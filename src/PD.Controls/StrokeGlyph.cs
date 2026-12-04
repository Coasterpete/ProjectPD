using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;

namespace PD.Controls;

/// <summary>Fits the painted bounds of a round-stroked glyph into its arranged slot.</summary>
internal sealed class StrokeGlyph
{
    private static readonly StrokeStyle Stroke = new(1.45, StrokeCap.Round, StrokeJoin.Round);
    private readonly Path2D[] _strokes;
    private readonly Rect2D _ink;

    internal StrokeGlyph(params PathContour2D[] contours)
    {
        // Contours are independent strokes. Their centerlines may touch or cross by design.
        _strokes = contours.Select(contour => new Path2D([contour])).ToArray();
        Rect2D pathBounds = GeometryQueries2D.GetConservativeBounds(new Path2D(contours));
        double radius = Stroke.Width / 2;
        _ink = new(pathBounds.X - radius, pathBounds.Y - radius,
            pathBounds.Width + Stroke.Width, pathBounds.Height + Stroke.Width);
    }

    internal void Draw(DrawingContext context, Rect2D slot, DrawingBrush brush, double size)
    {
        if (slot.Width <= 0 || slot.Height <= 0) { return; }
        // Keep antialiased stroke edges clear of a presenter clip at fractional placement.
        double gutter = Math.Min(1, Math.Min(slot.Width, slot.Height) / 8);
        double scale = Math.Min(Math.Min((slot.Width - 2 * gutter) / _ink.Width, (slot.Height - 2 * gutter) / _ink.Height),
            size / Math.Max(_ink.Width, _ink.Height));
        double x = slot.X + (slot.Width - _ink.Width * scale) / 2 - _ink.X * scale;
        double y = slot.Y + (slot.Height - _ink.Height * scale) / 2 - _ink.Y * scale;
        context.PushTransform(new(scale, 0, 0, scale, x, y));
        foreach (var stroke in _strokes) { context.StrokePath(stroke, brush, Stroke); }
        context.Pop();
    }

    internal static PathContour2D Open(params Point2D[] points) => FromPoints(points, closed: false);
    internal static PathContour2D Closed(params Point2D[] points) => FromPoints(points, closed: true);

    internal static PathContour2D Circle(double x, double y, double radius) =>
        new(new(x + radius, y), [
            new EllipticalArcSegment2D(new(x - radius, y), radius, radius, 0, false, true),
            new EllipticalArcSegment2D(new(x + radius, y), radius, radius, 0, false, true)
        ], isClosed: true);

    private static PathContour2D FromPoints(Point2D[] points, bool closed) =>
        new(points[0], points.Skip(1).Select(point => new LinePathSegment2D(point)).ToArray(), closed);

    internal static StrokeGlyph Undo { get; } = Turn(backward: true);
    internal static StrokeGlyph Redo { get; } = Turn(backward: false);
    internal static StrokeGlyph Check { get; } = new(Open(new(3, 8), new(7, 12), new(14, 4)));
    internal static StrokeGlyph ChevronDown { get; } = new(Open(new(4, 6), new(8, 10), new(12, 6)));
    internal static StrokeGlyph ChevronRight { get; } = new(Open(new(6, 4), new(10, 8), new(6, 12)));

    private static StrokeGlyph Turn(bool backward)
    {
        Point2D At(double x, double y) => new(backward ? x : 18 - x, y);
        return new(Open(At(7, 3), At(3, 7), At(7, 11)),
            new(At(3, 7), [new LinePathSegment2D(At(11, 7)),
                new CubicBezierSegment2D(At(15, 7), At(16, 10), At(15, 14))]));
    }
}

internal sealed class GlyphIcon : Control
{
    private readonly StrokeGlyph _glyph;
    private readonly double _size;

    internal GlyphIcon(StrokeGlyph glyph, double size = 15)
    {
        _glyph = glyph;
        _size = size;
        HitTestMode = HitTestMode.None;
    }

    protected override Size2D MeasureContent(LayoutConstraint available) => new(_size, _size);

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Foreground is { } brush) { _glyph.Draw(context, bounds, brush, _size); }
    }
}
