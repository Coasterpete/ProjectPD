using PD.Geometry;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Rendering;

public sealed class DrawingCommandList
{
    private readonly DrawingCommand[] _commands = [];

    internal DrawingCommandList() { }
    internal DrawingCommandList(ReadOnlySpan<DrawingCommand> commands) => _commands = commands.ToArray();

    public int Count => _commands.Length;
    internal ReadOnlySpan<DrawingCommand> Commands => _commands;
}

internal abstract record DrawingCommand
{
    private DrawingCommand() { }

    internal abstract record Draw(DrawingBrush Brush, StrokeStyle? Style) : DrawingCommand;
    internal sealed record Rectangle(Rect2D Bounds, DrawingBrush Brush, StrokeStyle? Style) : Draw(Brush, Style);
    internal sealed record RoundedRectangle(RoundedRect2D Shape, DrawingBrush Brush, StrokeStyle? Style) : Draw(Brush, Style);
    internal sealed record Ellipse(Ellipse2D Shape, DrawingBrush Brush, StrokeStyle? Style) : Draw(Brush, Style);
    internal sealed record Line(LineSegment2D Shape, DrawingBrush Brush, StrokeStyle? Style) : Draw(Brush, Style);
    internal sealed record PathDraw(Path2D Shape, DrawingBrush Brush, StrokeStyle? Style) : Draw(Brush, Style);
    internal sealed record TextDraw(TextLayout Layout, Point2D Origin, DrawingBrush Brush) : DrawingCommand;
    internal sealed record ScalarPlot(IScalarFunction Function, ParameterInterval Domain, ScalarPlotErrorBound? ErrorBound,
        DrawingBrush Brush, StrokeStyle Pen) : Draw(Brush, Pen);
    internal sealed record ImageDraw(RasterImage Image, ImagePixelRect Source, Rect2D Destination,
        ImageFilter Filter, double Opacity) : DrawingCommand;
    internal sealed record VectorDraw(VectorAsset Asset, Rect2D Destination, VectorFit Fit, double Opacity) : DrawingCommand;
    internal sealed record GridDraw(Rect2D Viewport, GridAppearance Appearance) : DrawingCommand;
    internal sealed record Transform(Affine2D LocalToParent) : DrawingCommand;
    /// <summary>
    /// Maps geometry like <see cref="Transform"/>. Strokes inside the scope keep their width, caps, and joins
    /// in the space outside the scope, so the map can scale its axes independently without distorting strokes.
    /// </summary>
    internal sealed record GeometryTransform(Affine2D GeometryToLocal) : DrawingCommand;
    internal sealed record ClipRectangle(Rect2D Bounds) : DrawingCommand;
    internal sealed record ClipPath(Path2D Shape) : DrawingCommand;
    internal sealed record OpacityGroup(double Opacity) : DrawingCommand;
    internal sealed record Restore : DrawingCommand
    {
        internal static readonly Restore Instance = new();

        private Restore() { }
    }
}
