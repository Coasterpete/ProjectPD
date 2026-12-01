using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Layout;

namespace PD.Designer;

internal sealed record DesignDrop(DesignChildSite Site, ImmutableDictionary<string, DesignValue> Properties,
    LayoutElement? Parent, Rect2D Preview);

internal static class DesignPlacement
{
    internal static DesignDrop? Find(DesignerSession session, Point2D point, string typeId,
        Guid? moving, DesignerSurfaceOptions options, bool bypass, double zoom, double displayScale)
    {
        var document = session.Document;
        var design = session.Realization;
        var viewport = design.Snapshot.ViewportSize;
        var artboard = new Rect2D(0, 0, viewport.Width, viewport.Height);
        if (!Contains(artboard, point)) { return null; }
        if (document.Window.Content is null)
        {
            return new(new(document.Window.Id, "content", 0), BuiltInDesignControls.EmptyValues, null, artboard);
        }

        var descriptor = session.Registry.Get(typeId);
        DesignElement probe = moving is { } id ? design.Model.Get(id).Element : BuiltInDesignControls.Empty(typeId);
        for (Visual? hit = design.Snapshot.HitTest(point)?.Visual; hit is not null; hit = hit.Parent)
        {
            if (!design.Ids.TryGetValue(hit, out Guid parentId) || hit is not LayoutElement parent ||
                parentId == moving || IsDescendant(design.Model, parentId, moving) ||
                !design.Snapshot.TryConvertPoint(null, parent, point, out var local) ||
                !design.Snapshot.TryGetPlacement(parent, out var placement)) { continue; }

            var element = design.Model.Get(parentId).Element;
            var parentDescriptor = session.Registry.Get(element.TypeId);
            var slots = parentDescriptor.Slots;
            (string Slot, Rect2D Bounds)? splitTarget = parent is PD.Controls.SplitView split
                ? FindSplitPane(design.Snapshot, split, local, DesignPlacement.Inset(placement.LocalBounds, split.Padding))
                : null;
            if (parent is PD.Controls.SplitView)
            {
                if (splitTarget is not { } target) { continue; }
                slots = [.. slots.Where(slot => slot.Id == target.Slot)];
            }
            foreach (DesignSlotDescriptor slot in slots)
            {
                if (slot.Accepts?.Invoke(probe) == false) { continue; }
                DesignChild[] children = [.. element.Children.Where(child => child.SlotId == slot.Id && child.Element.Id != moving)];
                if (children.Length >= slot.Capacity) { continue; }
                var index = children.Length;
                var content = Inset(placement.LocalBounds, parent.Padding);
                if (parent is Border border) { content = Inset(content, new(border.BorderThickness)); }
                if (!Contains(placement.LocalBounds, local)) { continue; }
                var preview = content;
                var properties = BuiltInDesignControls.EmptyValues;

                switch (slot.Layout)
                {
                    case DesignLayoutKind.Canvas:
                        var pointInContent = new Point2D(local.X - content.X, local.Y - content.Y);
                        Size2D size = descriptor.InitialCanvasSize ?? new(100, 30);
                        if (moving is { } source && design.Snapshot.TryGetPlacement(design.Visuals[source], out var sourcePlacement))
                        {
                            size = new(sourcePlacement.LocalBounds.Width, sourcePlacement.LocalBounds.Height);
                        }
                        var rectangle = new Rect2D(pointInContent.X + content.X, pointInContent.Y + content.Y, size.Width, size.Height);
                        var snap = Snap(design, parent, children, rectangle, options, bypass, zoom, displayScale, content);
                        preview = new(rectangle.X + snap.Delta.X, rectangle.Y + snap.Delta.Y, rectangle.Width, rectangle.Height);
                        properties = BuiltInDesignControls.Values(
                            (BuiltInDesignControls.Left, new DesignLiteral<double>(preview.X - content.X)),
                            (BuiltInDesignControls.Top, new DesignLiteral<double>(preview.Y - content.Y)));
                        break;
                    case DesignLayoutKind.Stack when parent is StackPanel stack:
                        bool horizontal = stack.Orientation == Orientation.Horizontal;
                        double coordinate = horizontal ? local.X : local.Y;
                        double leading = horizontal ? content.X : content.Y;
                        for (int i = 0; i < children.Length; i++)
                        {
                            if (!TryBounds(design.Snapshot, design.Visuals[children[i].Element.Id], parent, out var child)) { continue; }
                            double start = horizontal ? child.X : child.Y, end = horizontal ? child.Right : child.Bottom;
                            if (coordinate < (start + end) / 2)
                            {
                                index = i;
                                leading = start;
                                break;
                            }
                            leading = end;
                        }
                        preview = horizontal ? new(leading, content.Y, 1, content.Height) : new(content.X, leading, content.Width, 1);
                        break;
                    case DesignLayoutKind.Grid when parent is GridPanel grid:
                        if (!grid.TryGetTrackLayout(design.Snapshot, out var tracks)) { continue; }
                        int row = TrackAt(tracks.RowHeights, local.Y - tracks.ContentBounds.Y, out double top);
                        int column = TrackAt(tracks.ColumnWidths, local.X - tracks.ContentBounds.X, out double left);
                        if (row < 0 || column < 0) { continue; }
                        int rowSpan = moving is { } rowId ? GridPanel.GetRowSpan(design.Visuals[rowId]) : 1;
                        int columnSpan = moving is { } columnId ? GridPanel.GetColumnSpan(design.Visuals[columnId]) : 1;
                        if (rowSpan > tracks.RowHeights.Length - row || columnSpan > tracks.ColumnWidths.Length - column)
                        {
                            continue;
                        }
                        preview = new(tracks.ContentBounds.X + left, tracks.ContentBounds.Y + top,
                            Sum(tracks.ColumnWidths, column, columnSpan), Sum(tracks.RowHeights, row, rowSpan));
                        properties = BuiltInDesignControls.Values((BuiltInDesignControls.Row, new DesignLiteral<int>(row)),
                            (BuiltInDesignControls.Column, new DesignLiteral<int>(column)));
                        break;
                    case DesignLayoutKind.Dock when parent is DockPanel dock:
                        var free = RemainingDock(design, dock, children, content);
                        if (!Contains(free, local)) { continue; }
                        var dockPreview = DockPreview(free, local, dock.LastChildFill);
                        preview = dockPreview.Bounds;
                        if (dockPreview.Side is { } side)
                        {
                            if (dock.LastChildFill && index > 0) { index--; }
                            properties = BuiltInDesignControls.Values((BuiltInDesignControls.Dock, new DesignLiteral<DockSide>(side)));
                        }
                        break;
                    case DesignLayoutKind.Single when splitTarget is { } pane:
                        preview = pane.Bounds;
                        break;
                }
                return new(new(parentId, slot.Id, index), properties, parent, preview);
            }
        }
        return null;
    }

    private static (string Slot, Rect2D Bounds)? FindSplitPane(VisualSnapshot snapshot, PD.Controls.SplitView split,
        Point2D point, Rect2D content)
    {
        if (!Contains(content, point)) { return null; }
        if (split.Definition.CollapsedPane == PD.Controls.SplitPane.First) { return ("second", content); }
        if (split.Definition.CollapsedPane == PD.Controls.SplitPane.Second) { return ("first", content); }
        var splitter = split.Children.OfType<GridPanel>().SelectMany(panel => panel.Children)
            .OfType<PD.Controls.GridSplitter>().FirstOrDefault();
        if (splitter is null || !TryBounds(snapshot, splitter, split, out var grip)) { return null; }
        if (split.Definition.Orientation == Orientation.Horizontal)
        {
            if (point.X < grip.X) { return ("first", new(content.X, content.Y, grip.X - content.X, content.Height)); }
            if (point.X >= grip.Right) { return ("second", new(grip.Right, content.Y, content.Right - grip.Right, content.Height)); }
        }
        else
        {
            if (point.Y < grip.Y) { return ("first", new(content.X, content.Y, content.Width, grip.Y - content.Y)); }
            if (point.Y >= grip.Bottom) { return ("second", new(content.X, grip.Bottom, content.Width, content.Bottom - grip.Bottom)); }
        }
        return null;
    }

    private static bool IsDescendant(DesignModel model, Guid node, Guid? ancestor)
    {
        if (ancestor is null) { return false; }
        while (model.Nodes.TryGetValue(node, out var parent))
        {
            if (parent.ParentId == ancestor) { return true; }
            node = parent.ParentId;
        }
        return false;
    }

    private static Rect2D RemainingDock(DesignRealization design, DockPanel parent, DesignChild[] children, Rect2D free)
    {
        int count = parent.LastChildFill ? Math.Max(0, children.Length - 1) : children.Length;
        for (int i = 0; i < count; i++)
        {
            var visual = design.Visuals[children[i].Element.Id];
            if (visual.Visibility == Visibility.Collapsed ||
                !design.Snapshot.TryGetPlacement(visual, out var placement) || placement.DesiredSize is not { } desired) { continue; }
            double width = Math.Min(desired.Width, free.Width);
            double height = Math.Min(desired.Height, free.Height);
            free = DockPanel.GetDock(visual) switch
            {
                DockSide.Left => new(free.X + width, free.Y, free.Width - width, free.Height),
                DockSide.Right => new(free.X, free.Y, free.Width - width, free.Height),
                DockSide.Top => new(free.X, free.Y + height, free.Width, free.Height - height),
                _ => new(free.X, free.Y, free.Width, free.Height - height)
            };
        }
        return free;
    }

    private static (DockSide? Side, Rect2D Bounds) DockPreview(Rect2D content, Point2D local, bool allowFill)
    {
        double width = content.Width / 3, height = content.Height / 3;
        (DockSide Side, double Distance, Rect2D Bounds)[] edges =
        [
            (DockSide.Left, (local.X - content.X) / width, new(content.X, content.Y, width, content.Height)),
            (DockSide.Top, (local.Y - content.Y) / height, new(content.X, content.Y, content.Width, height)),
            (DockSide.Right, (content.Right - local.X) / width, new(content.Right - width, content.Y, width, content.Height)),
            (DockSide.Bottom, (content.Bottom - local.Y) / height, new(content.X, content.Bottom - height, content.Width, height))
        ];
        var nearest = edges.MinBy(edge => edge.Distance);
        return allowFill && nearest.Distance >= 1 ? (null, content) : (nearest.Side, nearest.Bounds);
    }

    private static int TrackAt(ImmutableArray<double> tracks, double position, out double start)
    {
        start = 0;
        if (position < 0) { return -1; }
        for (int i = 0; i < tracks.Length; i++)
        {
            if (position < start + tracks[i]) { return i; }
            start += tracks[i];
        }
        return -1;
    }

    private static double Sum(ImmutableArray<double> values, int start, int count)
    {
        double total = 0;
        for (int index = start; index < start + count; index++) { total += values[index]; }
        return total;
    }

    internal static bool TryBounds(VisualSnapshot snapshot, LayoutElement visual, LayoutElement? basis, out Rect2D bounds)
    {
        bounds = default;
        if (!snapshot.TryGetPlacement(visual, out var placement) || !placement.IsVisible ||
            !TryQuad(snapshot, visual, basis, placement.LocalBounds, out var points)) { return false; }
        double left = points.Min(p => p.X), top = points.Min(p => p.Y);
        bounds = new(left, top, points.Max(p => p.X) - left, points.Max(p => p.Y) - top);
        return true;
    }

    internal static bool TryQuad(VisualSnapshot snapshot, Visual? visual, Visual? basis, Rect2D rect, out Point2D[] points)
    {
        points = [new(rect.X, rect.Y), new(rect.Right, rect.Y), new(rect.Right, rect.Bottom), new(rect.X, rect.Bottom)];
        for (int i = 0; i < points.Length; i++)
        {
            if (!snapshot.TryConvertPoint(visual, basis, points[i], out points[i])) { return false; }
        }
        return true;
    }

    internal static (Vector2D Delta, LineSegment2D[] Guides) Snap(DesignRealization design, LayoutElement parent,
        IEnumerable<DesignChild> siblings, Rect2D bounds, DesignerSurfaceOptions options, bool bypass, double zoom,
        double scale, Rect2D content)
    {
        if (bypass) { return (default, []); }
        double gridX = options.SnapToGrid ? Round(bounds.X - content.X, options.GridSpacing) + content.X - bounds.X : 0;
        double gridY = options.SnapToGrid ? Round(bounds.Y - content.Y, options.GridSpacing) + content.Y - bounds.Y : 0;
        if (!options.SnapToAlignment || !design.Snapshot.TryGetPlacement(parent, out var parentPlacement))
        {
            return (new(gridX, gridY), []);
        }

        Affine2D transform = parentPlacement.LocalToViewport;
        double pixelsX = double.Hypot(transform.M11, transform.M21) * zoom * scale;
        double pixelsY = double.Hypot(transform.M12, transform.M22) * zoom * scale;
        var guideX = (Distance: double.PositiveInfinity, Delta: 0d, Target: 0d);
        var guideY = guideX;
        Compare(content);
        foreach (var sibling in siblings)
        {
            if (TryBounds(design.Snapshot, design.Visuals[sibling.Element.Id], parent, out var siblingBounds))
            {
                Compare(siblingBounds);
            }
        }

        var guides = new List<LineSegment2D>(2);
        if (double.IsFinite(guideX.Distance)) { guides.Add(new(new(guideX.Target, content.Y), new(guideX.Target, content.Bottom))); }
        if (double.IsFinite(guideY.Distance)) { guides.Add(new(new(content.X, guideY.Target), new(content.Right, guideY.Target))); }
        return (new(double.IsFinite(guideX.Distance) ? guideX.Delta : gridX,
            double.IsFinite(guideY.Distance) ? guideY.Delta : gridY), [.. guides]);

        void Compare(Rect2D target)
        {
            CompareAxis(bounds.X, bounds.Width, target.X, target.Width, pixelsX, ref guideX);
            CompareAxis(bounds.Y, bounds.Height, target.Y, target.Height, pixelsY, ref guideY);
        }

        void CompareAxis(double moving, double extent, double target, double size, double pixels,
            ref (double Distance, double Delta, double Target) guide)
        {
            if (pixels <= 0 || !double.IsFinite(pixels)) { return; }
            for (int from = 0; from < 3; from++)
            {
                for (int to = 0; to < 3; to++)
                {
                    double edge = target + size * (to / 2d);
                    double delta = edge - (moving + extent * (from / 2d));
                    double distance = Math.Abs(delta) * pixels;
                    if (distance <= options.AlignmentThresholdPixels && distance < guide.Distance)
                    {
                        guide = (distance, delta, edge);
                    }
                }
            }
        }
    }

    internal static double Round(double coordinate, double spacing)
    {
        double units = coordinate / spacing;
        return double.IsFinite(units) ? Math.Round(units, MidpointRounding.AwayFromZero) * spacing : coordinate;
    }

    internal static Rect2D Inset(Rect2D bounds, Thickness inset) =>
        new(bounds.X + Math.Min(bounds.Width, inset.Left), bounds.Y + Math.Min(bounds.Height, inset.Top),
            Math.Max(0, bounds.Width - inset.Left - inset.Right), Math.Max(0, bounds.Height - inset.Top - inset.Bottom));

    internal static bool Contains(Rect2D rect, Point2D point) =>
        point.X >= rect.X && point.Y >= rect.Y && point.X < rect.Right && point.Y < rect.Bottom;
}
