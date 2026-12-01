using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Skia;

namespace PD.Tests;

[TestClass]
public sealed class DesignerRenderingTests
{
    private static readonly ColorRgba32 White = new(255, 255, 255);
    private static readonly SolidBrush Red = new(new(215, 23, 21, 160));
    private static readonly SolidBrush Blue = new(new(30, 39, 191, 180));

    [TestMethod]
    public void DrawCommandsPreservesNestedClipsTransformsAndSourceOverComposition()
    {
        var embedded = new DrawingContext();
        Record(embedded);
        var source = embedded.Finish();
        var composed = Shell();
        composed.DrawCommands(source);
        composed.Pop();
        composed.Pop();
        composed.FillRectangle(new(0, 0, 5, 5), Blue);

        var direct = Shell();
        Record(direct);
        direct.Pop();
        direct.Pop();
        direct.FillRectangle(new(0, 0, 5, 5), Blue);

        var viewport = new RenderViewport(80, 62, 120, 93, 1.5);
        using var surface = new SkiaCpuRenderer().CreateSurface(viewport.PixelWidth, viewport.PixelHeight);
        surface.Draw(new(direct.Finish(), White), viewport);
        byte[] expected = surface.GetPixels().ToArray();
        surface.Draw(new(composed.Finish(), White), viewport);
        CollectionAssert.AreEqual(expected, surface.GetPixels().ToArray());

        static DrawingContext Shell()
        {
            var context = new DrawingContext();
            context.PushClip(new Rect2D(10, 8, 28, 24));
            context.PushTransform(new(1.125, 0.15, 0.17, 1.3, 9.25, 7.125));
            return context;
        }
        static void Record(DrawingContext context)
        {
            context.FillRectangle(new(1, 1, 31, 22), Red);
            context.PushClip(new Rect2D(3.2, 4.1, 10, 10));
            context.PushTransform(Affine2D.CreateTranslation(1.5, 2.25));
            context.FillEllipse(new(new(1, 1, 30, 10)), Blue);
            context.Pop();
            context.Pop();
        }
    }

    [TestMethod]
    [DataRow(1d)]
    [DataRow(1.25d)]
    [DataRow(1.5d)]
    [DataRow(2d)]
    public void PlotLabelsFitInkAtBothEndsAndOmitOverlappingOrUnfittableTicks(double scale)
    {
        const string unit = "kilonewtons per metre";
        var graph = new GraphEditor
        {
            Width = 460, Height = 122,
            Viewport = new(new(99_000, 112_000), new(-1, 1)), HorizontalUnit = unit,
            Foreground = Blue, TextServices = Text()
        };
        var canvas = new Canvas();
        Canvas.SetLeft(graph, 0.375);
        Canvas.SetTop(graph, 0.625);
        canvas.AddChild(graph);
        using var tree = new VisualTree(new RetainedVisualTests.TestDispatcher()) { Root = canvas };
        var viewport = new RenderViewport(462, 125, (int)Math.Ceiling(462 * scale), (int)Math.Ceiling(125 * scale), scale);
        using var raster = new SkiaCpuRenderer().CreateSurface(viewport.PixelWidth, viewport.PixelHeight);

        var wide = Inspect(460);
        Assert.IsTrue(wide.Any(label => label.Layout.Text.StartsWith("1.12E+05", StringComparison.Ordinal)));
        string first = 99_000d.ToString("G4", CultureInfo.InvariantCulture) + " " + unit;
        Assert.IsTrue(wide.Any(label => label.Layout.Text == first));
        graph.Width = 82;
        Assert.IsEmpty(Inspect(82));
        graph.Width = 250;
        var narrow = Inspect(250);
        Assert.IsNotEmpty(narrow);
        Assert.IsLessThan(wide.Length, narrow.Length);
        graph.Width = 460;
        graph.Viewport = new(new(100_000.1, 100_000.11), new(-1, 1));
        Assert.HasCount(1, Inspect(460));

        DrawingCommand.TextDraw[] Inspect(double width)
        {
            var snapshot = tree.Update(new(462, 125));
            var labels = snapshot.Commands.Commands.ToArray().OfType<DrawingCommand.TextDraw>()
                .Where(draw => draw.Layout.Text.EndsWith(unit, StringComparison.Ordinal))
                .OrderBy(draw => draw.Origin.X + draw.Layout.Measurement.InkBounds.X).ToArray();
            double right = double.NegativeInfinity;
            foreach (var label in labels)
            {
                Rect2D ink = label.Layout.Measurement.InkBounds;
                double left = label.Origin.X + ink.X;
                Assert.IsTrue(left >= -1e-9 && left >= right + 3 - 1e-9);
                right = label.Origin.X + ink.Right;
                Assert.IsLessThanOrEqualTo(width + 1e-9, right);
                Assert.IsLessThanOrEqualTo(122 + 1e-9, label.Origin.Y + ink.Bottom);
            }
            raster.Draw(new(snapshot.Commands, White), viewport);
            Assert.IsTrue(raster.GetPixels().ContainsAnyExcept((byte)255));
            return labels;
        }
    }

    [TestMethod]
    public void DesignerDrawCommandsReplayAtFractionalViewAndBackingScale()
    {
        string? report = Environment.GetEnvironmentVariable("PD_DESIGNER_REPLAY_REPORT");
        int[] counts = report is null ? [100] : [100, 1000, 5000];
        var output = new StringBuilder("elements,workload,p50_ms,p95_ms,p99_ms,managed_bytes_per_operation\n");
        foreach (int count in counts)
        {
            var none = ImmutableDictionary<string, DesignValue>.Empty;
            var text = Text();
            var children = Enumerable.Range(1, count - 1).Select(index => new DesignChild("children",
                BuiltInDesignControls.Empty("pd.text-block") with
                {
                    Id = Guid.NewGuid(),
                    Properties = BuiltInDesignControls.Values(
                        ("text", new DesignLiteral<string>("Label")),
                        ("layout.canvas.left", new DesignLiteral<double>(5.25 + index % 12 * 44)),
                        ("layout.canvas.top", new DesignLiteral<double>(4.375 + index % 19 * 16)))
                }, none)).ToImmutableArray();
            var content = BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid(), Children = children };
            var doc = new DesignDocument(Guid.NewGuid(), new(Guid.NewGuid(), "MainWindow", new(560, 350), content, none), none);
            var dispatcher = new RetainedVisualTests.TestDispatcher();
            using var session = new DesignerSession(dispatcher, DesignControlRegistry.CreateBuiltIn(), doc, new(text));
            var design = new DesignerSurface(session) { View = new(0.875, new(8.125, 9.25)), DisplayScale = 1.25 };
            using var tree = new VisualTree(dispatcher) { Root = design };
            var snapshot = tree.Update(new(600, 400));
            var viewport = new RenderViewport(600, 400, 750, 500, 1.25);
            using var raster = new SkiaCpuRenderer().CreateSurface(viewport.PixelWidth, viewport.PixelHeight);
            var frame = new PortableFrame(snapshot.Commands, White);
            raster.Draw(frame, viewport);
            Assert.IsTrue(raster.GetPixels().ContainsAnyExcept((byte)255));

            if (report is null) { continue; }
            const int samples = 30;
            for (int i = 0; i < 5; i++) { raster.Draw(frame, viewport); }
            double[] times = new double[samples];
            long allocated = 0;
            for (int i = 0; i < samples; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                raster.Draw(frame, viewport);
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Array.Sort(times);
            output.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"{count},skia_cpu_replay_125_percent,{times[14]:F4},{times[28]:F4},{times[29]:F4},{allocated / samples}"));
        }
        if (report is not null) { File.WriteAllText(report, output.ToString()); }
    }

    private static ControlTextServices Text()
    {
        var assets = SkiaAssetServices.Create();
        using var font = typeof(DesignerRenderingTests).Assembly.GetManifestResourceStream("ProjectPD.Fonts.NotoSans-Regular.ttf")!;
        var face = assets.Fonts.Load(font);
        return new(assets.Text, assets.CreateFontCollection([face]), new(new(face, 13)));
    }
}
