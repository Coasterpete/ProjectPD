using System.Buffers.Binary;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using SkiaSharp;

namespace PD.Tests;

[TestClass]
public sealed class PortableRenderingTests
{
    private static readonly SkiaCpuRenderer Renderer = new();
    private static readonly SolidBrush Red = new(new(255, 0, 0));
    private static readonly SolidBrush Blue = new(new(0, 0, 255));
    private static readonly RenderViewport Viewport = new(64, 64, 64, 64, 1);
    private const uint RedPixel = 0xffff0000;
    private const uint BluePixel = 0xff0000ff;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void BothDiagnosticVariantsMatchThroughBothEntryPoints(double scale)
    {
        int width = (int)(800 * scale);
        int height = (int)(420 * scale);
        var viewport = new RenderViewport(800, 420, width, height, scale);
        ICpuRenderer legacyRenderer = Renderer;
        using ICpuRenderSurface legacy = legacyRenderer.CreateSurface(width, height);
        using SkiaCpuRenderer.Surface portable = Renderer.CreateSurface(width, height);
        foreach (bool alternate in new[] { false, true })
        {
            PrototypeScene scene = PrototypeDiagnosticScene.Create(alternate);
            DrawingCommandList list = PrototypeDrawing.CommandsFor(scene);
            Assert.AreSame(list, PrototypeDrawing.CommandsFor(scene));
            Assert.AreEqual(scene.Commands.Length, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                VerifyPromotedCommand(scene.Commands[i], (DrawingCommand.Draw)list.Commands[i]);
            }

            legacy.Draw(PrototypeDrawing.FrameFor(scene), viewport);
            portable.Draw(new(list, PrototypeDrawing.Color(scene.ClearColor)), viewport);
            Assert.IsTrue(legacy.GetPixels().SequenceEqual(portable.GetPixels()), $"Alternate={alternate}, scale={scale}.");
            uint expected = alternate ? 0xffa75f1fu : 0xff265887u;
            Assert.AreEqual(expected, Pixel(portable, (int)(50 * scale), (int)(50 * scale)));
            Assert.AreEqual(0xfff2f5f8u, Pixel(portable, 0, 0));
        }
    }

    [TestMethod]
    public void NestedClipsRemainFixedAndStateRestoresInStackOrder()
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.PushTransform(Affine2D.CreateTranslation(16, 8));
        context.PushClip(new Rect2D(0, 0, 32, 26));
        context.PushTransform(Affine2D.CreateScale(2, 1));
        context.PushClip(new Path2D([Box(1, 2, 12, 21), Box(4, 6, 8, 16)], FillRule.EvenOdd));
        context.PushTransform(Affine2D.CreateTranslation(90, 50));
        context.FillRectangle(new(-100, -60, 200, 100), Blue);
        context.Pop();
        context.Pop();
        context.FillRectangle(new(13, 0, 5, 5), Red);
        context.Pop();
        context.Pop();
        context.Pop();
        context.FillRectangle(new(0, 0, 6, 6), Red);
        surface.Draw(new(context.Finish(), default), Viewport);
        Assert.AreEqual(BluePixel, Pixel(surface, 21, 13));
        Assert.AreEqual(BluePixel, Pixel(surface, 37, 22));
        Assert.AreEqual(0u, Pixel(surface, 26, 19));
        Assert.AreEqual(0u, Pixel(surface, 17, 19));
        Assert.AreEqual(RedPixel, Pixel(surface, 45, 10));
        Assert.AreEqual(0u, Pixel(surface, 49, 10));
        Assert.AreEqual(RedPixel, Pixel(surface, 2, 2));
    }

    [TestMethod]
    [DataRow(FillRule.EvenOdd, false, false)]
    [DataRow(FillRule.NonZero, false, true)]
    [DataRow(FillRule.NonZero, true, false)]
    public void CompoundOpenContoursFillByRuleUnderReflection(FillRule rule, bool reverseInner, bool fillsHole)
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.PushTransform(new(-1, 0.25, 0, 1, 55, 3));
        context.FillPath(new([Box(8, 8, 48, 48, closed: false), Box(18, 18, 38, 38, reverseInner, closed: false)], rule), Red);
        context.Pop();
        surface.Draw(new(context.Finish(), default), Viewport);
        Assert.AreEqual(RedPixel, Pixel(surface, 45, 32)); // Near the first contour's virtual closing edge.
        Assert.AreEqual(fillsHole ? RedPixel : 0u, Pixel(surface, 33, 32));
        Assert.AreEqual(0u, Pixel(surface, 6, 54));
    }

    [TestMethod]
    public void StrokesDistinguishOpenEndsClosedJoinsAndEntirelyCoincidentContours()
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.StrokePath(new([Box(8, 8, 24, 24, closed: false)]), Blue, new(4));
        context.StrokePath(new([Box(33, 8, 49, 24)]), Red, new(4));
        var coincident = new Point2D(15, 40);
        context.DrawLine(new(coincident, coincident), Red, new(6, StrokeCap.Round));
        context.StrokePath(new([new(coincident, [new CubicBezierSegment2D(coincident, coincident, coincident)])]),
            Red, new(6, StrokeCap.Square));
        context.StrokePath(new([new(new(40, 54), [new QuadraticBezierSegment2D(new(40, 30), new(40, 54))])]),
            Blue, new(4, StrokeCap.Round));
        surface.Draw(new(context.Finish(), default), Viewport);
        Assert.AreEqual(BluePixel, Pixel(surface, 15, 8));
        Assert.AreEqual(0u, Pixel(surface, 8, 16));
        Assert.AreEqual(RedPixel, Pixel(surface, 33, 16));
        Assert.AreEqual(0u, Pixel(surface, 15, 40));
        Assert.AreEqual(BluePixel, Pixel(surface, 40, 46));
    }

    [TestMethod]
    [DataRow(StrokeCap.Butt, false, false)]
    [DataRow(StrokeCap.Round, true, false)]
    [DataRow(StrokeCap.Square, true, true)]
    public void NativeCapsUseLocalStrokeWidth(StrokeCap cap, bool extends, bool coversCorner)
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.DrawLine(new(new(12, 20), new(32, 20)), Red, new(8, cap));
        surface.Draw(new(context.Finish(), default), Viewport);
        Assert.AreEqual(RedPixel, Pixel(surface, 20, 16));
        Assert.AreEqual(0u, Pixel(surface, 20, 15));
        Assert.AreEqual(extends ? RedPixel : 0u, Pixel(surface, 9, 20));
        Assert.AreEqual(coversCorner ? RedPixel : 0u, Pixel(surface, 8, 16));
    }

    [TestMethod]
    [DataRow(StrokeJoin.Miter, 4.0, true)]
    [DataRow(StrokeJoin.Miter, 1.5, false)]
    [DataRow(StrokeJoin.Round, 4.0, false)]
    [DataRow(StrokeJoin.Bevel, 4.0, false)]
    public void MiterLimitAndJoinAffectTheOuterTip(StrokeJoin join, double miterLimit, bool coversTip)
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.StrokePath(new([new(new(12, 28), [new LinePathSegment2D(new(20, 12)), new LinePathSegment2D(new(28, 28))])]),
            Red, new(6, join: join, miterLimit: miterLimit));
        surface.Draw(new(context.Finish(), default), Viewport);
        Assert.AreEqual(RedPixel, Pixel(surface, 20, 13));
        uint tip = Pixel(surface, 20, 7);
        if (coversTip)
        {
            Assert.IsGreaterThanOrEqualTo(240u, tip >> 24);
        }
        else
        {
            Assert.AreEqual(0u, tip);
        }
    }

    [TestMethod]
    [DataRow(0.25)]
    [DataRow(0.75)]
    [DataRow(1.25)]
    [DataRow(4.0)]
    public void IntegratedCoverageTracksWidthUnderShearAndNonuniformScale(double width)
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(128, 64);
        var context = new DrawingContext();
        context.PushTransform(new(1.5, 0.5, 0.25, 1, 8, 8));
        context.DrawLine(new(new(4, 10), new(64, 10)), Red, new(width));
        context.Pop();
        surface.Draw(new(context.Finish(), default), new(128, 64, 128, 64, 1));

        // Stroke area is the local butt-capped rectangle's area times |determinant|.
        double expected = 60 * width * 1.375;
        double observed = TotalCoverage(surface);
        TestContext.WriteLine($"Sheared stroke width {width:R}, area {observed:R} px², analytic {expected:R} px².");
        Assert.AreEqual(expected, observed, Math.Max(1.5, expected * 0.08));
    }

    [TestMethod]
    public void PrimitiveDegeneraciesAndFractionalEdgesMatchExpectedCoverage()
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.FillRoundedRectangle(new(new(4, 4, 12, 8), new(0, 4)), Red);
        context.StrokeRoundedRectangle(new(new(22, 4, 16, 12), new(3, 4)), Blue, new(2));
        context.StrokeEllipse(new(new(46, 4, 12, 12)), Blue, new(2));
        context.FillRectangle(new(4.25, 20.25, 30.5, 5.25), Red);
        context.StrokeRectangle(new(4, 42, 0, 14), Blue, new(5));
        context.StrokeEllipse(new(new(20, 42, 12, 0)), Blue, new(5));
        context.StrokeRoundedRectangle(new(new(40, 44, 8, 0), default), Blue, new(5));
        surface.Draw(new(context.Finish(), default), Viewport);
        Assert.AreEqual(RedPixel, Pixel(surface, 4, 4));
        Assert.AreEqual(BluePixel, Pixel(surface, 30, 4));
        Assert.AreEqual(0u, Pixel(surface, 30, 10));
        Assert.AreEqual(BluePixel, Pixel(surface, 52, 4));
        Assert.AreEqual(0u, Pixel(surface, 52, 10));
        Assert.AreEqual(0u, Pixel(surface, 4, 47));
        Assert.AreEqual(0u, Pixel(surface, 26, 42));
        Assert.AreEqual(0u, Pixel(surface, 44, 44));
        double coverage = Enumerable.Range(19, 9).Sum(y => (Pixel(surface, 14, y) >> 24) / 255d);
        TestContext.WriteLine($"Fractional rectangle edge strip {coverage:R} px, analytic 5.25 px.");
        Assert.AreEqual(5.25, coverage, 0.05);
    }

    [TestMethod]
    public void SingularDrawAndClipHaveNoAreaAndNearlySingularForwardMapIsEligible()
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.PushTransform(Affine2D.CreateScale(0, 1));
        context.FillRectangle(new(0, 0, 64, 64), Red);
        context.PushClip(new Rect2D(0, 0, 64, 64));
        context.Pop();
        context.Pop();
        context.PushClip(new Path2D([new(new(1, 1), [new LinePathSegment2D(new(3, 3)), new LinePathSegment2D(new(2, 2))])]));
        context.FillRectangle(new(0, 0, 64, 64), Red);
        context.Pop();
        context.PushTransform(new(Math.ScaleB(1, -42), 0, 0, 1, 20, 20));
        context.FillRectangle(new(0, 0, Math.ScaleB(12, 42), 12), Blue);
        context.Pop();
        surface.Draw(new(context.Finish(), default), Viewport);
        Assert.AreEqual(0u, Pixel(surface, 5, 5));
        Assert.AreEqual(BluePixel, Pixel(surface, 25, 25));
        Assert.AreEqual(0u, Pixel(surface, 33, 25));
    }

    [TestMethod]
    public void FailedReplayRevokesPixelBorrowAndRestoresCanvasMatrixAndClip()
    {
        var context = new DrawingContext();
        context.FillRectangle(new(0, 0, 64, 64), Red);
        context.PushTransform(Affine2D.CreateTranslation(8, 8));
        context.PushClip(new Rect2D(0, 0, 16, 16));
        context.StrokePath(new([new(default, [new RationalQuadraticBezierSegment2D(new(4, 4), new(8, 0), double.MaxValue)])]),
            Blue, new(2));
        context.Pop();
        context.Pop();
        DrawingCommandList bad = context.Finish();
        var recovery = new DrawingContext();
        recovery.FillRectangle(new(0, 0, 64, 64), Blue);
        DrawingCommandList good = recovery.Finish();
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        surface.Draw(new(good, default), Viewport);
        Assert.AreEqual(BluePixel, Pixel(surface, 60, 60));
        DrawingConversionException failure = Assert.ThrowsExactly<DrawingConversionException>(() => surface.Draw(new(bad, default), Viewport));
        StringAssert.Contains(failure.Message, "conic weight");
        StringAssert.Contains(failure.Message, "Effective device transform");
        Assert.ThrowsExactly<InvalidOperationException>(() => surface.GetPixels());
        surface.Draw(new(good, default), Viewport);
        Assert.AreEqual(BluePixel, Pixel(surface, 0, 0));
        Assert.AreEqual(BluePixel, Pixel(surface, 63, 63));

        using var bitmap = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(bitmap);
        canvas.Translate(2, 3);
        canvas.ClipRect(new SKRect(2, 3, 50, 50));
        SKRect clip = canvas.LocalClipBounds;
        SKMatrix matrix = canvas.TotalMatrix;
        int count = canvas.SaveCount;
        Assert.ThrowsExactly<DrawingConversionException>(() => DrawingReplay.Run(canvas, bad, Affine2D.Identity, 1));
        Assert.AreEqual(clip, canvas.LocalClipBounds);
        Assert.AreEqual(matrix, canvas.TotalMatrix);
        Assert.AreEqual(count, canvas.SaveCount);
        DrawingReplay.Run(canvas, good, Affine2D.Identity, 1);
        Assert.AreEqual(clip, canvas.LocalClipBounds);
        Assert.AreEqual(matrix, canvas.TotalMatrix);
        Assert.AreEqual(count, canvas.SaveCount);
    }

    internal static PathContour2D Box(double left, double top, double right, double bottom,
        bool reverse = false, bool closed = true) => reverse
        ? new(new(left, top), [new LinePathSegment2D(new(left, bottom)), new LinePathSegment2D(new(right, bottom)),
            new LinePathSegment2D(new(right, top))], closed)
        : new(new(left, top), [new LinePathSegment2D(new(right, top)), new LinePathSegment2D(new(right, bottom)),
            new LinePathSegment2D(new(left, bottom))], closed);

    internal static uint Pixel(ICpuRenderSurface surface, int x, int y) =>
        BinaryPrimitives.ReadUInt32LittleEndian(surface.GetPixels().Slice(y * surface.Stride + x * 4, 4));

    private static double TotalCoverage(ICpuRenderSurface surface)
    {
        long sum = 0;
        ReadOnlySpan<byte> pixels = surface.GetPixels();
        for (int i = 3; i < pixels.Length; i += 4)
        {
            sum += pixels[i];
        }

        return sum / 255d;
    }

    private static void VerifyPromotedCommand(PrototypeCommand source, DrawingCommand.Draw target)
    {
        ColorRgba32 color = ((SolidBrush)target.Brush).Color;
        switch (source)
        {
            case PrototypeCommand.FillRectangle rect:
                Assert.AreEqual(Bounds(rect.Bounds), ((DrawingCommand.Rectangle)target).Bounds);
                VerifyPaint(rect.Color);
                break;
            case PrototypeCommand.FillRoundedRectangle rounded:
                Assert.AreEqual(new RoundedRect2D(Bounds(rounded.Bounds), new(rounded.Radius, rounded.Radius)),
                    ((DrawingCommand.RoundedRectangle)target).Shape);
                VerifyPaint(rounded.Color);
                break;
            case PrototypeCommand.FillEllipse ellipse:
                Assert.AreEqual(new Ellipse2D(Bounds(ellipse.Bounds)), ((DrawingCommand.Ellipse)target).Shape);
                VerifyPaint(ellipse.Color);
                break;
            case PrototypeCommand.StrokeLine line:
                Assert.AreEqual(new LineSegment2D(Point(line.Start), Point(line.End)), ((DrawingCommand.Line)target).Shape);
                VerifyPaint(line.Color, line.Width);
                break;
            case PrototypeCommand.StrokeQuadratic quad:
                var q = (QuadraticBezierSegment2D)VerifyCurve(quad.Start, quad.End);
                Assert.AreEqual(Point(quad.Control), q.Control);
                VerifyPaint(quad.Color, quad.Width);
                break;
            case PrototypeCommand.StrokeCubic cubic:
                var c = (CubicBezierSegment2D)VerifyCurve(cubic.Start, cubic.End);
                Assert.AreEqual(Point(cubic.Control1), c.Control1);
                Assert.AreEqual(Point(cubic.Control2), c.Control2);
                VerifyPaint(cubic.Color, cubic.Width);
                break;
            case PrototypeCommand.StrokeConic conic:
                var r = (RationalQuadraticBezierSegment2D)VerifyCurve(conic.Start, conic.End);
                Assert.AreEqual(Point(conic.Control), r.Control);
                Assert.AreEqual((double)conic.Weight, r.Weight);
                VerifyPaint(conic.Color, conic.Width);
                break;
            default:
                Assert.Fail($"Unexpected source command {source.GetType()}.");
                break;
        }

        PathSegment2D VerifyCurve(PrototypePoint start, PrototypePoint end)
        {
            Path2D shape = ((DrawingCommand.PathDraw)target).Shape;
            Assert.HasCount(1, shape.Contours);
            PathContour2D contour = shape.Contours[0];
            Assert.IsFalse(contour.IsClosed);
            Assert.AreEqual(Point(start), contour.Start);
            Assert.HasCount(1, contour.Segments);
            Assert.AreEqual(Point(end), contour.Segments[0].End);
            return contour.Segments[0];
        }

        void VerifyPaint(PrototypeColor expected, float? width = null)
        {
            Assert.AreEqual(new ColorRgba32(expected.Red, expected.Green, expected.Blue, expected.Alpha), color);
            Assert.AreEqual((double?)width, target.Style?.Width);
            if (width.HasValue)
            {
                Assert.AreEqual(StrokeCap.Butt, target.Style!.Cap);
            }
        }

        static Rect2D Bounds(PrototypeRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);
        static Point2D Point(PrototypePoint point) => new(point.X, point.Y);
    }
}
