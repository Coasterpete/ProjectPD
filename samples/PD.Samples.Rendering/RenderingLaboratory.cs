using PD.Geometry;
using PD.Rendering;

namespace PD.Samples.Rendering;

internal static class RenderingLaboratory
{
    internal const int Width = 800;
    internal const int Height = 420;
    internal static readonly ColorRgba32 Background = new(237, 234, 228);
    internal static readonly ColorRgba32 SolidSample = new(27, 57, 79);

    internal static DrawingCommandList Record()
    {
        var context = new DrawingContext();
        var paper = new SolidBrush(new(252, 250, 245));
        foreach (Rect2D panel in new Rect2D[]
        {
            new(24, 24, 240, 170), new(280, 24, 240, 170), new(536, 24, 240, 170),
            new(24, 218, 368, 178), new(408, 218, 368, 178)
        })
        {
            context.FillRoundedRectangle(new(panel, new(12, 12)), paper);
        }

        var ink = new SolidBrush(SolidSample);
        context.FillRectangle(new(48, 62, 112, 96), ink);
        context.FillEllipse(new(new(108, 44, 134, 136)), new SolidBrush(new(247, 123, 75, 178)));
        context.FillEllipse(new(new(141, 80, 72, 72)), new SolidBrush(new(249, 224, 146, 160)));

        var sunset = new LinearGradientBrush(new(305, 54), new(492, 154),
            [new(0.08, new(32, 52, 110)), new(0.57, new(193, 62, 112)), new(0.92, new(250, 175, 91))]);
        context.FillRoundedRectangle(new(new(304, 47, 192, 124), new(22, 22)), sunset);
        context.StrokeRoundedRectangle(new(new(322, 65, 156, 88), new(15, 15)),
            new SolidBrush(new(255, 248, 232, 150)), new StrokeStyle(2));

        context.FillRoundedRectangle(new(new(560, 47, 192, 124), new(22, 22)), ink);
        var glow = new RadialGradientBrush(new(642, 103), 81,
            [new(0, new(255, 244, 162)), new(0.41, new(90, 229, 179, 210)), new(1, new(217, 10, 164, 0))]);
        context.PushClip(new Rect2D(560, 50, 192, 118));
        context.FillEllipse(new(new(565, 42, 180, 134)), glow);
        context.Pop();

        DrawCurves(context);
        DrawClippedCompoundPath(context, ink);
        return context.Finish();
    }

    internal static Affine2D View(double zoom, Vector2D pan)
    {
        const double pivot = 64;
        return new Affine2D(zoom, 0, 0, zoom, pivot * (1 - zoom) + pan.X, pivot * (1 - zoom) + pan.Y);
    }

    private static void DrawCurves(DrawingContext context)
    {
        var guide = new SolidBrush(new(201, 197, 190));
        var fine = new StrokeStyle(1);
        var curve = new StrokeStyle(4, StrokeCap.Round);
        foreach (double x in new[] { 54d, 173, 282 })
        {
            context.DrawLine(new(new(x, 358), new(x + 81, 358)), guide, fine);
        }

        context.StrokePath(new([new(new(54, 342), [new QuadraticBezierSegment2D(new(91, 243), new(135, 342))])]),
            new SolidBrush(new(42, 120, 126)), curve);
        context.StrokePath(new([new(new(173, 338), [new CubicBezierSegment2D(new(210, 254), new(220, 385), new(254, 281))])]),
            new LinearGradientBrush(new(173, 338), new(254, 281),
                [new(0, new(85, 76, 161)), new(1, new(209, 76, 119))]), curve);
        context.StrokePath(new([new(new(282, 345),
            [new RationalQuadraticBezierSegment2D(new(282, 264), new(363, 264), Math.Sqrt(0.5))])]),
            new SolidBrush(new(201, 113, 54)), curve);
    }

    private static void DrawClippedCompoundPath(DrawingContext context, SolidBrush ink)
    {
        context.PushClip(new Rect2D(430, 242, 324, 130));
        context.PushTransform(Affine2D.CreateRotation(0.22).Then(Affine2D.CreateTranslation(579, 304)));
        var diamond = new Path2D([Polygon(new(-132, 0), new(0, -92), new(132, 0), new(0, 92))]);
        context.PushClip(diamond);
        context.FillRectangle(new(-136, -98, 272, 196), ink);
        var bands = new LinearGradientBrush(new(-116, 0), new(115, 0),
            [new(0, new(50, 188, 166)), new(1, new(158, 150, 242))]);
        var ring = new Path2D(
            [
                Polygon(new(-119, -46), new(102, -65), new(120, 44), new(-97, 67)),
                Polygon(new(-55, -22), new(50, -33), new(64, 20), new(-46, 32))
            ], FillRule.EvenOdd);
        context.FillPath(ring, bands);
        context.StrokePath(diamond, new SolidBrush(new(250, 210, 133)), new StrokeStyle(4, join: StrokeJoin.Round));
        context.Pop();
        context.Pop();
        context.Pop();
    }

    private static PathContour2D Polygon(Point2D start, Point2D second, Point2D third, Point2D fourth) =>
        new(start, [new LinePathSegment2D(second), new LinePathSegment2D(third), new LinePathSegment2D(fourth)], isClosed: true);
}
