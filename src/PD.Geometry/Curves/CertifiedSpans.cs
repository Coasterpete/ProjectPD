using QuantumDynamix.Mathematics;

namespace PD.Geometry;

// All coordinates here are relative to the caller's origin. Each interval encloses
// the exact value for the authored binary64 input, including intermediate rounding.
internal readonly record struct SpanPoint(Interval X, Interval Y)
{
    internal double MinX => X.Low;
    internal double MaxX => X.High;
    internal double MinY => Y.Low;
    internal double MaxY => Y.High;
    internal bool IsPoint => X.Low == X.High && Y.Low == Y.High;
    internal bool IsFinite => X.IsFinite && Y.IsFinite;
    internal Point2D Representative => CurveNumerics.Point(Mid(X), Mid(Y));

    internal static SpanPoint Relative(Point2D point, Point2D origin) => new(
        Enclose((ExactBinary)point.X - origin.X), Enclose((ExactBinary)point.Y - origin.Y));

    internal static Interval Enclose(ExactBinary exact)
    {
        double rounded = CurveNumerics.Finite(exact.ToDouble());
        return new(exact < rounded ? Math.BitDecrement(rounded) : rounded,
            exact > rounded ? Math.BitIncrement(rounded) : rounded);
    }

    internal SpanPoint MapVector(Affine2D map) => new(
        X * Interval.Point(map.M11) + Y * Interval.Point(map.M12),
        X * Interval.Point(map.M21) + Y * Interval.Point(map.M22));

    public static SpanPoint operator +(SpanPoint a, SpanPoint b) => new(a.X + b.X, a.Y + b.Y);
    public static SpanPoint operator -(SpanPoint a, SpanPoint b) => new(a.X - b.X, a.Y - b.Y);
    public static SpanPoint operator *(SpanPoint point, Interval scale) => new(point.X * scale, point.Y * scale);
    internal SpanPoint Divide(Interval denominator) => new(X.DividePositive(denominator), Y.DividePositive(denominator));

    private static double Mid(Interval value)
    {
        if (!value.IsFinite) { throw new ArithmeticException("A curve control could not be enclosed in binary64."); }
        return value.Low == value.High ? value.Low : value.Low / 2 + value.High / 2;
    }
}

internal static class IntervalInput
{
    internal static Interval AsInterval(this double value) => Interval.Point(value);

    internal static Interval Difference(double a, double b) => SpanPoint.Enclose((ExactBinary)a - b);

    internal static Interval Ratio(double low, double high, double argument)
    {
        if (argument == low) { return Interval.Point(0); }
        if (argument == high) { return Interval.One; }
        Interval ratio = Difference(argument, low).DividePositive(Difference(high, low));
        if (!ratio.IsFinite) { throw new ArithmeticException("A knot ratio could not be bounded."); }
        return ratio.Unit();
    }
}

internal readonly record struct HomogeneousPoint(SpanPoint Numerator, Interval Weight)
{
    internal SpanPoint Cartesian => Numerator.Divide(Weight);
    internal static HomogeneousPoint Lerp(HomogeneousPoint a, HomogeneousPoint b, Interval t)
    {
        if (a == b || t == Interval.Point(0)) { return a; }
        if (t == Interval.One) { return b; }
        Interval complement = (Interval.One - t).Unit();
        Interval weight = a.Weight == b.Weight ? a.Weight : a.Weight * complement + b.Weight * t;
        return new(a.Numerator * complement + b.Numerator * t, weight);
    }
}

internal readonly record struct SpanBounds(double Left, double Top, double Right, double Bottom)
{
    internal bool IsFinite => double.IsFinite(Left) && double.IsFinite(Top) && double.IsFinite(Right) && double.IsFinite(Bottom);
    internal bool Excludes(SpanBounds other) => Right < other.Left || Left > other.Right || Bottom < other.Top || Top > other.Bottom;
    internal SpanBounds Union(SpanBounds other) => new(Math.Min(Left, other.Left), Math.Min(Top, other.Top),
        Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    internal static SpanBounds At(SpanPoint point) => new(point.MinX, point.MinY, point.MaxX, point.MaxY);
}

internal sealed class CertifiedSpan
{
    private static readonly (Interval Forward, Interval Reverse)[][] ChordRatios = CreateChordRatios();
    private readonly HomogeneousPoint[] _controls;
    private readonly Func<ParameterInterval, CertifiedSpan>? _angularBuilder;

    internal CertifiedSpan(ParameterInterval domain, HomogeneousPoint[] controls, bool constant,
        Func<ParameterInterval, CertifiedSpan>? angularBuilder = null)
    {
        Domain = domain;
        _controls = controls;
        IsConstant = constant;
        _angularBuilder = angularBuilder;
    }

    internal ParameterInterval Domain { get; }
    internal int Degree => _controls.Length - 1;
    internal bool IsConstant { get; }
    internal bool IsPolynomial => _controls.All(point => point.Weight == Interval.One);
    internal SpanPoint Start => Control(0);
    internal SpanPoint End => Control(Degree);
    internal SpanPoint Control(int index) => _controls[index].Cartesian;

    internal SpanBounds GetBounds(Affine2D map)
    {
        SpanBounds bounds = SpanBounds.At(Start.MapVector(map));
        for (int i = 1; i <= Degree; i++)
        {
            bounds = bounds.Union(SpanBounds.At(Control(i).MapVector(map)));
        }
        if (!bounds.IsFinite) { throw new ArithmeticException("A control hull exceeds finite binary64 range."); }
        return bounds;
    }

    internal (CertifiedSpan Left, CertifiedSpan Right) Bisect()
    {
        double midpoint = Domain.Minimum + Domain.Width / 2;
        if (!(midpoint > Domain.Minimum && midpoint < Domain.Maximum))
        {
            throw new ArithmeticException("No representable subdivision parameter remains.");
        }
        return Split(midpoint);
    }

    internal CertifiedSpan Trim(ParameterInterval domain)
    {
        CertifiedSpan result = this;
        if (domain.Maximum != Domain.Maximum) { result = result.Split(domain.Maximum).Left; }
        if (domain.Minimum != Domain.Minimum) { result = result.Split(domain.Minimum).Right; }
        return result;
    }

    private (CertifiedSpan Left, CertifiedSpan Right) Split(double parameter)
    {
        ParameterInterval leftDomain = new(Domain.Minimum, parameter);
        ParameterInterval rightDomain = new(parameter, Domain.Maximum);
        if (_angularBuilder is not null)
        {
            return (_angularBuilder(leftDomain), _angularBuilder(rightDomain));
        }
        Interval t = IntervalInput.Ratio(Domain.Minimum, Domain.Maximum, parameter);
        Span<HomogeneousPoint> scratch = stackalloc HomogeneousPoint[_controls.Length];
        _controls.AsSpan().CopyTo(scratch);
        HomogeneousPoint[] left = new HomogeneousPoint[_controls.Length];
        HomogeneousPoint[] right = new HomogeneousPoint[_controls.Length];
        left[0] = scratch[0];
        right[^1] = scratch[^1];
        for (int width = Degree; width > 0; width--)
        {
            for (int j = 0; j < width; j++) { scratch[j] = HomogeneousPoint.Lerp(scratch[j], scratch[j + 1], t); }
            left[Degree - width + 1] = scratch[0];
            right[width - 1] = scratch[width - 1];
        }
        return (new(leftDomain, left, IsConstant), new(rightDomain, right, IsConstant));
    }

    // A superlevel bound uses the convex hull of the Bernstein coefficients of
    // N-WQ, divided by the minimum Bernstein weight. The L1 norm bounds L2.
    internal double ChordError()
    {
        SpanPoint start = Start;
        SpanPoint end = End;
        var ratios = ChordRatios[Degree];
        double upper = 0;
        double denominator = double.PositiveInfinity;
        for (int i = 0; i <= Degree; i++)
        {
            denominator = Math.Min(denominator, _controls[i].Weight.Low);
        }
        for (int i = 1; i <= Degree; i++)
        {
            (Interval t, Interval reverse) = ratios[i - 1];
            SpanPoint l = _controls[i - 1].Numerator - end * _controls[i - 1].Weight;
            SpanPoint r = _controls[i].Numerator - start * _controls[i].Weight;
            SpanPoint delta = l * t + r * reverse;
            upper = Math.Max(upper, (delta.X.AbsoluteMaximum.AsInterval() + delta.Y.AbsoluteMaximum.AsInterval()).High);
        }
        return CurveNumerics.Finite(upper.AsInterval().DividePositive(denominator.AsInterval()).High);
    }

    private static (Interval, Interval)[][] CreateChordRatios()
    {
        var result = new (Interval, Interval)[SplineDefinition.MaximumDegree + 1][];
        for (int degree = 0; degree < result.Length; degree++)
        {
            var ratios = new (Interval, Interval)[degree];
            for (int i = 1; i <= degree; i++)
            {
                Interval ratio = IntervalInput.Ratio(0, degree + 1, i);
                ratios[i - 1] = (ratio, (Interval.One - ratio).Unit());
            }
            result[degree] = ratios;
        }
        return result;
    }

    internal double NativeConicWeight()
    {
        Interval weight = ConicWeightInterval();
        return CurveNumerics.Finite(weight.Low / 2 + weight.High / 2);
    }

    internal double ConicWeightError(double value)
    {
        Interval weight = ConicWeightInterval();
        return weight == value.AsInterval() ? 0 : (weight - value.AsInterval()).AbsoluteMaximum;
    }

    private Interval ConicWeightInterval()
    {
        if (Degree != 2) { throw new InvalidOperationException("A native conic requires degree two."); }
        Interval first = _controls[0].Weight;
        Interval last = _controls[2].Weight;
        Interval normalizer = first == last && first.Low == first.High ? first : (first * last).SquareRoot();
        return _controls[1].Weight.DividePositive(normalizer);
    }

    // Positive weights make a strictly increasing sequence of projected Cartesian
    // controls sufficient for a strictly increasing projection of the rational curve.
    internal bool Increases(Vector2D direction)
    {
        Interval dx = direction.X.AsInterval();
        Interval dy = direction.Y.AsInterval();
        SpanPoint previous = Start;
        for (int i = 1; i <= Degree; i++)
        {
            SpanPoint point = Control(i);
            SpanPoint delta = point - previous;
            if (!((delta.X * dx + delta.Y * dy).Low > 0))
            {
                return false;
            }
            previous = point;
        }
        return true;
    }

    internal bool HasExactConstantX(double x) => _controls.All(point =>
    {
        Interval coordinate = point.Cartesian.X;
        return coordinate.Low == x && coordinate.High == x;
    });

    internal (double Minimum, double Maximum) Project(Vector2D direction)
    {
        double low = double.PositiveInfinity;
        double high = double.NegativeInfinity;
        for (int index = 0; index <= Degree; index++)
        {
            SpanPoint point = Control(index);
            Interval along = point.X * direction.X.AsInterval() + point.Y * direction.Y.AsInterval();
            low = Math.Min(low, along.Low);
            high = Math.Max(high, along.High);
        }
        return (low, high);
    }

    internal static CertifiedSpan Line(SpanPoint start, SpanPoint end) =>
        new(CurveNumerics.UnitDomain, [new(start, Interval.One), new(end, Interval.One)], start.IsPoint && start == end);
}

internal static class CertifiedSpans
{
    internal static IEnumerable<CertifiedSpan> For(Curve2D curve, Point2D origin)
    {
        ParameterInterval requested = curve.Domain;
        while (curve is CurveSlice2D slice) { curve = slice.Source; }

        return curve switch
        {
            SegmentCurve2D { Segment: EllipticalArcSegment2D arc } endpoint =>
                arc.Spans(endpoint.Start, origin)
                    .Where(span => span.Domain.Minimum < requested.Maximum && span.Domain.Maximum > requested.Minimum)
                    .Select(span => span.Trim(Intersect(span.Domain, requested))),
            SegmentCurve2D segment => new[] { Segment(segment, origin).Trim(requested) },
            PolylineCurve2D polyline => Polylines(polyline, origin, requested),
            SplineCurve2D spline => Splines(spline, origin, requested),
            CatmullRomCurve2D catmull => Catmull(catmull, origin, requested),
            CircularArc2D circular => Arcs(circular.Center, circular.Radius, circular.Radius, 0,
                circular.StartTurns, circular.SweepTurns, origin, requested),
            EllipticalArc2D ellipse => Arcs(ellipse.Center, ellipse.RadiusX, ellipse.RadiusY, ellipse.RotationTurns,
                ellipse.StartTurns, ellipse.SweepTurns, origin, requested),
            _ => throw new ArgumentException("Unsupported mathematical curve.", nameof(curve))
        };
    }

    private static CertifiedSpan Segment(SegmentCurve2D curve, Point2D origin)
    {
        ReadOnlySpan<Point2D> points = curve.Controls;
        double middleWeight = curve.Segment is RationalQuadraticBezierSegment2D conic ? conic.Weight : 1;
        double maximum = Math.Max(1, middleWeight);
        int exponent = Math.ILogB(maximum);
        Interval outer = Math.ScaleB(1, -exponent).AsInterval();
        Interval middle = SpanPoint.Enclose(((ExactBinary)middleWeight).Scale(-exponent));
        HomogeneousPoint[] controls = new HomogeneousPoint[points.Length];
        bool constant = true;
        for (int i = 0; i < points.Length; i++)
        {
            Interval weight = i == 1 ? middle : outer;
            controls[i] = new(SpanPoint.Relative(points[i], origin) * weight, weight);
            constant &= points[i] == points[0];
        }
        return new(curve.Domain, controls, constant);
    }

    private static IEnumerable<CertifiedSpan> Polylines(PolylineCurve2D line, Point2D origin, ParameterInterval requested)
    {
        for (int i = (int)requested.Minimum; i < line.SegmentCount && i < requested.Maximum; i++)
        {
            Point2D a = line.PointAt(i);
            Point2D b = line.PointAt(i + 1);
            CertifiedSpan span = Polynomial(new(i, i + 1), a == b, SpanPoint.Relative(a, origin), SpanPoint.Relative(b, origin));
            yield return span.Trim(Intersect(span.Domain, requested));
        }
    }

    private static IEnumerable<CertifiedSpan> Splines(SplineCurve2D curve, Point2D origin, ParameterInterval requested)
    {
        SplineDefinition definition = curve.Definition;
        IReadOnlyList<double> knots = definition.Knots;
        int p = definition.Degree;
        int count = knots.Count - p - 1;
        for (int span = p; span < count; span++)
        {
            double a = Math.Max(knots[span], requested.Minimum);
            double b = Math.Min(knots[span + 1], requested.Maximum);
            if (b > a)
            {
                yield return Extract(curve, origin, span, new(a, b));
            }
        }
    }

    private static CertifiedSpan Extract(SplineCurve2D curve, Point2D origin, int span, ParameterInterval domain)
    {
        SplineDefinition definition = curve.Definition;
        IReadOnlyList<double> knots = definition.Knots;
        int p = definition.Degree;
        HomogeneousPoint[] controls = new HomogeneousPoint[p + 1];
        Span<HomogeneousPoint> active = stackalloc HomogeneousPoint[p + 1];
        Span<HomogeneousPoint> scratch = stackalloc HomogeneousPoint[p + 1];
        Point2D firstPoint = curve.ControlPoints[definition.ControlIndex(span - p)];
        bool constant = true;
        double largest = 0;
        for (int j = 0; j <= p; j++)
        {
            largest = Math.Max(largest, definition.Weight(span - p + j));
        }
        int exponent = Math.ILogB(largest);
        for (int j = 0; j <= p; j++)
        {
            Interval weight = SpanPoint.Enclose(((ExactBinary)definition.Weight(span - p + j)).Scale(-exponent));
            Point2D point = curve.ControlPoints[definition.ControlIndex(span - p + j)];
            constant &= point == firstPoint;
            active[j] = new(SpanPoint.Relative(point, origin) * weight, weight);
        }

        // A Bernstein control is the spline blossom with p-i copies of the
        // left endpoint and i copies of the right endpoint. These are local
        // Boehm interpolations restricted to the active controls of this span.
        // Each (level, j) uses the same two interval ratios in every blossom.
        Span<(Interval Left, Interval Right)> ratios = stackalloc (Interval, Interval)[p * (p + 1) / 2];
        int nextRatio = 0;
        for (int level = 1; level <= p; level++)
        {
            for (int j = p; j >= level; j--)
            {
                int index = span - p + j;
                double low = knots[index];
                double high = knots[index + p - level + 1];
                ratios[nextRatio++] = (IntervalInput.Ratio(low, high, domain.Minimum),
                    IntervalInput.Ratio(low, high, domain.Maximum));
            }
        }
        for (int i = 0; i <= p; i++)
        {
            active.CopyTo(scratch);
            nextRatio = 0;
            for (int level = 1; level <= p; level++)
            {
                bool useLeft = level <= p - i;
                for (int j = p; j >= level; j--)
                {
                    var ratio = ratios[nextRatio++];
                    scratch[j] = HomogeneousPoint.Lerp(scratch[j - 1], scratch[j], useLeft ? ratio.Left : ratio.Right);
                }
            }
            controls[i] = scratch[p];
        }
        return new(domain, controls, constant);
    }

    private static IEnumerable<CertifiedSpan> Catmull(CatmullRomCurve2D curve, Point2D origin, ParameterInterval requested)
    {
        for (int i = 0; i < curve.SegmentCount; i++)
        {
            ParameterInterval domain = new(curve.Parameters[i], curve.Parameters[i + 1]);
            if (domain.Maximum <= requested.Minimum || domain.Minimum >= requested.Maximum) { continue; }
            SpanPoint a = SpanPoint.Relative(curve.PointAt(i), origin);
            SpanPoint b = SpanPoint.Relative(curve.PointAt(i + 1), origin);
            Interval oneThirdSpan = Width(i).DividePositive(3d.AsInterval());
            SpanPoint c = a + Tangent(i) * oneThirdSpan;
            SpanPoint d = b - Tangent(i + 1) * oneThirdSpan;
            yield return Polynomial(domain, curve.IsConstantSpan(domain.Minimum), a, c, d, b).Trim(Intersect(domain, requested));
        }

        Interval Width(int index) => IntervalInput.Difference(curve.Parameters[index + 1], curve.Parameters[index]);

        SpanPoint Secant(int index) => SpanPoint.Relative(curve.PointAt(index + 1), curve.PointAt(index)).Divide(Width(index));

        SpanPoint Tangent(int index)
        {
            if (!curve.IsClosed && index == 0) { return Secant(0); }
            if (!curve.IsClosed && index == curve.SegmentCount) { return Secant(index - 1); }
            int left = curve.PreviousSegment(index);
            int right = curve.NextSegment(index);
            Interval a = Width(left);
            Interval b = Width(right);
            Interval sum = a + b;
            return Secant(left) * b.DividePositive(sum) + Secant(right) * a.DividePositive(sum);
        }
    }

    private static IEnumerable<CertifiedSpan> Arcs(Point2D center, double rx, double ry, double rotation,
        double start, double sweep, Point2D origin, ParameterInterval requested)
    {
        SpanPoint offset = SpanPoint.Relative(center, origin);
        (Interval sr, Interval cr) = Interval.SinCosTurns(rotation.AsInterval());
        int count = Math.Abs(sweep) <= 0.125 ? 1 : Math.Abs(sweep) <= 0.25 ? 2 : Math.Abs(sweep) <= 0.5 ? 4 : 8;
        for (int i = 0; i < count; i++)
        {
            double a = Math.Max((double)i / count, requested.Minimum);
            double b = Math.Min((double)(i + 1) / count, requested.Maximum);
            if (b > a) { yield return Build(new(a, b)); }
        }

        CertifiedSpan Build(ParameterInterval domain)
        {
            Interval from = Angle(domain.Minimum);
            Interval to = Angle(domain.Maximum);
            Interval middle = (from + to) * Interval.Half;
            Interval halfSweep = IntervalInput.Difference(domain.Maximum, domain.Minimum) *
                Math.Abs(sweep).AsInterval() * Interval.Half;
            (_, Interval weight) = Interval.SinCosTurns(halfSweep);
            Interval endAngle = domain.Maximum == 1 && Math.Abs(sweep) == 1 ? start.AsInterval() : to;
            // Middle control = (C + A*q(mid)/w, w) in Cartesian-weight form.
            // Build its weighted numerator directly to avoid dividing by w.
            return new(domain, [new(offset + EllipseAt(from), Interval.One),
                new(offset * weight + EllipseAt(middle), weight), new(offset + EllipseAt(endAngle), Interval.One)],
                false, Build);
        }

        Interval Angle(double t) => t == 0 ? start.AsInterval() : SpanPoint.Enclose((ExactBinary)sweep * t + start);

        SpanPoint EllipseAt(Interval turns)
        {
            (Interval sine, Interval cosine) = Interval.SinCosTurns(turns);
            Interval x = rx.AsInterval() * cosine;
            Interval y = ry.AsInterval() * sine;
            return new(cr * x - sr * y, sr * x + cr * y);
        }
    }

    private static CertifiedSpan Polynomial(ParameterInterval domain, bool constant, params SpanPoint[] points) =>
        new(domain, points.Select(point => new HomogeneousPoint(point, Interval.One)).ToArray(), constant);

    private static ParameterInterval Intersect(ParameterInterval a, ParameterInterval b) =>
        new(Math.Max(a.Minimum, b.Minimum), Math.Min(a.Maximum, b.Maximum));
}
