using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;
using static PD.Platform.Windows.Win32InputTranslation;
using static PD.Tests.Win32WindowIntegrationTests;
using static PD.Tests.WindowsBackendIntegrationTests;

namespace PD.Tests;

[TestClass]
public sealed class WindowsInputTranslationTests
{
    [TestMethod]
    public void SignedCoordinatesHighResolutionWheelAndAdditionalButtonFlagsSurviveTranslation()
    {
        Point location = PointFromMessage(Pack(-13, -7));
        Assert.AreEqual(-13, location.X);
        Assert.AreEqual(-7, location.Y);
        PointerPacket wheel = Pointer(MouseHorizontalWheel, unchecked((uint)(-30 & 0xFFFF) << 16) | 0x58u,
            location, 1.25, false, KeyModifiers.Alt | KeyModifiers.Control);
        Assert.AreEqual(-10.4, wheel.Sample.X);
        Assert.AreEqual(-5.6, wheel.Sample.Y);
        Assert.AreEqual(-0.25, wheel.WheelDeltaX);
        Assert.AreEqual(PointerButtons.Middle | PointerButtons.X2, wheel.Sample.Buttons);
        Assert.AreEqual(KeyModifiers.Alt | KeyModifiers.Control, wheel.Sample.Modifiers);
        PointerPacket press = Pointer(XDown, 0x10000u, location, 1.5, false, KeyModifiers.None, 2);
        Assert.AreEqual(PointerButton.X1, press.ChangedButton);
        Assert.AreEqual(PointerButtons.X1, press.Sample.Buttons);
        Assert.AreEqual(2, press.ClickCount);
        Assert.AreEqual(PointerButtons.None,
            Pointer(XUp, 0x10020u, location, 1.5, false, KeyModifiers.None).Sample.Buttons);
    }

    [TestMethod]
    public void KeyPressDistinguishesLayoutPositionKeypadModifiersAndRepeats()
    {
        KeyInput repeated = Keyboard(0x41, (nint)0x40100003, true, KeyModifiers.Shift);
        Assert.AreEqual(Key.A, repeated.LogicalKey);
        Assert.AreEqual(Key.Q, repeated.PhysicalKey);
        Assert.AreEqual(3, repeated.RepeatCount);
        Assert.IsTrue(repeated.IsRepeat);
        KeyInput keypad = Keyboard(0x23, (nint)0x004F0001, true, KeyModifiers.None);
        Assert.AreEqual(Key.End, keypad.LogicalKey);
        Assert.AreEqual(Key.Numpad1, keypad.PhysicalKey);
        Assert.AreEqual(Key.End, Keyboard(0x23, (nint)0x014F0001, true, KeyModifiers.None).PhysicalKey);
        Assert.AreEqual(Key.NumpadEnter, Keyboard(0x0D, (nint)0x011C0001, true, KeyModifiers.None).PhysicalKey);
        Assert.AreEqual(Key.RightAlt, Keyboard(0x12, (nint)0x01380001, true,
            KeyModifiers.Control | KeyModifiers.Alt).PhysicalKey);
        Assert.IsFalse(Keyboard(0x41, (nint)0x40100001, false, KeyModifiers.None).IsRepeat);
        Assert.AreEqual(Key.F12, Keyboard(0x7B, (nint)0x00580001, true, KeyModifiers.None).PhysicalKey);
    }

    [TestMethod]
    public void TextTranslationCombinesSurrogatesResetsAndFiltersControlCodes()
    {
        var translator = new Win32TextTranslation();
        Assert.IsNull(translator.Character(0xD83D, 2));
        Assert.AreEqual(("😀", 2), translator.Character(0xDE00, 2)!.Value);
        Assert.IsNull(translator.Character(0xDE00, 1));
        Assert.IsNull(translator.Character(0xD83D, 1));
        translator.Reset();
        Assert.IsNull(translator.Character(0xDE00, 1));
        Assert.IsNull(translator.Character(9, 1));
        Assert.IsNull(translator.Unicode(0x110000, 1));
        Assert.AreEqual(("é", 1), translator.Character('é', 1)!.Value);
        Assert.AreEqual(("𝄞", 1), translator.Unicode(0x1D11E, 1)!.Value);
    }

    internal static nint Pack(int x, int y) => unchecked((nint)((uint)(ushort)x | ((uint)(ushort)y << 16)));
}

[TestClass]
[TestCategory("WindowsIntegration")]
public sealed class WindowsInputTests
{
    private static readonly ColorRgba32 Clear = new(255, 255, 255);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void ReplayFailureRetainsInputAndPartialExposureRecoversTheEntireUpdate()
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var item = new Tile(75);
            using var tree = new VisualTree(backend.Dispatcher) { Root = item };
            using var input = new InputManager(tree);
            var renderer = new ProbeRenderer();
            using IDisposable host = WindowsRetainedRendering.Attach(window, tree, new(renderer), Clear, input);
            window.IsVisible = true;
            Paint(window.Handle);
            VisualSnapshot first = input.PresentedSnapshot!;
            Assert.AreSame(tree.Snapshot, first);
            int presses = 0;
            item.AddHandler(InputEvents.PointerPressed, (_, _) => presses++);

            item.LocalTransform = Affine2D.CreateTranslation(90, 0);
            var failure = new ApplicationException("replay");
            renderer.BeforeDraw = () => throw failure;
            Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(() => Paint(window.Handle)));
            Assert.AreNotSame(first, tree.Snapshot);
            Assert.AreSame(first, input.PresentedSnapshot);
            MousePacket(window, LeftDown, 15, 15);
            MousePacket(window, LeftUp, 15, 15);
            Assert.AreEqual(1, presses);

            renderer.BeforeDraw = null;
            InvalidateSmall(window.Handle);
            Paint(window.Handle);
            Assert.AreSame(tree.Snapshot, input.PresentedSnapshot);
            MousePacket(window, LeftDown, 15, 15);
            MousePacket(window, LeftUp, 15, 15);
            MousePacket(window, LeftDown, 103, 15);
            MousePacket(window, LeftUp, 103, 15);
            Assert.AreEqual(2, presses);
            Assert.AreEqual(0x000000A5u, PixelAt(window, 105, 15));

            VisualSnapshot accepted = input.PresentedSnapshot!;
            InvalidateSmall(window.Handle);
            Paint(window.Handle);
            Assert.AreSame(accepted, input.PresentedSnapshot);
        });
    }

    [TestMethod]
    public void TransferRejectionSuspendsSpatialInputAndNextPaintRestoresIt()
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var item = new Tile(75);
            using var tree = new VisualTree(backend.Dispatcher) { Root = item };
            using var input = new InputManager(tree);
            var renderer = new ProbeRenderer();
            using IDisposable host = WindowsRetainedRendering.Attach(window, tree, new(renderer), Clear, input);
            window.IsVisible = true;
            Paint(window.Handle);
            Assert.IsNotNull(input.PresentedSnapshot);
            renderer.RejectTransfer = true;
            item.InvalidateRender();
            Assert.ThrowsExactly<ArgumentException>(() => Paint(window.Handle));
            Assert.IsNotNull(tree.Snapshot);
            Assert.IsNull(input.PresentedSnapshot);
            int presses = 0;
            item.AddHandler(InputEvents.PointerPressed, (_, _) => presses++);
            MousePacket(window, LeftDown, 15, 15);
            Assert.AreEqual(0, presses);
            renderer.RejectTransfer = false;
            InvalidateSmall(window.Handle);
            Paint(window.Handle);
            Assert.AreSame(tree.Snapshot, input.PresentedSnapshot);
            MousePacket(window, LeftDown, 15, 15);
            Assert.AreEqual(1, presses);
        });
    }

    [TestMethod]
    public void ReentrantResizeObsoletesFrameAndDpiChangeRequiresPresentation()
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var item = new Tile(75);
            using var tree = new VisualTree(backend.Dispatcher) { Root = item };
            using var input = new InputManager(tree);
            var renderer = new ProbeRenderer();
            using IDisposable host = WindowsRetainedRendering.Attach(window, tree, new(renderer), Clear, input);
            window.IsVisible = true;
            Paint(window.Handle);
            renderer.BeforeDraw = () =>
            {
                renderer.BeforeDraw = null;
                Assert.AreNotEqual(0, NativeMethods.SetWindowPos(window.Handle, 0, 0, 0, 405, 285,
                    SwpNoMove | SwpNoZOrder | SwpNoActivate));
            };
            item.InvalidateRender();
            Paint(window.Handle);
            Assert.IsNull(input.PresentedSnapshot);
            Paint(window.Handle);
            Assert.AreSame(tree.Snapshot, input.PresentedSnapshot);
            var outer = new Rect { Left = 50, Top = 60, Right = 490, Bottom = 370 };
            nint address = Marshal.AllocHGlobal(Marshal.SizeOf<Rect>());
            try
            {
                Marshal.StructureToPtr(outer, address, false);
                Send(window.Handle, WmDpiChanged, 0x00780078, address);
            }
            finally { Marshal.FreeHGlobal(address); }
            Assert.IsNull(input.PresentedSnapshot);
            Assert.AreEqual(1.25, window.ScaleFactor);
            Paint(window.Handle);
            Assert.AreSame(tree.Snapshot, input.PresentedSnapshot);
        });
    }

    [TestMethod]
    public void NativeClickSeriesAndWheelUseTranslatedCoordinates()
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var item = new Tile(150);
            using var tree = new VisualTree(backend.Dispatcher) { Root = item };
            using var input = new InputManager(tree);
            using IDisposable host = WindowsRetainedRendering.Attach(window, tree,
                SkiaRendering.CreateCpuRenderer(), Clear, input);
            window.IsVisible = true;
            Paint(window.Handle);
            var counts = new List<int>();
            item.AddHandler(InputEvents.PointerPressed, (_, e) => counts.Add(e.ClickCount));
            item.AddHandler(InputEvents.PointerReleased, (_, e) => counts.Add(e.ClickCount));
            MousePacket(window, LeftDown, 18, 25);
            MousePacket(window, LeftUp, 18, 25);
            MousePacket(window, LeftDown, 18, 25);
            MousePacket(window, LeftUp, 18, 25);
            CollectionAssert.AreEqual(new[] { 1, 1, 2, 2 }, counts);

            Point client = new() { X = (int)(18 * window.ScaleFactor), Y = (int)(25 * window.ScaleFactor) };
            Point screen = client;
            Assert.AreNotEqual(0, NativeMethods.ClientToScreen(window.Handle, ref screen));
            if (NativeMethods.WindowFromPoint(screen) != window.Handle)
            {
                // Full-screen applications can cover the first monitor, including topmost test windows.
                // Place only this fixture on another available work area, with no activation.
                var workAreas = new List<Rect>();
                Assert.AreNotEqual(0, EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
                {
                    var info = new Win32Window.MonitorInfo { Size = (uint)Marshal.SizeOf<Win32Window.MonitorInfo>() };
                    if (NativeMethods.GetMonitorInfoW(monitor, ref info) != 0) { workAreas.Add(info.Work); }
                    return 1;
                }, 0));
                foreach (var bounds in workAreas.Where(area => screen.X < area.Left || screen.X >= area.Right ||
                             screen.Y < area.Top || screen.Y >= area.Bottom))
                {
                    Assert.AreNotEqual(0, NativeMethods.SetWindowPos(window.Handle, 0, bounds.Left + 55, bounds.Top + 55,
                        0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate));
                    client = new() { X = (int)(18 * window.ScaleFactor), Y = (int)(25 * window.ScaleFactor) };
                    screen = client;
                    Assert.AreNotEqual(0, NativeMethods.ClientToScreen(window.Handle, ref screen));
                    if (NativeMethods.WindowFromPoint(screen) == window.Handle) { Paint(window.Handle); break; }
                }
            }
            Assert.AreEqual(window.Handle, NativeMethods.WindowFromPoint(screen));
            var wheel = new List<(Point2D Point, double X, double Y)>();
            item.AddHandler(InputEvents.PointerWheel,
                (_, e) => wheel.Add((e.Position, e.WheelDeltaX, e.WheelDeltaY)));
            nint detail = WindowsInputTranslationTests.Pack(screen.X, screen.Y);
            Send(window.Handle, MouseWheel, 0x003C0000, detail);
            Send(window.Handle, MouseHorizontalWheel, 0xFFE20000, detail);
            var logical = new Point2D(client.X / window.ScaleFactor, client.Y / window.ScaleFactor);
            CollectionAssert.AreEqual(new[] { (logical, 0d, 0.5), (logical, -0.25, 0d) }, wheel);
        });
    }

    [TestMethod]
    public void NativeCharacterMessagesUseCurrentFocusAndProduceEachScalarOnce()
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            var root = new Tile(180);
            var first = new Tile(50) { Focusable = true };
            var second = new Tile(50) { Focusable = true };
            root.AddChild(first);
            root.AddChild(second);
            using var tree = new VisualTree(backend.Dispatcher) { Root = root };
            using var input = new InputManager(tree);
            using IDisposable host = WindowsRetainedRendering.Attach(window, tree,
                SkiaRendering.CreateCpuRenderer(), Clear, input);
            window.IsVisible = true;
            Paint(window.Handle);
            Send(window.Handle, Win32Window.InputAttachment.SetFocus);
            Assert.IsTrue(input.TryFocus(first));
            KeyInput? observed = null;
            first.AddHandler(InputEvents.KeyPressed, (_, e) => { observed = e.Input; input.TryFocus(second); });
            var texts = new List<string>();
            first.AddHandler(InputEvents.TextInput, (_, _) => Assert.Fail("Text used the old focus."));
            second.AddHandler(InputEvents.TextInput, (_, e) => texts.Add(e.Text));
            Send(window.Handle, KeyDown, 0x41, 0x40100003);
            Assert.AreEqual(Key.A, observed?.LogicalKey);
            Assert.AreEqual(Key.Q, observed?.PhysicalKey);
            Assert.AreEqual(3, observed?.RepeatCount);
            Assert.IsTrue(observed?.IsRepeat);
            Send(window.Handle, DeadCharacter, 0xB4, 1);
            Send(window.Handle, Character, 'é', 1);
            Send(window.Handle, Character, 0xD83D, 1);
            Send(window.Handle, Character, 0xDE00, 1);
            Assert.AreEqual((nint)1, Send(window.Handle, UnicodeCharacter, UnicodeProbe, 1));
            Assert.AreEqual((nint)0, Send(window.Handle, UnicodeCharacter, 0x1D11E, 1));
            Send(window.Handle, Character, 0x09, 1);
            Send(window.Handle, Character, 0xD83D, 1);
            Send(window.Handle, Win32Window.InputAttachment.KillFocus);
            Assert.IsNull(input.FocusedVisual);
            Send(window.Handle, Win32Window.InputAttachment.SetFocus);
            Assert.AreSame(second, input.FocusedVisual);
            Send(window.Handle, Character, 0xDE00, 1);
            CollectionAssert.AreEqual(new[] { "é", "😀", "𝄞" }, texts);
        });
    }

    [TestMethod]
    public void NativeCaptureIsReleasedOnDestructionAndCaptureStealingCancelsDrag()
    {
        RunOnDesktopThread(TestContext, () =>
        {
            using IPlatformBackend backend = CreateBackend();
            using Win32PlatformWindow window = Window(backend);
            using var other = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions());
            var item = new Tile(150) { Focusable = true };
            using var tree = new VisualTree(backend.Dispatcher) { Root = item };
            using var input = new InputManager(tree);
            using IDisposable host = WindowsRetainedRendering.Attach(window, tree,
                SkiaRendering.CreateCpuRenderer(), Clear, input);
            window.IsVisible = true;
            Paint(window.Handle);
            Send(window.Handle, Win32Window.InputAttachment.SetFocus);
            var cancellations = new List<PointerChangeReason?>();
            item.AddHandler(InputEvents.PointerPressed,
                (_, e) => Assert.IsTrue(input.TryBeginDrag(e.Sample.Id, item, e.ChangedButton)));
            item.AddHandler(InputEvents.DragCanceled, (_, e) => cancellations.Add(e.CancelReason));
            Point2D? lastMove = null;
            item.AddHandler(InputEvents.DragUpdated, (_, e) => lastMove = e.Position);
            MousePacket(window, LeftDown, 15, 16, flags: 1);
            Assert.AreEqual(window.Handle, NativeMethods.GetCapture());
            MousePacket(window, MouseMove, -21, -13, flags: 1);
            Assert.AreEqual(new Point2D((int)(-21 * window.ScaleFactor) / window.ScaleFactor,
                (int)(-13 * window.ScaleFactor) / window.ScaleFactor), lastMove);
            NativeMethods.SetCapture(other.Handle);
            Win32Window.ThrowPendingCallbackFailure();
            Assert.AreEqual(other.Handle, NativeMethods.GetCapture());
            Assert.IsNull(input.GetPointerState(Mouse)?.Captured);
            NativeMethods.ReleaseCapture();
            MousePacket(window, LeftDown, 15, 16, flags: 1);
            Assert.AreEqual(window.Handle, NativeMethods.GetCapture());
            window.Close();
            Assert.AreEqual(0, NativeMethods.GetCapture());
            Assert.IsNull(input.PresentedSnapshot);
            CollectionAssert.AreEqual(new PointerChangeReason?[]
                { PointerChangeReason.NativeCaptureLost, PointerChangeReason.WindowDestroyed }, cancellations);
        });
    }

    private static Win32PlatformWindow Window(IPlatformBackend backend)
    {
        var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions { InitialClientSize = new(340, 210) });
        Assert.AreNotEqual(0, NativeMethods.SetWindowPos(window.Handle, -1, 55, 55, 0, 0, SwpNoSize | SwpNoActivate));
        return window;
    }

    private static void Paint(nint hwnd)
    {
        using var scope = new Win32CallbackErrors.Scope();
        Assert.AreNotEqual(0, NativeMethods.UpdateWindow(hwnd));
        Win32Window.ThrowPendingCallbackFailure();
    }

    private static void MousePacket(Win32PlatformWindow window, uint message, int x, int y, nuint flags = 0) =>
        Send(window.Handle, message, flags, WindowsInputTranslationTests.Pack(
            (int)(x * window.ScaleFactor), (int)(y * window.ScaleFactor)));

    private static nint Send(nint hwnd, uint message, nuint parameter = 0, nint detail = 0)
    {
        using var scope = new Win32CallbackErrors.Scope();
        nint result = SendMessageW(hwnd, message, parameter, detail);
        Win32Window.ThrowPendingCallbackFailure();
        return result;
    }

    private static void InvalidateSmall(nint hwnd)
    {
        nint memory = Marshal.AllocHGlobal(Marshal.SizeOf<Rect>());
        try
        {
            Marshal.StructureToPtr(new Rect { Right = 8, Bottom = 8 }, memory, false);
            Assert.AreNotEqual(0, NativeMethods.InvalidateRect(hwnd, memory, 0));
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    private static uint PixelAt(Win32PlatformWindow window, int x, int y)
    {
        nint dc = NativeMethods.GetDC(window.Handle);
        Assert.AreNotEqual(0, dc);
        try { return GetPixel(dc, (int)(x * window.ScaleFactor), (int)(y * window.ScaleFactor)); }
        finally { NativeMethods.ReleaseDC(window.Handle, dc); }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, uint message, nuint parameter, nint detail);

    private delegate int MonitorCallback(nint monitor, nint dc, nint bounds, nint data);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int EnumDisplayMonitors(nint dc, nint clip, MonitorCallback callback, nint data);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern uint GetPixel(nint dc, int x, int y);

    private sealed class Tile(double size) : Visual
    {
        protected override Rect2D GetLocalBounds() => new(0, 0, size, size);
        protected override void OnRender(DrawingContext context, Rect2D localBounds) =>
            context.FillRectangle(localBounds, new SolidBrush(new(165, 0, 0)));
    }

    private sealed class ProbeRenderer : ICpuRenderer
    {
        private readonly SkiaCpuRenderer _renderer = new();
        internal Action? BeforeDraw;
        internal bool RejectTransfer;

        public ICpuRenderSurface CreateSurface(int width, int height) =>
            new ProbeSurface(this, _renderer.CreateSurface(width, height));

        private sealed class ProbeSurface(ProbeRenderer owner, ICpuRenderSurface surface) : ICpuRenderSurface
        {
            public int Stride => surface.Stride;
            public ReadOnlySpan<byte> GetPixels() => owner.RejectTransfer ? [] : surface.GetPixels();
            public void Draw(PortableFrame frame, RenderViewport viewport)
            {
                owner.BeforeDraw?.Invoke();
                surface.Draw(frame, viewport);
            }
            public void Dispose() => surface.Dispose();
        }
    }
}

