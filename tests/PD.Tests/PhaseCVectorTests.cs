using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Vector;
using static PD.Tests.PhaseCImageTests;

namespace PD.Tests;

[TestClass]
public sealed class PhaseCVectorTests
{
    [TestMethod]
    public void PathCommandsPreserveRelativeSmoothAndCompoundGeometry()
    {
        VectorAsset asset = Import("""
            <svg xmlns="http://www.w3.org/2000/svg" width="100" height="50" viewBox="0 0 50 50">
              <g transform="translate(3 4) scale(2)" fill-rule="evenodd">
                <path fill="none" stroke="#123456" stroke-width="2" stroke-linecap="round"
                   stroke-linejoin="bevel" stroke-miterlimit="3" d="M1,1 h4 v4 l-4,0 z M10 10 q3 4 6 0 t6 0
                   C24 9 25 9 26 10 s2 1 4 0 A4 4 0 0 1 34 14"/>
              </g>
            </svg>
            """);
        VectorGroup group = (VectorGroup)asset.Root.Children.Single();
        VectorShape shape = (VectorShape)group.Children.Single();
        var path = ((VectorGeometry.Path)shape.Geometry).Shape;
        Assert.AreEqual(new Point2D(25, 0), asset.Root.Transform.Transform(default(Point2D)));
        Assert.AreEqual(new Point2D(5, 6), group.Transform.Transform(new Point2D(1, 1)));
        Assert.AreEqual(FillRule.EvenOdd, path.FillRule);
        Assert.HasCount(2, path.Contours);
        Assert.IsTrue(path.Contours[0].IsClosed);
        Assert.AreEqual(new Point2D(19, 6), ((QuadraticBezierSegment2D)path.Contours[1].Segments[1]).Control);
        Assert.AreEqual(new Point2D(27, 11), ((CubicBezierSegment2D)path.Contours[1].Segments[3]).Control1);
        Assert.AreEqual(new Point2D(34, 14), ((EllipticalArcSegment2D)path.Contours[1].Segments[4]).End);
        Assert.AreEqual(StrokeCap.Round, shape.StrokeStyle!.Cap);
        Assert.AreEqual(StrokeJoin.Bevel, shape.StrokeStyle.Join);
        Assert.AreEqual(3d, shape.StrokeStyle.MiterLimit);

        SvgExportResult export = SvgAssetCodec.Export(asset);
        Assert.AreEqual(0d, export.MaximumGeometryDeviation);
        VectorAsset copy = Import(export.Svg);
        var second = (VectorShape)((VectorGroup)copy.Root.Children.Single()).Children.Single();
        Assert.AreEqual(path.FillRule, ((VectorGeometry.Path)second.Geometry).Shape.FillRule);
        Assert.AreEqual(group.Transform, ((VectorGroup)copy.Root.Children.Single()).Transform);
    }

    [TestMethod]
    public void ArcsCorrectRadiiAndSupportRotationDirectionAndDegeneracy()
    {
        VectorShape shape = (VectorShape)Import("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 30 20">
              <path d="M 0 0 A2 2 0 0 1 10 0 M0 -5 A5 2 90 0 1 0 5
                        M5 0 A5 5 0 1 1 0 5 M10 0 A2 2 0 0 0 0 0 A0 2 0 0 1 4 0 A3 3 0 0 1 4 0"/>
            </svg>
            """).Root.Children.Single();
        var path = ((VectorGeometry.Path)shape.Geometry).Shape;
        Assert.HasCount(4, path.Contours);
        Check(path.Contours[0], new(5, -5), new(10, 0));
        Check(path.Contours[1], new(2, 0), new(0, 5));
        Check(path.Contours[2], new(5 + 5 / Math.Sqrt(2), 5 + 5 / Math.Sqrt(2)), new(0, 5));
        Check(path.Contours[3], new(5, -5), new(0, 0));
        Assert.HasCount(2, path.Contours[3].Segments);
        Assert.IsInstanceOfType<LinePathSegment2D>(path.Contours[3].Segments[1]);

        static void Check(PathContour2D contour, Point2D middle, Point2D end)
        {
            var curve = new SegmentCurve2D(contour.Start, contour.Segments[0]);
            Assert.AreEqual(contour.Start, curve.Start);
            Assert.AreEqual(end, curve.End);
            Point2D actual = curve.Evaluate(0.5, 1).Position;
            Assert.AreEqual(middle.X, actual.X, 1e-7);
            Assert.AreEqual(middle.Y, actual.Y, 1e-7);
        }
    }

    [TestMethod]
    public void GroupAndShapeOpacityCompositeOnceAndClipInLocalSpace()
    {
        VectorAsset asset = Import("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 30 20">
              <defs><clipPath id="limit"><path d="M0 0H16V14H0Z M6 6H10V10H6Z" clip-rule="evenodd"/></clipPath></defs>
              <g transform="translate(2 2)" clip-path="url(#limit)" opacity=".5">
                <rect x="1" y="1" width="13" height="11" fill="red"/>
                <rect x="4" y="2" width="13" height="11" fill="blue"/>
              </g>
              <rect x="22" y="4" width="6" height="8" fill="red" stroke="blue" stroke-width="4" opacity=".5"
                 fill-opacity=".5" stroke-opacity=".5"/>
            </svg>
            """);
        using var surface = new SkiaCpuRenderer().CreateSurface(30, 20);
        Draw(surface, asset);
        AssertPixel(surface, 4, 6, 0, 0, 128, 128, 1);
        AssertPixel(surface, 7, 7, 128, 0, 0, 128, 1);
        AssertPixel(surface, 9, 9, 0, 0, 0, 0);
        AssertPixel(surface, 18, 7, 0, 0, 0, 0);
        AssertPixel(surface, 25, 8, 0, 0, 64, 64, 1);
        AssertPixel(surface, 23, 8, 64, 0, 32, 96, 2);

        byte[] reference = surface.GetPixels().ToArray();
        Draw(surface, Import(SvgAssetCodec.Export(asset).Svg));
        Assert.IsTrue(surface.GetPixels().SequenceEqual(reference));
    }

    [TestMethod]
    public void SvgGradientUsesStraightColorsAndObjectBoundsTransforms()
    {
        VectorAsset asset = Import("""
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 30 20">
              <defs>
                <linearGradient id="blue" gradientTransform="translate(.05,0) scale(.9,1)">
                  <stop offset="0" stop-color="red" stop-opacity="0"/>
                  <stop offset="1" stop-color="blue"/>
                </linearGradient>
                <radialGradient id="light"><stop offset="0" stop-color="white"/>
                  <stop offset="1" stop-color="black"/></radialGradient>
              </defs>
              <rect x="5.5" y="1" width="20" height="8" fill="url(#blue)"/>
              <ellipse cx="15.5" cy="14.5" rx="10" ry="4" fill="url(#light)"/>
            </svg>
            """);
        using var surface = new SkiaCpuRenderer().CreateSurface(30, 20);
        Draw(surface, asset);
        AssertPixel(surface, 15, 4, 64, 0, 64, 128, 2);
        AssertPixel(surface, 15, 14, 255, 255, 255, 255, 2);
        AssertPixel(surface, 20, 14, 128, 128, 128, 255, 2);
        byte[] reference = surface.GetPixels().ToArray();
        Draw(surface, Import(SvgAssetCodec.Export(asset).Svg));
        Assert.IsTrue(surface.GetPixels().SequenceEqual(reference));

        var native = new VectorPaint(new LinearGradientBrush(default, new(20, 0),
            [new(0, new(255, 0, 0, 0)), new(1, new(0, 0, 255))]));
        var incompatible = new VectorAsset(new(0, 0, 30, 20),
            new([new VectorShape(new VectorGeometry.Rectangle(new(0, 0, 30, 20)), native)]));
        Assert.AreEqual(AssetFailure.UnsupportedFeature, Assert.ThrowsExactly<AssetException>(() =>
            SvgAssetCodec.Export(incompatible)).Failure);
    }

    [TestMethod]
    public void CurvesRetainNativeDefinitionAndExportWithAViewportBound()
    {
        var curve = new SplineCurve2D(SplineDefinition.Clamped(5, 4, [1, 2, 1, 0.5, 1]),
            [new(0, 0), new(1, 2), new(2, 1), new(3, -1), new(4, 0)]);
        var original = new Path2D([new(curve.Start, [new CurvePathSegment2D(curve)])]);
        var shape = new VectorShape(new VectorGeometry.Path(original), stroke: new(new SolidBrush(new(0, 0, 0))),
            strokeStyle: new(1));
        var asset = new VectorAsset(new(0, 0, 100, 100),
            new([new VectorGroup([shape], Affine2D.CreateScale(5, 5))]));
        SvgExportResult export = SvgAssetCodec.Export(asset, 0.02);
        Assert.IsTrue(export.ApproximatedSegmentCount > 1);
        Assert.IsTrue(export.MaximumGeometryDeviation is > 0 and <= 0.02);
        Assert.AreSame(curve, ((CurvePathSegment2D)original.Contours[0].Segments[0]).Curve);
        VectorAsset imported = Import(export.Svg);
        var path = ((VectorGeometry.Path)((VectorShape)((VectorGroup)imported.Root.Children[0]).Children[0]).Geometry).Shape;
        Assert.AreEqual(curve.End, path.Contours[0].Segments[^1].End);

        for (int i = 0; i <= 32; i++)
        {
            Point2D point = curve.Evaluate(i / 32d).Position;
            PathClosestPoint closest = GeometryQueries2D.ClosestPoint(path, point, new(0.00005));
            Assert.IsTrue(closest.Closest.DistanceUpperBound * 5 <= 0.0205);
        }
    }

    [TestMethod]
    public void ExactCardinalArcsExportAsSvgArcVerbs()
    {
        var ring = new CircularArc2D(new(10, 10), 5, 0, 1);
        var path = new Path2D([new(ring.Start, [new CurvePathSegment2D(ring)], true)]);
        var original = new VectorAsset(new(0, 0, 20, 20),
            new([new VectorShape(new VectorGeometry.Path(path), new(new SolidBrush(new(20, 20, 20))))]));
        SvgExportResult export = SvgAssetCodec.Export(original);
        Assert.AreEqual(0d, export.MaximumGeometryDeviation);
        Assert.AreEqual(0, export.ApproximatedSegmentCount);
        VectorShape shape = (VectorShape)Import(export.Svg).Root.Children.Single();
        PathContour2D contour = ((VectorGeometry.Path)shape.Geometry).Shape.Contours.Single();
        Assert.HasCount(2, contour.Segments);
        Assert.IsTrue(contour.Segments.All(segment => segment is EllipticalArcSegment2D));
        Assert.AreEqual(ring.End, contour.Segments[^1].End);
    }

    [TestMethod]
    public void VectorFailureRevokesFrameAndNextDrawRecovers()
    {
        var context = new DrawingContext();
        var asset = new VectorAsset(new(0, 0, 30, 20),
            new([new VectorShape(new VectorGeometry.Rectangle(new(1, 1, 10, 10)),
                new(new LinearGradientBrush(default, new(1, 0), [new(0, new(0, 0, 0)), new(1, new(255, 255, 255))]),
                    Affine2D.CreateScale(0, 1)))], opacity: 0.5));
        using var surface = new SkiaCpuRenderer().CreateSurface(30, 20);
        Draw(surface, Import("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 30 20\"><rect width=\"30\" height=\"20\" fill=\"green\"/></svg>"));
        context.DrawVectorAsset(asset, new(0, 0, 30, 20));
        Assert.ThrowsExactly<DrawingConversionException>(() =>
            surface.Draw(new(context.Finish(), default), new(30, 20, 30, 20, 1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => { surface.GetPixels(); });
        Draw(surface, Import("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 30 20\"><rect width=\"30\" height=\"20\" fill=\"green\"/></svg>"));
        AssertPixel(surface, 15, 10, 0, 128, 0, 255);
    }

    [TestMethod]
    [DataRow("<g><script/></g>", AssetFailure.UnsupportedFeature)]
    [DataRow("<image href='https://example.org/x'/>", AssetFailure.UnsupportedFeature)]
    [DataRow("<path fill='url(https://example.org/x)' d='M0 0L1 2'/>", AssetFailure.UnsupportedFeature)]
    [DataRow("<path d='M0 0C 1 2'/>", AssetFailure.InvalidData)]
    [DataRow("<circle onclick='foo()'/>", AssetFailure.UnsupportedFeature)]
    [DataRow("<rect width='10' filter='url(#f)'/>", AssetFailure.UnsupportedFeature)]
    public void UnsupportedAndMalformedSvgHasLocatedDiagnostics(string node, AssetFailure reason)
    {
        const string root = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 20 20'>";
        AssetException error = Assert.ThrowsExactly<AssetException>(() => Import(root + node + "</svg>"));
        Assert.AreEqual(reason, error.Failure);
        Assert.IsGreaterThan(0, error.LineNumber);
    }

    [TestMethod]
    public void SvgProhibitsDtdAndBoundsNestingAndGeometry()
    {
        const string root = "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 20 20'>";
        Assert.AreEqual(AssetFailure.InvalidData, Assert.ThrowsExactly<AssetException>(() =>
            Import("<!DOCTYPE svg [<!ENTITY a SYSTEM 'file:///nonexistent'>]>" + root + "</svg>")).Failure);
        Assert.AreEqual(AssetFailure.ResourceLimit, Assert.ThrowsExactly<AssetException>(() =>
            Import(root + string.Concat(Enumerable.Repeat("<g>", 32)) + string.Concat(Enumerable.Repeat("</g>", 32)) + "</svg>")).Failure);
        Assert.AreEqual(AssetFailure.ResourceLimit, Assert.ThrowsExactly<AssetException>(() =>
            Import(root + "<path d='M0 0" + string.Concat(Enumerable.Repeat("L1 1", 65536)) + "'/></svg>")).Failure);
    }

    private static VectorAsset Import(string xml)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        VectorAsset asset = SvgAssetCodec.Import(stream);
        Assert.IsTrue(stream.CanRead);
        return asset;
    }

    private static void Draw(ICpuRenderSurface surface, VectorAsset asset)
    {
        var draw = new DrawingContext();
        draw.DrawVectorAsset(asset, new(0, 0, 30, 20));
        surface.Draw(new(draw.Finish(), default), new(30, 20, 30, 20, 1));
    }
}
