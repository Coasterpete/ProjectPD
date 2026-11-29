namespace PD.Geometry;

public readonly record struct Point2D
{
    public Point2D(double x, double y)
    {
        GeometryValue.RequireFinite(x, nameof(x));
        GeometryValue.RequireFinite(y, nameof(y));
        X = x;
        Y = y;
    }

    public double X { get; }
    public double Y { get; }

    public static Point2D operator +(Point2D point, Vector2D offset) =>
        new(point.X + offset.X, point.Y + offset.Y);

    public static Point2D operator -(Point2D point, Vector2D offset) =>
        new(point.X - offset.X, point.Y - offset.Y);

    public static Vector2D operator -(Point2D end, Point2D start) =>
        new(end.X - start.X, end.Y - start.Y);
}

public readonly record struct Vector2D
{
    public Vector2D(double x, double y)
    {
        GeometryValue.RequireFinite(x, nameof(x));
        GeometryValue.RequireFinite(y, nameof(y));
        X = x;
        Y = y;
    }

    public double X { get; }
    public double Y { get; }

    public static Vector2D operator +(Vector2D first, Vector2D second) =>
        new(first.X + second.X, first.Y + second.Y);

    public static Vector2D operator -(Vector2D first, Vector2D second) =>
        new(first.X - second.X, first.Y - second.Y);

    public static Vector2D operator *(Vector2D vector, double scale)
    {
        GeometryValue.RequireFinite(scale, nameof(scale));
        return new(vector.X * scale, vector.Y * scale);
    }
}

public readonly record struct Size2D
{
    public Size2D(double width, double height)
    {
        GeometryValue.RequireExtent(width, nameof(width));
        GeometryValue.RequireExtent(height, nameof(height));
        Width = width;
        Height = height;
    }

    public double Width { get; }
    public double Height { get; }
}

public readonly record struct Rect2D
{
    public Rect2D(double x, double y, double width, double height)
    {
        GeometryValue.RequireFinite(x, nameof(x));
        GeometryValue.RequireFinite(y, nameof(y));
        GeometryValue.RequireExtent(width, nameof(width));
        GeometryValue.RequireExtent(height, nameof(height));
        GeometryValue.RequireFinite(x + width, nameof(width));
        GeometryValue.RequireFinite(y + height, nameof(height));
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

public readonly record struct LineSegment2D
{
    public LineSegment2D(Point2D start, Point2D end)
    {
        Start = start;
        End = end;
    }

    public Point2D Start { get; }
    public Point2D End { get; }
}

public readonly record struct RoundedRect2D
{
    public RoundedRect2D(Rect2D bounds, Size2D cornerRadii)
    {
        if (cornerRadii.Width * 2 > bounds.Width || cornerRadii.Height * 2 > bounds.Height)
        {
            throw new ArgumentOutOfRangeException(nameof(cornerRadii), "The radii must fit within half the bounds.");
        }

        Bounds = bounds;
        CornerRadii = cornerRadii;
    }

    public Rect2D Bounds { get; }
    public Size2D CornerRadii { get; }
}

public readonly record struct Ellipse2D
{
    public Ellipse2D(Rect2D bounds) => Bounds = bounds;

    public Rect2D Bounds { get; }
}

internal static class GeometryValue
{
    internal static void RequireFinite(double value, string parameter)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(parameter, "The value must be finite.");
        }
    }

    internal static void RequireExtent(double value, string parameter)
    {
        RequireFinite(value, parameter);
        ArgumentOutOfRangeException.ThrowIfNegative(value, parameter);
    }
}
