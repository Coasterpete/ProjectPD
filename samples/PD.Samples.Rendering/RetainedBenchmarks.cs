using System.Diagnostics;
using System.Text;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using static PD.Samples.Rendering.RenderingBenchmarks;

namespace PD.Samples.Rendering;

internal static class RetainedBenchmarks
{
    private const int TilesPerScene = 128;
    private static readonly Size2D ViewportSize = new(1280, 720);
    private static readonly RenderViewport Viewport = new(1280, 720, 1280, 720, 1);
    private static readonly SolidBrush Ink = new(new(46, 82, 101));
    private static readonly Path2D Marker = new([new(new(2, 2),
        [new LinePathSegment2D(new(22, 2)), new LinePathSegment2D(new(22, 20)),
            new LinePathSegment2D(new(2, 20))], isClosed: true)]);

    internal static void Run(ICpuRenderer renderer, string report, bool native) =>
        WriteReport(report, (output, process) =>
        {
            if (native) { Native(renderer, output, process); }
            else { Portable(renderer, output, process); }
        });

    private static void Portable(ICpuRenderer renderer, StringBuilder output, Process process)
    {
        Measure("Create 128 visuals", () =>
        {
            var nodes = new Tile[TilesPerScene];
            for (int index = 0; index < nodes.Length; index++) { nodes[index] = new(); }
            GC.KeepAlive(nodes);
        }, output, process);

        var parent = new Visual();
        var children = new Visual[TilesPerScene];
        for (int index = 0; index < children.Length; index++) { children[index] = new(); }

        Measure("Insert and remove 128 children", () =>
        {
            foreach (Visual visual in children) { parent.AddChild(visual); }
            foreach (Visual visual in children) { parent.RemoveChild(visual); }
        }, output, process);

        int iteration = 0;
        Measure("Set 128 local properties", () =>
        {
            int zIndex = ++iteration;
            foreach (Visual visual in children) { visual.ZIndex = zIndex; }
        }, output, process);

        var dispatcher = new HeadlessDispatcher();
        VisualTree[] initial = Enumerable.Range(0, OperationsPerMeasurement)
            .Select(_ => CreateTileTree(dispatcher).Tree).ToArray();
        int initialIndex = 0;
        try
        {
            Measure("Initial layout and recording 128 tiles", () => initial[initialIndex++].Update(ViewportSize),
                output, process);
        }
        finally
        {
            foreach (VisualTree unneeded in initial) { unneeded.Dispose(); }
        }

        (VisualTree tree, Tile selected) = CreateTileTree(dispatcher);
        using (tree)
        {
            VisualSnapshot stable = tree.Update(ViewportSize);
            Measure("Repeated clean update", () => tree.Update(ViewportSize), output, process);
            Measure("Localized measure arrange and compose", () =>
            {
                selected.Width = selected.Width == 30 ? 31 : 30;
                tree.Update(ViewportSize);
            }, output, process);

            Measure("Traversal and hit-only snapshot 128 tiles", () =>
            {
                selected.HitTestMode = selected.HitTestMode == HitTestMode.None ? HitTestMode.Bounds : HitTestMode.None;
                tree.Update(ViewportSize);
            }, output, process);

            Measure("Record 128 path commands", () =>
            {
                var draw = new DrawingContext();
                for (int index = 0; index < TilesPerScene; index++) { draw.FillPath(Marker, Ink); }
                GC.KeepAlive(draw.Finish());
            }, output, process);

            Measure("Invalidate and rerecord one tile", () =>
            {
                selected.InvalidateRender();
                tree.Update(ViewportSize);
            }, output, process);

            Measure("Move one tile and reuse all recordings", () =>
            {
                selected.LocalTransform = selected.LocalTransform == Affine2D.Identity
                    ? Affine2D.CreateTranslation(0.75, 0) : Affine2D.Identity;
                tree.Update(ViewportSize);
            }, output, process);

            Measure("Bounds hit test 128 tiles", () => stable.HitTest(new(10, 10)), output, process);
            selected.HitTestMode = HitTestMode.Geometry;
            selected.HitGeometry = Marker;
            var hitSnapshot = tree.Update(ViewportSize);
            if (!hitSnapshot.TryConvertPoint(selected, null, new(10, 10), out Point2D probe))
            {
                throw new InvalidOperationException("The geometric benchmark could not resolve its probe.");
            }
            if (!ReferenceEquals(hitSnapshot.HitTest(probe)?.Visual, selected))
            {
                throw new InvalidOperationException("The geometric benchmark probe missed its authored path.");
            }
            Measure("Path fill hit test 128 tiles", () => hitSnapshot.HitTest(probe), output, process);

            using ICpuRenderSurface surface = renderer.CreateSurface(Viewport.PixelWidth, Viewport.PixelHeight);
            var tileFrame = new PortableFrame(hitSnapshot.Commands, RetainedLaboratory.Background);
            Measure("Stable replay 128 retained mathematical tiles", () => surface.Draw(tileFrame, Viewport),
                output, process);
            DescribeResources(output, "Stable retained tiles", surface);

            Measure("Localized layout compose and replay 128 tiles", () =>
            {
                selected.Width = selected.Width == 30 ? 31 : 30;
                VisualSnapshot changed = tree.Update(ViewportSize);
                surface.Draw(new(changed.Commands, RetainedLaboratory.Background), Viewport);
            }, output, process);

            bool smaller = false;
            Measure("Logical viewport resize 128 tiles", () =>
            {
                smaller = !smaller;
                tree.Update(smaller ? new(1160, 680) : ViewportSize);
            }, output, process);
        }

        PortableFrame diagnostic = PrototypeDrawing.FrameFor(PrototypeDiagnosticScene.Create());
        MeasureDiagnostic("Phase D original direct diagnostic 1280x720", diagnostic);

        using var retained = new VisualTree(dispatcher) { Root = new DiagnosticVisual(diagnostic.Commands) };
        DrawingCommandList retainedCommands = retained.Update(ViewportSize).Commands;
        VerifySameCommands(diagnostic.Commands, retainedCommands);
        MeasureDiagnostic("Retained original diagnostic 1280x720", new(retainedCommands, diagnostic.ClearColor));

        void MeasureDiagnostic(string name, PortableFrame frame)
        {
            using ICpuRenderSurface surface = renderer.CreateSurface(Viewport.PixelWidth, Viewport.PixelHeight);
            Measure(name, () => surface.Draw(frame, Viewport), output, process);
        }
    }

    private static void Native(ICpuRenderer renderer, StringBuilder output, Process process)
    {
        using IPlatformBackend backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
        {
            Title = "ProjectPD — Retained benchmark",
            InitialClientSize = new(1280, 720)
        });

        PortableFrame diagnostic = PrototypeDrawing.FrameFor(PrototypeDiagnosticScene.Create());
        var tracked = new CountingRenderer(renderer);
        using var tree = new VisualTree(backend.Dispatcher) { Root = new DiagnosticVisual(diagnostic.Commands) };
        using (IDisposable attachment = WindowsRetainedRendering.Attach(window, tree, new(tracked), diagnostic.ClearColor))
        {
            window.IsVisible = true;
            RetainedLaboratory.PaintNow(window);
            VerifySameCommands(diagnostic.Commands, tree.Snapshot!.Commands);
            PixelSize pixelSize = window.ClientSizeInPixels;
            Measure($"Native retained diagnostic paint {pixelSize.Width}x{pixelSize.Height}", () =>
            {
                tree.RequestUpdate();
                RetainedLaboratory.PaintNow(window);
            }, output, process);
            if (tracked.Draws != OperationsPerMeasurement + 1)
            {
                throw new InvalidOperationException("The native benchmark did not complete every requested diagnostic paint.");
            }
        }

        var retained = new RetainedLaboratory();
        tree.Root = retained.Root;
        using IDisposable resized = WindowsRetainedRendering.Attach(window, tree, new(tracked), RetainedLaboratory.Background);
        RetainedLaboratory.PaintNow(window);
        Measure("Native burst of 100 property edits and one paint", () =>
        {
            for (int edit = 0; edit < 100; edit++)
            {
                retained.Root.HitTestMode = retained.Root.HitTestMode == HitTestMode.ChildrenOnly
                    ? HitTestMode.None : HitTestMode.ChildrenOnly;
            }
            RetainedLaboratory.PaintNow(window);
        }, output, process);

        bool smaller = false;
        Measure("Native sample resize layout and paint", () =>
        {
            smaller = !smaller;
            if (NativeMethods.SetWindowPos(window.Handle, 0, 0, 0, smaller ? 850 : 970, smaller ? 490 : 575,
                NativeConstants.SwpNoMove | NativeConstants.SwpNoZOrder | NativeConstants.SwpNoActivate) == 0)
            {
                throw new InvalidOperationException("Could not resize the retained benchmark window.");
            }
            RetainedLaboratory.PaintNow(window);
        }, output, process);

        int before = tracked.Draws;
        IPlatformDispatcher dispatcher = backend.Dispatcher;
        using var timer = new Timer(_ => dispatcher.RequestStop(), null, TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
        long start = Stopwatch.GetTimestamp();
        dispatcher.Run();
        output.AppendLine(FormattableString.Invariant(
            $"# Idle {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms, {tracked.Draws - before} draws; scale {window.ScaleFactor:P0}"));
        output.AppendLine($"# Attachment backing allocations {tracked.Allocations}, peak backing payload {tracked.PeakBytes} B");
        resized.Dispose();
        output.AppendLine($"# Live attachment backing bytes after detach {tracked.LiveBytes}");
    }

    private static (VisualTree Tree, Tile Last) CreateTileTree(IPlatformDispatcher dispatcher)
    {
        var root = new StackPanel { Spacing = 2 };
        Tile? last = null;
        for (int row = 0; row < TilesPerScene / 16; row++)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Height = 24 };
            root.AddChild(panel);
            for (int column = 0; column < 16; column++)
            {
                last = new() { Width = 30 };
                panel.AddChild(last);
            }
        }
        return (new(dispatcher) { Root = root }, last!);
    }

    private static void VerifySameCommands(DrawingCommandList direct, DrawingCommandList retained)
    {
        if (!direct.Commands.SequenceEqual(retained.Commands))
        {
            throw new InvalidOperationException("The retained diagnostic does not match the direct workload.");
        }
    }

    private sealed class Tile : LayoutElement
    {
        protected override Size2D MeasureOverride(LayoutConstraint available) => new(24, 24);
        protected override void OnRender(DrawingContext context, Rect2D localBounds) => context.FillPath(Marker, Ink);
    }

    private sealed class DiagnosticVisual(DrawingCommandList commands) : Visual
    {
        protected override void OnRender(DrawingContext context, Rect2D localBounds) => context.Append(commands);
    }

    private sealed class HeadlessDispatcher : IPlatformDispatcher
    {
        private readonly Thread _owner = Thread.CurrentThread;
        public bool CheckAccess() => Thread.CurrentThread == _owner;
        public void Post(Action callback) => throw new NotSupportedException();
        public void Run() => throw new NotSupportedException();
        public void RequestStop() => throw new NotSupportedException();
    }
}
