using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using SkiaSharp;
using static PD.Tests.PortableRenderingTests;

namespace PD.Tests;

[TestClass]
public sealed class VectorFidelityTests
{
    private static readonly SkiaCpuRenderer Renderer = new();
    private static readonly SolidBrush Ink = new(new(55, 105, 150));
    private const uint InkPixel = 0xff376996;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(20)]
    [DataRow(24)]
    [DataRow(40)]
    [DataRow(52)]
    public void RebasingPreservesFractionsAndAuthoritativeExtents(int exponent)
    {
        double origin = Math.ScaleB(1, exponent);
        bool pointsStillDistinct = exponent < 52;
        var viewport = new RenderViewport(8, 8, 128, 128, 16);
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(128, 128);
        var view = Affine2D.CreateTranslation(-origin, -origin);
        surface.Draw(new(Scene(origin), default, view), viewport);
        byte[] large = surface.GetPixels().ToArray();
        surface.Draw(new(Scene(0), default), viewport);
        Assert.IsTrue(surface.GetPixels().SequenceEqual(large));
        int row = pointsStillDistinct ? 13 : 21;
        Assert.AreEqual(InkPixel, Pixel(surface, 2, row));
        Assert.AreEqual(0u, Pixel(surface, 5, row));
        Assert.AreEqual(InkPixel, Pixel(surface, 36, 40));
        if (pointsStillDistinct)
        {
            Assert.AreNotEqual(0u, Pixel(surface, 83, 83));
        }

        DrawingCommandList Scene(double anchor)
        {
            var context = new DrawingContext();
            double top = pointsStillDistinct ? 0.5 : 1;
            context.FillRectangle(new(anchor, anchor + top, 0.25, 1.25), Ink);
            context.FillEllipse(new(new(anchor + 2, anchor + 2, 2, 2)), Ink);
            if (pointsStillDistinct)
            {
                // The first control uses a representable 1/256-unit offset at 2^40.
                context.DrawLine(new(new(anchor + 4, anchor + 4.0 + 1d / 256),
                    new(anchor + 6, anchor + 6.0 + 1d / 256)), Ink, new(0.25));
            }

            return context.Finish();
        }
    }

    [TestMethod]
    public void NestedCompositionKeepsOffsetsThroughLargeCancellation()
    {
        double large = Math.ScaleB(1, 52);
        var context = new DrawingContext();
        context.PushTransform(Affine2D.CreateTranslation(large, large));
        context.PushTransform(Affine2D.CreateTranslation(0.25, 0.5));
        context.FillRectangle(new(0, 0, 1, 1), Ink);
        context.Pop();
        context.Pop();
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(32, 32);
        surface.Draw(new(context.Finish(), default, Affine2D.CreateTranslation(-large, -large)), new(2, 2, 32, 32, 16));
        Assert.AreEqual(InkPixel, Pixel(surface, 4, 8));
        Assert.AreEqual(0u, Pixel(surface, 3, 8));
        Assert.AreEqual(0u, Pixel(surface, 4, 7));
    }

    [TestMethod]
    public void IndependentViewZoomAndDisplayScalePlaceFractionalRotatedGeometry()
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(128, 128);
        var context = new DrawingContext();
        context.PushTransform(Affine2D.CreateRotation(Math.PI / 8));
        context.PushTransform(new(-1.25, 0.4, 0.125, 0.8, 0, 0));
        context.FillRectangle(new(-1, -1, 2, 2), Ink);
        context.Pop();
        context.Pop();
        DrawingCommandList commands = context.Finish();
        foreach (double scale in new[] { 1d, 1.25, 1.5, 1.75, 2d })
        {
            foreach (double zoom in new[] { 0.5, 1, 2, 4, 16 })
            {
                double pan = zoom == 0.5 ? 0.25 : 0.5;
                Affine2D view = Affine2D.CreateScale(zoom, zoom).Then(
                    Affine2D.CreateTranslation((64 + pan) / scale, (64 + pan) / scale));
                surface.Draw(new(commands, default, view), new(128 / scale, 128 / scale, 128, 128, scale));
                Assert.AreNotEqual(0u, Pixel(surface, 64, 64), $"scale={scale}, zoom={zoom}");
                Assert.AreEqual(0u, Pixel(surface, 18, 18));
                if (zoom >= 1)
                {
                    Assert.AreEqual(InkPixel, Pixel(surface, 64, 64), $"scale={scale}, zoom={zoom}");
                }
            }
        }
    }

    [TestMethod]
    public void NarrowHoleSurvivesInARebasedCompoundPath()
    {
        double origin = Math.ScaleB(1, 40);
        var context = new DrawingContext();
        context.FillPath(new([
            Box(origin, origin, origin + 1, origin + 0.5),
            Box(origin + 0.25, origin + 0.125, origin + 0.25 + 1d / 256, origin + 0.375)
        ], FillRule.EvenOdd), Ink);
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(512, 128);
        surface.Draw(new(context.Finish(), default, Affine2D.CreateTranslation(-origin, -origin)), new(2, 0.5, 512, 128, 256));
        Assert.AreEqual(InkPixel, Pixel(surface, 63, 50));
        Assert.AreEqual(0u, Pixel(surface, 64, 50));
        Assert.AreEqual(InkPixel, Pixel(surface, 65, 50));
    }

    [TestMethod]
    public void ReportFiniteButOutOfBudgetAndUnusableConversions()
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(32, 32);
        var viewport = new RenderViewport(32, 32, 32, 32, 1);
        Verify(context => context.DrawLine(new(new(0, 10), new(16_777_217, 10)), Ink, new(1)), "position");
        Verify(context => context.FillRectangle(new(0, 0, Math.ScaleB(1, 40), 8), Ink), "device range");
        Verify(context => context.FillRectangle(new(0, 0, double.MaxValue, 8), Ink), "local range");
        Verify(context => context.DrawLine(new(new(1, 10), new(20, 10)), Ink, new(double.Epsilon)), "stroke width");
        Verify(context => context.StrokePath(Conic(new(0, 20_000_000), new(20_000_000, 0), Math.Sqrt(0.5)), Ink, new(1)), "conic weight");
        Verify(context => context.StrokePath(Conic(new(0, 8), new(8, 0), double.Epsilon), Ink, new(1)), "conic weight");
        Verify(context => context.StrokePath(Conic(new(0, 8), new(8, 0), 8192), Ink, new(1)), "conic weight");
        Verify(context => context.FillPath(new([
            Box(0, 0, 16_777_216, 20), Box(16_777_214, 5, 16_777_214.01, 15)
        ], FillRule.EvenOdd), Ink), "path points");
        Verify(context => context.FillPath(new([
            Box(0, 0, 30, 30), Box(2.1, 2.1, 10.1, 10.1)
        ], FillRule.EvenOdd), Ink), "path topology");
        Verify(context => context.FillRectangle(new(0, 0, 4, 4), Ink), "matrix narrowing",
            new(1, 1, 1, double.BitIncrement(1), 0, 0));

        void Verify(Action<DrawingContext> record, string stage, Affine2D? transform = null)
        {
            var context = new DrawingContext();
            record(context);
            DrawingCommandList commands = context.Finish();
            DrawingConversionException failure = Assert.ThrowsExactly<DrawingConversionException>(
                () => surface.Draw(new(commands, default, transform), viewport));
            StringAssert.Contains(failure.Message, stage);
            Assert.ThrowsExactly<InvalidOperationException>(() => surface.GetPixels());
        }
    }

    [TestMethod]
    [DataRow(0.000244140625)]
    [DataRow(0.7071067811865476)]
    [DataRow(1.0)]
    [DataRow(4096.0)]
    public void NativeConicHandoffMatchesTheAnalyticBudgetAndIndependentSamples(double weight)
    {
        var start = new Point2D(0, 0);
        var control = new Point2D(0, 78);
        var end = new Point2D(78, 78);
        var transform = new Affine2D(-1024.00001, 297.125, 91.3, 720.125, 0.125, 0.3);
        var conversion = new DrawingConversion(DeviceTransform.From(transform), default, "conic test");
        using SKPath path = DrawingReplay.BuildPath(Conic(control, end, weight), conversion, filling: false);
        using SKPath.RawIterator iterator = path.CreateRawIterator();
        Span<SKPoint> points = stackalloc SKPoint[4];
        Assert.AreEqual(SKPathVerb.Move, iterator.Next(points));
        Assert.AreEqual(weight == 1d ? SKPathVerb.Quad : SKPathVerb.Conic, iterator.Next(points));
        double nativeWeight = weight == 1d ? 1d : iterator.ConicWeight();
        Assert.AreEqual((double)(float)weight, nativeWeight);
        var nativeStart = new Point2D(points[0].X, points[0].Y);
        var nativeControl = new Point2D(points[1].X, points[1].Y);
        var nativeEnd = new Point2D(points[2].X, points[2].Y);
        Assert.AreEqual(SKPathVerb.Done, iterator.Next(points));

        double maxResidual = 0;
        double maxCircleResidual = 0;
        SKMatrix nativeMatrix = conversion.Matrix;
        for (int i = 0; i <= 4096; i++)
        {
            double t = i / 4096d;
            Point2D source = Sample(start, control, end, weight, t);
            Point2D native = Sample(nativeStart, nativeControl, nativeEnd, nativeWeight, t);
            double dx = transform.M11 * source.X + transform.M12 * source.Y + transform.OffsetX -
                (nativeMatrix.ScaleX * native.X + nativeMatrix.SkewX * native.Y + nativeMatrix.TransX);
            double dy = transform.M21 * source.X + transform.M22 * source.Y + transform.OffsetY -
                (nativeMatrix.SkewY * native.X + nativeMatrix.ScaleY * native.Y + nativeMatrix.TransY);
            maxResidual = Math.Max(maxResidual, Math.Sqrt(dx * dx + dy * dy));
            maxCircleResidual = Math.Max(maxCircleResidual, Math.Abs(double.Hypot(source.X - 78, source.Y) - 78));
        }

        TestContext.WriteLine($"w={weight:R}, submitted weight {nativeWeight:R}, observed maximum {maxResidual:R} px, analytic bound {conversion.ErrorBound:R} px.");
        Assert.IsLessThanOrEqualTo(DrawingConversion.NumericalBudget, conversion.ErrorBound);
        Assert.IsLessThanOrEqualTo(conversion.ErrorBound + 1e-9, maxResidual);
        if (weight == Math.Sqrt(0.5))
        {
            Assert.IsLessThan(3e-14, maxCircleResidual);
        }
    }

    [TestMethod]
    public void SimpleFractionalPolygonAndConicFillCanNarrowWithoutLosingTopology()
    {
        using SkiaCpuRenderer.Surface surface = Renderer.CreateSurface(64, 64);
        var context = new DrawingContext();
        context.FillPath(new([Box(2.1, 2.1, 17.1, 17.1)]), Ink);
        context.PushTransform(Affine2D.CreateTranslation(30, 10));
        context.FillPath(Conic(new(0, 18), new(18, 18), Math.Sqrt(0.5)), Ink);
        context.Pop();
        surface.Draw(new(context.Finish(), default), new(64, 64, 64, 64, 1));
        Assert.AreEqual(InkPixel, Pixel(surface, 10, 10));
        Assert.AreEqual(InkPixel, Pixel(surface, 35, 20));
        Assert.AreEqual(0u, Pixel(surface, 32, 22));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PolynomialHandoffBoundsExtremumAndInflectionSamples(bool cubic)
    {
        Point2D first = new(0.1, 0.2);
        Point2D control = new(12.3, 38.4);
        Point2D control2 = new(36.5, -37.1);
        Point2D last = new(61.6, 0.2);
        Point2D[] source = cubic ? [first, control, control2, last] : [first, control, last];
        PathSegment2D segment = cubic ? new CubicBezierSegment2D(control, control2, last)
            : new QuadraticBezierSegment2D(control, last);
        var transform = new Affine2D(-1234.567, 90.3, 21.1, 511.123, 17.1, 18.2);
        var conversion = new DrawingConversion(DeviceTransform.From(transform), default, "polynomial test");
        using SKPath path = DrawingReplay.BuildPath(new([new(first, [segment])]), conversion, filling: false);
        using SKPath.RawIterator iterator = path.CreateRawIterator();
        Span<SKPoint> nativePoints = stackalloc SKPoint[4];
        Assert.AreEqual(SKPathVerb.Move, iterator.Next(nativePoints));
        Assert.AreEqual(cubic ? SKPathVerb.Cubic : SKPathVerb.Quad, iterator.Next(nativePoints));
        var native = new Point2D[source.Length];
        SKMatrix matrix = conversion.Matrix;
        var submittedMap = new Affine2D(matrix.ScaleX, matrix.SkewX, matrix.SkewY, matrix.ScaleY, matrix.TransX, matrix.TransY);
        for (int i = 0; i < native.Length; i++)
        {
            native[i] = new(nativePoints[i].X, nativePoints[i].Y);
        }

        double worst = 0;
        for (int i = 0; i <= 1024; i++)
        {
            double t = i / 1024d;
            Point2D original = transform.Transform(DeCasteljau(source, t));
            Point2D submitted = submittedMap.Transform(DeCasteljau(native, t));
            worst = Math.Max(worst, double.Hypot(original.X - submitted.X, original.Y - submitted.Y));
        }

        TestContext.WriteLine($"Polynomial degree {source.Length - 1}, observed maximum {worst:R} px, analytic bound {conversion.ErrorBound:R} px.");
        Assert.IsLessThanOrEqualTo(DrawingConversion.NumericalBudget, conversion.ErrorBound);
        Assert.IsLessThanOrEqualTo(conversion.ErrorBound + 1e-9, worst);
    }

    private static Point2D DeCasteljau(ReadOnlySpan<Point2D> controls, double t)
    {
        Span<Point2D> row = stackalloc Point2D[4];
        controls.CopyTo(row);
        for (int length = controls.Length - 1; length > 0; length--)
        {
            for (int i = 0; i < length; i++)
            {
                row[i] = new(double.Lerp(row[i].X, row[i + 1].X, t), double.Lerp(row[i].Y, row[i + 1].Y, t));
            }
        }

        return row[0];
    }

    private static Path2D Conic(Point2D control, Point2D end, double weight) =>
        new([new(default, [new RationalQuadraticBezierSegment2D(control, end, weight)])]);

    private static Point2D Sample(Point2D start, Point2D control, Point2D end, double weight, double t)
    {
        double a = (1 - t) * (1 - t);
        double b = 2 * t * (1 - t) * weight;
        double c = t * t;
        return new((a * start.X + b * control.X + c * end.X) / (a + b + c),
            (a * start.Y + b * control.Y + c * end.Y) / (a + b + c));
    }
}
