using System.Collections.Immutable;
using QuantumDynamix.Mathematics;

namespace PD.Geometry;

public enum FunctionKind
{
    Linear = 0, Quadratic = 1, Cubic = 2, Quartic = 3, Quintic = 4,
    Sine = 5, Cosine = 6, Plateau = 7,
    Exponential = 9, Circular = 10, Back = 11, Elastic = 12, Bounce = 13,
    CubicSmoothstep = 14, QuinticSmootherstep = 15, SmoothShoulder = 16,
    Constant = 17, Step = 18, RiseHoldFall = 19, CubicHermite = 20, QuinticHermite = 21,
    Polynomial = 22, Piecewise = 23, Composition = 24
}

public sealed record FunctionEndpoints(double Start, double End);

/// <summary>A declarative scalar function, including its final output scale, offset and argument direction.</summary>
public sealed record FunctionDefinition(FunctionKind Kind, ParameterInterval Domain, EasingDirection Direction,
    ImmutableArray<double> Parameters, ImmutableArray<FunctionDefinition> Children, double Scale, double Offset,
    bool Reverse, bool AllowDiscontinuities, ImmutableArray<CompositionContact> Contacts, FunctionEndpoints? Endpoints = null)
{
    public static FunctionDefinition Default(FunctionKind kind)
    {
        ImmutableArray<double> parameters = kind switch
        {
            FunctionKind.Plateau => [.25, .75, .5],
            FunctionKind.Exponential => [MathFunction.DefaultExponentialRate],
            FunctionKind.Back => [MathFunction.DefaultBackOvershoot],
            FunctionKind.Elastic => [MathFunction.DefaultExponentialRate, MathFunction.DefaultElasticPeriod],
            FunctionKind.RiseHoldFall => [.25, .75],
            FunctionKind.Constant => [0],
            FunctionKind.Step => [.5, 0, 1],
            FunctionKind.Polynomial => [0, 1],
            FunctionKind.CubicHermite => [0, 1, 0, 0],
            FunctionKind.QuinticHermite => [0, 1, 0, 0, 0, 0],
            _ => []
        };
        ImmutableArray<FunctionDefinition> children = kind switch
        {
            FunctionKind.Piecewise => [Default(FunctionKind.Linear)],
            FunctionKind.Composition => [Default(FunctionKind.Linear), Default(FunctionKind.Linear)],
            _ => []
        };
        return new(kind, new(0, 1), kind == FunctionKind.Elastic ? EasingDirection.Out : EasingDirection.In,
            parameters, children, 1, 0, false, false, []);
    }

    public MathFunction Create()
    {
        int remaining = 4096;
        return Create(1, ref remaining);
    }

    private MathFunction Create(int depth, ref int remaining)
    {
        if (depth > 32 || --remaining < 0)
        {
            throw new ArgumentException("The function definition exceeds the nesting or node limit.");
        }
        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Direction) || Parameters.IsDefault ||
            Children.IsDefault || Contacts.IsDefault || !double.IsFinite(Scale) || !double.IsFinite(Offset))
        {
            throw new ArgumentException("A function needs a supported kind, direction, initialized parameters and finite output transform.");
        }
        int parameterCount = Kind switch
        {
            FunctionKind.Constant or FunctionKind.Exponential or FunctionKind.Back => 1,
            FunctionKind.Elastic or FunctionKind.RiseHoldFall => 2,
            FunctionKind.Step or FunctionKind.Plateau => 3,
            FunctionKind.CubicHermite => 4,
            FunctionKind.QuinticHermite => 6,
            FunctionKind.Polynomial => Parameters.Length,
            _ => 0
        };
        if (Parameters.Length != parameterCount || Parameters.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentException("The function requires the specified number of finite parameters.");
        }
        if ((Kind == FunctionKind.Composition ? Children.Length != 2 :
            Kind == FunctionKind.Piecewise ? Children.IsEmpty : !Children.IsEmpty) ||
            Kind != FunctionKind.Composition && !Contacts.IsEmpty ||
            Kind != FunctionKind.Piecewise && AllowDiscontinuities)
        {
            throw new ArgumentException("Child functions or composition settings do not match the selected kind.");
        }

        var children = new MathFunction[Children.Length];
        for (int i = 0; i < children.Length; i++)
        {
            children[i] = (Children[i] ?? throw new ArgumentException("A child function is missing.")).Create(depth + 1, ref remaining);
        }
        double min = Domain.Minimum, max = Domain.Maximum;
        var direction = (MathEasingDirection)Direction;
        var p = Parameters;
        var function = Kind switch
        {
            FunctionKind.Plateau => MathFunction.Transition(MathEasingKind.Plateau, direction, p[0], p[1], p[2]),
            FunctionKind.Exponential => MathFunction.Exponential(p[0], direction),
            FunctionKind.Back => MathFunction.Back(p[0], direction),
            FunctionKind.Elastic => MathFunction.Elastic(p[0], p[1], direction),
            FunctionKind.RiseHoldFall => MathFunction.RiseHoldFall(p[0], p[1]),
            FunctionKind.Constant => MathFunction.Constant(min, max, p[0]),
            FunctionKind.Step => MathFunction.Step(min, max, p[0], p[1], p[2]),
            FunctionKind.Polynomial => MathFunction.Polynomial(min, max, p),
            FunctionKind.CubicHermite => MathFunction.CubicHermite(min, max, p[0], p[1], p[2], p[3]),
            FunctionKind.QuinticHermite => MathFunction.QuinticHermite(min, max, p[0], p[1], p[2], p[3], p[4], p[5]),
            FunctionKind.Piecewise => MathFunction.Piecewise(children, AllowDiscontinuities),
            FunctionKind.Composition => MathFunction.Compose(children[0], children[1], Contacts.IsEmpty ? null : Contacts),
            _ => MathFunction.Transition((MathEasingKind)Kind, direction)
        };
        if (Endpoints is { } endpoints)
        {
            if (function.Category != MathFunctionCategory.Transition)
            {
                throw new ArgumentException("Start and end values apply to a normalized transition.");
            }
            var scalar = new MathematicalScalarFunction(function);
            var segment = FunctionSegment.Transition(Domain, endpoints.Start, endpoints.End, scalar);
            function = new MathFunction(segment.Kernel, MathFunctionCategory.Transition);
        }
        return function.Minimum == min && function.Maximum == max && Scale == 1 && Offset == 0 && !Reverse
            ? function : function.Remap(min, max, Scale, Offset, Reverse);
    }
}

/// <summary>Exposes a shared mathematics function to the ProjectPD graph and timeline APIs.</summary>
public sealed class MathematicalScalarFunction(MathFunction function) : IScalarFunction
{
    public MathFunction Function { get; } = function ?? throw new ArgumentNullException(nameof(function));
    public ParameterInterval Domain => new(Function.Minimum, Function.Maximum);
    public IReadOnlyList<double> Breakpoints => Function.Breakpoints;
    public ScalarJet Evaluate(double coordinate, EvaluationSide side = EvaluationSide.Automatic) =>
        new(Function.Evaluate(coordinate, (MathEvaluationSide)side).Kernel);
}
