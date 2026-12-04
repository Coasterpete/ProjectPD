using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using PD.Core;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed partial class Win32Window(
    Win32WindowClass windowClass, Func<nint, Rect, PixelSize, int>? setDpiBounds = null) : IDisposable
{
    [ThreadStatic]
    private static Dictionary<nint, Win32Window>? s_windows;

    [ThreadStatic]
    private static nint s_creationToken;

    [ThreadStatic]
    private static int s_procedureDepth;

    private Win32PlatformWindow? _contract;
    private WindowsPlatformBackend? _backend;
    private nint _handle;
    private bool _wasAssociated;
    private bool _destroying;
    private uint _dpi;
    private bool _processingGeometry;
    private bool _pendingSize;
    private (uint Dpi, Rect Bounds, PixelSize Size)? _pendingDpiChange;

    internal nint Handle
    {
        get
        {
            windowClass.VerifyAccess();
            ObjectDisposedException.ThrowIf(_handle == 0 || _destroying, this);
            return _handle;
        }
    }

    internal bool HasNativeWindow => _handle != 0;
    private void VerifyRenderingAccess() => windowClass.VerifyAccess();

    internal static bool IsInWindowProcedure => s_procedureDepth != 0;
    internal double ScaleFactor => Win32DisplayScaling.GetScaleFactor(_dpi);

    internal void AttachContract(Win32PlatformWindow contract, WindowsPlatformBackend backend)
    {
        _contract = contract;
        _backend = backend;
    }

    internal static unsafe nint ProcedureAddress =>
        (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WindowProcedure;

    internal void Create(WindowOptions options)
    {
        windowClass.VerifyAccess();
        _dpi = Win32DpiAwareness.RunPerMonitorV2(() => CreateDpiAware(options));
    }

    private uint CreateDpiAware(WindowOptions options)
    {
        _chromeOptions = options;
        uint style = GetWindowStyle(options.IsResizable);
        _chromeStyle = style;
        uint sizingDpi = NativeMethods.GetDpiForSystem();
        WindowSize initial = ConstrainInitialSize(options);
        PixelSize outerSize = OuterSize(initial, sizingDpi);
        using var errors = new Win32CallbackErrors.Scope();
        GCHandle creationHandle = GCHandle.Alloc(this);
        nint previousToken = s_creationToken;
        nint hwnd;
        int error;
        try
        {
            s_creationToken = GCHandle.ToIntPtr(creationHandle);
            hwnd = NativeMethods.CreateWindowExW(
                0, windowClass.Name, options.Title, style, CwUseDefault, CwUseDefault,
                outerSize.Width, outerSize.Height, (options.Owner as Win32PlatformWindow)?.Handle ?? 0,
                0, windowClass.Instance, s_creationToken);
            error = hwnd == 0 ? Marshal.GetLastPInvokeError() : 0;
        }
        finally
        {
            s_creationToken = previousToken;
            creationHandle.Free();
        }

        if (hwnd == 0)
        {
            // Creation can fail before or after WM_NCCREATE. Windows owns any failed native HWND.
            Detach(_handle);
            var nativeFailure = NativeMethods.Error(nameof(NativeMethods.CreateWindowExW), error);
            Win32CallbackErrors.ThrowPending(nativeFailure);
        }

        if (!_wasAssociated)
        {
            // Keep an unexpected native handle available for rollback.
            _handle = hwnd;
        }

        ThrowPendingCallbackFailure();
        VerifyLiveAssociation(hwnd);
        if (options.StartupPlacement != WindowStartupPlacement.Default) { CenterWindow(hwnd, options, initial); }
        if (options.Icon is { } icon) { SetNativeIcon(hwnd, icon); }
        uint effectiveDpi = ReadWindowDpi(hwnd);
        const uint sizingFlags = SwpNoMove | SwpNoZOrder | SwpNoActivate;
        // Changing the bounds can move the window onto a different monitor again.
        // Limit corrections and keep the final native measurement if placement does not settle.
        for (int correction = 0; effectiveDpi != sizingDpi && correction < 2; correction++)
        {
            sizingDpi = effectiveDpi;
            outerSize = OuterSize(initial, sizingDpi);
            int result = NativeMethods.SetWindowPos(hwnd, 0, 0, 0, outerSize.Width, outerSize.Height, sizingFlags);
            CompleteNativeOperation(nameof(NativeMethods.SetWindowPos), result);
            VerifyLiveAssociation(hwnd);
            effectiveDpi = ReadWindowDpi(hwnd);
        }

        return effectiveDpi;
    }

    internal void Show() => SetVisibility(SwpShowWindow);

    internal void Show(Action onShown) => SetVisibility(SwpShowWindow, onShown);

    internal void Hide() => SetVisibility(SwpHideWindow);

    internal PixelSize GetClientSizeInNativePixels()
    {
        nint hwnd = Handle;
        return Win32DpiAwareness.RunPerMonitorV2(() => ReadClientSize(hwnd));
    }

    internal bool IsVisible => NativeMethods.IsWindowVisible(Handle) != 0;

    internal unsafe string GetTitle()
    {
        using var errors = new Win32CallbackErrors.Scope();
        int length = NativeMethods.GetWindowTextLengthW(Handle);
        CompleteTextRead(nameof(NativeMethods.GetWindowTextLengthW), length);
        Span<char> buffer = length < 256 ? stackalloc char[length + 1] : new char[checked(length + 1)];
        fixed (char* text = buffer)
        {
            int count = NativeMethods.GetWindowTextW(Handle, text, buffer.Length);
            CompleteTextRead(nameof(NativeMethods.GetWindowTextW), count);
            return new string(buffer[..count]);
        }
    }

    internal void SetTitle(string title)
    {
        using var errors = new Win32CallbackErrors.Scope();
        int result = NativeMethods.SetWindowTextW(Handle, title);
        CompleteNativeOperation(nameof(NativeMethods.SetWindowTextW), result);
    }

    internal WindowState GetState()
    {
        nint hwnd = Handle;
        if (NativeMethods.IsIconic(hwnd) != 0)
        {
            return WindowState.Minimized;
        }

        return NativeMethods.IsZoomed(hwnd) != 0 ? WindowState.Maximized : WindowState.Normal;
    }

    internal void SetState(WindowState state)
    {
        int command = state switch
        {
            WindowState.Minimized => SwShowMinNoActive,
            WindowState.Maximized => SwShowMaximized,
            _ => SwShowNormal
        };
        using var errors = new Win32CallbackErrors.Scope();
        NativeMethods.ShowWindow(Handle, command);
        ThrowPendingCallbackFailure();
    }

    public void Dispose()
    {
        windowClass.VerifyAccess();
        nint hwnd = _handle;
        if (hwnd == 0)
        {
            return;
        }

        if (_destroying)
        {
            return;
        }

        using var errors = new Win32CallbackErrors.Scope();
        _destroying = true;
        try
        {
            DetachInputForDestruction();
            DetachRenderingForDestruction();
            int result = NativeMethods.DestroyWindow(hwnd);
            int error = result == 0 ? Marshal.GetLastPInvokeError() : 0;
            if (result != 0 && _handle == hwnd)
            {
                Detach(hwnd);
                NotifyNativeClosed();
            }

            CompleteNativeOperation(nameof(NativeMethods.DestroyWindow), result, error);
        }
        finally
        {
            _destroying = false;
        }
    }

    internal static uint GetWindowStyle(bool isResizable)
    {
        const uint baseStyle = WsCaption | WsSysMenu | WsMinimizeBox;
        return isResizable ? baseStyle | WsThickFrame | WsMaximizeBox : baseStyle;
    }

    private static PixelSize GetOuterSize(WindowSize logicalSize, uint style, uint dpi)
    {
        double scaleFactor = Win32DisplayScaling.GetScaleFactor(dpi);
        int clientWidth = Win32DisplayScaling.ToNativeDimension(logicalSize.Width, scaleFactor, nameof(WindowSize.Width));
        int clientHeight = Win32DisplayScaling.ToNativeDimension(logicalSize.Height, scaleFactor, nameof(WindowSize.Height));

        // Calculate the frame separately to keep large client dimensions out of the native arithmetic.
        Rect frame = default;
        if (NativeMethods.AdjustWindowRectExForDpi(ref frame, style, 0, 0, dpi) == 0)
        {
            throw NativeMethods.Error(nameof(NativeMethods.AdjustWindowRectExForDpi), Marshal.GetLastPInvokeError());
        }

        return new PixelSize(
            Win32DisplayScaling.AddFrame(clientWidth, frame.Left, frame.Right, nameof(WindowSize.Width)),
            Win32DisplayScaling.AddFrame(clientHeight, frame.Top, frame.Bottom, nameof(WindowSize.Height)));
    }

    private static uint ReadWindowDpi(nint hwnd)
    {
        uint dpi = NativeMethods.GetDpiForWindow(hwnd);
        if (dpi == 0)
        {
            throw NativeMethods.Error(nameof(NativeMethods.GetDpiForWindow), 0);
        }

        return dpi;
    }

    private bool HasLiveAssociation(nint hwnd) =>
        !_destroying && _handle == hwnd && ReferenceEquals(FindAssociatedWindow(hwnd), this);

    private void VerifyLiveAssociation(nint hwnd)
    {
        if (!HasLiveAssociation(hwnd))
        {
            throw new InvalidOperationException("The native window did not remain associated during creation.");
        }
    }

    private void OnDpiChanged(nint hwnd, uint dpi, Rect bounds, PixelSize size)
    {
        if (dpi == (_pendingDpiChange?.Dpi ?? _dpi))
        {
            return;
        }

        _pendingDpiChange = (dpi, bounds, size);
        ProcessPendingGeometry(hwnd);
    }

    private void ProcessPendingGeometry(nint hwnd)
    {
        if (_processingGeometry)
        {
            return;
        }

        _processingGeometry = true;
        try
        {
            while (_pendingDpiChange.HasValue || _pendingSize)
            {
                // A newer DPI can arrive inside SetWindowPos. Apply it before publishing geometry.
                while (HasLiveAssociation(hwnd) && _pendingDpiChange is { } change)
                {
                    _pendingDpiChange = null;
                    _dpi = change.Dpi;
                    int result = setDpiBounds is null
                        ? NativeMethods.SetWindowPos(hwnd, 0, change.Bounds.Left, change.Bounds.Top,
                            change.Size.Width, change.Size.Height, SwpNoZOrder | SwpNoActivate)
                        : setDpiBounds(hwnd, change.Bounds, change.Size);
                    if (result == 0)
                    {
                        Win32CallbackErrors.Capture(
                            NativeMethods.Error(nameof(NativeMethods.SetWindowPos), Marshal.GetLastPInvokeError()), _backend);
                    }
                }

                if (!HasLiveAssociation(hwnd))
                {
                    return;
                }

                // Publish one snapshot before handling geometry queued by its subscribers.
                _pendingSize = false;
                _contract?.OnNativeGeometryChanged(ReadClientSize(hwnd), ScaleFactor);
            }
        }
        finally
        {
            _processingGeometry = false;
            _pendingDpiChange = null;
            _pendingSize = false;
            try
            {
                ObserveRenderingTarget(hwnd);
            }
            catch (Exception failure)
            {
                Win32CallbackErrors.Capture(failure, _backend);
            }
        }
    }

    private void SetVisibility(uint visibilityFlag, Action? onShown = null)
    {
        using var errors = new Win32CallbackErrors.Scope();
        nint hwnd = Handle;
        const uint preserve = SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate;
        int result = NativeMethods.SetWindowPos(hwnd, 0, 0, 0, 0, 0, preserve | visibilityFlag);
        if (result != 0 && onShown is not null)
        {
            // A callback may have failed even though Win32 applied the visibility change.
            try
            {
                onShown();
            }
            catch (Exception failure)
            {
                Win32CallbackErrors.Capture(failure);
            }
        }

        CompleteNativeOperation(nameof(NativeMethods.SetWindowPos), result);
    }

    private static void CompleteNativeOperation(string operation, int result, int? capturedError = null)
    {
        Exception? nativeFailure = result == 0
            ? NativeMethods.Error(operation, capturedError ?? Marshal.GetLastPInvokeError())
            : null;

        Win32CallbackErrors.ThrowPending(nativeFailure);
    }

    private static void CompleteTextRead(string operation, int length)
    {
        int error = length == 0 ? Marshal.GetLastPInvokeError() : 0;
        Win32CallbackErrors.ThrowPending(error == 0 ? null : NativeMethods.Error(operation, error));
    }

    private static PixelSize ReadClientSize(nint hwnd)
    {
        if (NativeMethods.GetClientRect(hwnd, out Rect rect) == 0)
        {
            throw NativeMethods.Error(nameof(NativeMethods.GetClientRect), Marshal.GetLastPInvokeError());
        }

        return Win32DisplayScaling.MeasureRectangle(rect, allowEmpty: true);
    }

    private void NotifyNativeClosed()
    {
        Win32PlatformWindow? contract = _contract;
        _contract = null;
        contract?.OnNativeClosed();
    }

    internal static Win32Window? FindAssociatedWindow(nint hwnd)
    {
        return s_windows is not null && s_windows.TryGetValue(hwnd, out Win32Window? window) ? window : null;
    }

    private void Attach(nint hwnd)
    {
        if (_wasAssociated)
        {
            throw new InvalidOperationException("The native window was already associated during creation.");
        }

        (s_windows ??= []).Add(hwnd, this);
        _handle = hwnd;
        _wasAssociated = true;
    }

    private void Detach(nint hwnd)
    {
        if (hwnd != 0 && _handle == hwnd)
        {
            if (ReferenceEquals(FindAssociatedWindow(hwnd), this))
            {
                s_windows!.Remove(hwnd);
            }

            _handle = 0;
            if (_nativeIcon != 0)
            {
                NativeMethods.DestroyIcon(_nativeIcon);
                _nativeIcon = 0;
            }
        }
    }

    internal static void ThrowPendingCallbackFailure() => Win32CallbackErrors.ThrowPending();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        s_procedureDepth++;
        Win32Window? window = null;
        try
        {
            window = FindAssociatedWindow(hwnd);
            if (window is { _destroying: false } &&
                window.HandleChrome(hwnd, message, wParam, lParam, out nint chromeResult)) { return chromeResult; }
            switch (message)
            {
                case WmNcCreate:
                    nint token = lParam == 0 ? 0 : ((CreateStruct*)lParam)->CreateParams;
                    if (token == 0 || token != s_creationToken || Win32CallbackErrors.HasPending)
                    {
                        return 0;
                    }

                    ((Win32Window)GCHandle.FromIntPtr(token).Target!).Attach(hwnd);
                    break;
                case WmCreate when Win32CallbackErrors.HasPending:
                    return -1;
                case WmSize when window is { _contract: not null, _destroying: false }:
                    window._pendingSize = true;
                    window.ProcessPendingGeometry(hwnd);
                    window._contract?.ObservePresentationActivity();
                    return 0;
                case WmDpiChanged when window is { _destroying: false }:
                    // Initial creation uses GetDpiForWindow after Win32 has settled the placement.
                    if (window._dpi != 0)
                    {
                        uint dpi = Win32DisplayScaling.ReadMessageDpi(wParam);
                        if (lParam == 0)
                        {
                            throw new ArgumentNullException(nameof(lParam), "The DPI change has no recommended window rectangle.");
                        }

                        Rect bounds = *(Rect*)lParam;
                        window.OnDpiChanged(hwnd, dpi, bounds, Win32DisplayScaling.MeasureRectangle(bounds, allowEmpty: false));
                    }

                    return 0;
                case 0x0015 or 0x001A or 0x031E or 0x0320 when window is { _destroying: false }:
                    window._backend?.RefreshAppearance();
                    break;
                case WmPaint when window?._rendering is { } attachment:
                    if (window._input is null) { window.Paint(hwnd, attachment); }
                    else { InteractionDispatch.Current.Run(() => window.Paint(hwnd, attachment)); }
                    return 0;
                case WmTimer when window?._rendering?.HandleRestoreTimer(hwnd, wParam) == true:
                    return 0;
                case WmEraseBackground when window?._rendering is not null:
                    return 1;
                case WmWindowPosChanged when window is { _contract: not null, _destroying: false }:
                case WmShowWindow when window is { _contract: not null, _destroying: false }:
                    window!._windowPositionDepth++;
                    nint positioned;
                    try
                    {
                        positioned = NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
                    }
                    finally
                    {
                        window._windowPositionDepth--;
                    }
                    window.ObserveRenderingTarget(hwnd);
                    window._contract?.ObservePresentationActivity();
                    return positioned;
                case WmClose when window?._contract is not null:
                    if (!window._destroying)
                    {
                        window._contract.OnNativeCloseRequested();
                    }

                    return 0;
                case WmDestroy when window is not null:
                    window._destroying = true;
                    window._contract?.OnNativeDestroying();
                    window.DetachInputForDestruction();
                    window.DetachRenderingForDestruction();
                    break;
                case WmNcDestroy when window is not null:
                    window._destroying = true;
                    window._contract?.OnNativeDestroying();
                    window.DetachInputForDestruction();
                    window.DetachRenderingForDestruction();
                    window.Detach(hwnd);
                    nint result = NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
                    window.NotifyNativeClosed();
                    return result;
            }

            if (window is { _destroying: false, _input: { } input } &&
                input.Handle(message, wParam, lParam, out nint inputResult))
            {
                return inputResult;
            }
            return NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
        }
        catch (Exception failure)
        {
            Win32CallbackErrors.Capture(failure, window?._backend);
            if (window?._input is not null && message is
                Win32InputTranslation.KeyDown or Win32InputTranslation.KeyUp or
                Win32InputTranslation.SystemKeyDown or Win32InputTranslation.SystemKeyUp or
                InputAttachment.CancelMode or InputAttachment.Activate or
                InputAttachment.SetFocus or InputAttachment.KillFocus)
            {
                return NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
            }
            return message == WmCreate ? -1 : 0;
        }
        finally
        {
            s_procedureDepth--;
        }
    }
}
