using PD.Geometry;
using PD.Rendering;

namespace PD.Samples.Rendering;

internal static class MathematicsLaboratory
{
    private static readonly SolidBrush Ink = new(RenderingLaboratory.SolidSample);
    private static readonly SolidBrush Accent = new(new(165, 95, 31));
    internal static ColorRgba32 AccentColor => Accent.Color;
    private static readonly SolidBrush Guides = new(new(141, 150, 155));
    private static readonly StrokeStyle Stroke = new(2, StrokeCap.Round, StrokeJoin.Round);
    private static readonly StrokeStyle Guide = new(1);

    internal static DrawingCommandList Curves()
    {
        var draw = new DrawingContext();
        Curve(new SegmentCurve2D(new(35, 105), new QuadraticBezierSegment2D(new(100, 30), new(175, 105))), Ink,
            [new(35, 105), new(100, 30), new(175, 105)]);
        Curve(new SegmentCurve2D(new(35, 145), new CubicBezierSegment2D(new(80, 135), new(125, 205), new(175, 150))), Ink,
            [new(35, 145), new(80, 135), new(125, 205), new(175, 150)]);

        Point2D[] quadratic = [new(215, 100), new(260, 48), new(315, 136), new(365, 80)];
        Curve(new SplineCurve2D(SplineDefinition.Clamped(quadratic.Length, 2), quadratic), Ink, quadratic);

        Point2D[] rational = [new(35, 310), new(115, 210), new(180, 340), new(260, 245), new(340, 350), new(410, 270)];
        Curve(new SplineCurve2D(SplineDefinition.Clamped(rational.Length, 5, [1, 1.5, 0.75, 2, 1.5, 1]), rational), Accent, rational);

        Point2D[] catmull = [new(420, 100), new(485, 55), new(557, 112), new(613, 74)];
        Curve(new CatmullRomCurve2D(catmull), Ink, catmull);

        var conic = new SegmentCurve2D(new(650, 118), new RationalQuadraticBezierSegment2D(new(722, 118), new(722, 46), Math.Sqrt(0.5)));
        Curve(conic, Ink, [new(650, 118), new(722, 118), new(722, 46)]);
        Curve(new CircularArc2D(new(650, 46), 72, 0.25, -0.25), Accent, []);

        Point2D[] repeated = [new(425, 177), new(473, 147), new(515, 176), new(555, 195), new(614, 166)];
        Curve(new SplineCurve2D(new(2, [0, 0, 0, 0.5, 0.5, 1, 1, 1]), repeated), Accent, repeated);

        Point2D[] periodic = [new(459, 277), new(515, 238), new(582, 265), new(594, 328), new(526, 367), new(463, 337)];
        draw.PushTransform(Affine2D.CreateTranslation(0.125, 0.375));
        Curve(new SplineCurve2D(SplineDefinition.UniformPeriodic(periodic.Length, 3), periodic), Ink, periodic);
        draw.Pop();

        Curve(new EllipticalArc2D(new(690, 305), 68, 36, 0.05, 0, 1), Accent, []);
        return draw.Finish();

        void Curve(Curve2D curve, SolidBrush brush, ReadOnlySpan<Point2D> polygon)
        {
            for (int i = 1; i < polygon.Length; i++)
            {
                draw.DrawLine(new(polygon[i - 1], polygon[i]), Guides, Guide);
            }
            if (curve.IsPeriodic && polygon.Length > 1)
            {
                draw.DrawLine(new(polygon[^1], polygon[0]), Guides, Guide);
            }
            foreach (Point2D control in polygon)
            {
                draw.FillRectangle(new(control.X - 2, control.Y - 2, 4, 4), Guides);
            }

            var segment = new CurvePathSegment2D(curve);
            draw.StrokePath(new([new(segment.Start, [segment], curve.IsClosed)]), brush, Stroke);
        }
    }

    internal static DrawingCommandList Graphs()
    {
        var draw = new DrawingContext();
        for (int y = 65; y <= 365; y += 50)
        {
            draw.DrawLine(new(new(65, y), new(735, y)), Guides, Guide);
        }
        for (int x = 65; x <= 735; x += 67)
        {
            draw.DrawLine(new(new(x, 65), new(x, 365)), Guides, Guide);
        }

        // These fixtures use integer values and cubic power easings. Their exact
        // Bézier coefficients come from the endpoint values and the x increments.
        var cubic = new EasingFunction(EasingKind.Cubic, EasingDirection.In);
        GraphKeyframe[] keys = [new(0, 30), new(3, 130), new(6, 75), new(9, 230)];
        PiecewiseScalarFunction linear = PiecewiseScalarFunction.FromKeyframes(keys);
        PiecewiseScalarFunction eased = PiecewiseScalarFunction.FromKeyframes(keys, cubic);
        Plot(linear, Guides, cubicSpans: false);
        Plot(eased, Ink, cubicSpans: true);
        foreach (GraphKeyframe key in keys)
        {
            Point2D marker = Chart(key.Coordinate, key.Value);
            draw.FillRectangle(new(marker.X - 2, marker.Y - 2, 4, 4), Ink);
        }

        var first = FunctionSegment.Transition(new(0, 6), 150, 205, cubic);
        var second = FunctionSegment.Transition(new(6, 9), 100, 170, cubic);
        var piecewise = new PiecewiseScalarFunction([first, second], allowDiscontinuities: true);
        Plot(piecewise, Accent, cubicSpans: true);

        // Quadratic polynomial spline with exact Greville abscissae, so its first
        // coordinate is the scalar argument throughout the full knot domain.
        var definition = new SplineDefinition(2, [0, 0, 0, 4, 8, 10, 10, 10]);
        var scalar = new ScalarSpline(definition, [200, 210, 250, 195, 210]);
        Point2D[] controls = Enumerable.Range(0, definition.ControlPointCount).Select(i =>
            Chart((definition.Knots[i + 1] + definition.Knots[i + 2]) / 2, scalar.Coefficients[i])).ToArray();
        var segment = new CurvePathSegment2D(new SplineCurve2D(definition, controls));
        draw.StrokePath(new([new(segment.Start, [segment])]), Ink, Stroke);
        return draw.Finish();

        void Plot(PiecewiseScalarFunction function, SolidBrush brush, bool cubicSpans)
        {
            foreach (IScalarFunction span in function.Segments)
            {
                double a = span.Domain.Minimum;
                double b = span.Domain.Maximum;
                ScalarJet left = span.Evaluate(a, EvaluationSide.Right);
                ScalarJet right = span.Evaluate(b, EvaluationSide.Left);
                Point2D start = Chart(a, left.Value);
                Point2D end = Chart(b, right.Value);
                PathSegment2D path = cubicSpans
                    ? new CubicBezierSegment2D(
                        new(start.X + (end.X - start.X) / 3, start.Y),
                        new(end.X - (end.X - start.X) / 3, start.Y), end)
                    : new LinePathSegment2D(end);
                draw.StrokePath(new([new(start, [path])]), brush, Stroke);
            }
        }

        static Point2D Chart(double coordinate, double value) => new(65 + 67 * coordinate, 365 - value);
    }
}
