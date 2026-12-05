using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;

namespace PD.Designer;

internal enum CanvasAlignment { Left, HorizontalCenter, Right, Top, VerticalCenter, Bottom }

public sealed partial class DesignerSurface
{
    private static readonly StrokeStyle OutlineStroke = new(1.25);
    private static readonly StrokeStyle GuideStroke = new(0.75);
    private const double HandleSize = 7;

    private Gesture? _gesture;
    private GestureDraft? _draft;
    private Rect2D? _marquee;

    public bool TryBeginToolboxDrag(string typeId, PointerEventArgs press)
    {
        _session.VerifyLive();
        ArgumentNullException.ThrowIfNull(press);
        if (Mode != DesignerMode.Design || !_session.Registry.TryGet(typeId, out _) ||
            press.ChangedButton != PointerButton.Primary || !TryFrame(out var frame)) { return false; }

        return Begin(press, frame, GestureKind.Toolbox, typeId: typeId);
    }

    public bool CancelGesture()
    {
        _session.VerifyLive();
        if (_gesture is not { } gesture) { return false; }
        ClearGesture(restorePan: true);
        _ = Input?.CancelDrag(gesture.Pointer, this);
        return true;
    }

    private void Press(object? sender, PointerEventArgs args)
    {
        if (Mode != DesignerMode.Design || _gesture is not null || !TryFrame(out var frame) ||
            !frame.Shell.TryConvertPoint(null, this, args.Position, out var local) ||
            !DesignPlacement.Contains(frame.SurfaceBounds, local)) { return; }

        if (args.ChangedButton == PointerButton.Middle)
        {
            Begin(args, frame, GestureKind.Pan);
            return;
        }
        if (args.ChangedButton != PointerButton.Primary) { return; }

        Point2D document = frame.Inverse.Transform(args.Position);
        _ = Input?.TryFocus(this);
        var selected = _session.SelectedIds;
        bool multiple = (args.Sample.Modifiers & KeyModifiers.Control) != 0;
        if (!multiple && selected.Length == 1 && TryFindHandle(selected[0], local) is { } handle)
        {
            Begin(args, frame, GestureKind.Resize, selected[0], handle: handle);
            return;
        }

        Guid? hit = Hit(document);
        var design = _session.Realization;
        if (_session.Document.Window.Content is { } root && (hit is null || hit == root.Id) &&
            design.Visuals[root.Id] is Canvas canvas && design.Snapshot.TryGetPlacement(canvas, out var rootPlacement) &&
            rootPlacement.IsVisible && design.Snapshot.TryConvertPoint(null, canvas, document, out var canvasPoint) &&
            DesignPlacement.Contains(rootPlacement.LocalBounds, canvasPoint) && Begin(args, frame, GestureKind.Marquee, root.Id))
        {
            return;
        }
        if (hit is null)
        {
            var size = _session.Document.Window.ClientSize;
            if (!multiple)
            {
                _session.TrySelect(DesignPlacement.Contains(new(0, 0, size.Width, size.Height), document)
                    ? [_session.Document.Window.Id] : []);
            }
            args.Handled = true;
            return;
        }

        Guid id = hit.Value;
        if (multiple)
        {
            var window = _session.Document.Window.Id;
            _session.TrySelect(selected.Contains(id) ? selected.Remove(id) : [.. selected.Where(item => item != window), id]);
            args.Handled = true;
            return;
        }

        if (args.ClickCount == 2 && ElementActivated is { } activated)
        {
            // The first click selected and released without a drag. A handled second click opens authoring commands.
            var activation = new DesignerActivation(id, local, placeholder: false);
            activated(this, activation);
            if (activation.Handled)
            {
                if (selected.Length != 1 || selected[0] != id) { _session.TrySelect([id]); }
                args.Handled = true;
                return;
            }
        }

        if (!selected.Contains(id)) { _session.TrySelect([id]); }
        args.Handled = true;
        var placeholder = _layer is Artboard board && board.PlaceholderAt(document) is { } badge && badge.Id == id ? badge.MenuAnchor : (Point2D?)null;
        if (Begin(args, frame, GestureKind.Move, id) && placeholder is not null && _gesture is { } started)
        {
            _gesture = started with { PlaceholderAnchor = placeholder };
        }
    }

    private void Hover(object? sender, PointerEventArgs args)
    {
        CursorShape? cursor = null;
        if (Mode == DesignerMode.Design && _gesture is null && _layer is Artboard board && TryFrame(out var frame) &&
            board.PlaceholderAt(frame.Inverse.Transform(args.Position)) is not null)
        {
            cursor = CursorShape.Hand;
        }
        if (Cursor != cursor) { Cursor = cursor; }
    }

    private Guid? Hit(Point2D document)
    {
        var realization = _session.Realization;
        for (Visual? visual = realization.Snapshot.HitTest(document)?.Visual; visual is not null; visual = visual.Parent)
        {
            if (!realization.Ids.TryGetValue(visual, out Guid id)) { continue; }
            if (visual is TextBlock && realization.Model.Get(id) is { Edge.SlotId: "content" } node &&
                realization.Visuals.GetValueOrDefault(node.ParentId) is ButtonBase)
            {
                return node.ParentId;
            }
            return id;
        }
        return null;
    }

    private bool Begin(PointerEventArgs args, PresentedFrame frame, GestureKind kind,
        Guid id = default, string? typeId = null, ResizeHandle? handle = null)
    {
        if (_gesture is not null || Input is not { } input || !input.TryBeginDrag(args.Sample.Id, this, args.ChangedButton))
        {
            return false;
        }

        _ = input.TryFocus(this);
        _gesture = new(kind, args.Sample.Id, frame, args.Position, _view, _session.SelectedIds, id, typeId, handle,
            (args.Sample.Modifiers & KeyModifiers.Control) != 0);
        LastInteractionError = null;
        args.Handled = true;
        return true;
    }

    private void UpdateGesture(Point2D viewport)
    {
        if (_gesture is not { } gesture) { return; }
        if (!TryFrame(out var frame) || frame.Layer != gesture.Frame.Layer ||
            frame.Revision != gesture.Frame.Revision || frame.SurfaceBounds != gesture.Frame.SurfaceBounds ||
            frame.SurfaceTransform != gesture.Frame.SurfaceTransform ||
            gesture.Kind != GestureKind.Pan && frame.Transform != gesture.Frame.Transform)
        {
            CancelGesture();
            return;
        }

        try
        {
            if (gesture.Kind == GestureKind.Pan)
            {
                if (frame.Shell.TryConvertPoint(null, this, viewport, out var end) &&
                    frame.Shell.TryConvertPoint(null, this, gesture.StartPointer, out var start))
                {
                    ApplyView(gesture.StartView with { Pan = gesture.StartView.Pan + (end - start) });
                }
                return;
            }

            Vector2D travel = viewport - gesture.StartPointer;
            if (double.Hypot(travel.X, travel.Y) * _displayScale < 3)
            {
                SetDraft(null);
                SetMarquee(null);
                return;
            }
            if (!gesture.Moved) { _gesture = gesture with { Moved = true }; }
            Point2D startDocument = gesture.Frame.Inverse.Transform(gesture.StartPointer);
            Point2D endDocument = gesture.Frame.Inverse.Transform(viewport);
            if (gesture.Kind == GestureKind.Marquee)
            {
                var size = _session.Realization.Snapshot.ViewportSize;
                double x = Math.Clamp(endDocument.X, 0, size.Width);
                double y = Math.Clamp(endDocument.Y, 0, size.Height);
                SetMarquee(new(Math.Min(startDocument.X, x), Math.Min(startDocument.Y, y),
                    Math.Abs(startDocument.X - x), Math.Abs(startDocument.Y - y)));
                return;
            }
            if (!frame.Shell.TryConvertPoint(null, this, viewport, out var local) ||
                !DesignPlacement.Contains(frame.SurfaceBounds, local))
            {
                SetDraft(null);
                return;
            }

            KeyModifiers modifiers = Input?.GetPointerState(gesture.Pointer)?.Sample.Modifiers ?? KeyModifiers.None;
            bool bypass = (modifiers & KeyModifiers.Shift) != 0;
            SetDraft(gesture.Kind switch
            {
                GestureKind.Toolbox => MakeDrop(endDocument, gesture.TypeId!, bypass),
                GestureKind.Move => MoveDraft(gesture, startDocument, endDocument, bypass, (modifiers & KeyModifiers.Alt) != 0),
                GestureKind.Resize => ResizeDraft(gesture, startDocument, endDocument, bypass),
                _ => null
            });
        }
        catch (Exception error) when (error is ArgumentException or OverflowException or DesignRejection)
        {
            LastInteractionError = error.Message;
            SetDraft(null);
            SetMarquee(null);
        }
    }

    private void CompleteGesture(Point2D viewport)
    {
        if (_gesture is null) { return; }
        UpdateGesture(viewport);
        if (_gesture is not { } gesture) { return; }
        var draft = _draft;
        var marquee = _marquee;
        ClearGesture(restorePan: false);
        if (gesture.Kind == GestureKind.Marquee)
        {
            if (marquee is { } area) { SelectMarquee(gesture, area); }
            else if (!gesture.Moved && !gesture.Additive) { _session.TrySelect([_session.Document.Window.Id]); }
        }
        else if (draft is not null)
        {
            _session.TryApply(draft.Edit, out var failure);
            LastInteractionError = failure;
        }
        else if (gesture.Kind == GestureKind.Move && !gesture.Moved && gesture.Selection.Length > 1)
        {
            _session.TrySelect([gesture.Id]);
        }
        InteractionFinished?.Invoke(this, EventArgs.Empty);
        // A click that stays on a resource placeholder opens its commands. A drag still moves the control.
        if (gesture is { Kind: GestureKind.Move, Moved: false, PlaceholderAnchor: { } below } && Mode == DesignerMode.Design &&
            _session.Realization.Model.Nodes.ContainsKey(gesture.Id) &&
            gesture.Frame.Shell.TryConvertPoint(null, this, gesture.Frame.Transform.Transform(below), out var anchor))
        {
            ElementActivated?.Invoke(this, new(gesture.Id, anchor, placeholder: true));
        }
    }

    private void ClearGesture(bool restorePan)
    {
        var active = _gesture;
        _gesture = null;
        if (restorePan && active is { Kind: GestureKind.Pan }) { ApplyView(active.StartView); }
        SetDraft(null);
        SetMarquee(null);
    }

    private void SetMarquee(Rect2D? marquee)
    {
        if (_marquee == marquee) { return; }
        _marquee = marquee;
        _adornments.InvalidateRender();
    }

    private void SelectMarquee(Gesture gesture, Rect2D area)
    {
        var design = _session.Realization;
        var selection = gesture.Additive
            ? gesture.Selection.Where(id => id != _session.Document.Window.Id && id != gesture.Id).ToList() : [];
        var seen = selection.ToHashSet();
        foreach (var child in design.Model.Get(gesture.Id).Element.Children)
        {
            Guid id = child.Element.Id;
            var visual = design.Visuals[id];
            if (design.Model.Get(id).Slot.Layout != DesignLayoutKind.Canvas ||
                !design.Snapshot.TryGetPlacement(visual, out var placement) || !placement.IsVisible) { continue; }
            var bounds = design.Snapshot.GetClippedBounds(visual, placement.LocalBounds);
            if (bounds.Width > 0 && bounds.Height > 0 && area.Width > 0 && area.Height > 0 &&
                area.X < bounds.Right && area.Right > bounds.X && area.Y < bounds.Bottom && area.Bottom > bounds.Y && seen.Add(id))
            {
                selection.Add(id);
            }
        }
        _session.TrySelect([.. selection]);
    }

    private void SetDraft(GestureDraft? draft)
    {
        if (_draft is null && draft is null) { return; }
        _draft = draft;
        _adornments.InvalidateRender();
    }

    private GestureDraft? MakeDrop(Point2D document, string typeId, bool bypass)
    {
        var drop = DesignPlacement.Find(_session, document, typeId, null, _options, bypass, _view.Zoom, _displayScale, InteractionOptions, _artboardGrid);
        LastInteractionError = drop is null ? DesignPlacement.PlacementHint(_session.Registry.Get(typeId)) ??
            "No available slot here. Select a container in Hierarchy to view placement options." : null;
        return drop is null ? null : DropDraft(new DesignEdit.Place(typeId, drop.Site,
            drop.Properties.SetItems(drop.InitialProperties)), drop);
    }

    private GestureDraft? MoveDraft(Gesture gesture, Point2D start, Point2D end, bool bypass, bool reparent)
    {
        var design = _session.Realization;
        var node = design.Model.Get(gesture.Id);
        if (!reparent && node.Slot.Layout == DesignLayoutKind.Canvas && design.Visuals[node.ParentId] is Canvas canvas &&
            design.Snapshot.TryConvertPoint(null, canvas, start, out var startLocal) &&
            design.Snapshot.TryConvertPoint(null, canvas, end, out var endLocal) &&
            design.Snapshot.TryGetPlacement(canvas, out var canvasPlacement))
        {
            var group = gesture.Selection.Contains(gesture.Id) && TryCanvasSelection(gesture.Selection, out var sharedCanvas) &&
                ReferenceEquals(canvas, sharedCanvas)
                ? gesture.Selection : [gesture.Id];
            if (!DesignPlacement.TryBounds(design.Snapshot, design.Visuals[gesture.Id], canvas, out var moving))
            {
                return null;
            }
            foreach (Guid item in group)
            {
                if (item == gesture.Id || !DesignPlacement.TryBounds(design.Snapshot, design.Visuals[item], canvas, out var bounds)) { continue; }
                double x = Math.Min(moving.X, bounds.X), y = Math.Min(moving.Y, bounds.Y);
                moving = new(x, y, Math.Max(moving.Right, bounds.Right) - x, Math.Max(moving.Bottom, bounds.Bottom) - y);
            }
            Vector2D delta = endLocal - startLocal;
            var rectangle = new Rect2D(moving.X + delta.X, moving.Y + delta.Y, moving.Width, moving.Height);
            var others = design.Model.Get(node.ParentId).Element.Children.Where(child => !group.Contains(child.Element.Id));
            var content = DesignPlacement.Inset(canvasPlacement.LocalBounds, canvas.Padding);
            var snap = DesignPlacement.Snap(design, canvas, others, rectangle, _options, bypass, _view.Zoom, _displayScale,
                content, InteractionOptions, _artboardGrid);
            delta += snap.Delta;
            var edit = CanvasMove(group, delta);
            var outlines = new List<Point2D[]>();
            foreach (Guid item in group)
            {
                LayoutElement visual = design.Visuals[item];
                if (!design.Snapshot.TryGetPlacement(visual, out var child) || !child.IsVisible ||
                    !DesignPlacement.TryQuad(design.Snapshot, visual, canvas, child.LocalBounds, out var quad)) { continue; }
                for (int i = 0; i < quad.Length; i++) { quad[i] += delta; }
                if (ConvertQuad(design.Snapshot, canvas, quad)) { outlines.Add(quad); }
            }
            return new(edit, [.. outlines], ToDocumentLines(design.Snapshot, canvas, snap.Guides));
        }

        var drop = DesignPlacement.Find(_session, end, node.Element.TypeId, gesture.Id, _options, bypass, _view.Zoom, _displayScale,
            InteractionOptions, _artboardGrid);
        if (drop is null) { return null; }
        var site = drop.Site;
        if (site.ParentId == node.ParentId && site.SlotId == node.Edge?.SlotId &&
            node.Slot.Layout is DesignLayoutKind.Grid or DesignLayoutKind.Overlay)
        {
            site = site with { Index = design.Model.Get(node.ParentId).Element.Children
                .Where(child => child.SlotId == site.SlotId).TakeWhile(child => child.Element.Id != gesture.Id).Count() };
        }
        return DropDraft(new DesignEdit.Batch("Move element",
            [new DesignEdit.MoveTo(gesture.Id, site), .. drop.Properties.Select(pair =>
                new DesignEdit.SetProperty(gesture.Id, pair.Key, pair.Value))]), drop);
    }

    private DesignEdit CanvasMove(ImmutableArray<Guid> selection, Vector2D delta)
    {
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        foreach (Guid id in selection)
        {
            AddCanvasOffset(edits, id, delta);
        }
        return new DesignEdit.Batch("Move controls", edits.ToImmutable());
    }

    private void AddCanvasOffset(ImmutableArray<DesignEdit>.Builder edits, Guid id, Vector2D delta)
    {
        var visual = _session.Realization.Visuals[id];
        if (delta.X != 0)
        {
            edits.Add(new DesignEdit.SetProperty(id, BuiltInDesignControls.Left,
                new DesignLiteral<double>(Canvas.GetLeft(visual) + delta.X)));
        }
        if (delta.Y != 0)
        {
            edits.Add(new DesignEdit.SetProperty(id, BuiltInDesignControls.Top,
                new DesignLiteral<double>(Canvas.GetTop(visual) + delta.Y)));
        }
    }

    private bool TryCanvasSelection(ImmutableArray<Guid> ids, out Canvas? canvas)
    {
        canvas = null;
        var design = _session.Realization;
        if (ids.IsEmpty || !design.Model.Nodes.TryGetValue(ids[0], out var first) ||
            first.Slot.Layout != DesignLayoutKind.Canvas || design.Visuals[first.ParentId] is not Canvas owner ||
            ids.Any(id => !design.Model.Nodes.TryGetValue(id, out var node) || node.ParentId != first.ParentId ||
                node.Slot.Layout != DesignLayoutKind.Canvas)) { return false; }
        canvas = owner;
        return true;
    }

    internal DesignEdit? CreateAlignmentEdit(CanvasAlignment alignment)
    {
        var selection = _session.SelectedIds;
        if (selection.Length < 2 || !TryCanvasSelection(selection, out var canvas)) { return null; }
        var design = _session.Realization;
        Guid primary = selection[^1];
        if (!DesignPlacement.TryBounds(design.Snapshot, design.Visuals[primary], canvas, out var anchor)) { return null; }
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        foreach (Guid id in selection.AsSpan()[..^1])
        {
            if (!DesignPlacement.TryBounds(design.Snapshot, design.Visuals[id], canvas, out var bounds)) { return null; }
            Vector2D delta = alignment switch
            {
                CanvasAlignment.Left => new(anchor.X - bounds.X, 0),
                CanvasAlignment.HorizontalCenter => new((anchor.X - bounds.X) + (anchor.Width - bounds.Width) / 2, 0),
                CanvasAlignment.Right => new(anchor.Right - bounds.Right, 0),
                CanvasAlignment.Top => new(0, anchor.Y - bounds.Y),
                CanvasAlignment.VerticalCenter => new(0, (anchor.Y - bounds.Y) + (anchor.Height - bounds.Height) / 2),
                CanvasAlignment.Bottom => new(0, anchor.Bottom - bounds.Bottom),
                _ => throw new ArgumentOutOfRangeException(nameof(alignment))
            };
            AddCanvasOffset(edits, id, delta);
        }
        return new DesignEdit.Batch("Align controls", edits.ToImmutable());
    }

    internal DesignEdit.Duplicate CreateDuplicateEdit()
    {
        const double offset = 16;
        var selection = _session.SelectedIds;
        var design = _session.Realization;
        var positions = ImmutableDictionary.CreateBuilder<Guid, Point2D>();
        foreach (Guid id in selection)
        {
            if (design.Model.Nodes.TryGetValue(id, out var node) && node.Slot.Layout == DesignLayoutKind.Canvas)
            {
                LayoutElement visual = design.Visuals[id];
                positions.Add(id, new(Canvas.GetLeft(visual) + offset, Canvas.GetTop(visual) + offset));
            }
        }
        return new(selection) { CanvasPositions = positions.ToImmutable() };
    }

    private GestureDraft? ResizeDraft(Gesture gesture, Point2D start, Point2D end, bool bypass)
    {
        var handle = gesture.Handle!.Value;
        var design = _session.Realization;
        var visual = design.Visuals[gesture.Id];
        if (!design.Snapshot.TryGetPlacement(visual, out var placement) ||
            !design.Snapshot.TryConvertPoint(null, visual, start, out var startLocal) ||
            !design.Snapshot.TryConvertPoint(null, visual, end, out var endLocal)) { return null; }

        var old = placement.LocalBounds;
        Vector2D delta = endLocal - startLocal;
        double width = old.Width + handle.X * delta.X;
        double height = old.Height + handle.Y * delta.Y;
        var node = design.Model.Get(gesture.Id);
        var canvas = node.Slot.Layout == DesignLayoutKind.Canvas ? (Canvas)design.Visuals[node.ParentId] : null;
        if (!bypass && _options.SnapToGrid)
        {
            var spacing = canvas is null ? new Vector2D(_options.GridSpacing, InteractionOptions.VerticalSpacing ?? _options.GridSpacing) :
                DesignPlacement.Lattice(design, canvas, _options, InteractionOptions, _artboardGrid, default).Step;
            if (handle.X != 0 && delta.X != 0) { width = DesignPlacement.Round(width, spacing.X); }
            if (handle.Y != 0 && delta.Y != 0) { height = DesignPlacement.Round(height, spacing.Y); }
        }
        width = Math.Clamp(width, visual.MinWidth, visual.MaxWidth ?? double.MaxValue);
        height = Math.Clamp(height, visual.MinHeight, visual.MaxHeight ?? double.MaxValue);
        double left = handle.X < 0 ? old.Width - width : 0;
        double top = handle.Y < 0 ? old.Height - height : 0;
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        if (handle.X != 0 && width != old.Width)
        {
            edits.Add(new DesignEdit.SetProperty(gesture.Id, BuiltInDesignControls.Width, new DesignLiteral<double?>(width)));
        }
        if (handle.Y != 0 && height != old.Height)
        {
            edits.Add(new DesignEdit.SetProperty(gesture.Id, BuiltInDesignControls.Height, new DesignLiteral<double?>(height)));
        }
        if (canvas is not null && (left != 0 || top != 0) &&
            design.Snapshot.TryConvertPoint(visual, canvas, default, out var origin) &&
            design.Snapshot.TryConvertPoint(visual, canvas, new(left, top), out var anchor))
        {
            Vector2D shift = anchor - origin;
            if (shift.X != 0)
            {
                edits.Add(new DesignEdit.SetProperty(gesture.Id, BuiltInDesignControls.Left,
                    new DesignLiteral<double>(Canvas.GetLeft(visual) + shift.X)));
            }
            if (shift.Y != 0)
            {
                edits.Add(new DesignEdit.SetProperty(gesture.Id, BuiltInDesignControls.Top,
                    new DesignLiteral<double>(Canvas.GetTop(visual) + shift.Y)));
            }
        }
        if (edits.Count == 0 || !DesignPlacement.TryQuad(design.Snapshot, visual, null, new(left, top, width, height), out var quad))
        {
            return null;
        }
        return new(new DesignEdit.Batch("Resize control", edits.ToImmutable()), [quad], [],
            Label: FormattableString.Invariant($"{width:G8} × {height:G8}"));
    }

    private GestureDraft? DropDraft(DesignEdit edit, DesignDrop drop)
    {
        var snapshot = _session.Realization.Snapshot;
        if (!DesignPlacement.TryQuad(snapshot, drop.Parent, null, drop.Preview, out var region)) { return null; }
        Point2D[]? footprint = drop.Footprint is { } bounds &&
            DesignPlacement.TryQuad(snapshot, drop.Parent, null, bounds, out var quad) ? quad : null;
        return new(edit, [region], drop.Parent is { } parent ? ToDocumentLines(snapshot, parent, drop.Guides) : [], footprint, drop.Label);
    }

    private static LineSegment2D[] ToDocumentLines(VisualSnapshot snapshot, Visual visual, IEnumerable<LineSegment2D> lines)
    {
        var result = new List<LineSegment2D>();
        foreach (var line in lines)
        {
            if (snapshot.TryConvertPoint(visual, null, line.Start, out var start) &&
                snapshot.TryConvertPoint(visual, null, line.End, out var end))
            {
                result.Add(new(start, end));
            }
        }
        return [.. result];
    }

    private static bool ConvertQuad(VisualSnapshot snapshot, Visual visual, Point2D[] quad)
    {
        for (int index = 0; index < quad.Length; index++)
        {
            if (!snapshot.TryConvertPoint(visual, null, quad[index], out quad[index])) { return false; }
        }
        return true;
    }

    private void Wheel(object? sender, PointerEventArgs args)
    {
        if (Mode != DesignerMode.Design || _gesture is not null || args.WheelDeltaY == 0 && args.WheelDeltaX == 0 ||
            !TryFrame(out var frame) || !frame.Shell.TryConvertPoint(null, this, args.Position, out var local)) { return; }
        if (InteractionOptions.WheelScrolls && !args.Sample.Modifiers.HasFlag(KeyModifiers.Control))
        {
            View = _view with { Pan = _view.Pan + new Vector2D(-Math.Clamp(args.WheelDeltaX, -12, 12) * 40,
                Math.Clamp(args.WheelDeltaY, -12, 12) * 40) };
            args.Handled = true;
            return;
        }
        if (args.WheelDeltaY == 0) { return; }
        double zoom = Math.Clamp(_view.Zoom * Math.Pow(InteractionOptions.WheelStep, Math.Clamp(args.WheelDeltaY, -12, 12)), MinimumZoom, MaximumZoom);
        var point = frame.Inverse.Transform(args.Position);
        double localZoom = zoom / _interfaceScale;
        View = new(zoom, new(local.X - point.X * localZoom, local.Y - point.Y * localZoom));
        args.Handled = true;
    }

    private void KeyPressed(object? sender, KeyEventArgs args)
    {
        if (Mode != DesignerMode.Design) { return; }
        if (args.Input.LogicalKey == Key.Escape && CancelGesture()) { args.Handled = true; return; }
        if (UseDesignerKeymap || _gesture is not null || args.Input.Modifiers != KeyModifiers.None) { return; }
        Vector2D direction = args.Input.LogicalKey switch
        {
            Key.Left => new(-1, 0),
            Key.Right => new(1, 0),
            Key.Up => new(0, -1),
            Key.Down => new(0, 1),
            _ => default
        };
        if (direction == default) { return; }
        args.Handled = Nudge(direction, false);
    }

    internal bool Nudge(Vector2D direction, bool large)
    {
        if (Mode != DesignerMode.Design || _gesture is not null || !TryCanvasSelection(_session.SelectedIds, out var canvas)) { return false; }
        double step = large ? InteractionOptions.LargeNudge : InteractionOptions.SmallNudge;
        var spacing = InteractionOptions.NudgeByGrid
            ? DesignPlacement.Lattice(_session.Realization, canvas!, _options, InteractionOptions, _artboardGrid, default).Step
            : new Vector2D(step, step);
        _session.TryApply(CanvasMove(_session.SelectedIds, new(direction.X * spacing.X, direction.Y * spacing.Y)), out var error);
        LastInteractionError = error;
        InteractionFinished?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool TryFrame(out PresentedFrame frame)
    {
        frame = default;
        if (Presented() is not { } shell || !shell.TryGetPlacement(this, out var surface) ||
            !shell.TryGetPlacement(_layer, out var artboard) || !artboard.LocalToViewport.TryInvert(out var inverse))
        {
            return false;
        }
        frame = new(shell, _layer, _revision, surface.LocalBounds, surface.LocalToViewport, artboard.LocalToViewport, inverse);
        return true;
    }

    private ResizeHandle? TryFindHandle(Guid id, Point2D surfacePoint)
    {
        if (Presented() is not { } snapshot) { return null; }
        double radius = HandleExtent / 2 + (UseDesignerKeymap ? 2 / (_displayScale * _interfaceScale) : 2);
        ResizeHandle? nearest = null;
        double distance = double.PositiveInfinity;
        foreach (var handle in Handles(id))
        {
            if (!snapshot.TryConvertPoint(_layer, this, handle.Point, out var displayed)) { continue; }
            double x = Math.Abs(displayed.X - surfacePoint.X), y = Math.Abs(displayed.Y - surfacePoint.Y);
            double candidate = x * x + y * y;
            if (x <= radius && y <= radius && candidate < distance)
            {
                nearest = handle;
                distance = candidate;
            }
        }
        return nearest;
    }

    private IEnumerable<ResizeHandle> Handles(Guid id)
    {
        var design = _session.Realization;
        if (!design.Model.Nodes.TryGetValue(id, out var node) || !design.Visuals.TryGetValue(id, out var visual) ||
            !design.Snapshot.TryGetPlacement(visual, out var placement) || !placement.IsVisible ||
            !placement.LocalToViewport.TryInvert(out _)) { yield break; }

        var descriptor = _session.Registry.Get(node.Element.TypeId);
        bool canvas = node.Slot.Layout == DesignLayoutKind.Canvas && design.Visuals[node.ParentId] is Canvas;
        bool width = visual.MaxWidth != visual.MinWidth && descriptor.Properties.Any(item => item.Id == BuiltInDesignControls.Width) &&
            (canvas || visual.LocalTransform == Affine2D.Identity && visual.HorizontalAlignment is LayoutAlignment.Start or LayoutAlignment.Stretch);
        bool height = visual.MaxHeight != visual.MinHeight && descriptor.Properties.Any(item => item.Id == BuiltInDesignControls.Height) &&
            (canvas || visual.LocalTransform == Affine2D.Identity && visual.VerticalAlignment is LayoutAlignment.Start or LayoutAlignment.Stretch);

        for (int y = canvas ? -1 : 0; y <= 1; y++)
        {
            for (int x = canvas ? -1 : 0; x <= 1; x++)
            {
                if (x == 0 && y == 0 || x != 0 && !width || y != 0 && !height) { continue; }
                var local = new Point2D(placement.LocalBounds.Width * (x + 1) / 2, placement.LocalBounds.Height * (y + 1) / 2);
                if (design.Snapshot.TryConvertPoint(visual, null, local, out var point)) { yield return new(x, y, point); }
            }
        }
    }

    private void DrawAdornments(DrawingContext context)
    {
        if (Mode != DesignerMode.Design || _revision != _session.DocumentRevision) { return; }
        var snapshot = _session.Realization.Snapshot;
        var camera = Camera;
        context.PushClip(new Rect2D(_view.Pan.X, _view.Pan.Y,
            snapshot.ViewportSize.Width * LocalZoom, snapshot.ViewportSize.Height * LocalZoom));
        var selection = _session.SelectedIds;
        if (ShowRulers) { RulerLabels(); }
        foreach (Guid id in selection)
        {
            if (_session.Realization.Visuals.TryGetValue(id, out var visual) &&
                snapshot.TryGetPlacement(visual, out var placement) && placement.IsVisible &&
                DesignPlacement.TryQuad(snapshot, visual, null, placement.LocalBounds, out var quad))
            {
                Outline(quad, _adornmentPalette.SelectionOutline);
                if (ShowLayoutGuides && id == selection[^1])
                {
                    var at = camera.Transform(quad[3]);
                    Text(FormattableString.Invariant($"{placement.LocalBounds.Width:G6} × {placement.LocalBounds.Height:G6}"),
                        new(at.X + 4, at.Y + 3));
                    LayoutGuides(visual);
                }
            }
        }
        if (selection.Length == 1)
        {
            foreach (var handle in Handles(selection[^1]))
            {
                var point = camera.Transform(handle.Point);
                double extent = HandleExtent;
                var rect = new Rect2D(point.X - extent / 2, point.Y - extent / 2, extent, extent);
                context.FillRectangle(rect, _adornmentPalette.HandleFill);
                context.StrokeRectangle(rect, _adornmentPalette.HandleOutline, OutlineStroke);
            }
        }
        if (_draft is { } draft)
        {
            foreach (var quad in draft.Outlines) { Outline(quad, draft.Footprint is null ? _adornmentPalette.InsertionPreview : _adornmentPalette.DropRegion); }
            if (draft.Footprint is { } footprint) { Outline(footprint, _adornmentPalette.InsertionPreview); }
            if (draft.Label is { } label && (draft.Footprint ?? draft.Outlines.FirstOrDefault()) is { } labeled)
            {
                Point2D anchor = camera.Transform(labeled[0]);
                Text(label, new(anchor.X + 5, anchor.Y + 5));
            }
            foreach (var line in draft.Guides)
            {
                context.DrawLine(new(camera.Transform(line.Start), camera.Transform(line.End)), _adornmentPalette.AlignmentGuide, GuideStroke);
            }
        }
        if (_marquee is { Width: > 0, Height: > 0 } area)
        {
            Point2D origin = camera.Transform(new Point2D(area.X, area.Y));
            var rectangle = new Rect2D(origin.X, origin.Y, area.Width * LocalZoom, area.Height * LocalZoom);
            context.FillRectangle(rectangle, _adornmentPalette.Marquee);
            context.StrokeRectangle(rectangle, _adornmentPalette.SelectionOutline, OutlineStroke);
        }
        context.Pop();

        void Outline(Point2D[] quad, DrawingBrush color)
        {
            for (int i = 0; i < quad.Length; i++)
            {
                context.DrawLine(new(camera.Transform(quad[i]), camera.Transform(quad[(i + 1) % quad.Length])), color, OutlineStroke);
            }
        }

        void RulerLabels()
        {
            if ((AdornmentText ?? _session.Services.TextServices) is not { } services) { return; }
            double spacing = Math.Pow(10, Math.Floor(Math.Log10(48 / _view.Zoom)));
            double interval = spacing * (spacing * _view.Zoom < 24 ? 5 : 2);
            Point2D end = camera.Transform(new Point2D(snapshot.ViewportSize.Width, snapshot.ViewportSize.Height));
            double nextHorizontal = _view.Pan.X, nextVertical = _view.Pan.Y;
            for (int index = 1; index <= 100; index++)
            {
                double logical = index * interval;
                if (logical >= Math.Max(snapshot.ViewportSize.Width, snapshot.ViewportSize.Height)) { break; }
                string label = logical.ToString("G6", System.Globalization.CultureInfo.InvariantCulture);
                var text = services.Engine.Layout(label, services.Fonts, services.DefaultFormat);
                var ink = text.Measurement.InkBounds;
                var at = camera.Transform(new Point2D(logical, logical));
                double horizontal = at.X + 2, vertical = at.Y + 2;
                if (horizontal >= nextHorizontal && horizontal + ink.Width <= end.X)
                {
                    context.DrawText(text, new(horizontal - ink.X, _view.Pan.Y + 1 - ink.Y), _adornmentPalette.RulerText);
                    nextHorizontal = horizontal + ink.Width + 4;
                }
                if (vertical >= nextVertical && vertical + ink.Height <= end.Y && _view.Pan.X + 3 + ink.Width <= end.X)
                {
                    context.DrawText(text, new(_view.Pan.X + 3 - ink.X, vertical - ink.Y), _adornmentPalette.RulerText);
                    nextVertical = vertical + ink.Height + 3;
                }
            }
        }

        void LayoutGuides(LayoutElement visual)
        {
            if (visual.Parent is LayoutElement parent && snapshot.TryGetPlacement(parent, out var host))
            {
                var content = DesignPlacement.Inset(host.LocalBounds, parent.Padding);
                if (DesignPlacement.TryQuad(snapshot, parent, null, content, out var parentQuad)) { Outline(parentQuad, _adornmentPalette.LayoutOverlay); }
                if (DesignPlacement.TryBounds(snapshot, visual, parent, out var child))
                {
                    MeasureGap(parent, new(content.X, child.Y), new(child.X, child.Y), child.X - content.X);
                    MeasureGap(parent, new(child.X, content.Y), new(child.X, child.Y), child.Y - content.Y);
                }
            }
            if ((visual as GridPanel ?? visual.Parent as GridPanel) is not { } grid ||
                !grid.TryGetTrackLayout(snapshot, out var tracks)) { return; }
            var area = tracks.ContentBounds;
            double x = area.X;
            foreach (double width in tracks.ColumnWidths.Take(128))
            {
                x += width;
                Line(grid, new(x, area.Y), new(x, area.Bottom));
            }
            double y = area.Y;
            foreach (double height in tracks.RowHeights.Take(128))
            {
                y += height;
                Line(grid, new(area.X, y), new(area.Right, y));
            }
        }

        void MeasureGap(LayoutElement parent, Point2D a, Point2D b, double distance)
        {
            if (distance <= 0 || distance * _view.Zoom < 20 || !Line(parent, a, b) ||
                !snapshot.TryConvertPoint(parent, null, new(double.Lerp(a.X, b.X, .5), double.Lerp(a.Y, b.Y, .5)), out var middle))
            {
                return;
            }
            Point2D center = camera.Transform(middle);
            Text(distance.ToString("G6", System.Globalization.CultureInfo.InvariantCulture), new(center.X + 3, center.Y + 3));
        }

        bool Line(LayoutElement space, Point2D a, Point2D b)
        {
            if (!snapshot.TryConvertPoint(space, null, a, out var start) || !snapshot.TryConvertPoint(space, null, b, out var end))
            {
                return false;
            }
            context.DrawLine(new(camera.Transform(start), camera.Transform(end)), _adornmentPalette.LayoutOverlay, GuideStroke);
            return true;
        }

        void Text(string label, Point2D point)
        {
            if ((AdornmentText ?? _session.Services.TextServices) is not { } services) { return; }
            TextLayout text = services.Engine.Layout(label, services.Fonts, services.DefaultFormat, default);
            var ink = text.Measurement.InkBounds;
            context.FillRectangle(new(point.X - 2, point.Y - 1, ink.Width + 4, ink.Height + 2), _adornmentPalette.HintBackground);
            context.DrawText(text, new(point.X - ink.X, point.Y - ink.Y), _adornmentPalette.HintText);
        }
    }

    private enum GestureKind { Toolbox, Move, Resize, Pan, Marquee }
    private readonly record struct ResizeHandle(int X, int Y, Point2D Point);
    private readonly record struct PresentedFrame(VisualSnapshot Shell, LayoutElement Layer, long Revision,
        Rect2D SurfaceBounds, Affine2D SurfaceTransform, Affine2D Transform, Affine2D Inverse);
    private sealed record Gesture(GestureKind Kind, PointerId Pointer, PresentedFrame Frame, Point2D StartPointer,
        DesignerView StartView, ImmutableArray<Guid> Selection, Guid Id, string? TypeId, ResizeHandle? Handle,
        bool Additive, bool Moved = false, Point2D? PlaceholderAnchor = null);
    private sealed record GestureDraft(DesignEdit Edit, Point2D[][] Outlines, LineSegment2D[] Guides,
        Point2D[]? Footprint = null, string? Label = null);
}
