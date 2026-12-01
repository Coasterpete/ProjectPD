using QuantumDynamix.Mathematics;

namespace PD.Geometry;

/// <summary>Evaluates an existing path verb on the normalized parameter interval.</summary>
public sealed class SegmentCurve2D : Curve2D
{
    private static readonly double[] LineKnots = [0, 0, 1, 1];
    private static readonly double[] QuadraticKnots = [0, 0, 0, 1, 1, 1];
    private static readonly double[] CubicKnots = [0, 0, 0, 0, 1, 1, 1, 1];
    private readonly Point2D[] _controls;
    private readonly double[] _knots;
    private readonly double[] _weights;
    private readonly Lazy<CertifiedSpan[]>? _arcSpans;

    public SegmentCurve2D(Point2D start, PathSegment2D segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        AuthoredStart = start;
        Segment = segment;
        (_controls, _knots) = segment switch
        {
            EllipticalArcSegment2D arc => (new[] { start, arc.End }, LineKnots),
            LinePathSegment2D line => (new[] { start, line.End }, LineKnots),
            QuadraticBezierSegment2D quad => (new[] { start, quad.Control, quad.End }, QuadraticKnots),
            CubicBezierSegment2D cubic => (new[] { start, cubic.Control1, cubic.Control2, cubic.End }, CubicKnots),
            RationalQuadraticBezierSegment2D conic => (new[] { start, conic.Control, conic.End }, QuadraticKnots),
            _ => throw new ArgumentException("Use the original curve for an advanced path segment.", nameof(segment))
        };
        if (segment is EllipticalArcSegment2D ellipse && start != ellipse.End)
        {
            _arcSpans = new(() => ellipse.Spans(start, start).ToArray());
        }
        _weights = segment is RationalQuadraticBezierSegment2D { Weight: not 1 } rational
            ? [1 / Math.Max(1, rational.Weight), rational.Weight / Math.Max(1, rational.Weight), 1 / Math.Max(1, rational.Weight)]
            : [];
    }

    public PathSegment2D Segment { get; }
    public Point2D AuthoredStart { get; }
    public override ParameterInterval Domain => CurveNumerics.UnitDomain;
    public override bool IsClosed => _controls[0] == _controls[^1];
    internal ReadOnlySpan<Point2D> Controls => _controls;
    private static readonly IReadOnlyList<double> ArcBreaks = Array.AsReadOnly(new[] { 0.25, 0.5, 0.75 });
    public override IReadOnlyList<double> Breakpoints => _arcSpans is null ? base.Breakpoints : ArcBreaks;

    internal override int ContinuityCore(double parameter) => _arcSpans is not null && ArcBreaks.Contains(parameter)
        ? 1 : int.MaxValue;

    internal override CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side)
    {
        if (_arcSpans is not null) { return EvaluateArc(parameter, order, side); }
        if (Segment is LinePathSegment2D or EllipticalArcSegment2D)
        {
            return CurveNumerics.Line(_controls[0], _controls[1], parameter, order);
        }
        if (order == 0 && (parameter == 0 || parameter == 1))
        {
            return new(parameter == 0 ? _controls[0] : _controls[^1], 0);
        }

        Span<double> basis = stackalloc double[_controls.Length * (order + 1)];
        SplineBasis.Evaluate(_knots, _weights, _controls.Length - 1, parameter, false, order, basis);
        CurveJet2D jet = SplineCurve2D.EvaluateControls(_controls, basis, order);
        if (parameter == 0 || parameter == 1)
        {
            return new(parameter == 0 ? _controls[0] : _controls[^1], order,
                order >= 1 ? jet.Derivative(1) : default, order >= 2 ? jet.Derivative(2) : default,
                order >= 3 ? jet.Derivative(3) : default);
        }
        return jet;
    }
    private CurveJet2D EvaluateArc(double parameter, int order, EvaluationSide side)
    {
        double global = parameter * 4;
        int piece = Math.Min(3, (int)global);
        if (side == EvaluationSide.Left && global == piece && piece > 0) { piece--; }
        CertifiedSpan span = _arcSpans!.Value[piece];
        Span<Point2D> controls = stackalloc Point2D[3];
        for (int i = 0; i < controls.Length; i++) { controls[i] = span.Control(i).Representative; }
        Span<double> weights = stackalloc double[3] { 1, span.NativeConicWeight(), 1 };
        Span<double> basis = stackalloc double[3 * (order + 1)];
        SplineBasis.Evaluate(QuadraticKnots, weights, 2, global - piece, false, order, basis);
        CurveJet2D jet = SplineCurve2D.EvaluateControls(controls, basis, order);
        Point2D position = parameter == 0 ? _controls[0] :
            parameter == 1 ? _controls[^1] : _controls[0] + new Vector2D(jet.Position.X, jet.Position.Y);
        return new(position, order, order >= 1 ? jet.Derivative(1) * 4 : default,
            order >= 2 ? jet.Derivative(2) * 16 : default, order >= 3 ? jet.Derivative(3) * 64 : default);
    }
}

public sealed class PolylineCurve2D : Curve2D
{
    private readonly Point2D[] _points;
    internal int SegmentCount => _points.Length - (IsClosed ? 0 : 1);

    public PolylineCurve2D(ReadOnlySpan<Point2D> points, bool isClosed = false)
    {
        if (points.Length < 2 || points.Length > CurveNumerics.MaximumControls)
        {
            throw new ArgumentException("A polyline requires at least two points within the control limit.", nameof(points));
        }

        _points = points.ToArray();
        IsClosed = isClosed;
        Points = Array.AsReadOnly(_points);
        Domain = new(0, SegmentCount);
        Breakpoints = Array.AsReadOnly(Enumerable.Range(1, SegmentCount - 1).Select(i => (double)i).ToArray());
    }

    public IReadOnlyList<Point2D> Points { get; }
    public override ParameterInterval Domain { get; }
    public override IReadOnlyList<double> Breakpoints { get; }
    public override bool IsClosed { get; }
    internal Point2D PointAt(int index) => index == _points.Length ? _points[0] : _points[index];

    internal override int ContinuityCore(double parameter) =>
        parameter == Math.Truncate(parameter) && parameter > 0 && parameter < Domain.Maximum ? 0 : int.MaxValue;

    internal override CurveJet2D EvaluateCore(double parameter, int order, EvaluationSide side)
    {
        int index = (int)parameter;
        if (index == SegmentCount || (side == EvaluationSide.Left && parameter == index && index > 0))
        {
            index--;
        }

        return CurveNumerics.Line(PointAt(index), PointAt(index + 1), parameter - index, order);
    }
}

public sealed class CurvePathSegment2D : PathSegment2D
{
    public CurvePathSegment2D(Curve2D curve)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (curve.Breakpoints.Any(parameter => curve.ContinuityAt(parameter) < 0))
        {
            throw new ArgumentException("Split possible position jumps into separate contours.", nameof(curve));
        }

        Curve = curve;
        Start = curve.Start;
        End = curve.End;
    }

    public Curve2D Curve { get; }
    public Point2D Start { get; }
    public override Point2D End { get; }
}
