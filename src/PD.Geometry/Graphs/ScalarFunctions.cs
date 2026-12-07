using QuantumDynamix.Mathematics;

namespace PD.Geometry;

public interface IScalarFunction
{
    ParameterInterval Domain { get; }
    IReadOnlyList<double> Breakpoints { get; }
    ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic);
}

public readonly record struct ScalarJet
{
    internal KernelJet Kernel { get; }

    public ScalarJet(double value, double first = 0, double second = 0, double third = 0, int derivativeOrder = 3)
        : this(new KernelJet(value, first, second, third, derivativeOrder)) { }

    internal ScalarJet(KernelJet kernel) => Kernel = kernel;

    public double Value => Kernel.Value;
    public int DerivativeOrder => Kernel.DerivativeOrder;
    public double Derivative(int order) => Kernel.Derivative(order);
}

/// <summary>Delegates provide their own derivatives and sided limits. The caller owns the lifetime and state of the delegate.</summary>
public sealed class CustomScalarFunction : IScalarFunction
{
    internal KernelCustomFunction Kernel { get; }
    public ParameterInterval Domain { get; }
    public IReadOnlyList<double> Breakpoints => Kernel.Breakpoints;

    public CustomScalarFunction(ParameterInterval domain, Func<double, EvaluationSide, ScalarJet> evaluate,
        ReadOnlySpan<double> breakpoints = default)
    {
        domain.RequirePositive(nameof(domain));
        ArgumentNullException.ThrowIfNull(evaluate);
        Domain = domain;
        Kernel = new(domain.Minimum, domain.Maximum, (point, side) => evaluate(point, (EvaluationSide)side).Kernel, breakpoints.ToArray());
    }

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic) =>
        new(Kernel.Evaluate(coordinate, (KernelSide)side));
}

public enum EasingKind
{
    Linear = 0, Quadratic = 1, Cubic = 2, Quartic = 3, Quintic = 4, Sine = 5, Cosine = 6, Plateau = 7, Custom = 8,
    Exponential = 9, Circular = 10, Back = 11, Elastic = 12, Bounce = 13,
    CubicSmoothstep = 14, QuinticSmootherstep = 15, SmoothShoulder = 16
}
public enum EasingDirection { In, Out, InOut }

public sealed class EasingFunction : IScalarFunction
{
    internal KernelEasing Kernel { get; }
    public ParameterInterval Domain => CurveNumerics.UnitDomain;
    public IReadOnlyList<double> Breakpoints => Kernel.Breakpoints;
    public EasingKind Kind => (EasingKind)Kernel.Kind;
    public EasingDirection Direction => (EasingDirection)Kernel.Direction;
    public double HoldStart => Kernel.PlateauParameters.Start;
    public double HoldEnd => Kernel.PlateauParameters.End;
    public double HoldValue => Kernel.PlateauParameters.Value;

    public EasingFunction(EasingKind kind = EasingKind.Linear, EasingDirection direction = EasingDirection.In,
        double holdStart = 0.25, double holdEnd = 0.75, double holdValue = 0.5)
        : this(new KernelEasing((KernelEasingKind)kind, (KernelEasingDirection)direction, holdStart, holdEnd, holdValue)) { }

    private EasingFunction(KernelEasing kernel) => Kernel = kernel;

    public static EasingFunction Custom(Func<double, EvaluationSide, ScalarJet> evaluate,
        EasingDirection direction = EasingDirection.In, ReadOnlySpan<double> breakpoints = default)
    {
        ArgumentNullException.ThrowIfNull(evaluate);
        KernelEasing kernel = KernelEasing.Custom((point, side) => evaluate(point, (EvaluationSide)side).Kernel,
            (KernelEasingDirection)direction, breakpoints.ToArray());
        GraphNumerics.RequireBreakpoints(CurveNumerics.UnitDomain, kernel.Breakpoints);
        return new(kernel);
    }

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic) =>
        new(Kernel.Evaluate(coordinate, (KernelSide)side));
}

public sealed class RiseHoldFallEnvelope : IScalarFunction
{
    internal KernelEnvelope Kernel { get; }
    public ParameterInterval Domain => CurveNumerics.UnitDomain;
    public IReadOnlyList<double> Breakpoints => Kernel.Breakpoints;
    public double RiseEnd => Kernel.RiseEnd;
    public double FallStart => Kernel.FallStart;

    public RiseHoldFallEnvelope(double riseEnd = 0.25, double fallStart = 0.75) => Kernel = new(riseEnd, fallStart);

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic) =>
        new(Kernel.Evaluate(coordinate, (KernelSide)side));
}

/// <summary>Maps a normalized function into the specified coordinate and value ranges.</summary>
public sealed class FunctionSegment : IScalarFunction
{
    internal KernelSegment Kernel { get; }
    public ParameterInterval Domain { get; }
    public IReadOnlyList<double> Breakpoints => Kernel.Breakpoints;
    public IScalarFunction Function { get; }
    public double Scale => Kernel.Scale;
    public double Offset => Kernel.Offset;

    public FunctionSegment(ParameterInterval domain, IScalarFunction function, double scale = 1, double offset = 0)
        : this(domain, function, scale, offset, null) { }

    private FunctionSegment(ParameterInterval domain, IScalarFunction function, double scale, double offset, double? exactEnd)
    {
        ArgumentNullException.ThrowIfNull(function);
        GraphNumerics.RequireBreakpoints(function.Domain, function.Breakpoints);
        Domain = domain;
        Function = function;
        Kernel = new(domain.Minimum, domain.Maximum, GraphNumerics.Wrap(function), scale, offset, exactEnd);
        GraphNumerics.RequireBreakpoints(domain, Kernel.Breakpoints);
    }

    public static FunctionSegment Transition(ParameterInterval domain, double from, double to, IScalarFunction? easing = null)
    {
        GeometryValue.RequireFinite(from, nameof(from));
        GeometryValue.RequireFinite(to, nameof(to));
        easing ??= new EasingFunction();
        if (easing.Domain != CurveNumerics.UnitDomain || easing.Evaluate(0, EvaluationSide.Right).Value != 0 ||
            easing.Evaluate(1, EvaluationSide.Left).Value != 1)
        {
            throw new ArgumentException("A transition easing needs exact inward endpoint values of zero and one.", nameof(easing));
        }

        return new(domain, easing, to - from, from, to);
    }

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic) =>
        new(Kernel.Evaluate(coordinate, (KernelSide)side));
}

public sealed class ScalarSpline : IScalarFunction
{
    private readonly double[] _coefficients;

    public ScalarSpline(SplineDefinition definition, ReadOnlySpan<double> coefficients)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (coefficients.Length != definition.ControlPointCount)
        {
            throw new ArgumentException("Supply one coefficient per authored control.", nameof(coefficients));
        }
        foreach (double value in coefficients)
        {
            GeometryValue.RequireFinite(value, nameof(coefficients));
        }
        _coefficients = coefficients.ToArray();
        Definition = definition;
        Coefficients = Array.AsReadOnly(_coefficients);
    }

    public SplineDefinition Definition { get; }
    public IReadOnlyList<double> Coefficients { get; }
    public ParameterInterval Domain => Definition.Domain;
    public IReadOnlyList<double> Breakpoints => Definition.Breakpoints;

    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic)
    {
        GraphNumerics.RequireEvaluation(Domain, coordinate, side);
        int order = side == EvaluationSide.Automatic ? Math.Clamp(Definition.ContinuityAt(coordinate), 0, 3) : 3;
        Definition.SelectLimit(ref coordinate, ref side);

        int count = Definition.Degree + 1;
        Span<double> basis = stackalloc double[count * (order + 1)];
        int first = Definition.Basis(coordinate, order, side, basis);
        int anchor = 0;
        for (int i = 1; i < count; i++)
        {
            if (basis[i] > basis[anchor]) { anchor = i; }
        }
        double origin = _coefficients[Definition.ControlIndex(first + anchor)];
        Span<double> values = stackalloc double[4];
        values.Clear();
        values[0] = origin;
        for (int derivative = 0; derivative <= order; derivative++)
        {
            double value = 0;
            for (int j = 0; j < count; j++)
            {
                double coefficient = basis[derivative * count + j];
                if (coefficient != 0 && j != anchor)
                {
                    value += (_coefficients[Definition.ControlIndex(first + j)] - origin) * coefficient;
                }
            }
            values[derivative] = CurveNumerics.Finite(values[derivative] + value);
        }

        return new(values[0], values[1], values[2], values[3], order);
    }
}

internal static class GraphNumerics
{
    internal static IKernelFunction Wrap(IScalarFunction function) => function switch
    {
        CustomScalarFunction custom => custom.Kernel,
        EasingFunction easing => easing.Kernel,
        RiseHoldFallEnvelope envelope => envelope.Kernel,
        FunctionSegment segment => segment.Kernel,
        PiecewiseScalarFunction piecewise => piecewise.Kernel,
        MathematicalScalarFunction mathematical => mathematical.Function.Kernel,
        _ => new FunctionBridge(function)
    };

    internal static void RequireEvaluation(ParameterInterval domain, double coordinate, EvaluationSide side)
    {
        domain.RequireArgument(coordinate, nameof(coordinate));
        if (!Enum.IsDefined(side)) { throw new ArgumentOutOfRangeException(nameof(side)); }
    }

    internal static void RequireBreakpoints(ParameterInterval domain, IReadOnlyList<double> breakpoints)
    {
        double previous = domain.Minimum;
        foreach (double point in breakpoints)
        {
            if (!(point > previous && point < domain.Maximum))
            {
                throw new ArgumentException("Breakpoints must resolve to distinct, ordered positions inside the domain.", nameof(breakpoints));
            }
            previous = point;
        }
    }

    internal static void RequireTolerances(ReadOnlySpan<double> tolerances)
    {
        if (tolerances.Length is < 1 or > 4)
        {
            throw new ArgumentException("Supply one to four absolute tolerances starting at derivative order zero.", nameof(tolerances));
        }
        foreach (double tolerance in tolerances)
        {
            GeometryValue.RequireExtent(tolerance, nameof(tolerances));
        }
    }

    internal static ContinuityDiagnostic Compare(double coordinate, ScalarJet left, ScalarJet right, ReadOnlySpan<double> tolerances) =>
        new(coordinate, left, right, tolerances.Length - 1, ScalarCheck.Continuity(left.Kernel, right.Kernel, tolerances));

    internal static void ValidateKeys(ReadOnlySpan<GraphKeyframe> keys, bool requireSlope = false)
    {
        if (keys.Length < 2 || keys.Length > CurveNumerics.MaximumControls)
        {
            throw new ArgumentException("Supply at least two keyframes within the keyframe limit.", nameof(keys));
        }
        for (int index = 0; index < keys.Length; index++)
        {
            GraphKeyframe key = keys[index];
            GeometryValue.RequireFinite(key.Coordinate, nameof(keys));
            GeometryValue.RequireFinite(key.Value, nameof(keys));
            if (key.Slope is double slope)
            {
                GeometryValue.RequireFinite(slope, nameof(keys));
            }
            else if (requireSlope)
            {
                throw new ArgumentException("Cubic Hermite interpolation requires slopes at each keyframe.", nameof(keys));
            }
            if (index > 0 && !(key.Coordinate > keys[index - 1].Coordinate))
            {
                throw new ArgumentException("Keyframe coordinates must be strictly increasing.", nameof(keys));
            }
        }
    }

    private sealed class FunctionBridge(IScalarFunction function) : IKernelFunction
    {
        public double Minimum => function.Domain.Minimum;
        public double Maximum => function.Domain.Maximum;
        public IReadOnlyList<double> Breakpoints => function.Breakpoints;
        public KernelJet Evaluate(double argument, KernelSide side) =>
            function.Evaluate(argument, (EvaluationSide)side).Kernel;
    }
}
