using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PD.Geometry;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Samples.Rendering;

internal static class RenderingBenchmarks
{
    private const int Samples = 150;
    private const int Warmup = 30;
    private static readonly ColorRgba32 Background = AssetLaboratory.Background;
    private static readonly SolidBrush Ink = new(new(27, 57, 79));

    internal static void Run(ICpuRenderer renderer, string report, bool native) =>
        WriteReport(report, (output, process) =>
        {
            if (native) { Native(renderer, output, process); }
            else { Offscreen(renderer, output, process); }
        });

    internal static int OperationsPerMeasurement => Samples + Warmup + 1;

    internal static void WriteReport(string report, Action<StringBuilder, Process> run)
    {
        using Process process = Process.GetCurrentProcess();
        ulong affinity = 0;
        if (OperatingSystem.IsWindows())
        {
            ulong available = (ulong)process.ProcessorAffinity;
            affinity = 1UL << System.Numerics.BitOperations.TrailingZeroCount(available);
            process.ProcessorAffinity = (nint)affinity;
        }
        var output = new StringBuilder();
        output.AppendLine(FormattableString.Invariant(
            $"# {RuntimeInformation.ProcessArchitecture} {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSDescription}, affinity 0x{affinity:X}, warm-up {Warmup}, samples {Samples}"));
        output.AppendLine("Workload,First ms,p50 ms,p95 ms,p99 ms,Managed B/op,Private start B,Private peak B,Private end B");
        run(output, process);
        File.WriteAllText(report, output.ToString());
    }

    private static void Offscreen(ICpuRenderer renderer, StringBuilder output, Process process)
    {
        AssetLaboratory lab = new();
        FontFace font = lab.LoadFont("NotoSans-Regular.ttf");
        var format = new TextFormat(new(font, 17),
            [lab.LoadFont("NotoSansArabic-Regular.ttf").Family, lab.LoadFont("NotoSansHebrew-Regular.ttf").Family,
                lab.LoadFont("NotoSansDevanagari-Regular.ttf").Family]);
        const string mixed = "office AV  العربية  123  עברית  कि नमस्ते";
        TextLayout label = lab.Services.Text.Layout(mixed, lab.Fonts, format);
        Measure("Mixed-script layout", () => GC.KeepAlive(lab.Services.Text.Layout(mixed, lab.Fonts, format)), output, process);
        Measure("PNG decode", () => GC.KeepAlive(lab.Services.Images.Decode(lab.Png)), output, process);
        byte[] svg = Encoding.UTF8.GetBytes(AssetLaboratory.SvgFixture);
        Measure("SVG import", () => GC.KeepAlive(SvgAssetCodec.Import(svg)), output, process);

        var curve = new SplineCurve2D(SplineDefinition.Clamped(5, 4, [1, 2, 1, 0.5, 1]),
            [new(0, 0), new(1, 2), new(2, 1), new(3, -1), new(4, 0)]);
        var path = new Path2D([new(curve.Start, [new CurvePathSegment2D(curve)])]);
        var zoom = new Affine2D(120, 14.25, 7.5, 132, 100.25, 200.375);
        Measure("Quartic certified conversion high zoom", () =>
        {
            using var converted = DrawingReplay.BuildPath(path, new(DeviceTransform.From(zoom), default, "quartic"), filling: false);
        }, output, process);

        Replay("Quartic high zoom", Record(draw => draw.StrokePath(path, Ink, new(0.025)), zoom), 800, 420, 1);
        Replay("320 primitives with gradient and clip", Record(Primitives), 1280, 720, 1);
        Replay("Mathematical paths", new(MathematicsLaboratory.Curves(), Background), 800, 420, 1);
        Replay("Graph curves", new(MathematicsLaboratory.Graphs(), Background), 800, 420, 1.5);
        Replay("32 repeated mixed-script labels", Record(Labels), 1280, 720, 1.5);
        Replay("Raster crops and filtering", Record(Images), 1280, 720, 1.5);
        Replay("Transformed SVG icons", Record(Icons), 1280, 720, 1.5);
        PortableFrame composite = Record(draw =>
        {
            Primitives(draw);
            draw.DrawVectorAsset(lab.Native, new(777, 504, 290, 150), opacity: 0.85);
            Labels(draw);
            Images(draw);
            Icons(draw);
        });
        Replay("Combined 1280x720 at 100%", composite, 1280, 720, 1);
        Replay("Combined 1920x1080 at 150%", composite, 1280, 720, 1.5);

        using ICpuRenderSurface first = renderer.CreateSurface(1280, 720);
        using ICpuRenderSurface second = renderer.CreateSurface(1920, 1080);
        var firstViewport = new RenderViewport(1280, 720, 1280, 720, 1);
        var secondViewport = new RenderViewport(1280, 720, 1920, 1080, 1.5);
        PortableFrame[] views = Enumerable.Range(0, 12).Select(i => new PortableFrame(composite.Commands, Background,
            Affine2D.CreateScale(1 + i / 32d, 1 + i / 32d).Then(Affine2D.CreateTranslation(-2.25 * i, -1.5 * i)))).ToArray();
        int step = 0;
        Measure("Zoom and pan on two surfaces (pair)", () =>
        {
            first.Draw(views[step % views.Length], firstViewport);
            second.Draw(views[(step + 6) % views.Length], secondViewport);
            step++;
        }, output, process);
        DescribeResources(output, "Zoom/pan 100%", first);
        DescribeResources(output, "Zoom/pan 150%", second);

        void Replay(string name, PortableFrame frame, int width, int height, double scale)
        {
            int pixelWidth = (int)(width * scale), pixelHeight = (int)(height * scale);
            var viewport = new RenderViewport(width, height, pixelWidth, pixelHeight, scale);
            using ICpuRenderSurface surface = renderer.CreateSurface(pixelWidth, pixelHeight);
            Measure(name, () => surface.Draw(frame, viewport), output, process);
            DescribeResources(output, name, surface);
        }

        void Labels(DrawingContext draw)
        {
            for (int i = 0; i < 32; i++) { draw.DrawText(label, new(14 + i % 4 * 310, 18 + i / 4 * 24), Ink); }
        }

        void Images(DrawingContext draw)
        {
            for (int i = 0; i < 12; i++)
            {
                draw.DrawImage(lab.Image, new(6, 3, 55, 30), new(18.25 + i % 6 * 104, 242 + i / 6 * 86, 99.5, 72),
                    i % 2 == 0 ? ImageFilter.Linear : ImageFilter.Nearest, 0.8);
            }
        }

        void Icons(DrawingContext draw)
        {
            for (int i = 0; i < 8; i++)
            {
                draw.PushTransform(new Affine2D(1, 0.125, -0.0625, 1, 645 + i % 4 * 130, 249 + i / 4 * 92));
                draw.DrawVectorAsset(lab.Imported, new(0, 0, 100, 70), opacity: 0.88);
                draw.Pop();
            }
        }
    }

    private static void Primitives(DrawingContext draw)
    {
        var gradient = new LinearGradientBrush(new(0, 0), new(1240, 550),
            [new(0, new(32, 120, 156, 160)), new(1, new(212, 161, 66))]);
        draw.PushClip(new Rect2D(8, 8, 1240, 696));
        for (int i = 0; i < 320; i++)
        {
            var bounds = new Rect2D(8 + i % 20 * 62, 212 + i / 20 * 29, 50, 21);
            if (i % 2 == 0) { draw.FillRectangle(bounds, gradient); }
            else { draw.FillEllipse(new(bounds), Ink); }
        }
        draw.Pop();
    }

    private static PortableFrame Record(Action<DrawingContext> action, Affine2D? view = null)
    {
        var draw = new DrawingContext();
        action(draw);
        return new(draw.Finish(), Background, view ?? Affine2D.Identity);
    }

    internal static void DescribeResources(StringBuilder output, string name, ICpuRenderSurface surface)
    {
        if (surface is not SkiaCpuRenderer.Surface skia) { return; }
        ReplayStatistics counts = skia.GetReplayStatistics();
        output.AppendLine($"# {name} resources (hits/misses/created/evicted/live/budget charge): paths {Describe(counts.Paths)}, " +
            $"gradients {Describe(counts.Gradients)}, images {Describe(counts.Images)}, text blobs {Describe(counts.TextBlobs)}, " +
            $"typefaces {Describe(counts.Typefaces)}, isolation layers {counts.LayerAllocations}, peak layer payload {counts.PeakLayerBytes} B");

        static string Describe(ResourceCacheStatistics cache) =>
            $"{cache.Hits}/{cache.Misses}/{cache.Created}/{cache.Evicted}/{cache.Live}/{cache.BudgetUsed}";
    }

    private static void Native(ICpuRenderer renderer, StringBuilder output, Process process)
    {
        using IPlatformBackend backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        using var window = (Win32PlatformWindow)backend.CreateWindow(new WindowOptions
        {
            Title = "ProjectPD — Rendering Benchmark",
            InitialClientSize = new(1280, 720)
        });
        PortableFrame frame = PrototypeDrawing.FrameFor(PrototypeDiagnosticScene.Create());
        var tracked = new CountingRenderer(renderer);
        using IWindowRenderAttachment attachment = WindowsRendering.Attach(window, tracked, frame);
        window.IsVisible = true;
        nint handle = window.Handle;
        Update();
        PixelSize size = window.ClientSizeInPixels;
        WindowSize logical = window.ClientSize;
        double scale = window.ScaleFactor;
        using (ICpuRenderSurface surface = renderer.CreateSurface(size.Width, size.Height))
        {
            surface.Draw(frame, new(logical.Width, logical.Height, size.Width, size.Height, scale));
            nint dc = NativeMethods.GetDC(handle);
            if (dc == 0) { throw new InvalidOperationException("Could not borrow the sample client DC."); }
            try
            {
                Measure($"GDI transfer {size.Width}x{size.Height}", () =>
                {
                    if (!Win32Presentation.Transfer(dc, size.Width, size.Height, surface.Stride, surface.GetPixels()))
                    {
                        throw new InvalidOperationException("The benchmark window was clipped.");
                    }
                }, output, process);
            }
            finally
            {
                if (NativeMethods.ReleaseDC(handle, dc) != 1) { throw new InvalidOperationException("Could not release the sample client DC."); }
            }
        }
        Measure($"WM_PAINT {size.Width}x{size.Height}", () =>
        {
            attachment.Invalidate();
            Update();
        }, output, process);
        int before = tracked.Draws;
        IPlatformDispatcher dispatcher = backend.Dispatcher;
        using var timer = new Timer(_ => dispatcher.RequestStop(), null, TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
        long start = Stopwatch.GetTimestamp();
        dispatcher.Run();
        output.AppendLine(FormattableString.Invariant(
            $"# Idle {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1} ms, {tracked.Draws - before} draws; scale {scale:P0}"));
        output.AppendLine($"# Attachment backing allocations {tracked.Allocations}, peak backing payload {tracked.PeakBytes} B");
        attachment.Dispose();
        output.AppendLine($"# Live attachment backing bytes after detach {tracked.LiveBytes}");

        void Update()
        {
            using var scope = new Win32CallbackErrors.Scope();
            if (NativeMethods.UpdateWindow(handle) == 0) { throw new InvalidOperationException("UpdateWindow failed."); }
            Win32Window.ThrowPendingCallbackFailure();
        }
    }

    internal static void Measure(string name, Action run, StringBuilder output, Process process)
    {
        process.Refresh();
        long baseline = process.PrivateMemorySize64;
        long peak = baseline;
        long start = Stopwatch.GetTimestamp();
        run();
        double first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        for (int i = 0; i < Warmup; i++) { run(); }
        var times = new long[Samples];
        long allocated = 0;
        for (int i = 0; i < times.Length; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            start = Stopwatch.GetTimestamp();
            run();
            times[i] = Stopwatch.GetTimestamp() - start;
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            if (i % 10 == 0)
            {
                process.Refresh();
                peak = Math.Max(peak, process.PrivateMemorySize64);
            }
        }
        process.Refresh();
        long end = process.PrivateMemorySize64;
        Array.Sort(times);
        output.AppendLine(FormattableString.Invariant(
            $"{name},{first:F4},{At(0.5):F4},{At(0.95):F4},{At(0.99):F4},{allocated / (double)Samples:F1},{baseline},{Math.Max(peak, end)},{end}"));

        double At(double quantile) => times[(int)Math.Ceiling(Samples * quantile) - 1] * 1000d / Stopwatch.Frequency;
    }

    internal sealed class CountingRenderer(ICpuRenderer renderer) : ICpuRenderer
    {
        internal int Draws { get; private set; }
        internal int Allocations { get; private set; }
        internal long LiveBytes { get; private set; }
        internal long PeakBytes { get; private set; }

        public ICpuRenderSurface CreateSurface(int width, int height)
        {
            ICpuRenderSurface surface = renderer.CreateSurface(width, height);
            long bytes = (long)surface.Stride * height;
            Allocations++;
            LiveBytes += bytes;
            PeakBytes = Math.Max(PeakBytes, LiveBytes);
            return new CountingSurface(this, surface, bytes);
        }

        private sealed class CountingSurface(CountingRenderer owner, ICpuRenderSurface surface, long bytes) : ICpuRenderSurface
        {
            public int Stride => surface.Stride;
            public ReadOnlySpan<byte> GetPixels() => surface.GetPixels();
            public void Draw(PortableFrame frame, RenderViewport viewport)
            {
                surface.Draw(frame, viewport);
                owner.Draws++;
            }
            public void Dispose()
            {
                surface.Dispose();
                owner.LiveBytes -= bytes;
            }
        }
    }
}
