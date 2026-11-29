namespace PD.Geometry;

public enum CatmullRomParameterization { Uniform, Centripetal, Chordal }
public enum CatmullRomBoundary { OpenSecant, ClosedPeriodic }

/// <summary>A cubic interpolant through the authored points, using secant or periodic boundary conditions.</summary>
public sealed class CatmullRomCurve2D : Curve2D
{
    private readonly Point2D[] _points;
    private readonly double[] _parameters;
    internal int SegmentCount => _parameters.Length - 1;

    public CatmullRomCurve2D(ReadOnlySpan<Point2D> points,
        CatmullRomParameterization parameterization = CatmullRomParameterization.Centripetal,
        CatmullRomBoundary boundary = CatmullRomBoundary.OpenSecant)
    {
        if (!Enum.IsDefined(parameterization))
        {
            throw new ArgumentOutOfRangeException(nameof(parameterization));
        }
        if (!Enum.IsDefined(boundary))
        {
            throw new ArgumentOutOfRangeException(nameof(boundary));
        }
        Parameterization = parameterization;
        Boundary = boundary;
        if (points.Length < (IsClosed ? 3 : 2) || points.Length > CurveNumerics.MaximumControls)
        {
            throw new ArgumentException("Supply enough interpolation points within the control limit.", nameof(points));
        }

        _points = points.ToArray();
        _parameters = new double[_points.Length + (IsClosed ? 1 : 0)];
        for (int i = 1; i < _parameters.Length; i++)
        {
            double step = 1;
            if (parameterization != CatmullRomParameterization.Uniform)
            {
                double chord = CurveNumerics.Length(Delta(PointAt(i - 1), PointAt(i)));
                step = parameterization == CatmullRomParameterization.Centripetal ? Math.Sqrt(chord) : chord;
            }
            _parameters[i] = _parameters[i - 1] + step;
            if (!double.IsFinite(_parameters[i]) || !(_parameters[i] > _parameters[i - 1]))
            {
                throw new ArgumentException("The interpolation points do not resolve a positive parameter span.", nameof(points));
            }
        }

        Parameters = Array.AsReadOnly(_parameters);
        Points = Array.AsReadOnly(_points);
        Breakpoints = Array.AsReadOnly(_parameters[1..^1]);
    }

    public IReadOnlyList<Point2D> Points { get; }
    public IReadOnlyList<double> Parameters { get; }
    public CatmullRomParameterization Parameterization { get; }
    public CatmullRomBoundary Boundary { get; }
    public override bool IsClosed => Boundary == CatmullRomBoundary.ClosedPeriodic;
    public override bool IsPeriodic => IsClosed;
    public override ParameterInterval Domain => new(0, _parameters[^1]);
    public override IReadOnlyList<double> Breakpoints { get; }

    internal Point2D PointAt(int index) => _points[index == _points.Length ? 0 : index];
    internal int PreviousSegment(int index) => index == 0 ? SegmentCount - 1 : index - 1;
    internal int NextSegment(int index) => index == SegmentCount ? 0 : index;

    internal bool IsConstantSpan(double parameter)
    {
        int index = Array.BinarySearch(_parameters, parameter);
        int segment = index < 0 ? ~index - 1 : index;
        Point2D point = PointAt(segment);
        return PointAt(segment + 1) == point &&
            ((!IsClosed && segment == 0) || PointAt(PreviousSegment(segment)) == point) &&
            ((!IsClosed && segment == SegmentCount - 1) || PointAt(NextSegment(segment + 1) + 1) == point);
    }

    internal override int ContinuityCore(double parameter)
    {
        int index = Array.BinarySearch(_parameters, parameter);
        return index < 0 || (!IsPeriodic && (index == 0 || index == SegmentCount)) ? int.MaxValue : 1;
    }

    internal override CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side)
    {
        int found = Array.BinarySearch(_parameters, parameter);
        if (found >= 0 && order == 0)
        {
            return new(PointAt(found), 0);
        }
        int segment = found < 0 ? ~found - 1 : found;
        if (found == SegmentCount || (found > 0 && side == EvaluationSide.Left))
        {
            segment--;
        }

        double span = Width(segment);
        double t = parameter == _parameters[segment + 1] ? 1 : (parameter - _parameters[segment]) / span;
        Point2D origin = PointAt(segment);
        Vector2D delta = Delta(origin, PointAt(segment + 1));
        Vector2D a = Tangent(segment);
        Vector2D b = Tangent(segment + 1);
        double t2 = t * t;
        double phase = t2 * (3 - 2 * t);
        double firstBasis = span * (t * (1 - t) * (1 - t));
        double secondBasis = span * (-t2 * (1 - t));
        Point2D position = found >= 0 ? PointAt(found) : CurveNumerics.Point(
            origin.X + phase * delta.X + firstBasis * a.X + secondBasis * b.X,
            origin.Y + phase * delta.Y + firstBasis * a.Y + secondBasis * b.Y);
        Vector2D first = default;
        Vector2D second = default;
        Vector2D third = default;
        if (order >= 1)
        {
            first = found >= 0 ? Tangent(found) : Combine(6 * t * (1 - t) / span, (1 - t) * (1 - 3 * t), t * (3 * t - 2));
        }
        if (order >= 2)
        {
            second = Combine((6 - 12 * t) / span / span, (6 * t - 4) / span, (6 * t - 2) / span);
        }
        if (order >= 3)
        {
            third = Combine(-12 / span / span / span, 6 / span / span, 6 / span / span);
        }
        return new(position, order, first, second, third);

        Vector2D Combine(double d, double u, double v) => CurveNumerics.Vector(
            d * delta.X + u * a.X + v * b.X, d * delta.Y + u * a.Y + v * b.Y);
    }

    private Vector2D Tangent(int index)
    {
        if (!IsClosed && index == 0)
        {
            return Secant(0);
        }
        if (!IsClosed && index == SegmentCount)
        {
            return Secant(SegmentCount - 1);
        }
        int left = PreviousSegment(index);
        int right = NextSegment(index);
        double a = Width(left);
        double b = Width(right);
        // Normalize the span-width ratios without overflowing a+b.
        double scale = Math.Max(a, b);
        double denominator = a / scale + b / scale;
        return Secant(left) * (b / scale / denominator) + Secant(right) * (a / scale / denominator);
    }

    private double Width(int segment) => _parameters[segment + 1] - _parameters[segment];

    private Vector2D Secant(int segment)
    {
        Vector2D delta = Delta(PointAt(segment), PointAt(segment + 1));
        double span = Width(segment);
        return CurveNumerics.Vector(delta.X / span, delta.Y / span);
    }

    private static Vector2D Delta(Point2D a, Point2D b) => CurveNumerics.Vector(b.X - a.X, b.Y - a.Y);
}
