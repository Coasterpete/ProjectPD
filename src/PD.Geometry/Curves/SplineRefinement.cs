using QuantumDynamix.Mathematics;

namespace PD.Geometry;

/// <summary>Exact spline basis changes with a certified bound on stored coefficient rounding.</summary>
public static class SplineRefinement
{
    public static SplineCurve2D InsertKnot(SplineCurve2D curve, double knot, out double maximumError)
    {
        ArgumentNullException.ThrowIfNull(curve);
        var result = Refine(curve.Definition, [.. curve.ControlPoints], knot, out maximumError);
        return new(result.Definition, result.Points, curve.IsClosed);
    }

    public static ScalarSpline InsertKnot(ScalarSpline spline, double knot, out double maximumError)
    {
        ArgumentNullException.ThrowIfNull(spline);
        var result = Refine(spline.Definition, spline.Coefficients.Select(value => new Point2D(value, 0)).ToArray(), knot, out maximumError);
        return new(result.Definition, result.Points.Select(point => point.X).ToArray());
    }

    public static SplineCurve2D ElevateDegree(SplineCurve2D curve, out double maximumError)
    {
        ArgumentNullException.ThrowIfNull(curve);
        var result = Refine(curve.Definition, [.. curve.ControlPoints], null, out maximumError);
        return new(result.Definition, result.Points, curve.IsClosed);
    }

    public static ScalarSpline ElevateDegree(ScalarSpline spline, out double maximumError)
    {
        ArgumentNullException.ThrowIfNull(spline);
        var result = Refine(spline.Definition, spline.Coefficients.Select(value => new Point2D(value, 0)).ToArray(), null, out maximumError);
        return new(result.Definition, result.Points.Select(point => point.X).ToArray());
    }

    private static (SplineDefinition Definition, Point2D[] Points) Refine(SplineDefinition definition,
        Point2D[] input, double? knot, out double maximumError)
    {
        if (definition.IsPeriodic) { throw new ArgumentException("Refinement requires a nonperiodic spline."); }
        if (input.Length == CurveNumerics.MaximumControls) { throw new ArgumentException("The spline is at its control limit."); }
        int degree = definition.Degree;
        double[] knots = [.. definition.Knots];
        Point2D[] points = new Point2D[input.Length + 1];
        bool rational = definition.Weights.Count != 0;
        double[] weights = rational ? new double[points.Length] : [];
        double scale = input.Max(point => Math.Max(Math.Abs(point.X), Math.Abs(point.Y)));
        double weightError = 0, numeratorError = 0;

        if (knot is double parameter)
        {
            if (!(parameter > definition.Domain.Minimum && parameter < definition.Domain.Maximum))
            {
                throw new ArgumentOutOfRangeException(nameof(knot), "Choose a knot strictly inside the active domain.");
            }
            int span = Array.BinarySearch(knots, parameter);
            int multiplicity = 0;
            if (span < 0) { span = ~span - 1; }
            else
            {
                while (knots[span + 1] == parameter) { span++; }
                for (int index = span; knots[index] == parameter; index--) { multiplicity++; }
            }
            if (multiplicity > degree) { throw new ArgumentException("The knot is already at its maximum multiplicity.", nameof(knot)); }
            for (int i = 0; i < points.Length; i++)
            {
                if (i <= span - degree) { Copy(i, i); }
                else if (i > span - multiplicity) { Copy(i, i - 1); }
                else { Blend(i, i - 1, i, IntervalInput.Ratio(knots[i], knots[i + degree], parameter)); }
            }
            knots = [.. knots.AsSpan(0, span + 1), parameter, .. knots.AsSpan(span + 1)];
        }
        else
        {
            var domain = definition.Domain;
            if (degree == SplineDefinition.MaximumDegree || input.Length != degree + 1 ||
                knots[0] != domain.Minimum || knots[^1] != domain.Maximum)
            {
                throw new ArgumentException("Degree elevation requires a single clamped span below the degree limit.");
            }
            degree++;
            Copy(0, 0);
            for (int i = 1; i < degree; i++)
            {
                Blend(i, i, i - 1, IntervalInput.Ratio(0, degree, i));
            }
            Copy(degree, degree - 1);
            knots = new double[2 * (degree + 1)];
            knots.AsSpan(0, degree + 1).Fill(domain.Minimum);
            knots.AsSpan(degree + 1).Fill(domain.Maximum);
        }

        // In the common refined basis, coefficients are nonnegative and sum to one.
        // For exact (N,W) and stored (n,w), divide |N-n| + |N/W| |W-w| by min(w).
        double denominator = rational ? weights.Min() : 1;
        maximumError = numeratorError == 0 && weightError == 0 ? 0 :
            (numeratorError.AsInterval() + scale.AsInterval() * weightError.AsInterval())
                .DividePositive(denominator.AsInterval()).High;
        if (!double.IsFinite(maximumError) || maximumError > Math.ScaleB(Math.Max(1, scale), -44))
        {
            throw new ArithmeticException("The refined coefficients exceed the certified binary64 position budget.");
        }
        return (new(degree, knots, weights), points);

        void Copy(int destination, int source)
        {
            points[destination] = input[source];
            if (rational) { weights[destination] = definition.Weight(source); }
        }

        HomogeneousPoint Lift(int index)
        {
            Interval weight = definition.Weight(index).AsInterval();
            return new(new SpanPoint(input[index].X.AsInterval(), input[index].Y.AsInterval()) * weight, weight);
        }

        void Blend(int destination, int left, int right, Interval fraction)
        {
            HomogeneousPoint exact = HomogeneousPoint.Lerp(Lift(left), Lift(right), fraction);
            Point2D point = exact.Cartesian.Representative;
            points[destination] = point;
            double weight = rational ? exact.Weight.Low / 2 + exact.Weight.High / 2 : 1;
            if (rational) { weights[destination] = weight; }
            Interval storedWeight = weight.AsInterval();
            weightError = Math.Max(weightError, exact.Weight == storedWeight ? 0 : (exact.Weight - storedWeight).AbsoluteMaximum);
            var stored = new SpanPoint(point.X.AsInterval(), point.Y.AsInterval()) * storedWeight;
            numeratorError = Math.Max(numeratorError, Math.Max((exact.Numerator.X - stored.X).AbsoluteMaximum,
                (exact.Numerator.Y - stored.Y).AbsoluteMaximum));
        }
    }
}
