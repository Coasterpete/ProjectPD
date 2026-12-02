using PD.Geometry;
using PD.Rendering;
using PD.Platform;

namespace PD.Core;

public readonly record struct VisualPlacement(Rect2D LocalBounds, Rect2D ArrangedBounds,
    Size2D? DesiredSize, Affine2D LocalToViewport, bool IsVisible);

public readonly record struct VisualHit(Visual Visual, Point2D LocalPoint);

/// <summary>Immutable logical placement, hit geometry, and drawing for a successfully prepared update.</summary>
/// <remarks>A window can fail to present this snapshot. It represents preparation, not native presentation.</remarks>
public sealed class VisualSnapshot
{
    private static readonly GeometryQueryOptions DefaultGeometryOptions = new(1e-6);

    private readonly SnapshotNode[] _nodes;
    private readonly Dictionary<Visual, int> _indices;

    internal VisualSnapshot(long version, Size2D viewportSize, DrawingCommandList commands,
        SnapshotNode[] nodes, Dictionary<Visual, int> indices)
    {
        Version = version;
        ViewportSize = viewportSize;
        Commands = commands;
        _nodes = nodes;
        _indices = indices;
    }

    public long Version { get; }
    public Size2D ViewportSize { get; }
    public DrawingCommandList Commands { get; }

    internal int NodeCount => _nodes.Length;
    internal ReadOnlySpan<SnapshotNode> Nodes => _nodes;

    internal Rect2D GetClippedBounds(Visual visual, Rect2D local)
    {
        if (Find(visual) is not { } node) { return default; }
        Rect2D result = Intersect(Map(local, node.Placement.LocalToViewport),
            new Rect2D(0, 0, ViewportSize.Width, ViewportSize.Height));
        for (SnapshotNode? current = node; current is not null && result.Width > 0 && result.Height > 0;
            current = current.Parent >= 0 ? _nodes[current.Parent] : null)
        {
            var transform = current.Placement.LocalToViewport;
            if (current.ClipToBounds) { result = Intersect(result, Map(current.Placement.LocalBounds, transform)); }
            if (current.Clip is { } clip)
            {
                result = Intersect(result, GeometryQueries2D.GetConservativeBounds(clip, transform));
            }
        }
        return result;

        static Rect2D Map(Rect2D rect, Affine2D transform)
        {
            var a = SnapshotTransform.Map(transform, new(rect.X, rect.Y));
            var b = SnapshotTransform.Map(transform, new(rect.Right, rect.Y));
            var c = SnapshotTransform.Map(transform, new(rect.X, rect.Bottom));
            var d = SnapshotTransform.Map(transform, new(rect.Right, rect.Bottom));
            double left = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X));
            double top = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
            return new(left, top, Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)) - left,
                Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)) - top);
        }

        static Rect2D Intersect(Rect2D a, Rect2D b)
        {
            double x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
            double width = Math.Min(a.Right, b.Right) - x, height = Math.Min(a.Bottom, b.Bottom) - y;
            return width > 0 && height > 0 ? new(x, y, width, height) : default;
        }
    }

    public bool TryGetPlacement(Visual visual, out VisualPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(visual);
        if (Find(visual) is { } node)
        {
            placement = node.Placement;
            return true;
        }

        placement = default;
        return false;
    }

    public bool TryConvertPoint(Visual? source, Visual? target, Point2D point, out Point2D result)
    {
        result = default;
        SnapshotNode? from = source is null ? null : Find(source);
        SnapshotNode? to = target is null ? null : Find(target);
        if ((source is not null && from is null) || (target is not null && to is null)) { return false; }
        if (ReferenceEquals(source, target))
        {
            result = point;
            return true;
        }
        if (to is not null && to.Inverse is null) { return false; }

        try
        {
            Point2D viewport = from is null ? point : SnapshotTransform.Map(from.Placement.LocalToViewport, point);
            result = to?.Inverse is Affine2D inverse ? SnapshotTransform.Map(inverse, viewport) : viewport;
            return true;
        }
        catch (OverflowException) { return false; }
    }

    public VisualHit? HitTest(Point2D viewportPoint, GeometryQueryOptions? geometryOptions = null)
    {
        GeometryQueryOptions options = geometryOptions ?? DefaultGeometryOptions;
        if (!(options.DistanceTolerance > 0) || !double.IsFinite(options.DistanceTolerance) ||
            options.MaximumDepth < 1 || options.MaximumNodes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(geometryOptions));
        }
        if (_nodes.Length == 0 || !Contains(new(0, 0, ViewportSize.Width, ViewportSize.Height), viewportPoint))
        {
            return null;
        }

        int current = 0;
        bool returningFromChild = false;
        while (current >= 0)
        {
            SnapshotNode node = _nodes[current];
            if (TryEnter(node, viewportPoint, options, out Point2D local, checkClip: !returningFromChild))
            {
                if (!returningFromChild && node.LastChild >= 0)
                {
                    current = node.LastChild;
                    continue;
                }
                if (HitSelf(node, local, options)) { return new(node.Visual, local); }
            }

            returningFromChild = node.PreviousSibling < 0;
            current = returningFromChild ? node.Parent : node.PreviousSibling;
        }
        return null;
    }

    internal SnapshotNode? Find(Visual visual) => _indices.TryGetValue(visual, out int index) ? _nodes[index] : null;

    internal WindowChromeHitRole ChromeHitRole(Point2D point)
    {
        if (HitTest(point) is not { } hit || hit.Visual.Tree is not { } tree || !IsCurrentInputPath(hit.Visual, tree))
        {
            return WindowChromeHitRole.Default;
        }
        for (SnapshotNode? node = Find(hit.Visual); node is not null; node = node.Parent < 0 ? null : _nodes[node.Parent])
        {
            if (WindowChrome.GetHitRole(node.Visual) != node.ChromeRole) { return WindowChromeHitRole.Client; }
            if (node.ChromeRole == WindowChromeHitRole.MaximizeButton && !node.Visual.IsEffectivelyEnabled)
            {
                return WindowChromeHitRole.Client;
            }
            if (node.ChromeRole != WindowChromeHitRole.Default) { return node.ChromeRole; }
        }
        return WindowChromeHitRole.Default;
    }

    internal bool IsCurrentInputPath(Visual visual, VisualTree tree)
    {
        if (!ReferenceEquals(visual.Tree, tree)) { return false; }
        for (SnapshotNode? node = Find(visual); node is not null;
            node = node.Parent < 0 ? null : _nodes[node.Parent])
        {
            if (node.Visual.TopologyVersion != node.TopologyVersion || node.Visual.Visibility != Visibility.Visible)
            {
                return false;
            }
            if (node.Parent < 0) { return ReferenceEquals(node.Visual, tree.Root); }
        }
        return false;
    }

    private static bool TryEnter(SnapshotNode node, Point2D viewport, GeometryQueryOptions options,
        out Point2D local, bool checkClip)
    {
        local = default;
        if (!node.Placement.IsVisible || node.Mode == HitTestMode.None || node.Inverse is not Affine2D inverse)
        {
            return false;
        }

        try { local = SnapshotTransform.Map(inverse, viewport); }
        catch (OverflowException) { return false; }

        return !checkClip ||
            ((!node.ClipToBounds || Contains(node.Placement.LocalBounds, local)) &&
            (node.Clip is null || Contains(node.Clip, local, options)));
    }

    private static bool HitSelf(SnapshotNode node, Point2D local, GeometryQueryOptions options) => node.Mode switch
    {
        HitTestMode.Bounds => Contains(node.Placement.LocalBounds, local),
        HitTestMode.Geometry => node.Geometry is not null && Contains(node.Geometry, local, options),
        _ => false
    };

    private static bool Contains(Rect2D rect, Point2D point) =>
        point.X >= rect.X && point.Y >= rect.Y &&
        point.X - rect.X < rect.Width && point.Y - rect.Y < rect.Height;

    private static bool Contains(Path2D path, Point2D point, GeometryQueryOptions options) =>
        GeometryQueries2D.ClassifyFill(path, point, options) == FillClassification.Inside;

}

internal sealed class SnapshotNode(Visual visual, VisualPlacement placement, Affine2D? inverse,
    int parent, int previousSibling, HitTestMode mode, bool clipToBounds, Path2D? clip, Path2D? geometry)
{
    internal readonly Visual Visual = visual;
    internal readonly ulong TopologyVersion = visual.TopologyVersion;
    internal readonly VisualPlacement Placement = placement;
    internal readonly Affine2D? Inverse = inverse;
    internal readonly int Parent = parent;
    internal readonly int PreviousSibling = previousSibling;
    internal readonly HitTestMode Mode = mode;
    internal readonly bool ClipToBounds = clipToBounds;
    internal readonly Path2D? Clip = clip;
    internal readonly Path2D? Geometry = geometry;
    internal object? InteractionState;
    internal readonly WindowChromeHitRole ChromeRole = WindowChrome.GetHitRole(visual);
    internal int LastChild = -1;
}
