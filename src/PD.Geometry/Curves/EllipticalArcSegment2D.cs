using QuantumDynamix.Mathematics;

namespace PD.Geometry;

/// <summary>An endpoint-defined ellipse arc with SVG-compatible radius correction and sweep flags.</summary>
public sealed class EllipticalArcSegment2D : PathSegment2D
{
    public EllipticalArcSegment2D(Point2D end, double radiusX, double radiusY, double rotationTurns,
        bool largeArc, bool sweepPositive)
    {
        ArcNumerics.Validate(radiusX, radiusY, rotationTurns, 0, 0.25);
        End = end;
        RadiusX = radiusX;
        RadiusY = radiusY;
        RotationTurns = rotationTurns;
        LargeArc = largeArc;
        SweepPositive = sweepPositive;
    }

    public override Point2D End { get; }
    public double RadiusX { get; }
    public double RadiusY { get; }
    public double RotationTurns { get; }
    public bool LargeArc { get; }
    public bool SweepPositive { get; }

    internal IEnumerable<CertifiedSpan> Spans(Point2D start, Point2D origin)
    {
        SpanPoint first = SpanPoint.Relative(start, origin);
        SpanPoint last = SpanPoint.Relative(End, origin);
        if (start == End)
        {
            yield return CertifiedSpan.Line(first, last);
            yield break;
        }

        (Interval sine, Interval cosine) = Interval.SinCosTurns(RotationTurns.AsInterval());
        Interval dx = IntervalInput.Difference(start.X, End.X) * Interval.Half;
        Interval dy = IntervalInput.Difference(start.Y, End.Y) * Interval.Half;
        Interval rx = RadiusX.AsInterval(), ry = RadiusY.AsInterval();
        var radial = new SpanPoint((cosine * dx + sine * dy).DividePositive(rx),
            (cosine * dy - sine * dx).DividePositive(ry));
        Interval lambda = NormSquared(radial);
        Interval limit = new(Math.Max(1, lambda.Low), Math.Max(1, lambda.High));
        Interval growth = limit.SquareRoot();
        Interval length = lambda.SquareRoot();
        rx *= growth;
        ry *= growth;
        SpanPoint direction = radial.Divide(length);
        SpanPoint normalized = radial.Divide(growth);

        // The center-offset direction follows the endpoint flags. The angular
        // midpoint uses the same perpendicular even for a corrected half turn.
        Interval height = (Interval.One - lambda).Unit().SquareRoot();
        Interval centerSign = (LargeArc == SweepPositive ? -1d : 1d).AsInterval();
        var right = new SpanPoint(direction.Y, 0d.AsInterval() - direction.X);
        SpanPoint centerOffset = right * (height * centerSign);
        SpanPoint middle = right * (SweepPositive ? -1d : 1d).AsInterval();
        SpanPoint u = normalized - centerOffset;
        SpanPoint v = normalized * (-1d).AsInterval() - centerOffset;
        SpanPoint center = (first + last) * Interval.Half + Map(centerOffset);

        SpanPoint[] directions = [u, Unit(u + middle), middle, Unit(middle + v), v];
        SpanPoint previous = first;
        for (int i = 0; i < 4; i++)
        {
            SpanPoint a = directions[i], b = directions[i + 1];
            SpanPoint sum = a + b;
            Interval weight = ((Interval.One + a.X * b.X + a.Y * b.Y) * Interval.Half).SquareRoot();
            if (weight.Low <= 0 || !weight.IsFinite) { throw Unresolved(); }
            SpanPoint controlNumerator = center * weight + Map(sum * Interval.Half).Divide(weight);
            SpanPoint next = i == 3 ? last : center + Map(b);
            yield return new(new(i / 4d, (i + 1) / 4d),
                [new(previous, Interval.One), new(controlNumerator, weight), new(next, Interval.One)], false);
            previous = next;
        }

        SpanPoint Map(SpanPoint p)
        {
            Interval x = p.X * rx, y = p.Y * ry;
            return new(cosine * x - sine * y, sine * x + cosine * y);
        }
    }

    private static SpanPoint Unit(SpanPoint value)
    {
        Interval length = NormSquared(value).SquareRoot();
        if (length.Low <= 0 || !length.IsFinite) { throw Unresolved(); }
        return value.Divide(length);
    }

    private static Interval NormSquared(SpanPoint point) => Square(point.X) + Square(point.Y);

    private static Interval Square(Interval value)
    {
        if (value.Low >= 0 || value.High <= 0) { return value * value; }
        Interval maximum = value.AbsoluteMaximum.AsInterval();
        return new(0, (maximum * maximum).High);
    }

    private static ArithmeticException Unresolved() => new("The endpoint arc could not be enclosed.");
}
