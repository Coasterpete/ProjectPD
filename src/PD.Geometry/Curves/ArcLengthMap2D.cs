using QuantumDynamix.Mathematics;

namespace PD.Geometry;

public sealed record ArcLengthOptions(double AbsoluteTolerance = 1e-8, double RelativeTolerance = 1e-10,
    int MaximumDepth = 20, int MaximumEvaluations = 100000);
public readonly record struct LengthEstimate(double Length, double EstimatedAbsoluteError, bool IsAnalytic);
public readonly record struct DistanceInversion(double Parameter, double DistanceResidual, double EstimatedLengthError, int Iterations);

public sealed class GeometryConvergenceException : InvalidOperationException
{
    internal GeometryConvergenceException(string message, ParameterInterval interval, int work, double residual, double tolerance,
        Exception? inner = null) : base(message, inner)
    {
        Interval = interval;
        Work = work;
        Residual = residual;
        Tolerance = tolerance;
    }

    public ParameterInterval Interval { get; }
    public int Work { get; }
    public double Residual { get; }
    public double Tolerance { get; }
}

/// <summary>A cumulative centerline length map. Length and error estimates use the curve's coordinate units.</summary>
public sealed class ArcLengthMap2D
{
    private readonly ArcLengthOptions _options;
    private readonly double[] _parameters;
    private readonly double[] _distances;
    private readonly double[] _errors;
    private readonly double[] _linearRates;
    private readonly bool[] _analyticPrefix;

    public ArcLengthMap2D(Curve2D curve, ArcLengthOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(curve);
        options ??= new();
        if (!(options.AbsoluteTolerance > 0) || !double.IsFinite(options.AbsoluteTolerance) ||
            !double.IsFinite(options.RelativeTolerance) || options.RelativeTolerance is < 0 or >= 1 ||
            options.MaximumDepth < 1 || options.MaximumEvaluations < 15)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Supply finite positive tolerances and quadrature budgets.");
        }
        if (curve.Breakpoints.Any(k => curve.ContinuityAt(k) < 0))
        {
            throw new ArgumentException("A possible interior position jump prevents a continuous length map.", nameof(curve));
        }

        Curve = curve;
        _options = options;
        _parameters = curve.Breakpoints.Prepend(curve.Domain.Minimum).Append(curve.Domain.Maximum).ToArray();
        _distances = new double[_parameters.Length];
        _errors = new double[_parameters.Length];
        _linearRates = new double[_parameters.Length - 1];
        _analyticPrefix = new bool[_parameters.Length];
        _analyticPrefix[0] = true;
        Curve2D source = curve;
        while (source is CurveSlice2D slice) { source = slice.Source; }
        int remaining = options.MaximumEvaluations;
        for (int i = 0; i < _linearRates.Length; i++)
        {
            ParameterInterval span = new(_parameters[i], _parameters[i + 1]);
            _linearRates[i] = AnalyticRate(source, span);
            LengthEstimate length = Integrate(i, span.Maximum, ref remaining);
            _distances[i + 1] = CurveNumerics.Finite(_distances[i] + length.Length);
            _errors[i + 1] = CurveNumerics.Finite(_errors[i] + length.EstimatedAbsoluteError);
            _analyticPrefix[i + 1] = _analyticPrefix[i] && length.IsAnalytic;
            if (_linearRates[i] != 0 && !(_distances[i + 1] > _distances[i]))
            {
                throw new GeometryConvergenceException("A nonconstant span could not advance the cumulative distance.",
                    span, options.MaximumEvaluations - remaining, length.EstimatedAbsoluteError, options.AbsoluteTolerance);
            }
        }

        TotalLength = new(_distances[^1], _errors[^1], _analyticPrefix[^1]);
    }

    public Curve2D Curve { get; }
    public LengthEstimate TotalLength { get; }

    public LengthEstimate DistanceAt(double parameter)
    {
        Curve.Domain.RequireArgument(parameter, nameof(parameter));
        int index = Array.BinarySearch(_parameters, parameter);
        if (index >= 0)
        {
            return new(_distances[index], _errors[index], _analyticPrefix[index]);
        }

        int remaining = _options.MaximumEvaluations;
        return Measure(~index - 1, parameter, ref remaining);
    }

    public DistanceInversion Invert(double distance, int maximumIterations = 64)
    {
        GeometryValue.RequireFinite(distance, nameof(distance));
        if (distance < 0 || distance > TotalLength.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(distance));
        }
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumIterations);
        int upper = LowerBound(_distances, distance);
        if (_distances[upper] == distance)
        {
            return new(_parameters[upper], 0, _errors[upper], 0);
        }

        int lower = upper - 1;
        double fraction = (distance - _distances[lower]) / (_distances[upper] - _distances[lower]);
        double guess = double.Lerp(_parameters[lower], _parameters[upper], fraction);
        double tolerance = CurveNumerics.Finite(_options.AbsoluteTolerance + _options.RelativeTolerance * TotalLength.Length);
        int remaining = _options.MaximumEvaluations;
        Inversion result = BracketedInversion.Solve(_parameters[lower], _parameters[upper], guess, tolerance,
            maximumIterations, parameter =>
            {
                LengthEstimate measured = Measure(lower, parameter, ref remaining);
                return (measured.Length - distance, measured.EstimatedAbsoluteError);
            }, Speed);
        if (!result.Converged)
        {
            throw new GeometryConvergenceException("Distance-to-parameter inversion exhausted its bracket or iteration budget.",
                new(result.Low, result.High), result.Iterations, Math.Abs(result.Residual) + result.EstimatedError, tolerance);
        }

        return new(result.Parameter, result.Residual, result.EstimatedError, result.Iterations);
    }

    private LengthEstimate Measure(int index, double parameter, ref int remaining)
    {
        LengthEstimate segment = Integrate(index, parameter, ref remaining);
        return new(CurveNumerics.Finite(_distances[index] + segment.Length),
            CurveNumerics.Finite(_errors[index] + segment.EstimatedAbsoluteError), _analyticPrefix[index] && segment.IsAnalytic);
    }

    private LengthEstimate Integrate(int index, double parameter, ref int remaining)
    {
        double a = _parameters[index];
        if (a == parameter) { return new(0, 0, true); }
        if (double.IsFinite(_linearRates[index]))
        {
            return new(CurveNumerics.Finite(_linearRates[index] * (parameter - a)), 0, true);
        }

        double absolute = Math.Max(double.Epsilon, _options.AbsoluteTolerance * ((parameter - a) / Curve.Domain.Width) / 4);
        if (remaining < 15)
        {
            throw new GeometryConvergenceException("The length calculation exhausted its integrand evaluation budget.",
                new(a, parameter), _options.MaximumEvaluations - remaining, double.PositiveInfinity, absolute);
        }

        try
        {
            Integral result = GaussKronrod.Integrate(Speed, a, parameter,
                new(absolute, _options.RelativeTolerance / 4, _options.MaximumDepth, remaining));
            remaining -= result.Evaluations;
            return new(result.Value, result.EstimatedAbsoluteError, false);
        }
        catch (KernelConvergenceException failure)
        {
            throw new GeometryConvergenceException(failure.Message, new(a, parameter),
                _options.MaximumEvaluations - remaining + failure.Iterations,
                failure.Residual, failure.ResidualBudget?.Limit ?? absolute, failure);
        }
    }

    private double Speed(double parameter) =>
        CurveNumerics.Length(Curve.Evaluate(parameter, 1, EvaluationSide.Right).Derivative(1));

    private static double AnalyticRate(Curve2D source, ParameterInterval span)
    {
        switch (source)
        {
            case CircularArc2D arc:
                return PositiveRate(((ExactBinary)arc.Radius * Math.Abs(arc.SweepTurns) * Math.Tau).ToDouble());
            case EllipticalArc2D ellipse when ellipse.RadiusX == ellipse.RadiusY:
                return PositiveRate(((ExactBinary)ellipse.RadiusX * Math.Abs(ellipse.SweepTurns) * Math.Tau).ToDouble());
            case PolylineCurve2D:
            case SegmentCurve2D { Segment: LinePathSegment2D }:
                return CurveNumerics.Length(source.Evaluate(span.Minimum, 1, EvaluationSide.Right).Derivative(1));
            case CatmullRomCurve2D catmull when catmull.IsConstantSpan(span.Minimum):
                return 0;
            case SegmentCurve2D segment:
                foreach (Point2D point in segment.Controls)
                {
                    if (point != segment.Controls[0]) { return double.NaN; }
                }
                return 0;
            case SplineCurve2D spline:
                // Test the active authored polygon. This avoids integration near a zero-speed plateau.
                int degree = spline.Definition.Degree;
                Span<double> basis = stackalloc double[degree + 1];
                int first = spline.Definition.Basis(span.Minimum, 0, EvaluationSide.Right, basis);
                Point2D origin = spline.ControlPoints[spline.Definition.ControlIndex(first)];
                for (int j = 1; j <= degree; j++)
                {
                    if (spline.ControlPoints[spline.Definition.ControlIndex(first + j)] != origin) { return double.NaN; }
                }
                return 0;
            default:
                return double.NaN;
        }

        static double PositiveRate(double rate) => rate > 0
            ? CurveNumerics.Finite(rate) : throw new ArithmeticException("A positive arc speed underflows binary64.");
    }

    private static int LowerBound(double[] sorted, double value)
    {
        int low = 0;
        int high = sorted.Length - 1;
        while (low < high)
        {
            int midpoint = low + (high - low) / 2;
            if (sorted[midpoint] < value) { low = midpoint + 1; }
            else { high = midpoint; }
        }
        return low;
    }
}
