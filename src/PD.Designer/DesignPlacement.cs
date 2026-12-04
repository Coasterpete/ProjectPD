using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;

namespace PD.Designer;

internal sealed record DesignDrop(DesignChildSite Site, ImmutableDictionary<string, DesignValue> Properties,
    LayoutElement? Parent, Rect2D Preview, Rect2D? Footprint, string Label,
    ImmutableDictionary<string, DesignValue> InitialProperties, LineSegment2D[] Guides);

internal sealed record DesignerInteractionOptions(double? VerticalSpacing = null, Point2D Origin = default,
    bool MatchVisibleGrid = false, bool ContainerEdges = true, bool SiblingEdges = true, bool Centers = true,
    bool EqualSpacing = false, double SmallNudge = 1, double LargeNudge = 10, bool NudgeByGrid = false,
    bool WheelScrolls = false, double WheelStep = 1.18);

internal static class DesignPlacement
{
    internal static DesignDrop? Find(DesignerSession session, Point2D point, string typeId,
        Guid? moving, DesignerSurfaceOptions options, bool bypass, double zoom, double displayScale,
        DesignerInteractionOptions? interaction = null, GridAppearance? gridAppearance = null)
    {
        var document = session.Document;
        var design = session.Realization;
        var viewport = design.Snapshot.ViewportSize;
        var artboard = new Rect2D(0, 0, viewport.Width, viewport.Height);
        if (!Contains(artboard, point)) { return null; }
        var descriptor = session.Registry.Get(typeId);
        DesignElement probe = moving is { } id ? design.Model.Get(id).Element : BuiltInDesignControls.Empty(typeId);
        if (document.Window.Content is null)
        {
            var slot = DesignValues.WindowSlot;
            return Accepts(slot, null, descriptor, probe)
                ? Create(new(document.Window.Id, slot.Id, 0), slot, null, artboard, artboard, "Window content",
                    BuiltInDesignControls.EmptyValues, [])
                : null;
        }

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
                if (!Accepts(slot, parent, descriptor, probe)) { continue; }
                DesignChild[] children = [.. element.Children.Where(child => child.SlotId == slot.Id && child.Element.Id != moving)];
                if (children.Length >= slot.Capacity) { continue; }
                var index = children.Length;
                var content = Inset(placement.LocalBounds, parent.Padding);
                if (parent is Border border) { content = Inset(content, new(border.BorderThickness)); }
                if (!Contains(placement.LocalBounds, local)) { continue; }
                var preview = content;
                var room = content;
                string label = $"{parentDescriptor.DisplayName} / {SlotName(slot.Id)}";
                var properties = BuiltInDesignControls.EmptyValues;
                LineSegment2D[] guides = [];

                switch (slot.Layout)
                {
                    case DesignLayoutKind.Canvas:
                        Size2D size = descriptor.InitialCanvasSize ?? new(100, 30);
                        if (moving is { } source && design.Snapshot.TryGetPlacement(design.Visuals[source], out var sourcePlacement))
                        {
                            size = new(sourcePlacement.LocalBounds.Width, sourcePlacement.LocalBounds.Height);
                        }
                        var rectangle = new Rect2D(local.X, local.Y, size.Width, size.Height);
                        var snap = Snap(design, parent, children, rectangle, options, bypass, zoom, displayScale, content,
                            interaction, gridAppearance);
                        preview = new(rectangle.X + snap.Delta.X, rectangle.Y + snap.Delta.Y, rectangle.Width, rectangle.Height);
                        guides = snap.Guides;
                        room = preview;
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
                            leading = end + stack.Spacing;
                        }
                        preview = horizontal ? new(leading, content.Y, 1, content.Height) : new(content.X, leading, content.Width, 1);
                        room = horizontal
                            ? new(leading, content.Y, Math.Max(0, content.Right - leading), content.Height)
                            : new(content.X, leading, content.Width, Math.Max(0, content.Bottom - leading));
                        label += $" / Position {index + 1}";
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
                        if (moving is null && descriptor.RuntimeType == typeof(GridSplitter))
                        {
                            bool columns = grid.Columns.Length >= 2;
                            if (columns && column == tracks.ColumnWidths.Length - 1) { left -= tracks.ColumnWidths[--column]; }
                            if (!columns && row == tracks.RowHeights.Length - 1) { top -= tracks.RowHeights[--row]; }
                        }
                        preview = new(tracks.ContentBounds.X + left, tracks.ContentBounds.Y + top,
                            Sum(tracks.ColumnWidths, column, columnSpan), Sum(tracks.RowHeights, row, rowSpan));
                        room = preview;
                        properties = BuiltInDesignControls.Values((BuiltInDesignControls.Row, new DesignLiteral<int>(row)),
                            (BuiltInDesignControls.Column, new DesignLiteral<int>(column)));
                        label = $"{parentDescriptor.DisplayName} / Row {row + 1}, column {column + 1}";
                        break;
                    case DesignLayoutKind.Dock when parent is DockPanel dock:
                        var free = RemainingDock(design, dock, children, content);
                        if (!Contains(free, local)) { continue; }
                        var dockPreview = DockPreview(free, local, dock.LastChildFill);
                        preview = dockPreview.Bounds;
                        room = free;
                        if (dockPreview.Side is { } side)
                        {
                            if (dock.LastChildFill && index > 0) { index--; }
                            properties = BuiltInDesignControls.Values((BuiltInDesignControls.Dock, new DesignLiteral<DockSide>(side)));
                        }
                        label = $"{parentDescriptor.DisplayName} / {dockPreview.Side?.ToString() ?? "Remaining space"}";
                        break;
                    case DesignLayoutKind.Single when splitTarget is { } pane:
                        preview = pane.Bounds;
                        room = preview;
                        break;
                }
                return Create(new(parentId, slot.Id, index), slot, parent, preview, room, label, properties, guides);
            }
        }
        return null;

        DesignDrop Create(DesignChildSite site, DesignSlotDescriptor slot, LayoutElement? parent, Rect2D region,
            Rect2D room, string label, ImmutableDictionary<string, DesignValue> properties, LineSegment2D[] guides)
        {
            var initial = moving is null && session.Registry.IsBuiltIn
                ? StarterProperties(descriptor, slot, parent, properties, room) : BuiltInDesignControls.EmptyValues;
            var footprint = Footprint(room, slot.Layout == DesignLayoutKind.Dock ? region : room, initial);
            if (slot.Id == "context-menu") { label += " (attached)"; }
            return new(site, properties, parent, region, footprint, label, initial, guides);
        }
    }

    internal static bool Accepts(DesignSlotDescriptor slot, LayoutElement? owner, DesignControlDescriptor descriptor,
        DesignElement child) => owner is not MenuItem { Kind: MenuItemKind.Separator } &&
        slot.Accepts?.Invoke(child) != false && (descriptor.RuntimeType switch
        {
            var type when type == typeof(ContextMenu) => slot.Id == "context-menu",
            var type when type == typeof(MenuItem) => slot.Id == "items" && owner is MenuBar or MenuItem or ContextMenu,
            var type when type == typeof(GridSplitter) => owner is GridPanel grid && slot.Layout == DesignLayoutKind.Grid &&
                (grid.Columns.Length >= 2 || grid.Rows.Length >= 2),
            _ => true
        });

    internal static string? PlacementHint(DesignControlDescriptor descriptor) => descriptor.TypeId switch
    {
        "pd.menu-item" => "Place in a menu bar, context menu, or another menu item's Items slot.",
        "pd.context-menu" => "Select its owner in Hierarchy and use the Context menu slot.",
        "pd.grid-splitter" => "Place in a GridPanel with at least two rows or columns.",
        "pd.window-title-bar" => "Place at the top of the window. Set window chrome to Custom for caption actions.",
        _ => null
    };

    internal static string SlotName(string id) => id switch
    {
        "context-menu" => "Context menu", "first" => "First pane", "second" => "Second pane",
        "tabs" => "Tabs", "panes" => "Panes", "items" => "Items", "children" => "Children", "content" => "Content", _ => id
    };

    internal static ImmutableDictionary<string, DesignValue> StarterProperties(DesignControlDescriptor descriptor,
        DesignSlotDescriptor slot, LayoutElement? owner, ImmutableDictionary<string, DesignValue> placement,
        Rect2D? room = null)
    {
        var result = BuiltInDesignControls.EmptyValues;
        if (descriptor.RuntimeType == typeof(GridSplitter) && owner is GridPanel grid)
        {
            bool columns = grid.Columns.Length >= 2;
            string axis = columns ? BuiltInDesignControls.Column : BuiltInDesignControls.Row;
            int track = placement.GetValueOrDefault(axis)?.LiteralValue is int index ? index : 0;
            return BuiltInDesignControls.Values(
                ("axis", new DesignLiteral<GridResizeAxis>(columns ? GridResizeAxis.Columns : GridResizeAxis.Rows)),
                ("track-index", new DesignLiteral<int>(track)),
                (columns ? BuiltInDesignControls.Width : BuiltInDesignControls.Height, new DesignLiteral<double?>(12)),
                (columns ? "horizontal-alignment" : "vertical-alignment", new DesignLiteral<LayoutAlignment>(LayoutAlignment.End)));
        }
        if (slot.Layout == DesignLayoutKind.Canvas || slot.Id is "context-menu" or "tabs" or "panes" ||
            descriptor.RuntimeType == typeof(MenuItem) || descriptor.InitialCanvasSize is not { } size) { return result; }

        bool container = descriptor.Category == "Layout" || descriptor.RuntimeType == typeof(WorkspaceHost) ||
            descriptor.RuntimeType == typeof(TabControl);
        bool strip = descriptor.RuntimeType == typeof(MenuBar) || descriptor.RuntimeType == typeof(ToolBar) ||
            descriptor.RuntimeType == typeof(StatusBar) || descriptor.RuntimeType == typeof(WindowTitleBar);
        var side = placement.GetValueOrDefault(BuiltInDesignControls.Dock)?.LiteralValue as DockSide?;
        if (slot.Layout == DesignLayoutKind.Dock && side is null && owner is DockPanel { LastChildFill: false }) { side = DockSide.Left; }
        bool verticalEdge = side is DockSide.Left or DockSide.Right;
        bool horizontalEdge = side is DockSide.Top or DockSide.Bottom;
        bool horizontalStack = slot.Layout == DesignLayoutKind.Stack && owner is StackPanel { Orientation: Orientation.Horizontal };
        bool verticalStack = slot.Layout == DesignLayoutKind.Stack && !horizontalStack;
        if (verticalEdge || horizontalStack || !container && !strip)
        {
            Add(BuiltInDesignControls.Width, size.Width, room?.Width);
        }
        if (horizontalEdge || verticalStack || !container && (!strip || !verticalEdge))
        {
            Add(BuiltInDesignControls.Height, size.Height, room?.Height);
        }
        if (side is DockSide.Right or DockSide.Bottom)
        {
            // The first child can occupy the fill slot until a sibling is added. Keep its previewed edge.
            result = result.Add(side == DockSide.Right ? "horizontal-alignment" : "vertical-alignment",
                new DesignLiteral<LayoutAlignment>(LayoutAlignment.End));
        }
        return result;

        void Add(string property, double preferred, double? available)
        {
            if (descriptor.Properties.Any(item => item.Id == property))
            {
                result = result.Add(property, new DesignLiteral<double?>(available is > 0 ? Math.Min(preferred, available.Value) : preferred));
            }
        }
    }

    private static Rect2D? Footprint(Rect2D room, Rect2D region, ImmutableDictionary<string, DesignValue> values)
    {
        if (values.IsEmpty) { return null; }
        double width = values.GetValueOrDefault(BuiltInDesignControls.Width)?.LiteralValue as double? ?? region.Width;
        double height = values.GetValueOrDefault(BuiltInDesignControls.Height)?.LiteralValue as double? ?? region.Height;
        bool right = region.X > room.X || values.GetValueOrDefault("horizontal-alignment")?.LiteralValue is LayoutAlignment.End;
        bool bottom = region.Y > room.Y || values.GetValueOrDefault("vertical-alignment")?.LiteralValue is LayoutAlignment.End;
        return new(right ? region.Right - width : region.X, bottom ? region.Bottom - height : region.Y, width, height);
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

    internal static bool IsDescendant(DesignModel model, Guid node, Guid? ancestor)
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
        double scale, Rect2D content, DesignerInteractionOptions? interaction = null, GridAppearance? gridAppearance = null)
    {
        if (bypass) { return (default, []); }
        var lattice = Lattice(design, parent, options, interaction, gridAppearance, content);
        double gridX = options.SnapToGrid ? SnapAxis(bounds.X, lattice.Origin.X, lattice.Step.X) - bounds.X : 0;
        double gridY = options.SnapToGrid ? SnapAxis(bounds.Y, lattice.Origin.Y, lattice.Step.Y) - bounds.Y : 0;
        if (!options.SnapToAlignment || !design.Snapshot.TryGetPlacement(parent, out var parentPlacement))
        {
            return (new(gridX, gridY), []);
        }

        Affine2D transform = parentPlacement.LocalToViewport;
        double pixelsX = double.Hypot(transform.M11, transform.M21) * zoom * scale;
        double pixelsY = double.Hypot(transform.M12, transform.M22) * zoom * scale;
        var guideX = (Distance: double.PositiveInfinity, Delta: 0d, Target: 0d);
        var guideY = guideX;
        if (interaction?.ContainerEdges != false) { Compare(content); }
        List<Rect2D>? otherBounds = interaction?.EqualSpacing == true ? [] : null;
        foreach (var sibling in siblings)
        {
            if (TryBounds(design.Snapshot, design.Visuals[sibling.Element.Id], parent, out var siblingBounds))
            {
                if (interaction?.SiblingEdges != false) { Compare(siblingBounds); }
                otherBounds?.Add(siblingBounds);
            }
        }
        if (otherBounds is { Count: >= 2 })
        {
            EqualGaps(otherBounds.Where(other => other.Y <= bounds.Bottom && other.Bottom >= bounds.Y)
                .Select(other => (other.X, other.Right)), bounds.X, bounds.Width, pixelsX, ref guideX);
            EqualGaps(otherBounds.Where(other => other.X <= bounds.Right && other.Right >= bounds.X)
                .Select(other => (other.Y, other.Bottom)), bounds.Y, bounds.Height, pixelsY, ref guideY);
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
                if (from == 1 && interaction?.Centers == false) { continue; }
                for (int to = 0; to < 3; to++)
                {
                    if (to == 1 && interaction?.Centers == false) { continue; }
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

        void EqualGaps(IEnumerable<(double Start, double End)> ranges, double moving, double extent, double pixels,
            ref (double Distance, double Delta, double Target) guide)
        {
            if (pixels <= 0 || !double.IsFinite(pixels)) { return; }
            (double Start, double End)? before = null;
            foreach (var after in ranges.OrderBy(range => range.Start))
            {
                if (before is { } prior && after.Start >= prior.End)
                {
                    double gap = after.Start - prior.End;
                    Test(prior.Start - gap - extent, ref guide);
                    Test(after.End + gap, ref guide);
                    if (gap >= extent) { Test(prior.End + (gap - extent) / 2, ref guide); }
                }
                before = after;
            }

            void Test(double target, ref (double Distance, double Delta, double Target) best)
            {
                double delta = target - moving, distance = Math.Abs(delta) * pixels;
                if (distance <= options.AlignmentThresholdPixels && distance < best.Distance)
                {
                    best = (distance, delta, target);
                }
            }
        }
    }

    internal static (Point2D Origin, Vector2D Step) Lattice(DesignRealization design, LayoutElement parent,
        DesignerSurfaceOptions options, DesignerInteractionOptions? interaction, GridAppearance? grid, Rect2D content)
    {
        if (interaction?.MatchVisibleGrid == true && grid is { IsValid: true } &&
            design.Snapshot.TryGetPlacement(parent, out var placement) &&
            placement.LocalToViewport is { M11: 1, M22: 1, M12: 0, M21: 0 } translation)
        {
            return (new(grid.Origin.X + grid.Offset.X - translation.OffsetX, grid.Origin.Y + grid.Offset.Y - translation.OffsetY),
                new(grid.HorizontalSpacing / grid.HorizontalSubdivisions, grid.VerticalSpacing / grid.VerticalSubdivisions));
        }
        Point2D origin = interaction?.Origin ?? default;
        return (new(content.X + origin.X, content.Y + origin.Y), new(options.GridSpacing, interaction?.VerticalSpacing ?? options.GridSpacing));
    }

    private static double SnapAxis(double coordinate, double origin, double spacing)
    {
        double rounded = Round(coordinate - origin, spacing) + origin;
        return double.IsFinite(rounded) ? rounded : coordinate;
    }

    internal static double Round(double coordinate, double spacing)
    {
        double units = coordinate / spacing;
        double rounded = Math.Round(units, MidpointRounding.AwayFromZero) * spacing;
        return double.IsFinite(rounded) ? rounded : coordinate;
    }

    internal static Rect2D Inset(Rect2D bounds, Thickness inset) =>
        new(bounds.X + Math.Min(bounds.Width, inset.Left), bounds.Y + Math.Min(bounds.Height, inset.Top),
            Math.Max(0, bounds.Width - inset.Left - inset.Right), Math.Max(0, bounds.Height - inset.Top - inset.Bottom));

    internal static bool Contains(Rect2D rect, Point2D point) =>
        point.X >= rect.X && point.Y >= rect.Y && point.X < rect.Right && point.Y < rect.Bottom;
}
