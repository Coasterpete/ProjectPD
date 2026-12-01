using QuantumDynamix.Mathematics;

namespace PD.Geometry;

public enum ScalarBoundary { Reject, Hold, Zero, Repeat }

public readonly record struct GraphKeyframe(double Coordinate, double Value, double? Slope = null);
public readonly record struct ContinuityDiagnostic(double Coordinate, ScalarJet Left, ScalarJet Right, int RequiredOrder, int MatchingOrder);

public sealed class PiecewiseScalarFunction : IScalarFunction
{
    internal KernelTimeline Kernel { get; }
    public ParameterInterval Domain { get; }
    public IReadOnlyList<double> Breakpoints => Kernel.Breakpoints;
    public IReadOnlyList<IScalarFunction> Segments { get; }
    public IReadOnlyList<GraphKeyframe> Keyframes { get; }
    public ScalarBoundary Boundary => (ScalarBoundary)Kernel.Boundary;
    public bool AllowsDiscontinuities => Kernel.AllowsDiscontinuities;

    public PiecewiseScalarFunction(ReadOnlySpan<IScalarFunction> segments, ScalarBoundary boundary = ScalarBoundary.Reject,
        bool allowDiscontinuities = false) : this(segments, [], boundary, allowDiscontinuities) { }

    private PiecewiseScalarFunction(ReadOnlySpan<IScalarFunction> segments, ReadOnlySpan<GraphKeyframe> keys,
        ScalarBoundary boundary, bool allowDiscontinuities)
    {
        IScalarFunction[] copy = segments.ToArray();
        foreach (IScalarFunction segment in copy)
        {
            ArgumentNullException.ThrowIfNull(segment);
            GraphNumerics.RequireBreakpoints(segment.Domain, segment.Breakpoints);
        }
        Kernel = new(copy.Select(GraphNumerics.Wrap), (KernelBoundary)boundary, allowDiscontinuities,
            continuityTolerance: 0, compareInternalBreakpoints: true);
        Segments = Array.AsReadOnly(copy);
        Keyframes = Array.AsReadOnly(keys.ToArray());
        Domain = new(Kernel.Minimum, Kernel.Maximum);
    }

    public static PiecewiseScalarFunction FromKeyframes(ReadOnlySpan<GraphKeyframe> keys, IScalarFunction? easing = null,
        ScalarBoundary boundary = ScalarBoundary.Reject)
    {
        GraphNumerics.ValidateKeys(keys);
        easing ??= new EasingFunction();
        IScalarFunction[] segments = new IScalarFunction[keys.Length - 1];
        for (int i = 0; i < segments.Length; i++)
        {
            GraphKeyframe a = keys[i];
            GraphKeyframe b = keys[i + 1];
            segments[i] = FunctionSegment.Transition(new(a.Coordinate, b.Coordinate), a.Value, b.Value, easing);
        }

        return new(segments, keys, boundary, allowDiscontinuities: false);
    }

    public static PiecewiseScalarFunction CubicHermite(ReadOnlySpan<GraphKeyframe> keys, ScalarBoundary boundary = ScalarBoundary.Reject)
    {
        GraphNumerics.ValidateKeys(keys, requireSlope: true);
        IScalarFunction[] segments = new IScalarFunction[keys.Length - 1];
        for (int i = 0; i < segments.Length; i++)
        {
            segments[i] = new HermiteSpan(keys[i], keys[i + 1]);
        }

        return new(segments, keys, boundary, allowDiscontinuities: false);
    }

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic) =>
        new(Kernel.Evaluate(coordinate, (KernelSide)side));

    public ScalarJet EvaluateFromOrigin(double coordinate, double origin, EvaluationSide side = EvaluationSide.Automatic)
    {
        GeometryValue.RequireFinite(coordinate, nameof(coordinate));
        GeometryValue.RequireFinite(origin, nameof(origin));
        return Evaluate(coordinate - origin, side);
    }

    public IReadOnlyList<ContinuityDiagnostic> DiagnoseContinuity(ReadOnlySpan<double> absoluteTolerances)
    {
        GraphNumerics.RequireTolerances(absoluteTolerances);
        List<ContinuityDiagnostic> diagnostics = new(Breakpoints.Count + 2);
        if (Boundary != ScalarBoundary.Reject)
        {
            diagnostics.Add(Compare(Domain.Minimum, absoluteTolerances));
        }
        foreach (double point in Breakpoints)
        {
            diagnostics.Add(Compare(point, absoluteTolerances));
        }
        if (Boundary != ScalarBoundary.Reject)
        {
            diagnostics.Add(Compare(Domain.Maximum, absoluteTolerances));
        }

        return diagnostics.AsReadOnly();

        ContinuityDiagnostic Compare(double coordinate, ReadOnlySpan<double> tolerances) => GraphNumerics.Compare(
            coordinate, Evaluate(coordinate, EvaluationSide.Left), Evaluate(coordinate, EvaluationSide.Right), tolerances);
    }

    internal static IScalarFunction Hermite(GraphKeyframe start, GraphKeyframe end)
    {
        GraphNumerics.ValidateKeys([start, end], requireSlope: true);
        return new HermiteSpan(start, end);
    }

    internal sealed class HermiteSpan(GraphKeyframe a, GraphKeyframe b) : IScalarFunction
    {
        internal GraphKeyframe Start => a;
        internal GraphKeyframe End => b;
        public ParameterInterval Domain { get; } = new(a.Coordinate, b.Coordinate);
        public IReadOnlyList<double> Breakpoints => Array.Empty<double>();

        public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic)
        {
            GraphNumerics.RequireEvaluation(Domain, coordinate, side);
            double width = Domain.Width;
            double t = coordinate == Domain.Maximum ? 1 : (coordinate - Domain.Minimum) / width;
            double delta = b.Value - a.Value;
            double s0 = a.Slope!.Value;
            double s1 = b.Slope!.Value;
            double value = t == 0 ? a.Value : t == 1 ? b.Value : a.Value + t * t * (3 - 2 * t) * delta
                + width * (t * (1 - t) * (1 - t) * s0 - t * t * (1 - t) * s1);
            double first = t == 0 ? s0 : t == 1 ? s1 : 6 * t * (1 - t) * (delta / width)
                + (1 - t) * (1 - 3 * t) * s0 + t * (3 * t - 2) * s1;
            double second = ((6 - 12 * t) * (delta / width) + (6 * t - 4) * s0 + (6 * t - 2) * s1) / width;
            double third = 6 * (-2 * (delta / width) + s0 + s1) / width / width;
            return new(CurveNumerics.Finite(value), CurveNumerics.Finite(first), CurveNumerics.Finite(second), CurveNumerics.Finite(third));
        }
    }
}

public sealed class ScalarRegion : IScalarFunction
{
    public ScalarRegion(IScalarFunction function, ParameterInterval domain)
    {
        ArgumentNullException.ThrowIfNull(function);
        domain.RequirePositive(nameof(domain));
        function.Domain.RequireArgument(domain.Minimum, nameof(domain));
        function.Domain.RequireArgument(domain.Maximum, nameof(domain));
        Function = function;
        Domain = domain;
        Breakpoints = Array.AsReadOnly(function.Breakpoints.Where(x => x > domain.Minimum && x < domain.Maximum).ToArray());
    }

    public IScalarFunction Function { get; }
    public ParameterInterval Domain { get; }
    public IReadOnlyList<double> Breakpoints { get; }

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic)
    {
        GraphNumerics.RequireEvaluation(Domain, coordinate, side);
        side = coordinate == Domain.Minimum ? EvaluationSide.Right :
            coordinate == Domain.Maximum ? EvaluationSide.Left : side;
        return Function.Evaluate(coordinate, side);
    }

    public ContinuityDiagnostic CompareJoin(ScalarRegion next, ReadOnlySpan<double> absoluteTolerances)
    {
        ArgumentNullException.ThrowIfNull(next);
        GraphNumerics.RequireTolerances(absoluteTolerances);
        double join = Domain.Maximum;
        if (next.Domain.Minimum != join)
        {
            throw new ArgumentException("The two regions must have an exactly shared boundary.", nameof(next));
        }

        return GraphNumerics.Compare(join, Evaluate(join, EvaluationSide.Left),
            next.Evaluate(join, EvaluationSide.Right), absoluteTolerances);
    }
}
