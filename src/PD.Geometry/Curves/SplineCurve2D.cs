using QuantumDynamix.Mathematics;

namespace PD.Geometry;

/// <summary>Authored degree, knots, and optional positive weights for a scalar or planar spline.</summary>
public sealed class SplineDefinition
{
    internal const int MaximumDegree = 16;
    private readonly double[] _knots;
    private readonly double[] _weights;
    private readonly double[] _scaledWeights;
    private readonly double[] _breakpoints;

    public SplineDefinition(int degree, ReadOnlySpan<double> knots, ReadOnlySpan<double> weights = default)
        : this(degree, knots, weights, false) { }

    private SplineDefinition(int degree, ReadOnlySpan<double> knots, ReadOnlySpan<double> weights, bool periodic)
    {
        ValidateDegree(degree);
        int count = knots.Length - degree - 1;
        ControlPointCount = periodic ? count - degree : count;
        if (ControlPointCount <= degree || ControlPointCount > CurveNumerics.MaximumControls)
        {
            throw new ArgumentException("The knot vector must describe more controls than the degree, within the control limit.", nameof(knots));
        }

        _knots = knots.ToArray();
        Degree = degree;
        IsPeriodic = periodic;
        for (int index = 0; index < _knots.Length; index++)
        {
            double knot = _knots[index];
            GeometryValue.RequireFinite(knot, nameof(knots));
            if ((index > 0 && knot < _knots[index - 1]) ||
                (index > degree && knot == _knots[index - degree - 1]))
            {
                throw new ArgumentException("Knots must be nondecreasing with multiplicity no greater than degree plus one.", nameof(knots));
            }
        }

        if (!double.IsFinite(_knots[^1] - _knots[0]))
        {
            throw new ArgumentException("The full knot range must be finite.", nameof(knots));
        }

        Domain = new(_knots[degree], _knots[count]);
        Domain.RequirePositive(nameof(knots));
        _breakpoints = _knots.Where(knot => knot > Domain.Minimum && knot < Domain.Maximum).Distinct().ToArray();
        _weights = weights.ToArray();
        if (_weights.Length != 0 && _weights.Length != ControlPointCount)
        {
            throw new ArgumentException("Supply one weight per authored control.", nameof(weights));
        }

        double maximum = 0;
        foreach (double weight in _weights)
        {
            if (!(weight > 0) || !double.IsFinite(weight))
            {
                throw new ArgumentException("Spline weights must be finite and positive.", nameof(weights));
            }
            maximum = Math.Max(maximum, weight);
        }

        _scaledWeights = weights.IsEmpty ? [] : new double[count];
        for (int index = 0; index < _scaledWeights.Length; index++)
        {
            _scaledWeights[index] = _weights[ControlIndex(index)] / maximum;
            if (_scaledWeights[index] == 0)
            {
                throw new ArgumentException("A normalized weight underflows binary64.", nameof(weights));
            }
        }

        Knots = Array.AsReadOnly(_knots);
        Weights = Array.AsReadOnly(_weights);
        Breakpoints = Array.AsReadOnly(_breakpoints);
    }

    public int Degree { get; }
    public int ControlPointCount { get; }
    public ParameterInterval Domain { get; }
    public bool IsPeriodic { get; }
    public IReadOnlyList<double> Knots { get; }
    public IReadOnlyList<double> Weights { get; }
    public IReadOnlyList<double> Breakpoints { get; }

    public static SplineDefinition Clamped(int controlPointCount, int degree, ReadOnlySpan<double> weights = default)
    {
        ValidateCount(controlPointCount, degree);
        double[] knots = new double[controlPointCount + degree + 1];
        for (int index = degree + 1; index < knots.Length; index++)
        {
            knots[index] = index >= controlPointCount ? 1 : (double)(index - degree) / (controlPointCount - degree);
        }

        return new(degree, knots, weights);
    }

    public static SplineDefinition UniformPeriodic(int uniqueControlPointCount, int degree, ReadOnlySpan<double> weights = default)
    {
        ValidateCount(uniqueControlPointCount, degree);
        double[] knots = new double[uniqueControlPointCount + 2 * degree + 1];
        for (int index = 0; index < knots.Length; index++)
        {
            knots[index] = index - degree;
        }

        return new(degree, knots, weights, true);
    }

    public int ContinuityAt(double parameter)
    {
        Domain.RequireArgument(parameter, nameof(parameter));
        if (parameter == Domain.Minimum || parameter == Domain.Maximum)
        {
            return IsPeriodic ? Degree - 1 : int.MaxValue;
        }

        int index = Array.BinarySearch(_knots, parameter);
        if (index < 0)
        {
            return int.MaxValue;
        }
        int first = index;
        int last = index;
        while (_knots[first - 1] == parameter) { first--; }
        while (_knots[last + 1] == parameter) { last++; }
        return Degree - (last - first + 1);
    }

    public double WrapParameter(double parameter)
    {
        GeometryValue.RequireFinite(parameter, nameof(parameter));
        if (!IsPeriodic)
        {
            throw new InvalidOperationException("Wrapping requires a periodic spline.");
        }
        return CurveNumerics.Wrap(Domain, parameter);
    }

    internal int ControlIndex(int expandedIndex) =>
        expandedIndex >= ControlPointCount ? expandedIndex - ControlPointCount : expandedIndex;
    internal double Weight(int expandedIndex) => _weights.Length == 0 ? 1 : _weights[ControlIndex(expandedIndex)];

    internal int Basis(double parameter, int order, EvaluationSide side, Span<double> destination) =>
        SplineBasis.Evaluate(_knots, _scaledWeights, Degree, parameter, side == EvaluationSide.Left, order, destination);

    internal void SelectLimit(ref double parameter, ref EvaluationSide side)
    {
        if (parameter != Domain.Minimum && parameter != Domain.Maximum)
        {
            return;
        }
        if (IsPeriodic)
        {
            parameter = side == EvaluationSide.Left ? Domain.Maximum : Domain.Minimum;
        }
        side = parameter == Domain.Maximum ? EvaluationSide.Left : EvaluationSide.Right;
    }

    private static void ValidateDegree(int degree)
    {
        if (degree is < 1 or > MaximumDegree)
        {
            throw new ArgumentOutOfRangeException(nameof(degree), "Supported spline degrees are 1 through 16.");
        }
    }

    private static void ValidateCount(int count, int degree)
    {
        ValidateDegree(degree);
        if (count <= degree || count > CurveNumerics.MaximumControls)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }
    }
}

public sealed class SplineCurve2D : Curve2D
{
    private readonly Point2D[] _controls;

    public SplineCurve2D(SplineDefinition definition, ReadOnlySpan<Point2D> controlPoints, bool isClosed = false)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (controlPoints.Length != definition.ControlPointCount)
        {
            throw new ArgumentException("The control count must match the spline definition.", nameof(controlPoints));
        }

        _controls = controlPoints.ToArray();
        Definition = definition;
        ControlPoints = Array.AsReadOnly(_controls);
        if (isClosed && !definition.IsPeriodic && !HasMatchingClampedEndpoints())
        {
            throw new ArgumentException("Explicit closure requires clamped endpoints with identical authored endpoint controls.", nameof(isClosed));
        }

        IsClosed = definition.IsPeriodic || isClosed;
    }

    public SplineDefinition Definition { get; }
    public IReadOnlyList<Point2D> ControlPoints { get; }
    public override ParameterInterval Domain => Definition.Domain;
    public override IReadOnlyList<double> Breakpoints => Definition.Breakpoints;
    public override bool IsPeriodic => Definition.IsPeriodic;
    public override bool IsClosed { get; }

    internal override int ContinuityCore(double parameter) => Definition.ContinuityAt(parameter);

    internal override CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side)
    {
        Span<Point2D> active = stackalloc Point2D[Definition.Degree + 1];
        Span<double> basis = stackalloc double[active.Length * (order + 1)];
        int first = Definition.Basis(parameter, order, side, basis);
        for (int j = 0; j < active.Length; j++)
        {
            active[j] = _controls[Definition.ControlIndex(first + j)];
        }

        return EvaluateControls(active, basis, order);
    }

    internal static CurveJet2D EvaluateControls(ReadOnlySpan<Point2D> controls, ReadOnlySpan<double> basis, int order)
    {
        int anchor = 0;
        for (int index = 1; index < controls.Length; index++)
        {
            if (basis[index] > basis[anchor]) { anchor = index; }
        }
        Point2D origin = controls[anchor];
        Span<double> x = stackalloc double[4];
        Span<double> y = stackalloc double[4];
        x.Clear();
        y.Clear();
        x[0] = origin.X;
        y[0] = origin.Y;
        for (int derivative = 0; derivative <= order; derivative++)
        {
            double dx = 0;
            double dy = 0;
            for (int j = 0; j < controls.Length; j++)
            {
                double coefficient = basis[derivative * controls.Length + j];
                if (j != anchor && coefficient != 0)
                {
                    dx += (controls[j].X - origin.X) * coefficient;
                    dy += (controls[j].Y - origin.Y) * coefficient;
                }
            }
            x[derivative] += dx;
            y[derivative] += dy;
        }
        return new(CurveNumerics.Point(x[0], y[0]), order,
            CurveNumerics.Vector(x[1], y[1]), CurveNumerics.Vector(x[2], y[2]), CurveNumerics.Vector(x[3], y[3]));
    }

    private bool HasMatchingClampedEndpoints() =>
        Definition.Knots[0] == Domain.Minimum && Definition.Knots[^1] == Domain.Maximum && _controls[0] == _controls[^1];
}
