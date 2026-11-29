namespace PD.Geometry;

public enum FillRule { NonZero = 0, EvenOdd = 1 }

public abstract class PathSegment2D
{
    internal PathSegment2D() { }

    public abstract Point2D End { get; }
}

public sealed class LinePathSegment2D : PathSegment2D
{
    public LinePathSegment2D(Point2D end) => End = end;

    public override Point2D End { get; }
}

public sealed class QuadraticBezierSegment2D : PathSegment2D
{
    public QuadraticBezierSegment2D(Point2D control, Point2D end)
    {
        Control = control;
        End = end;
    }

    public Point2D Control { get; }
    public override Point2D End { get; }
}

public sealed class CubicBezierSegment2D : PathSegment2D
{
    public CubicBezierSegment2D(Point2D control1, Point2D control2, Point2D end)
    {
        Control1 = control1;
        Control2 = control2;
        End = end;
    }

    public Point2D Control1 { get; }
    public Point2D Control2 { get; }
    public override Point2D End { get; }
}

public sealed class RationalQuadraticBezierSegment2D : PathSegment2D
{
    public RationalQuadraticBezierSegment2D(Point2D control, Point2D end, double weight)
    {
        GeometryValue.RequireFinite(weight, nameof(weight));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(weight);
        Control = control;
        End = end;
        Weight = weight;
    }

    public Point2D Control { get; }
    public override Point2D End { get; }
    public double Weight { get; }
}

public sealed class PathContour2D
{
    public PathContour2D(Point2D start, ReadOnlySpan<PathSegment2D> segments, bool isClosed = false)
    {
        Start = start;
        Segments = Path2D.CopyEntries(segments, nameof(segments));
        Point2D current = start;
        foreach (PathSegment2D segment in Segments)
        {
            if (segment is CurvePathSegment2D advanced && advanced.Start != current)
            {
                throw new ArgumentException("An advanced segment must start at the preceding endpoint.", nameof(segments));
            }
            current = segment.End;
        }
        IsClosed = isClosed;
    }

    public Point2D Start { get; }
    public IReadOnlyList<PathSegment2D> Segments { get; }
    public bool IsClosed { get; }
}

public sealed class Path2D
{
    public Path2D(ReadOnlySpan<PathContour2D> contours, FillRule fillRule = FillRule.NonZero)
    {
        if (!Enum.IsDefined(fillRule))
        {
            throw new ArgumentOutOfRangeException(nameof(fillRule));
        }

        Contours = CopyEntries(contours, nameof(contours));
        FillRule = fillRule;
    }

    public IReadOnlyList<PathContour2D> Contours { get; }
    public FillRule FillRule { get; }

    internal static IReadOnlyList<T> CopyEntries<T>(ReadOnlySpan<T> entries, string parameter) where T : class
    {
        T[] copy = entries.ToArray();
        foreach (T entry in copy)
        {
            if (entry is null)
            {
                throw new ArgumentException("Path entries cannot be null.", parameter);
            }
        }

        return Array.AsReadOnly(copy);
    }
}
