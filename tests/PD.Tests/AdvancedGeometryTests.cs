using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using SkiaSharp;

namespace PD.Tests;

[TestClass]
public sealed class AdvancedGeometryTests
{
    [TestMethod]
    public void PolynomialJetsAndCatmullRomUseOriginalParameterUnits()
    {
        var quadratic = new SegmentCurve2D(new(0, 0), new QuadraticBezierSegment2D(new(1, 0), new(2, 4)));
        CurveJet2D jet = quadratic.Evaluate(0.25, 3);
        Assert.AreEqual(new Point2D(0.5, 0.25), jet.Position);
        Assert.AreEqual(new Vector2D(2, 2), jet.Derivative(1));
        Assert.AreEqual(new Vector2D(0, 8), jet.Derivative(2));
        Assert.AreEqual(default, jet.Derivative(3));
        Assert.IsTrue(quadratic.TryGetSignedCurvature(0, out double curvature));
        Assert.AreEqual(2, curvature, 1e-14);

        var catmull = new CatmullRomCurve2D([new(0, 0), new(2, 0), new(8, 0)], CatmullRomParameterization.Chordal);
        Assert.AreEqual(2, catmull.Parameters[1]);
        Assert.AreEqual(new Point2D(2, 0), catmull.Evaluate(2).Position);
        Assert.AreEqual(new Vector2D(1, 0), catmull.Evaluate(2, 3).Derivative(1));
        Assert.AreEqual(1, catmull.Evaluate(2, 3).DerivativeOrder);
        Assert.AreEqual(new Point2D(3.5, 0), catmull.Evaluate(3.5).Position);
    }

    [TestMethod]
    public void RepeatedKnotsUseSidedLimitsWithoutWeldingJumps()
    {
        var jump = new SplineCurve2D(new(1, [0, 0, 1, 1, 2, 2]), [new(0, 0), new(1, 0), new(1, 5), new(2, 5)]);
        Assert.AreEqual(-1, jump.ContinuityAt(1));
        Assert.AreEqual(new Point2D(1, 5), jump.Evaluate(1, 3).Position);
        Assert.AreEqual(0, jump.Evaluate(1, 3).DerivativeOrder);
        Assert.AreEqual(new Point2D(1, 0), jump.Evaluate(1, 3, EvaluationSide.Left).Position);
        Assert.ThrowsExactly<ArgumentException>(() => new CurvePathSegment2D(jump));
        Assert.ThrowsExactly<ArgumentException>(() => new ArcLengthMap2D(jump));
        var (left, right) = jump.Split(1);
        Assert.AreSame(jump, left.Source);
        Assert.AreEqual(new Point2D(1, 0), new CurvePathSegment2D(left).End);
        Assert.AreEqual(new Point2D(1, 5), new CurvePathSegment2D(right).Start);

        var corner = new SplineCurve2D(new(2, [0, 0, 0, 1, 1, 2, 2, 2]),
            [new(0, 0), new(1, 0), new(2, 0), new(2, 1), new(2, 2)]);
        Assert.AreEqual(0, corner.ContinuityAt(1));
        Assert.AreEqual(new Vector2D(2, 0), corner.Evaluate(1, 1, EvaluationSide.Left).Derivative(1));
        Assert.AreEqual(new Vector2D(0, 2), corner.Evaluate(1, 1, EvaluationSide.Right).Derivative(1));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(7)]
    [DataRow(16)]
    public void BasisReproducesConstantsAndLinearGrevilleData(int degree)
    {
        SplineDefinition definition = SplineDefinition.Clamped(degree + 5, degree);
        Point2D[] points = Enumerable.Range(0, definition.ControlPointCount).Select(index =>
            new Point2D(definition.Knots.Skip(index + 1).Take(degree).Average(), 103)).ToArray();
        var curve = new SplineCurve2D(definition, points);
        for (int i = 0; i <= 40; i++)
        {
            double t = i / 40.0;
            CurveJet2D jet = curve.Evaluate(t, 1, EvaluationSide.Right);
            Assert.AreEqual(t, jet.Position.X, 2e-14);
            Assert.AreEqual(103, jet.Position.Y);
            Assert.AreEqual(1, jet.Derivative(1).X, 2e-12);
            Assert.AreEqual(0, jet.Derivative(1).Y);
        }
    }

    [TestMethod]
    public void PeriodicSeamRetainsSidedDerivativesAndAuthoredWeights()
    {
        Point2D[] points = [new(0, 0), new(5, 0), new(7, 4), new(3, 9), new(0, 4)];
        double[] weights = [1, 0.5, 2, 1, 2];
        var spline = new SplineCurve2D(SplineDefinition.UniformPeriodic(points.Length, 3, weights), points);
        Assert.AreEqual(points.Length, spline.Definition.Weights.Count);
        Assert.IsTrue(spline.IsClosed && spline.IsPeriodic);
        var a = spline.Evaluate(spline.Domain.Minimum, 3, EvaluationSide.Right);
        var b = spline.Evaluate(spline.Domain.Maximum, 3, EvaluationSide.Left);
        Assert.AreEqual(a.Position.X, b.Position.X, 1e-13);
        Assert.AreEqual(a.Position.Y, b.Position.Y, 1e-13);
        for (int order = 1; order <= 2; order++)
        {
            Assert.AreEqual(a.Derivative(order).X, b.Derivative(order).X, 1e-13);
            Assert.AreEqual(a.Derivative(order).Y, b.Derivative(order).Y, 1e-13);
        }
        Assert.AreEqual(2, spline.Evaluate(spline.Domain.Maximum, 3).DerivativeOrder);
        Assert.AreEqual(4, spline.WrapParameter(-1));
        Assert.AreEqual(0, spline.WrapParameter(5));
    }

    [TestMethod]
    public void RationalConicAgreesWithCircleAndCommonWeightsCancel()
    {
        Point2D[] p = [new(1, 0), new(1, 1), new(0, 1)];
        var unit = new SplineCurve2D(SplineDefinition.Clamped(3, 2, [1, Math.Sqrt(0.5), 1]), p);
        double scale = Math.ScaleB(1, 630);
        var scaled = new SplineCurve2D(SplineDefinition.Clamped(3, 2, [scale, Math.Sqrt(0.5) * scale, scale]), p);
        for (int i = 0; i <= 32; i++)
        {
            double parameter = i / 32.0;
            CurveJet2D jet = unit.Evaluate(parameter, 3);
            Assert.AreEqual(jet, scaled.Evaluate(parameter, 3));
            Assert.AreEqual(1, double.Hypot(jet.Position.X, jet.Position.Y), 4e-15);
            Assert.IsTrue(unit.TryGetSignedCurvature(parameter, out double curvature));
            Assert.AreEqual(1, curvature, 4e-14);
        }
        Assert.AreEqual(Math.PI / 2, new ArcLengthMap2D(unit).TotalLength.Length, 1e-12);
    }

    [TestMethod]
    public void LinesCircularArcsEllipsesAndStationaryPortionsHaveDistinctLengthSemantics()
    {
        var line = new PolylineCurve2D([new(0, 0), new(3, 4), new(3, 4), new(6, 8)]);
        var map = new ArcLengthMap2D(line);
        Assert.AreEqual(new LengthEstimate(10, 0, true), map.TotalLength);
        Assert.AreEqual(1, map.Invert(5).Parameter);
        Assert.AreEqual(7.5, map.DistanceAt(2.5).Length);
        Assert.IsFalse(line.TryGetTangent(1.5, out _));
        var constant = new CatmullRomCurve2D([new(2, 3), new(2, 3), new(2, 3)], CatmullRomParameterization.Uniform);
        var constantMap = new ArcLengthMap2D(constant);
        Assert.AreEqual(new LengthEstimate(0, 0, true), constantMap.TotalLength);
        Assert.AreEqual(0, constantMap.Invert(0).Parameter);

        var circle = new CircularArc2D(new(10, 10), 4, 0, -0.5);
        var circleMap = new ArcLengthMap2D(circle);
        Assert.AreEqual(new Point2D(14, 10), circle.Start);
        Assert.AreEqual(new Point2D(6, 10), circle.End);
        Assert.AreEqual(4 * Math.PI, circleMap.TotalLength.Length, 1e-14);
        Assert.AreEqual(0.25, circleMap.Invert(Math.PI).Parameter, 1e-14);

        var ellipse = new EllipticalArc2D(default, 3, 2, 0.125, 0, 1);
        var ellipseMap = new ArcLengthMap2D(ellipse);
        Assert.IsFalse(ellipseMap.TotalLength.IsAnalytic);
        // Independent 40-digit reference: 4 a E(1 - (b/a)^2).
        Assert.AreEqual(15.865439589290589791, ellipseMap.TotalLength.Length, 1e-10);
        var inverse = ellipseMap.Invert(ellipseMap.TotalLength.Length / 4);
        Assert.AreEqual(0.25, inverse.Parameter, 1e-10);
        Assert.IsTrue(Math.Abs(inverse.DistanceResidual) + inverse.EstimatedLengthError < 1.1e-8);
    }

    [TestMethod]
    public void KeyframesRegionsAndCallbacksHaveExplicitLimits()
    {
        var graph = PiecewiseScalarFunction.CubicHermite([new(10, 5, 0), new(20, 15, 2), new(30, 35, 2)]);
        Assert.AreEqual(7.5, graph.EvaluateFromOrigin(115, 100).Value, 1e-14);
        Assert.AreEqual(2, graph.Evaluate(20).Derivative(1), 1e-14);
        Assert.AreEqual(1, graph.Evaluate(20).DerivativeOrder);
        var incoming = new ScalarRegion(graph, new(10, 20));
        var outgoing = new ScalarRegion(graph, new(20, 30));
        Assert.AreEqual(1, incoming.CompareJoin(outgoing, [0, 0, 1e-12]).MatchingOrder);

        double gain = 2;
        var custom = new CustomScalarFunction(new(0, 1), (x, _) => new(gain * x, gain));
        Assert.AreEqual(1, custom.Evaluate(0.5).Value);
        gain = 6;
        Assert.AreEqual(3, custom.Evaluate(0.5).Value);

        var first = FunctionSegment.Transition(new(0, 1), 0, 4);
        var second = FunctionSegment.Transition(new(1, 3), 6, 8);
        Assert.ThrowsExactly<ArgumentException>(() => new PiecewiseScalarFunction([first, second]));
        var piecewise = new PiecewiseScalarFunction([first, second], allowDiscontinuities: true);
        Assert.AreEqual(4, piecewise.Evaluate(1, EvaluationSide.Left).Value);
        Assert.AreEqual(6, piecewise.Evaluate(1).Value);
        Assert.AreEqual(-1, piecewise.DiagnoseContinuity([1e-14]).Single().MatchingOrder);
    }

    [TestMethod]
    [DataRow(EasingKind.Linear, 1)]
    [DataRow(EasingKind.Quadratic, 2)]
    [DataRow(EasingKind.Cubic, 3)]
    [DataRow(EasingKind.Quartic, 4)]
    [DataRow(EasingKind.Quintic, 5)]
    public void PowerEasingValuesAndDerivativesMatchIndependentAnalyticPowers(EasingKind kind, int exponent)
    {
        var easing = new EasingFunction(kind);
        Assert.AreEqual(0, easing.Evaluate(0).Value);
        Assert.AreEqual(1, easing.Evaluate(1).Value);
        Assert.AreEqual(Math.Pow(0.25, exponent), easing.Evaluate(0.25).Value, 1e-14);
        Assert.AreEqual(exponent * Math.Pow(0.25, exponent - 1), easing.Evaluate(0.25).Derivative(1), 1e-14);
    }

    [TestMethod]
    public void SharedSineShouldersAndBoundaryPoliciesRemainObservable()
    {
        var sine = new EasingFunction(EasingKind.Sine);
        var cosine = new EasingFunction(EasingKind.Cosine);
        Assert.AreEqual(sine.Evaluate(0.5), cosine.Evaluate(0.5));
        Assert.AreEqual(Math.PI / (2 * Math.Sqrt(2)), sine.Evaluate(0.5).Derivative(1), 1e-14);
        Assert.AreEqual(0, new EasingFunction(EasingKind.Plateau).Evaluate(0.5).Derivative(3));
        Assert.AreEqual(1, new RiseHoldFallEnvelope().Evaluate(0.5).Value);
        GraphKeyframe[] keys = [new(0, 2), new(3, 8)];
        var repeat = new PiecewiseScalarFunction(PiecewiseScalarFunction.FromKeyframes(keys).Segments.ToArray(),
            ScalarBoundary.Repeat, allowDiscontinuities: true);
        Assert.AreEqual(8, repeat.Evaluate(3, EvaluationSide.Left).Value);
        Assert.AreEqual(2, repeat.Evaluate(3).Value);
        Assert.AreEqual(4, repeat.Evaluate(4).Value);
    }

    [TestMethod]
    public void InterpolationAndWeightedFitsUseDifferentConstraints()
    {
        SplineDefinition cubic = SplineDefinition.Clamped(4, 3);
        GraphKeyframe[] keys = [new(0, 0), new(0.25, 1.0 / 64), new(0.5, 0.125), new(1, 1)];
        FitResult<ScalarSpline> result = SplineFitting.InterpolateScalar(cubic, keys);
        Assert.AreEqual(FitStatus.Success, result.Diagnostics.Status);
        Assert.IsNotNull(result.Candidate);
        Assert.AreEqual(Math.Pow(0.75, 3), result.Candidate.Evaluate(0.75).Value, 1e-12);
        Assert.AreEqual(3 * Math.Pow(0.75, 2), result.Candidate.Evaluate(0.75).Derivative(1), 1e-12);
        Assert.AreEqual(FitStatus.RankDeficient, SplineFitting.InterpolateScalar(cubic, keys.AsSpan(0, 2)).Diagnostics.Status);

        var fit = SplineFitting.FitScalar(SplineDefinition.Clamped(2, 1), [new(0, 1, 9), new(0, 3, 1), new(1, 2)]);
        Assert.IsNotNull(fit.Candidate);
        Assert.AreEqual(1.2, fit.Candidate.Evaluate(0).Value, 1e-12);
        Assert.IsTrue(fit.Diagnostics.WeightedResidualNorm > 0);
    }

    [TestMethod]
    public void SmoothingProducesCandidateAndRespectsLockedControls()
    {
        var source = new ScalarSpline(SplineDefinition.Clamped(6, 3), [0, 1, -2, 2, -1, 0]);
        var result = SplineSmoothing.SmoothScalar(source, new(1e-4, BoundaryDerivativeOrder: 0), [1]);
        Assert.IsNotNull(result.Candidate, result.Diagnostics.Message);
        Assert.IsTrue(result.Metrics.CandidateRoughness < result.Metrics.OriginalRoughness);
        Assert.AreEqual(source.Coefficients[1], result.Candidate.Coefficients[1]);
        Assert.AreEqual(0, result.Candidate.Evaluate(0).Value, 1e-10);
        Assert.AreEqual(-2, source.Coefficients[2]);
    }

    [TestMethod]
    public void GeometricQueriesGiveDistanceBoundsAndMultipleHorizontalSolutions()
    {
        var arch = new SegmentCurve2D(new(-1, 0), new QuadraticBezierSegment2D(new(1, 1), new(-1, 2)));
        var transform = new Affine2D(2, 0.5, 0, 3, 9, -4);
        Rect2D bounds = GeometryQueries2D.GetConservativeBounds(arch, transform);
        for (int i = 0; i <= 16; i++)
        {
            Point2D position = transform.Transform(arch.Evaluate(i / 16d).Position);
            Assert.IsTrue(position.X >= bounds.X && position.X <= bounds.Right);
            Assert.IsTrue(position.Y >= bounds.Y && position.Y <= bounds.Bottom);
        }

        var horizontal = GeometryQueries2D.FindParametersAtX(arch, -0.5, 2e-6);
        Assert.AreEqual(2, horizontal.Count);
        Assert.IsTrue(horizontal.All(hit => hit.Kind == HorizontalIntersectionKind.Isolated));
        double root = (1 - Math.Sqrt(0.5)) / 2;
        Assert.IsTrue(horizontal[0].Parameters.Minimum <= root && horizontal[0].Parameters.Maximum >= root);
        Assert.IsTrue(horizontal[1].Parameters.Minimum <= 1 - root && horizontal[1].Parameters.Maximum >= 1 - root);
        var dyadic = GeometryQueries2D.FindParametersAtX(arch, -0.25, 2e-6);
        Assert.AreEqual(2, dyadic.Count);
        Assert.IsTrue(dyadic.All(hit => hit.Kind == HorizontalIntersectionKind.Isolated));
        var vertical = new SegmentCurve2D(new(2, 0), new LinePathSegment2D(new(2, 10)));
        Assert.AreEqual(HorizontalIntersectionKind.Overlap, GeometryQueries2D.FindParametersAtX(vertical, 2, 1e-6).Single().Kind);
        CurveClosestPoint closest = GeometryQueries2D.ClosestPoint(vertical, new(5, 2.5), new(1e-8));
        Assert.IsTrue(closest.DistanceLowerBound <= 3 && closest.DistanceUpperBound >= 3);
        Assert.AreEqual(0.25, closest.Parameter, 1e-4);
        Assert.AreEqual(0, GeometryQueries2D.PickControlPoint([new(2, 2), new(2, 4)], new(2, 3), 1));
    }

    [TestMethod]
    public void FillAndClosestPathUseTheirOwnClosingRules()
    {
        var path = new Path2D([new(new(0, 0), [new LinePathSegment2D(new(10, 0)),
            new LinePathSegment2D(new(10, 10)), new LinePathSegment2D(new(0, 10))])]);
        var options = new GeometryQueryOptions(1e-5);
        Assert.AreEqual(FillClassification.Inside, GeometryQueries2D.ClassifyFill(path, new(5, 5), options));
        Assert.AreEqual(FillClassification.Outside, GeometryQueries2D.ClassifyFill(path, new(-1, 5), options));
        Assert.AreEqual(FillClassification.BoundaryBand, GeometryQueries2D.ClassifyFill(path, new(0, 5), options));
        PathClosestPoint result = GeometryQueries2D.ClosestPoint(path, new(-1, 7), options);
        Assert.AreEqual(0, result.ContourIndex);
        Assert.AreEqual(2, result.SegmentIndex);
        Assert.IsTrue(result.Closest.DistanceLowerBound <= Math.Sqrt(10) && result.Closest.DistanceUpperBound >= Math.Sqrt(10));

        var circle = new CircularArc2D(new(50, 50), 20, 0, 1);
        var segment = new CurvePathSegment2D(circle);
        var ring = new Path2D([new(segment.Start, [segment], true)]);
        Assert.AreEqual(FillClassification.Inside, GeometryQueries2D.ClassifyFill(ring, new(52, 51), options));
    }

    [TestMethod]
    public void AdaptiveConversionKeepsBothBudgetsAtFractionalHighZoom()
    {
        var curve = new SplineCurve2D(SplineDefinition.Clamped(5, 4, [1, 2, 1, 0.5, 1]),
            [new(0, 0), new(1, 2), new(2, 1), new(3, -1), new(4, 0)]);
        var segment = new CurvePathSegment2D(curve);
        var path = new Path2D([new(segment.Start, [segment])]);
        DrawingConversion small = new(DeviceTransform.From(Affine2D.CreateScale(2, 2)), default, "small");
        using SKPath normal = DrawingReplay.BuildPath(path, small, filling: false);
        var map = new Affine2D(200, 14.25, 7.5, 132, 0.25, 0.375);
        DrawingConversion large = new(DeviceTransform.From(map), default, "large");
        using SKPath zoomed = DrawingReplay.BuildPath(path, large, filling: false);
        Assert.IsTrue(zoomed.PointCount > normal.PointCount);
        Assert.IsTrue(large.AdvancedApproximationBound <= 0.1875);
        Assert.IsTrue(large.ErrorBound <= 0.0625);

        SKPoint[] lines = zoomed.Points;
        double maximum = 0;
        for (int j = 0; j <= 1024; j++)
        {
            decimal t = j / 1024m;
            decimal s = 1 - t;
            decimal[] b = [s*s*s*s, 8*t*s*s*s, 6*t*t*s*s, 2*t*t*t*s, t*t*t*t];
            decimal w = b.Sum();
            Point2D source = map.Transform(new Point2D((double)((b[1] + 2*b[2] + 3*b[3] + 4*b[4]) / w),
                (double)((2*b[1] + b[2] - b[3]) / w)));
            double nearest = double.PositiveInfinity;
            for (int i = 1; i < lines.Length; i++)
            {
                Point2D a = map.Transform(new Point2D(lines[i - 1].X, lines[i - 1].Y));
                Point2D end = map.Transform(new Point2D(lines[i].X, lines[i].Y));
                Vector2D edge = end - a;
                Vector2D offset = source - a;
                double fraction = Math.Clamp((offset.X * edge.X + offset.Y * edge.Y) /
                    (edge.X * edge.X + edge.Y * edge.Y), 0, 1);
                nearest = Math.Min(nearest, double.Hypot(a.X + fraction * edge.X - source.X, a.Y + fraction * edge.Y - source.Y));
            }
            maximum = Math.Max(maximum, nearest);
        }
        Assert.IsTrue(maximum <= large.AdvancedApproximationBound + large.ErrorBound);
    }

    [TestMethod]
    public void AdvancedFillPreservesSeparatedNestedContoursAndRejectsAmbiguousContacts()
    {
        var outer = new CircularArc2D(new(50, 50), 30, 0, 1);
        var inner = new EllipticalArc2D(new(50, 50), 9, 6, 0.05, 0, 1);
        var a = new CurvePathSegment2D(outer);
        var b = new CurvePathSegment2D(inner);
        var ring = new Path2D([new(a.Start, [a], true), new(b.Start, [b], true)], FillRule.EvenOdd);
        var conversion = new DrawingConversion(DeviceTransform.From(Affine2D.Identity), default, "ring");
        using SKPath result = DrawingReplay.BuildPath(ring, conversion, filling: true);
        Assert.IsTrue(result.Contains(30, 50));
        Assert.IsFalse(result.Contains(50, 50));
        var openContour = new Path2D([new(b.Start, [b])]);
        using SKPath openStroke = DrawingReplay.BuildPath(openContour,
            new(DeviceTransform.From(Affine2D.Identity), default, "open stroke of a periodic curve"), filling: false);
        using SKPath.RawIterator iterator = openStroke.CreateRawIterator();
        Span<SKPoint> points = stackalloc SKPoint[4];
        while (iterator.Next(points) is SKPathVerb verb && verb != SKPathVerb.Done)
        {
            Assert.AreNotEqual(SKPathVerb.Close, verb);
        }

        var contact = new Path2D([new(a.Start, [a], true), new(a.Start, [a], true)]);
        Assert.ThrowsExactly<DrawingConversionException>(() =>
            DrawingReplay.BuildPath(contact, new(DeviceTransform.From(Affine2D.Identity), default, "contact"), filling: true));
    }

    [TestMethod]
    public void UnresolvedConversionFailsAndAValidFrameRecovers()
    {
        ICpuRenderer renderer = new SkiaCpuRenderer();
        using ICpuRenderSurface surface = renderer.CreateSurface(64, 64);
        var viewport = new RenderViewport(64, 64, 64, 64, 1);
        var draw = new DrawingContext();
        var arc = new CircularArc2D(new(1, 1), double.Epsilon, 0, 0.25);
        var segment = new CurvePathSegment2D(arc);
        draw.StrokePath(new([new(segment.Start, [segment])]), new SolidBrush(new(3, 6, 9)), new(1));
        Assert.ThrowsExactly<DrawingConversionException>(() => surface.Draw(new(draw.Finish(), default), viewport));
        Assert.ThrowsExactly<InvalidOperationException>(() => surface.GetPixels());
        draw = new();
        draw.FillRectangle(new(1, 1, 40, 40), new SolidBrush(new(3, 6, 9)));
        surface.Draw(new(draw.Finish(), default), viewport);
        Assert.AreEqual(9, surface.GetPixels()[surface.Stride * 20 + 80]);
    }

    [TestMethod]
    public void BoundedRebasingRetainsAHighZoomCurveWithLargeAuthoredCoordinates()
    {
        double origin = Math.ScaleB(1, 40);
        Point2D[] controls = [new(origin, origin), new(origin + 1 / 1024d, origin + 1 / 512d),
            new(origin + 1 / 512d, origin - 1 / 1024d), new(origin + 1 / 256d, origin)];
        var curve = new SplineCurve2D(SplineDefinition.Clamped(4, 3), controls);
        var segment = new CurvePathSegment2D(curve);
        double zoom = 8192;
        var map = new Affine2D(zoom, 0, 0, zoom, -origin * zoom, -origin * zoom);
        var conversion = new DrawingConversion(DeviceTransform.From(map), segment.Start, "rebased cubic");
        using SKPath path = DrawingReplay.BuildPath(new([new(segment.Start, [segment])]), conversion, filling: false);
        Assert.AreEqual(4, path.PointCount);
        Assert.AreEqual(0, conversion.AdvancedApproximationBound);
        Assert.IsTrue(conversion.ErrorBound <= 0.0625);
        Assert.AreEqual(1 / 256f, path.Points[^1].X);
        Assert.AreEqual(controls[^1], curve.End);
    }
}
