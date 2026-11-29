namespace PD.Geometry;

public enum EvaluationSide { Automatic, Left, Right }

public readonly record struct ParameterInterval
{
    public ParameterInterval(double minimum, double maximum)
    {
        GeometryValue.RequireFinite(minimum, nameof(minimum));
        GeometryValue.RequireFinite(maximum, nameof(maximum));
        if (maximum < minimum || !double.IsFinite(maximum - minimum))
        {
            throw new ArgumentOutOfRangeException(nameof(maximum), "The interval must have a finite, nonnegative width.");
        }

        Minimum = minimum;
        Maximum = maximum;
    }

    public double Minimum { get; }
    public double Maximum { get; }
    internal double Width => Maximum - Minimum;

    internal void RequireArgument(double value, string name)
    {
        if (!double.IsFinite(value) || value < Minimum || value > Maximum)
        {
            throw new ArgumentOutOfRangeException(name, "The argument is outside the domain.");
        }
    }

    internal void RequirePositive(string name)
    {
        if (Width <= 0)
        {
            throw new ArgumentException("The domain must have positive width.", name);
        }
    }
}

public readonly record struct CurveJet2D
{
    private readonly Vector2D _first;
    private readonly Vector2D _second;
    private readonly Vector2D _third;

    internal CurveJet2D(Point2D position, int derivativeOrder, Vector2D first = default,
        Vector2D second = default, Vector2D third = default)
    {
        Position = position;
        DerivativeOrder = derivativeOrder;
        _first = first;
        _second = second;
        _third = third;
    }

    public Point2D Position { get; }
    public int DerivativeOrder { get; }

    public Vector2D Derivative(int order)
    {
        if (order is < 1 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(order));
        }
        if (order > DerivativeOrder)
        {
            throw new InvalidOperationException("The derivative is unavailable. At a knot or seam, request a sided limit.");
        }

        return order switch { 1 => _first, 2 => _second, _ => _third };
    }
}

/// <summary>A mathematical plane curve with an immutable definition and an explicit parameter domain.</summary>
public abstract class Curve2D
{
    internal Curve2D() { }

    public abstract ParameterInterval Domain { get; }
    public virtual IReadOnlyList<double> Breakpoints => Array.Empty<double>();
    public Point2D Start => Evaluate(Domain.Minimum, side: EvaluationSide.Right).Position;
    public Point2D End => Evaluate(Domain.Maximum, side: EvaluationSide.Left).Position;
    public virtual bool IsClosed => false;
    public virtual bool IsPeriodic => false;

    public CurveJet2D Evaluate(double parameter, int derivativeOrder = 0, EvaluationSide side = EvaluationSide.Automatic)
    {
        Domain.RequireArgument(parameter, nameof(parameter));
        if (derivativeOrder is < 0 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(derivativeOrder));
        }
        if (!Enum.IsDefined(side))
        {
            throw new ArgumentOutOfRangeException(nameof(side));
        }

        if (side == EvaluationSide.Automatic)
        {
            derivativeOrder = Math.Min(derivativeOrder, Math.Max(0, ContinuityCore(parameter)));
        }

        if (parameter == Domain.Minimum || parameter == Domain.Maximum)
        {
            if (IsPeriodic)
            {
                parameter = side == EvaluationSide.Left ? Domain.Maximum : Domain.Minimum;
            }
            side = parameter == Domain.Maximum ? EvaluationSide.Left : EvaluationSide.Right;
        }

        return EvaluateCore(parameter, derivativeOrder, side);
    }

    public int ContinuityAt(double parameter)
    {
        Domain.RequireArgument(parameter, nameof(parameter));
        return ContinuityCore(parameter);
    }

    public double WrapParameter(double parameter)
    {
        GeometryValue.RequireFinite(parameter, nameof(parameter));
        if (!IsPeriodic)
        {
            throw new InvalidOperationException("Wrapping requires a periodic curve.");
        }

        return CurveNumerics.Wrap(Domain, parameter);
    }

    public bool TryGetTangent(double parameter, out Vector2D tangent, EvaluationSide side = EvaluationSide.Automatic)
    {
        tangent = default;
        CurveJet2D jet = Evaluate(parameter, 1, side);
        if (jet.DerivativeOrder < 1 || jet.Derivative(1) == default)
        {
            return false;
        }

        tangent = CurveNumerics.Normalize(jet.Derivative(1));
        return true;
    }

    public bool TryGetSignedCurvature(double parameter, out double curvature, EvaluationSide side = EvaluationSide.Automatic)
    {
        curvature = 0;
        CurveJet2D jet = Evaluate(parameter, 2, side);
        if (jet.DerivativeOrder < 2 || jet.Derivative(1) == default)
        {
            return false;
        }

        Vector2D velocity = jet.Derivative(1);
        Vector2D acceleration = jet.Derivative(2);
        int exponent = Math.ILogB(Math.Max(Math.Abs(velocity.X), Math.Abs(velocity.Y)));
        Vector2D scaled = new(Math.ScaleB(velocity.X, -exponent), Math.ScaleB(velocity.Y, -exponent));
        double length = CurveNumerics.Length(scaled);
        // The numerator is exact for the supplied derivatives. Scaling speed first avoids overflow in |v| cubed.
        ExactBinary cross = (ExactBinary)velocity.X * acceleration.Y - (ExactBinary)velocity.Y * acceleration.X;
        curvature = CurveNumerics.Finite(cross.Scale(-3 * exponent).DivideToDouble(length * length * length));
        return true;
    }

    public CurveSlice2D Slice(ParameterInterval domain) => new(this, domain);

    public (CurveSlice2D Left, CurveSlice2D Right) Split(double parameter)
    {
        Domain.RequireArgument(parameter, nameof(parameter));
        if (parameter == Domain.Minimum || parameter == Domain.Maximum)
        {
            throw new ArgumentOutOfRangeException(nameof(parameter), "Split at an interior parameter.");
        }

        return (Slice(new(Domain.Minimum, parameter)), Slice(new(parameter, Domain.Maximum)));
    }

    internal abstract CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side);
    internal virtual int ContinuityCore(double parameter) => int.MaxValue;
}

public sealed class CurveSlice2D : Curve2D
{
    internal CurveSlice2D(Curve2D source, ParameterInterval domain)
    {
        domain.RequirePositive(nameof(domain));
        source.Domain.RequireArgument(domain.Minimum, nameof(domain));
        source.Domain.RequireArgument(domain.Maximum, nameof(domain));
        Source = source;
        Domain = domain;
        Breakpoints = Array.AsReadOnly(source.Breakpoints.Where(k => k > domain.Minimum && k < domain.Maximum).ToArray());
    }

    public Curve2D Source { get; }
    public override ParameterInterval Domain { get; }
    public override IReadOnlyList<double> Breakpoints { get; }
    public override bool IsClosed => Domain == Source.Domain && Source.IsClosed;
    public override bool IsPeriodic => Domain == Source.Domain && Source.IsPeriodic;

    internal override CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side) =>
        Source.Evaluate(parameter, order, side);

    internal override int ContinuityCore(double parameter) =>
        !IsPeriodic && (parameter == Domain.Minimum || parameter == Domain.Maximum)
            ? int.MaxValue : Source.ContinuityAt(parameter);
}

internal static class CurveNumerics
{
    internal static readonly ParameterInterval UnitDomain = new(0, 1);
    internal const int MaximumControls = 65536;

    internal static double Finite(double value) => double.IsFinite(value)
        ? value : throw new ArithmeticException("The curve calculation exceeds finite binary64 range.");

    internal static Point2D Point(double x, double y) => new(Finite(x), Finite(y));
    internal static Vector2D Vector(double x, double y) => new(Finite(x), Finite(y));

    internal static double Length(Vector2D value) => Finite(double.Hypot(value.X, value.Y));

    internal static Vector2D Normalize(Vector2D vector)
    {
        double scale = Math.Max(Math.Abs(vector.X), Math.Abs(vector.Y));
        double x = vector.X / scale;
        double y = vector.Y / scale;
        double length = double.Hypot(x, y);
        return new(x / length, y / length);
    }

    internal static double Wrap(ParameterInterval domain, double parameter)
    {
        double shifted = parameter - domain.Minimum;
        if (!double.IsFinite(shifted))
        {
            throw new ArgumentOutOfRangeException(nameof(parameter), "The offset from the start of the period is not finite.");
        }
        double remainder = shifted % domain.Width;
        if (remainder == 0)
        {
            return domain.Minimum;
        }
        double wrapped = domain.Minimum + (remainder < 0 ? remainder + domain.Width : remainder);
        return wrapped < domain.Maximum ? wrapped : Math.BitDecrement(domain.Maximum);
    }

    internal static CurveJet2D Line(Point2D start, Point2D end, double t, int order)
    {
        Point2D position = t == 0 ? start : t == 1 ? end : Point(
            double.Lerp(start.X, end.X, t), double.Lerp(start.Y, end.Y, t));
        return new(position, order, order > 0 ? Vector(end.X - start.X, end.Y - start.Y) : default);
    }
}
