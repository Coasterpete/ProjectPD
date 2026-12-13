using Avalonia;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Vector;

namespace PD.Controls;

/// <summary>A decorative grid. Its coordinates and pointer behavior are independent of layout and snapping.</summary>
public sealed class GridLayer : PdControl
{
    public static readonly StyledProperty<GridAppearance> GridAppearanceProperty = AvaloniaProperty.Register<GridLayer, GridAppearance>(
        nameof(GridAppearance), new(), validate: value => value is { IsValid: true });

    static GridLayer() => AffectsRender<GridLayer>(GridAppearanceProperty);

    public GridLayer() => IsHitTestVisible = false;

    public GridAppearance GridAppearance { get => GetValue(GridAppearanceProperty); set => SetValue(GridAppearanceProperty, value); }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds) => context.DrawGrid(bounds, GridAppearance);
}

/// <summary>Presents a ProjectPD vector asset with binary64 geometry through the certified Skia conversion.</summary>
public sealed class VectorView : PdControl
{
    public static readonly StyledProperty<VectorAsset?> SourceProperty = AvaloniaProperty.Register<VectorView, VectorAsset?>(nameof(Source));
    public static readonly StyledProperty<VectorFit> FitProperty = AvaloniaProperty.Register<VectorView, VectorFit>(
        nameof(Fit), VectorFit.Contain, validate: Enum.IsDefined);

    static VectorView()
    {
        AffectsRender<VectorView>(SourceProperty, FitProperty);
        AffectsMeasure<VectorView>(SourceProperty);
    }

    internal Func<Rect2D, Rect2D>? EditorDestination { get; set; }
    internal GridAppearance? EditorGrid { get; set; }

    public VectorAsset? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public VectorFit Fit { get => GetValue(FitProperty); set => SetValue(FitProperty, value); }

    protected override Size MeasureOverride(Size availableSize) =>
        Source is { } asset ? new(asset.Viewport.Width, asset.Viewport.Height) : default;

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Source is { } asset && bounds.Width > 0 && bounds.Height > 0) {
            var destination = EditorDestination?.Invoke(bounds) ?? bounds;
            if (EditorGrid is { } grid)
            {
                double scale = destination.Width / asset.Viewport.Width;
                double x = destination.X + (grid.Origin.X - asset.Viewport.X) * scale;
                double y = destination.Y + (grid.Origin.Y - asset.Viewport.Y) * scale;
                if (double.IsFinite(x) && double.IsFinite(y))
                {
                    var display = WorkspaceGrid.Project(grid, new(x, y), scale, scale);
                    if (display.IsValid) { context.DrawGrid(destination, display); }
                }
            }
            context.DrawVectorAsset(asset, destination, Fit);
        }
    }
}

/// <summary>A stroked ProjectPD glyph that follows the control's foreground.</summary>
internal sealed class GlyphIcon : PdControl
{
    private readonly StrokeGlyph _glyph;
    private readonly double _size;

    internal GlyphIcon(StrokeGlyph glyph, double size = 15)
    {
        _glyph = glyph;
        _size = size;
        IsHitTestVisible = false;
    }

    protected override Size MeasureOverride(Size availableSize) => new(_size, _size);

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (PdForeground is { } brush) { _glyph.Draw(context, bounds, brush, _size); }
    }
}
