using PD.Core;
using PD.Geometry;
using PD.Rendering;

namespace PD.Controls;

/// <summary>A decorative grid. Its coordinates and pointer behavior are independent of layout and snapping.</summary>
public sealed class GridLayer : Control
{
    public static readonly Property<GridAppearance> GridAppearanceProperty = Appearance<GridLayer, GridAppearance>(
        nameof(GridAppearance), new(), validate: value => value is { IsValid: true });

    public GridLayer() => HitTestMode = HitTestMode.None;

    public GridAppearance GridAppearance { get => GetValue(GridAppearanceProperty); set => SetValue(GridAppearanceProperty, value); }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds) => context.DrawGrid(bounds, GridAppearance);
}
