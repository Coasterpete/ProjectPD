using PD.Geometry;

namespace PD.Rendering;

public readonly record struct GradientStop
{
    public GradientStop(double offset, ColorRgba32 color)
    {
        if (!double.IsFinite(offset) || offset < 0 || offset > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "The gradient offset must be finite and in [0, 1].");
        }

        Offset = offset;
        Color = color;
    }

    public double Offset { get; }
    public ColorRgba32 Color { get; }

    internal static IReadOnlyList<GradientStop> CopyStops(ReadOnlySpan<GradientStop> stops)
    {
        if (stops.Length < 2)
        {
            throw new ArgumentException("A gradient requires at least two stops.", nameof(stops));
        }

        GradientStop[] snapshot = stops.ToArray();
        for (int i = 1; i < snapshot.Length; i++)
        {
            if (snapshot[i].Offset <= snapshot[i - 1].Offset)
            {
                throw new ArgumentException("Gradient offsets must be strictly increasing.", nameof(stops));
            }
        }

        return Array.AsReadOnly(snapshot);
    }
}

public sealed class LinearGradientBrush : DrawingBrush
{
    public LinearGradientBrush(Point2D start, Point2D end, ReadOnlySpan<GradientStop> stops)
    {
        if (start == end)
        {
            throw new ArgumentException("A linear gradient requires distinct endpoints.", nameof(end));
        }

        Stops = GradientStop.CopyStops(stops);
        Start = start;
        End = end;
    }

    public Point2D Start { get; }
    public Point2D End { get; }
    public IReadOnlyList<GradientStop> Stops { get; }
}

public sealed class RadialGradientBrush : DrawingBrush
{
    public RadialGradientBrush(Point2D center, double radius, ReadOnlySpan<GradientStop> stops)
    {
        if (!double.IsFinite(radius) || radius <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(radius), "The gradient radius must be finite and positive.");
        }

        Stops = GradientStop.CopyStops(stops);
        Center = center;
        Radius = radius;
    }

    public Point2D Center { get; }
    public double Radius { get; }
    public IReadOnlyList<GradientStop> Stops { get; }
}
