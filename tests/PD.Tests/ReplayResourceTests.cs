using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using PD.Rendering.Text;

namespace PD.Tests;

[TestClass]
public sealed class ReplayResourceTests
{
    private static readonly ColorRgba32 Background = new(255, 255, 255);
    private static readonly SolidBrush Ink = new(new(20, 40, 80));

    [TestMethod]
    public void CertifiedPathsUseExactDeviceMapAndRetainDistinctFillRulesAndSources()
    {
        var curve = new SplineCurve2D(SplineDefinition.Clamped(5, 4, [1, 2, 1, .5, 1]),
            [new(0, 0), new(1, 2), new(2, 1), new(3, -1), new(4, 0)]);
        var path = new Path2D([new(curve.Start, [new CurvePathSegment2D(curve)])]);
        var draw = new DrawingContext();
        draw.StrokePath(path, Ink, new(.04));
        var frame = new PortableFrame(draw.Finish(), Background, new Affine2D(19, 0.25, 0, 20, 8, 36));
        var otherView = new PortableFrame(frame.Commands, Background, new Affine2D(18, -.5, 1, 16, 8.375, 38.25));
        var viewport = new RenderViewport(96, 72, 96, 72, 1);
        var highDpi = new RenderViewport(64, 48, 96, 72, 1.5);
        var renderer = new SkiaCpuRenderer();
        using var surface = renderer.CreateSurface(96, 72);
        using var independent = renderer.CreateSurface(96, 72);
        foreach (var (view, target) in new[] { (frame, viewport), (otherView, viewport), (frame, highDpi), (frame, viewport) })
        {
            independent.Draw(view, target);
            surface.Draw(view, target);
            Assert.IsTrue(surface.GetPixels().SequenceEqual(independent.GetPixels()));
        }
        Assert.AreEqual(3L, surface.GetReplayStatistics().Paths.Created);
        Assert.AreEqual(1L, surface.GetReplayStatistics().Paths.Hits);

        Path2D first = Triangle();
        Path2D second = Triangle(FillRule.EvenOdd);
        var states = new DrawingContext();
        states.StrokePath(first, Ink, new(1));
        states.PushClip(first);
        states.Pop();
        states.FillPath(second, Ink);
        surface.Draw(new(states.Finish(), Background), viewport);
        Assert.AreEqual(6L, surface.GetReplayStatistics().Paths.Created);
    }

    [TestMethod]
    public void EvictionAndDisposalReleaseDerivedResourcesAndReplayRebuildsThem()
    {
        var renderer = new SkiaCpuRenderer();
        using var surface = renderer.CreateSurface(24, 24);
        var viewport = new RenderViewport(24, 24, 24, 24, 1);
        Path2D path = Triangle();
        var brush = new LinearGradientBrush(new(0, 0), new(20, 2), [new(0, Ink.Color), new(1, Background)]);
        var draw = new DrawingContext();
        draw.FillPath(path, brush);
        DrawingCommandList commands = draw.Finish();
        surface.Draw(new(commands, Background), viewport);
        byte[] initial = surface.GetPixels().ToArray();
        for (int i = 1; i <= PathReplayCache.Capacity + 16; i++)
        {
            surface.Draw(new(commands, Background, Affine2D.CreateTranslation(i / 32d, 0)), viewport);
        }
        ReplayStatistics bounded = surface.GetReplayStatistics();
        Assert.AreEqual(PathReplayCache.Capacity, bounded.Paths.Live);
        Assert.IsTrue(bounded.Paths.Evicted > 0);
        Assert.IsTrue(bounded.Gradients.Evicted > 0);
        surface.Draw(new(commands, Background), viewport);
        Assert.IsTrue(surface.GetPixels().SequenceEqual(initial));
        Assert.AreEqual(bounded.Paths.Created + 1, surface.GetReplayStatistics().Paths.Created);

        surface.Dispose();
        Assert.AreEqual(0, surface.GetReplayStatistics().Paths.Live);
        Assert.AreEqual(0, surface.GetReplayStatistics().Gradients.Live);
        Assert.ThrowsExactly<ObjectDisposedException>(() => surface.Draw(new(commands, Background), viewport));
    }

    [TestMethod]
    public void CropsAndPositionedTextReuseNativeResourcesWithoutAliasingAndRecoverAfterFailure()
    {
        byte[] pixels = [0, 0, 255, 255, 255, 0, 0, 255];
        var raster = new RasterImage(2, 1, RasterImageFormat.Png, pixels);
        var services = SkiaAssetServices.Create();
        using Stream data = typeof(ReplayResourceTests).Assembly.GetManifestResourceStream("ProjectPD.Fonts.NotoSans-Regular.ttf")!;
        FontFace face = services.Fonts.Load(data);
        TextLayout layout = services.Text.Layout("AV office", services.CreateFontCollection([face]), new(new(face, 12.125)));
        var draw = new DrawingContext();
        draw.DrawImage(raster, new ImagePixelRect(0, 0, 1, 1), new(0, 0, 16, 10), ImageFilter.Nearest);
        draw.DrawImage(raster, new ImagePixelRect(1, 0, 1, 1), new(16, 0, 16, 10), ImageFilter.Linear);
        draw.DrawText(layout, new(2, 11), Ink);
        draw.DrawText(layout, new(2, 25), Ink);
        var frame = new PortableFrame(draw.Finish(), Background);
        var viewport = new RenderViewport(64, 48, 64, 48, 1);
        using var surface = new SkiaCpuRenderer().CreateSurface(64, 48);
        surface.Draw(frame, viewport);
        byte[] expected = surface.GetPixels().ToArray();
        Assert.AreEqual((byte)255, expected[4 * 6 + 2]);
        Assert.AreEqual((byte)0, expected[4 * 6]);
        Assert.AreEqual((byte)255, expected[4 * 22]);
        Assert.AreEqual((byte)0, expected[4 * 22 + 2]);
        for (int i = 0; i < 80; i++) { surface.Draw(frame, viewport); }
        Assert.IsTrue(surface.GetPixels().SequenceEqual(expected));
        ReplayStatistics cached = surface.GetReplayStatistics();
        Assert.AreEqual(3L, cached.Images.Created);
        Assert.AreEqual(2L, cached.TextBlobs.Created);
        Assert.AreEqual(1L, cached.Typefaces.Created);
        Assert.IsTrue(cached.Images.Hits >= 160 && cached.TextBlobs.Hits == 160);

        var bad = new PortableFrame(frame.Commands, Background, Affine2D.CreateScale(1e20, 1e20));
        for (int i = 0; i < 3; i++)
        {
            Assert.ThrowsExactly<DrawingConversionException>(() => surface.Draw(bad, viewport));
            Assert.ThrowsExactly<InvalidOperationException>(() => { surface.GetPixels(); });
        }
        surface.Draw(frame, viewport);
        Assert.IsTrue(surface.GetPixels().SequenceEqual(expected));
        Assert.AreEqual(cached.TextBlobs.Created, surface.GetReplayStatistics().TextBlobs.Created);
        surface.Dispose();
        Assert.AreEqual(0, surface.GetReplayStatistics().Images.Live);
        Assert.AreEqual(0, surface.GetReplayStatistics().TextBlobs.Live);
        Assert.AreEqual(0, surface.GetReplayStatistics().Typefaces.Live);
    }

    [TestMethod]
    public void CachedStrokeDoesNotBypassRequiredClosingTopology()
    {
        var curve = new SplineCurve2D(SplineDefinition.Clamped(3, 2, [1, 2, 1]),
            [new(2, 8), new(10, 8), new(18, 8)]);
        var path = new Path2D([new(curve.Start, [new CurvePathSegment2D(curve)])]);
        var stroke = new DrawingContext();
        stroke.StrokePath(path, Ink, new(1));
        var fill = new DrawingContext();
        fill.FillPath(path, Ink);
        var viewport = new RenderViewport(24, 24, 24, 24, 1);
        using var surface = new SkiaCpuRenderer().CreateSurface(24, 24);
        var valid = new PortableFrame(stroke.Finish(), Background);
        surface.Draw(valid, viewport);
        var invalid = new PortableFrame(fill.Finish(), Background);
        Assert.ThrowsExactly<DrawingConversionException>(() => surface.Draw(invalid, viewport));
        Assert.AreEqual(1L, surface.GetReplayStatistics().Paths.Created);
        surface.Draw(valid, viewport);
        Assert.AreEqual(1L, surface.GetReplayStatistics().Paths.Hits);
    }

    [TestMethod]
    public void ByteBudgetEvictsAndOversizedResourcesRemainCallerOwned()
    {
        using var cache = new ReplayResourceCache<int, ResourceProbe>(8, 10);
        var first = new ResourceProbe();
        var second = new ResourceProbe();
        var oversized = new ResourceProbe();
        cache.Add(1, first, 6).Dispose();
        Assert.AreEqual(0, first.Disposals);
        cache.Add(2, second, 6).Dispose();
        Assert.AreEqual(1, first.Disposals);
        Assert.IsFalse(cache.TryGet(1, out _));
        Assert.IsTrue(cache.TryGet(2, out var kept));
        Assert.AreSame(second, kept.Value);
        cache.Add(3, oversized, 11).Dispose();
        Assert.AreEqual(1, oversized.Disposals);
        Assert.AreEqual(6L, cache.Statistics.BudgetUsed);
        cache.Dispose();
        Assert.AreEqual(1, second.Disposals);
        Assert.AreEqual(0L, cache.Statistics.BudgetUsed);
    }

    private static Path2D Triangle(FillRule rule = FillRule.NonZero) => new(
        [new(new(1, 1), [new LinePathSegment2D(new(19, 2)), new LinePathSegment2D(new(2, 20))], isClosed: true)], rule);

    private sealed class ResourceProbe : IDisposable
    {
        internal int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }
}
