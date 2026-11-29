using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;

namespace PD.Tests;

[TestClass]
public sealed class GeometryTests
{
    [TestMethod]
    public void ValuesValidateAndCompareTheirStoredCoordinates()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Point2D(double.NaN, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Vector2D(0, double.PositiveInfinity));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Size2D(-1, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Rect2D(double.MaxValue, 0, double.MaxValue, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Affine2D(1, 0, 0, 1, 0, double.NaN));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Affine2D.CreateRotation(double.NegativeInfinity));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new RoundedRect2D(new(0, 0, 3, 2), new(2, 0)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            new RoundedRect2D(new(0, 0, 3 * double.Epsilon, 1), new(2 * double.Epsilon, 0)));
        Assert.AreEqual(default, new Point2D(-0d, 0d));
        Assert.AreEqual(default(Point2D).GetHashCode(), new Point2D(-0d, 0d).GetHashCode());
        Assert.AreNotEqual(new Point2D(1, 0), new Point2D(double.BitIncrement(1), 0));
        Assert.AreEqual(new Point2D(3, 2), new Point2D(1, 3) + new Vector2D(2, -1));
        Assert.AreEqual(new Vector2D(2, -1), new Point2D(3, 2) - new Point2D(1, 3));
        Assert.AreEqual(new Vector2D(3, 5), new Vector2D(2, 3) * 2 - new Vector2D(1, 1));
        Assert.AreEqual(new Size2D(0, 2), new RoundedRect2D(new(-2, -3, 4, 4), new(0, 2)).CornerRadii);
        double large = Math.ScaleB(1, 52);
        var bounds = new Rect2D(large, -3, 0.25, 2);
        Assert.AreEqual(large, bounds.Right);
        Assert.AreEqual(0.25, bounds.Width);
        Assert.AreEqual(-1, bounds.Bottom);
        Assert.AreEqual(new Point2D(large, 0), new Point2D(large + 0.25, 0));
    }

    [TestMethod]
    public void AffineCompositionUsesColumnVectorsAndHandlesFiniteCancellation()
    {
        Affine2D scale = Affine2D.CreateScale(2, 3);
        Affine2D translation = Affine2D.CreateTranslation(10, 20);
        Assert.AreEqual(new Point2D(12, 26), scale.Then(translation).Transform(new Point2D(1, 2)));
        Assert.AreEqual(new Point2D(22, 66), translation.Then(scale).Transform(new Point2D(1, 2)));
        Assert.AreEqual(new Vector2D(2, 6), scale.Then(translation).Transform(new Vector2D(1, 2)));
        Point2D rotated = Affine2D.CreateRotation(Math.PI / 2).Transform(new Point2D(1, 0));
        Assert.AreEqual(0, rotated.X, 1e-15);
        Assert.AreEqual(1, rotated.Y, 1e-15);
        Assert.AreEqual(default, default(Affine2D).Transform(new Point2D(1, 5)));
        Affine2D extreme = new(double.MaxValue, -double.MaxValue, 0, 1, 7, 0);
        Assert.AreEqual(new Point2D(7, 2), extreme.Transform(new Point2D(2, 2)));
        Assert.AreEqual(new Vector2D(0, 2), extreme.Transform(new Vector2D(2, 2)));
        Assert.AreEqual(new Affine2D(0, 0, 2, 0, 7, 0), new Affine2D(2, 0, 2, 0, 0, 0).Then(extreme));
        Assert.ThrowsExactly<OverflowException>(() => extreme.Transform(new Point2D(2, 0)));
        Assert.ThrowsExactly<OverflowException>(() => extreme.Then(scale));
    }

    [TestMethod]
    public void InversionUsesTheScaledTwoNormCutoffAndHandlesExtremeFiniteInputs()
    {
        double cutoff = Math.ScaleB(1, -40);
        Affine2D[] rejected =
        [
            default,
            new(2, 2, 2, 2, 0, 0),
            new(1, 1, 1, double.BitIncrement(1), 0, 0),
            Affine2D.CreateScale(1, cutoff),
            Affine2D.CreateScale(1, double.BitDecrement(cutoff)),
            Affine2D.CreateScale(Math.ScaleB(1, -1024), Math.ScaleB(1, -1024)),
            new(0.5, 0, 0, 0.5, double.MaxValue, 0)
        ];
        foreach (Affine2D transform in rejected)
        {
            Assert.IsFalse(transform.TryInvert(out Affine2D inverse), transform.ToString());
            Assert.AreEqual(default, inverse);
        }

        Assert.IsTrue(Affine2D.CreateScale(1, double.BitIncrement(cutoff)).TryInvert(out _));
        foreach (double magnitude in new[] { Math.ScaleB(1, -1023), Math.ScaleB(1, -500), Math.ScaleB(1, 600), double.MaxValue })
        {
            Affine2D transform = Affine2D.CreateScale(magnitude, -magnitude);
            Assert.IsTrue(transform.TryInvert(out Affine2D inverse), transform.ToString());
            Assert.AreEqual(1 / magnitude, inverse.M11);
            Assert.AreEqual(-1 / magnitude, inverse.M22);
            Assert.AreEqual(1d, transform.Then(inverse).M11, 2e-15);
            Assert.AreEqual(1d, transform.Then(inverse).M22, 2e-15);
        }

        var general = new Affine2D(-3, 0.5, 0.25, 2, 10, -4);
        Assert.IsTrue(general.TryInvert(out Affine2D generalInverse));
        Point2D recovered = generalInverse.Transform(general.Transform(new Point2D(4, 7)));
        Assert.AreEqual(4, recovered.X, 1e-14);
        Assert.AreEqual(7, recovered.Y, 1e-14);
        Assert.IsTrue(new Affine2D(2, 2, 2, -2, double.MaxValue, double.MaxValue).TryInvert(out Affine2D translated));
        Assert.AreEqual(-double.MaxValue / 2, translated.OffsetX);
        Assert.AreEqual(0, translated.OffsetY);
    }

    [TestMethod]
    public void PathsOwnTheirCollectionsAndRetainTheRationalDefinition()
    {
        Point2D start = new(1, 0);
        Point2D end = new(0, 1);
        Point2D control = new(1, 1);
        double weight = Math.Sqrt(0.5);
        var conic = new RationalQuadraticBezierSegment2D(control, end, weight);
        PathSegment2D[] segments = [conic, new LinePathSegment2D(start)];
        var contour = new PathContour2D(start, segments, isClosed: true);
        PathContour2D[] contours = [contour, new(end, [])];
        var path = new Path2D(contours, FillRule.EvenOdd);
        segments[0] = segments[1];
        contours[0] = contours[1];
        Assert.AreSame(conic, contour.Segments[0]);
        Assert.AreSame(contour, path.Contours[0]);
        Assert.IsTrue(contour.IsClosed);
        Assert.AreEqual(FillRule.EvenOdd, path.FillRule);
        Assert.ThrowsExactly<NotSupportedException>(() => ((IList<PathSegment2D>)contour.Segments)[0] = segments[0]);
        Assert.ThrowsExactly<NotSupportedException>(() => ((IList<PathContour2D>)path.Contours).Clear());
        Assert.AreNotEqual(conic, new RationalQuadraticBezierSegment2D(control, end, weight));
        Assert.AreNotEqual(path, new Path2D([contour, path.Contours[1]], FillRule.EvenOdd));
        Assert.AreEqual(control, conic.Control);
        Assert.AreEqual(end, conic.End);
        Assert.AreEqual(weight, conic.Weight);
        Assert.AreEqual(1d, new RationalQuadraticBezierSegment2D(control, end, 1).Weight);
        Assert.AreEqual(double.Epsilon, new RationalQuadraticBezierSegment2D(control, end, double.Epsilon).Weight);
        Assert.AreEqual(double.MaxValue, new RationalQuadraticBezierSegment2D(control, end, double.MaxValue).Weight);
        foreach (double invalid in new[] { 0, -1, double.NaN, double.PositiveInfinity })
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new RationalQuadraticBezierSegment2D(control, end, invalid));
        }

        Assert.ThrowsExactly<ArgumentException>(() => new PathContour2D(default, [null!]));
        Assert.ThrowsExactly<ArgumentException>(() => new Path2D([null!]));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new Path2D([], (FillRule)7));
    }
}
