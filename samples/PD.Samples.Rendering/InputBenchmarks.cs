using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using static PD.Samples.Rendering.RenderingBenchmarks;

namespace PD.Samples.Rendering;

internal static class InputBenchmarks
{
    private static readonly PointerId Mouse = new(1);
    private static readonly Size2D Size = InteractiveLaboratory.ViewportSize;
    private const uint MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202;

    internal static void Run(ICpuRenderer renderer, string reportPath, bool native)
    {
        using Process process = Process.GetCurrentProcess();
        var report = new StringBuilder("workload,first_ms,p50_ms,p95_ms,p99_ms,managed_bytes,private_start,private_peak,private_end")
            .AppendLine();
        if (native) { MeasureNative(renderer, report, process); }
        else { MeasurePortable(renderer, report, process); }
        File.WriteAllText(reportPath, report.ToString());
    }

    private static void MeasurePortable(ICpuRenderer renderer, StringBuilder report, Process process)
    {
        using var tree = new VisualTree(new HeadlessDispatcher());
        using var input = new InputManager(tree);
        var peer = new HeadlessPeer();
        input.Bind(peer);
        input.SetKeyboardActive(peer, true);
        var lab = new InteractiveLaboratory(tree, input);
        var viewport = new RenderViewport(Size.Width, Size.Height, (int)Size.Width, (int)Size.Height, 1);
        using ICpuRenderSurface surface = renderer.CreateSurface(viewport.PixelWidth, viewport.PixelHeight);
        VisualSnapshot initial = tree.Update(Size);
        input.SetPresented(peer, initial);

        Visual handle = lab.FirstHandle;
        Visual canvas = lab.Canvas;
        (Point2D firstHandle, Point2D emptyCanvas) = GetProbes(lab, initial);

        MeasureCase("Geometry hit on transformed handle", () => initial.HitTest(firstHandle), report, process);
        MeasureCase("Pointer move with bounds hit and route", () => Send(PointerPacketKind.Move, emptyCanvas), report, process);
        var probe = new RoutedEvent<BenchmarkEventArgs>("Probe", RoutingStrategy.TunnelAndBubble);
        tree.Root!.AddHandler(probe, (_, _) => { }, RoutingPhase.Tunnel | RoutingPhase.Bubble);
        handle.AddHandler(probe, (_, _) => { });
        MeasureCase("Nested routed event", () => handle.RaiseEvent(probe, new BenchmarkEventArgs()), report, process);

        bool alternate = false;
        MeasureCase("Programmatic focus change", () =>
        {
            alternate = !alternate;
            input.TryFocus(alternate ? handle : canvas);
        }, report, process);
        MeasureCase("Button press capture and release", () =>
        {
            Send(PointerPacketKind.Press, firstHandle, PointerButtons.Primary, PointerButton.Primary);
            Send(PointerPacketKind.Release, firstHandle, changed: PointerButton.Primary);
        }, report, process);
        MeasureCase("Property invalidation and snapshot build", () =>
        {
            alternate = !alternate;
            handle.ZIndex = alternate ? 1 : 0;
            Publish();
        }, report, process);

        PortableFrame stable = new(tree.Snapshot!.Commands, InteractiveLaboratory.Background);
        MeasureCase("Stable cached spline replay", () => surface.Draw(stable, viewport), report, process);
        DescribeResources(report, "Stable cached spline replay", surface);

        int index = 0;
        SplineCurve2D original = lab.Curve;
        Send(PointerPacketKind.Press, firstHandle, PointerButtons.Primary, PointerButton.Primary);
        MeasureCase("Continuous control-point drag and snapshot build", () =>
        {
            index++;
            Send(PointerPacketKind.Move, new(firstHandle.X + index * 0.125, firstHandle.Y - index * 0.09),
                PointerButtons.Primary);
            Publish();
        }, report, process);
        input.CancelDrag(Mouse, handle);
        Publish();

        index = 0;
        Send(PointerPacketKind.Press, firstHandle, PointerButtons.Primary, PointerButton.Primary);
        MeasureCase("Continuous spline input layout and cold conversion", () =>
        {
            index++;
            Send(PointerPacketKind.Move, new(firstHandle.X + index * 0.5, firstHandle.Y - index * 0.25),
                PointerButtons.Primary);
            Draw();
        }, report, process);
        if (ReferenceEquals(lab.Curve, original) || !ReferenceEquals(lab.Curve.Definition, original.Definition))
        {
            throw new InvalidOperationException("The benchmark must edit points and preserve the spline definition.");
        }
        DescribeResources(report, "Continuous spline input layout and cold conversion", surface);
        input.CancelDrag(Mouse, handle);
        Publish();

        index = 0;
        Send(PointerPacketKind.Press, emptyCanvas, PointerButtons.Primary, PointerButton.Primary);
        MeasureCase("Continuous canvas pan input layout and replay", () =>
        {
            index++;
            Send(PointerPacketKind.Move, new(emptyCanvas.X + index * 0.125, emptyCanvas.Y - index * 0.105),
                PointerButtons.Primary);
            Draw();
        }, report, process);
        DescribeResources(report, "Continuous canvas pan input layout and replay", surface);
        input.CancelDrag(Mouse, canvas);

        void Send(PointerPacketKind kind, Point2D position, PointerButtons buttons = PointerButtons.None,
            PointerButton changed = PointerButton.None) =>
            input.ReceivePointer(peer, new(new(Mouse, PointerDeviceKind.Mouse, position.X, position.Y,
                buttons, KeyModifiers.None, true), kind, changed));

        VisualSnapshot Publish()
        {
            VisualSnapshot snapshot = tree.Update(Size);
            input.SetPresented(peer, snapshot);
            return snapshot;
        }

        void Draw() => surface.Draw(new(Publish().Commands, InteractiveLaboratory.Background), viewport);
    }

    private static void MeasureNative(ICpuRenderer renderer, StringBuilder report, Process process)
    {
        using IPlatformBackend backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
        {
            InitialClientSize = new(Size.Width, Size.Height), Title = "ProjectPD M4 input benchmark"
        });
        using var tree = new VisualTree(backend.Dispatcher);
        using var input = new InputManager(tree);
        var lab = new InteractiveLaboratory(tree, input);
        using IDisposable attachment = WindowsRetainedRendering.Attach(window, tree, new(renderer),
            InteractiveLaboratory.Background, input);

        nint hwnd = window.Handle;
        if (NativeMethods.SetWindowPos(hwnd, -1, 45, 65, 0, 0, 0x11) == 0)
        {
            throw new InvalidOperationException("Could not position the interaction benchmark.");
        }
        window.IsVisible = true;
        Paint();
        if (input.PresentedSnapshot is not { } initial)
        {
            throw new InvalidOperationException("The interaction benchmark requires a visible native desktop.");
        }
        (Point2D firstHandle, Point2D emptyCanvas) = GetProbes(lab, initial);
        PixelSize pixels = window.ClientSizeInPixels;
        double scale = window.ScaleFactor;
        var viewport = new RenderViewport(window.ClientSize.Width, window.ClientSize.Height, pixels.Width, pixels.Height, scale);
        using (ICpuRenderSurface surface = renderer.CreateSurface(pixels.Width, pixels.Height))
        {
            surface.Draw(new(initial.Commands, InteractiveLaboratory.Background), viewport);
            nint dc = NativeMethods.GetDC(hwnd);
            if (dc == 0) { throw new InvalidOperationException("Could not borrow the benchmark window DC."); }
            try
            {
                MeasureCase("GDI transfer only", () =>
                {
                    if (!Win32Presentation.Transfer(dc, pixels.Width, pixels.Height, surface.Stride, surface.GetPixels()))
                    {
                        throw new InvalidOperationException("The benchmark window is obscured.");
                    }
                }, report, process);
            }
            finally { NativeMethods.ReleaseDC(hwnd, dc); }
        }

        int index = 0;
        Send(LeftDown, firstHandle, 1);
        MeasureCase("Win32 mouse move spline edit and CPU paint", () =>
        {
            index++;
            Send(MouseMove, new(firstHandle.X + index * 0.5, firstHandle.Y - index * 0.375), 1);
            Paint();
        }, report, process);
        Send(LeftUp, new(firstHandle.X + index * 0.5, firstHandle.Y - index * 0.375));
        Paint();
        if (lab.Curve.ControlPoints[0] == new Point2D(70, 210))
        {
            throw new InvalidOperationException("Native benchmark packets did not move the spline point.");
        }

        index = 0;
        Send(LeftDown, emptyCanvas, 1);
        MeasureCase("Win32 mouse move canvas pan and CPU paint", () =>
        {
            index++;
            Send(MouseMove, new(emptyCanvas.X + index * 0.5, emptyCanvas.Y - index * 0.375), 1);
            Paint();
        }, report, process);
        Send(LeftUp, new(emptyCanvas.X + index * 0.5, emptyCanvas.Y - index * 0.375));
        Paint();

        void Send(uint message, Point2D point, uint flags = 0)
        {
            uint packed = (ushort)(point.X * scale) | ((uint)(ushort)(point.Y * scale) << 16);
            using var scope = new Win32CallbackErrors.Scope();
            SendMessageW(hwnd, message, flags, unchecked((nint)packed));
            Win32Window.ThrowPendingCallbackFailure();
        }

        void Paint()
        {
            using var scope = new Win32CallbackErrors.Scope();
            if (NativeMethods.UpdateWindow(hwnd) == 0) { throw new InvalidOperationException("UpdateWindow failed."); }
            Win32Window.ThrowPendingCallbackFailure();
        }
    }

    private static void MeasureCase(string name, Action action, StringBuilder report, Process process)
    {
        Console.WriteLine(name);
        Measure(name, action, report, process);
    }

    private static (Point2D Handle, Point2D Canvas) GetProbes(InteractiveLaboratory lab, VisualSnapshot snapshot)
    {
        if (!snapshot.TryConvertPoint(lab.FirstHandle, null, new(0.5, 2), out Point2D handle) ||
            !snapshot.TryConvertPoint(lab.Canvas, null, new(680, 315), out Point2D canvas) ||
            !ReferenceEquals(snapshot.HitTest(handle)?.Visual, lab.FirstHandle) ||
            !ReferenceEquals(snapshot.HitTest(canvas)?.Visual, lab.Canvas))
        {
            throw new InvalidOperationException($"The benchmark probes must hit the spline handle and canvas. " +
                $"Handle position {handle}, handle hit {snapshot.HitTest(handle)?.Visual.GetType().Name}.");
        }
        return (handle, canvas);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint hwnd, uint message, nuint parameter, nint detail);

    private sealed class BenchmarkEventArgs : RoutedEventArgs;
    private sealed class HeadlessDispatcher : IPlatformDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action callback) => throw new NotSupportedException();
        public void RequestStop() => throw new NotSupportedException();
        public void Run() => throw new NotSupportedException();
    }

    private sealed class HeadlessPeer : IPlatformInputPeer
    {
        private bool _captured;
        public bool TryCapture(PointerId id) => _captured = true;
        public bool HasCapture(PointerId id) => _captured;
        public void ReleaseCapture(PointerId id) => _captured = false;
        public void SetCursor(CursorShape cursor) { }
        public void ResetText() { }
        public void Detach() { }
    }
}

