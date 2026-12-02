using System.Runtime.InteropServices;
using PD.Core;
using PD.Input;
using PD.Platform;
using PD.Rendering;
using static PD.Platform.Windows.NativeTypes;
using static PD.Platform.Windows.Win32InputTranslation;

namespace PD.Platform.Windows;

internal sealed partial class Win32Window
{
    private InputAttachment? _input;

    private void DetachInputForDestruction()
    {
        try { _input?.Close(PointerChangeReason.WindowDestroyed); }
        catch (Exception exception) { Win32CallbackErrors.Capture(exception, _backend); }
    }

    internal InputAttachment AttachInput(InputManager manager, bool enableAccessibility = false)
    {
        nint hwnd = Handle;
        if (_input is not null) { throw new InvalidOperationException("The window already has an input attachment."); }

        var attachment = new InputAttachment(this, hwnd, manager);
        manager.Bind(attachment);
        _input = attachment;
        try
        {
            if (enableAccessibility) { attachment.EnableAccessibility(); }
            return attachment;
        }
        catch
        {
            attachment.Close(PointerChangeReason.AttachmentDisposed);
            throw;
        }
    }

    internal sealed class InputAttachment(Win32Window owner, nint hwnd, InputManager input) : IPlatformInputPeer
    {
        internal const uint Activate = 0x0006, SetFocus = 0x0007, KillFocus = 0x0008, CancelMode = 0x001F,
            SetCursorMessage = 0x0020, CaptureChanged = 0x0215, EnterMenuLoop = 0x0211, ExitMenuLoop = 0x0212,
            EnterSizeMove = 0x0231, ExitSizeMove = 0x0232;
        private const uint TrackLeave = 2, CancelTracking = 0x80000000;
        private readonly Win32TextTranslation _text = new();
        private Win32Ime? _ime;
        private Win32Accessibility? _accessibility;
        private readonly int[] _pressCounts = new int[6];
        private Point _lastPoint;
        private Point _lastClickPoint;
        private PointerButton _lastClickButton;
        private uint _lastClickTime;
        private int _lastClickCount;
        private int _loopDepth;
        private bool _tracking;
        private bool _releasingCapture;
        private bool _inside;
        private bool _enabled = true;
        private RenderViewport? _viewport;
        private CursorShape _cursor;
        private nint _cursorHandle;

        internal bool IsEnabled => _enabled;
        internal VisualSnapshot? PresentedSnapshot => _enabled && _viewport is not null ? input.PresentedSnapshot : null;
        internal void EnableAccessibility() => _accessibility = new(hwnd, input);

        internal void ObserveViewport(RenderViewport? viewport)
        {
            if (!_enabled) { return; }
            if (_viewport != viewport) { ResetText(); }
            _viewport = viewport;
            _accessibility?.Present(null, 0);
            input.InvalidatePresentation(this, viewportChanged: true);
            try { ResetMouse(); }
            finally
            {
                input.SetKeyboardActive(this, viewport is not null && _loopDepth == 0 && NativeMethods.GetFocus() == hwnd);
            }
        }

        internal void Presented(VisualSnapshot snapshot)
        {
            if (_enabled)
            {
                input.SetPresented(this, snapshot);
                if (_viewport is { } viewport)
                {
                    _ime?.Position(snapshot, viewport);
                    _accessibility?.Present(snapshot, viewport.ScaleFactor);
                }
            }
        }

        internal void PresentationFailed()
        {
            if (_enabled)
            {
                input.InvalidatePresentation(this, viewportChanged: false);
                _accessibility?.Present(null, 0);
            }
        }

        internal void Close(PointerChangeReason reason)
        {
            if (_enabled) { input.Unbind(this, reason); }
        }

        internal bool Handle(uint message, nuint parameter, nint detail, out nint result)
        {
            result = 0;
            switch (message)
            {
                case 0x003D when _accessibility is { } accessibility && unchecked((int)detail) == -25:
                    result = accessibility.GetObject(parameter, detail);
                    return true;
                case 0x0003 or 0x000A:
                    _accessibility?.NativeStateChanged();
                    return false;
                case Activate:
                    if ((parameter & 0xFFFF) == 0) { Deactivate(); }
                    else if (NativeMethods.GetFocus() == hwnd) { ActivateKeyboard(); }
                    return false;
                case SetFocus:
                    ActivateKeyboard();
                    return false;
                case KillFocus:
                    Deactivate();
                    return false;
                case CaptureChanged:
                    if (detail != hwnd && !_releasingCapture)
                    {
                        input.CaptureLost(this, Mouse);
                        ResetClicks();
                    }
                    return false;
                case CancelMode:
                    Suspend();
                    return false;
                case EnterMenuLoop:
                case EnterSizeMove:
                    _loopDepth++;
                    InteractionDispatch.Current.Run(() =>
                    {
                        try { Suspend(); }
                        finally { input.SetKeyboardActive(this, false); }
                    });
                    return false;
                case ExitMenuLoop:
                case ExitSizeMove:
                    if (_loopDepth > 0) { _loopDepth--; }
                    if (NativeMethods.GetFocus() == hwnd) { ActivateKeyboard(); }
                    return false;
                case SetCursorMessage when _loopDepth == 0 && ((nuint)detail & 0xFFFF) == 1:
                    ApplyCursor();
                    result = 1;
                    return true;
            }

            RenderViewport? viewport = _loopDepth == 0 && owner.IsGeometryStable ? _viewport : null;
            bool admitsInput = viewport is not null;
            if (Win32Ime.IsImeMessage(message))
            {
                if (admitsInput && input.IsKeyboardActive)
                {
                    _ime ??= new(hwnd, input, this);
                    return _ime.Handle(message, parameter, detail, viewport!.Value, out result);
                }
                return _ime?.SuppressCharacter(message) == true;
            }
            switch (message)
            {
                case KeyDown:
                case KeyUp:
                case SystemKeyDown:
                case SystemKeyUp:
                    if (admitsInput && _ime?.IsComposing != true)
                    {
                        bool pressed = message is KeyDown or SystemKeyDown;
                        input.ReceiveKey(this, Keyboard(unchecked((uint)parameter), detail, pressed, ReadModifiers()), pressed,
                            message is SystemKeyDown or SystemKeyUp);
                    }
                    // DefWindowProc owns system keys, including the F10 and Alt menu behavior.
                    return false;
                case Character:
                    if (admitsInput && input.IsKeyboardActive && _ime?.IsComposing != true)
                    {
                        DeliverText(_text.Character(parameter, RepeatCount(detail)));
                    }
                    return true;
                case DeadCharacter:
                    _text.Reset();
                    return true;
                case UnicodeCharacter:
                    if (parameter == UnicodeProbe)
                    {
                        result = 1;
                        return true;
                    }
                    if (admitsInput && input.IsKeyboardActive)
                    {
                        DeliverText(_text.Unicode(parameter, RepeatCount(detail)));
                    }
                    return true;
                case MouseLeave:
                    _tracking = false;
                    _inside = false;
                    if (viewport is { } leaveViewport)
                    {
                        PointerButtons buttons = input.GetPointerState(Mouse)?.Sample.Buttons ?? PointerButtons.None;
                        input.ReceivePointer(this, new(
                            new(Mouse, PointerDeviceKind.Mouse, _lastPoint.X / leaveViewport.ScaleFactor,
                                _lastPoint.Y / leaveViewport.ScaleFactor, buttons, ReadModifiers(), false), PointerPacketKind.Leave));
                    }
                    return true;
                case MouseMove:
                case LeftDown:
                case LeftUp:
                case RightDown:
                case RightUp:
                case MiddleDown:
                case MiddleUp:
                case XDown:
                case XUp:
                case MouseWheel:
                case MouseHorizontalWheel:
                    if (viewport is not { } pointerViewport)
                    {
                        if (message is LeftUp or RightUp or MiddleUp or XUp) { Suspend(); }
                        return false;
                    }
                    if ((message is XDown or XUp) && Button(message, parameter) == PointerButton.None) { return false; }
                    HandlePointer(message, parameter, detail, pointerViewport);
                    result = message is XDown or XUp ? 1 : 0;
                    return true;
                default:
                    return false;
            }
        }

        public bool TryCapture(PointerId id)
        {
            if (id != Mouse || !_enabled || _loopDepth != 0 || _viewport is null || !owner.HasLiveAssociation(hwnd))
            {
                return false;
            }
            NativeMethods.SetCapture(hwnd);
            return HasCapture(id);
        }

        public bool HasCapture(PointerId id) => id == Mouse && NativeMethods.GetCapture() == hwnd;

        public void ReleaseCapture(PointerId id)
        {
            if (!HasCapture(id)) { return; }

            _releasingCapture = true;
            try
            {
                if (NativeMethods.ReleaseCapture() == 0 && HasCapture(id))
                {
                    throw NativeMethods.Error(nameof(NativeMethods.ReleaseCapture), Marshal.GetLastPInvokeError());
                }
            }
            finally { _releasingCapture = false; }
        }

        public void SetCursor(CursorShape cursor)
        {
            _cursor = cursor;
            _cursorHandle = 0;
            if (_enabled && (_inside || HasCapture(Mouse))) { ApplyCursor(); }
        }

        public void ResetText()
        {
            _text.Reset();
            _ime?.Cancel();
        }

        public void Detach()
        {
            if (!_enabled) { return; }
            _enabled = false;
            if (ReferenceEquals(owner._input, this)) { owner._input = null; }
            try { ReleaseCapture(Mouse); }
            finally
            {
                ResetMouse();
                ResetText();
                _accessibility?.Dispose();
                _accessibility = null;
                _cursorHandle = 0;
            }
        }

        private void HandlePointer(uint message, nuint parameter, nint detail, RenderViewport viewport)
        {
            Point point = PointFromMessage(detail);
            bool wheel = message is MouseWheel or MouseHorizontalWheel;
            bool overWindow = true;
            if (wheel)
            {
                overWindow = NativeMethods.WindowFromPoint(point) == hwnd;
                if (NativeMethods.ScreenToClient(hwnd, ref point) == 0)
                {
                    throw NativeMethods.Error(nameof(NativeMethods.ScreenToClient), Marshal.GetLastPInvokeError());
                }
            }

            bool inside = overWindow && point.X >= 0 && point.Y >= 0 &&
                point.X < viewport.PixelWidth && point.Y < viewport.PixelHeight;
            if (inside && !wheel && HasCapture(Mouse))
            {
                // Capture can deliver client-relative points covered by another top-level window.
                Point screen = point;
                inside = NativeMethods.ClientToScreen(hwnd, ref screen) != 0 && NativeMethods.WindowFromPoint(screen) == hwnd;
            }
            if (inside && !_tracking && !wheel)
            {
                Track(TrackLeave);
                _tracking = true;
            }
            _inside = inside;
            _lastPoint = point;
            var modifiers = ReadModifiers(includeShiftAndControl: false);
            if ((parameter & 0x04) != 0) { modifiers |= KeyModifiers.Shift; }
            if ((parameter & 0x08) != 0) { modifiers |= KeyModifiers.Control; }

            PointerButton button = Button(message, parameter);
            int count = button == PointerButton.None ? 0 : CountClicks(
                button, point, message is LeftDown or RightDown or MiddleDown or XDown);
            input.ReceivePointer(this, Pointer(message, parameter, point, viewport.ScaleFactor, inside, modifiers, count));
        }

        private int CountClicks(PointerButton button, Point point, bool down)
        {
            int index = (int)button;
            if (!down)
            {
                int count = _pressCounts[index];
                _pressCounts[index] = 0;
                return count;
            }

            uint time = NativeMethods.GetMessageTime();
            uint dpi = owner._dpi;
            int width = Math.Max(1, NativeMethods.GetSystemMetricsForDpi(36, dpi));
            int height = Math.Max(1, NativeMethods.GetSystemMetricsForDpi(37, dpi));
            bool within = button == _lastClickButton && _pressCounts[index] == 0 &&
                unchecked(time - _lastClickTime) <= NativeMethods.GetDoubleClickTime() &&
                2 * Math.Abs(point.X - _lastClickPoint.X) <= width &&
                2 * Math.Abs(point.Y - _lastClickPoint.Y) <= height;
            _lastClickCount = within && _lastClickCount < int.MaxValue ? _lastClickCount + 1 : 1;
            _lastClickButton = button;
            _lastClickPoint = point;
            _lastClickTime = time;
            return _pressCounts[index] = _lastClickCount;
        }

        private void Track(uint flags)
        {
            var request = new MouseTracking
            {
                Size = (uint)Marshal.SizeOf<MouseTracking>(), Flags = flags, Window = hwnd
            };
            if (NativeMethods.TrackMouseEvent(ref request) == 0 && owner.HasNativeWindow && !owner._destroying)
            {
                throw NativeMethods.Error(nameof(NativeMethods.TrackMouseEvent), Marshal.GetLastPInvokeError());
            }
        }

        private void ResetClicks()
        {
            Array.Clear(_pressCounts);
            _lastClickButton = PointerButton.None;
            _lastClickCount = 0;
        }

        private void ResetMouse()
        {
            bool tracking = _tracking;
            _tracking = false;
            _inside = false;
            ResetClicks();
            if (tracking && owner.HasNativeWindow) { Track(TrackLeave | CancelTracking); }
        }

        private void ApplyCursor()
        {
            if (_cursorHandle == 0)
            {
                int resource = _cursor switch
                {
                    CursorShape.Text => 32513, CursorShape.Crosshair => 32515, CursorShape.Hand => 32649,
                    CursorShape.ResizeNorthwestSoutheast => 32642, CursorShape.ResizeNortheastSouthwest => 32643,
                    CursorShape.ResizeHorizontal => 32644, CursorShape.ResizeVertical => 32645, CursorShape.Move => 32646,
                    _ => 32512
                };
                _cursorHandle = NativeMethods.LoadCursorW(0, resource);
                if (_cursorHandle == 0)
                {
                    throw NativeMethods.Error(nameof(NativeMethods.LoadCursorW), Marshal.GetLastPInvokeError());
                }
            }
            NativeMethods.SetCursor(_cursorHandle);
        }

        private void Suspend()
        {
            try { input.SuspendPointer(this, PointerChangeReason.NativeCanceled); }
            finally { ResetMouse(); ResetText(); }
        }

        private void Deactivate()
        {
            try
            {
                if (input.IsKeyboardActive) { input.SetKeyboardActive(this, false); }
                else { input.SuspendPointer(this, PointerChangeReason.WindowDeactivated); }
            }
            finally { ResetMouse(); ResetText(); }
        }

        private void ActivateKeyboard() => input.SetKeyboardActive(this, _viewport is not null && _loopDepth == 0);

        private void DeliverText((string Text, int Repeat)? translated)
        {
            if (translated is { } text) { input.ReceiveText(this, text.Text, text.Repeat); }
        }

        private static KeyModifiers ReadModifiers(bool includeShiftAndControl = true)
        {
            KeyModifiers modifiers = KeyModifiers.None;
            if (includeShiftAndControl)
            {
                if (NativeMethods.GetKeyState(0x10) < 0) { modifiers |= KeyModifiers.Shift; }
                if (NativeMethods.GetKeyState(0x11) < 0) { modifiers |= KeyModifiers.Control; }
            }
            if (NativeMethods.GetKeyState(0x12) < 0) { modifiers |= KeyModifiers.Alt; }
            if (NativeMethods.GetKeyState(0x5B) < 0 || NativeMethods.GetKeyState(0x5C) < 0) { modifiers |= KeyModifiers.Meta; }
            if ((NativeMethods.GetKeyState(0x14) & 1) != 0) { modifiers |= KeyModifiers.CapsLock; }
            if ((NativeMethods.GetKeyState(0x90) & 1) != 0) { modifiers |= KeyModifiers.NumLock; }
            if ((NativeMethods.GetKeyState(0x91) & 1) != 0) { modifiers |= KeyModifiers.ScrollLock; }
            return modifiers;
        }
    }
}

