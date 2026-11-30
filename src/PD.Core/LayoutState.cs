using PD.Geometry;

namespace PD.Core;

internal interface ILayoutRoot
{
    LayoutState PrepareLayout(Size2D viewport, LayoutState? previous);
}

internal readonly record struct LayoutPlacement(Rect2D Bounds, Size2D Desired);

internal sealed class LayoutState(
    IReadOnlyDictionary<Visual, LayoutPlacement> placements, object cache)
{
    internal IReadOnlyDictionary<Visual, LayoutPlacement> Placements { get; } = placements;
    internal object Cache { get; } = cache;
}
