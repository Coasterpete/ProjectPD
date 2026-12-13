using System.Collections.Immutable;
using Avalonia.Controls;
using Avalonia.Input;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Text;
using AvaloniaControl = Avalonia.Controls.Control;
using AKey = Avalonia.Input.Key;
using AKeyModifiers = Avalonia.Input.KeyModifiers;
using DrawingBrush = PD.Rendering.DrawingBrush;
using PdContext = PD.Rendering.DrawingContext;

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
    internal bool HasActiveGesture => _gesture is not null;
    internal double ResizeHandleHitRadius { get; set; } = HandleSize / 2 + 2;

    /// <summary>
    /// Starts placing a new control from a toolbox press. The surface captures the pointer, previews the drop while the
    /// pointer moves, and places the control on release.
    /// </summary>
    public bool TryBeginToolboxDrag(string typeId, PointerPressedEventArgs press)
    {
        _session.VerifyLive();
        ArgumentNullException.ThrowIfNull(press);
        if (Mode != DesignerMode.Design || !_session.Registry.TryGet(typeId, out _) ||
            press.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) { return false; }
        return Begin(press, GestureKind.Toolbox, typeId: typeId);
    }

    public bool CancelGesture()
    {
        _session.VerifyLive();
        if (_gesture is not { } gesture) { return false; }
        ClearGesture(restorePan: true);
        if (ReferenceEquals(gesture.Pointer.Captured, this)) { gesture.Pointer.Capture(null); }
        return true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs args)
    {
        base.OnPointerPressed(args);
        if (args.Handled || Mode != DesignerMode.Design || _gesture is not null) { return; }
        var point = args.GetCurrentPoint(this);
        var local = Surface(point.Position);
        if (!DesignPlacement.Contains(SurfaceBounds, local)) { return; }

        if (point.Properties.PointerUpdateKind == PointerUpdateKind.MiddleButtonPressed)
        {
            Begin(args, GestureKind.Pan);
            return;
        }
        if (point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
        {
            _session.Realization.EnsureLayout();
            Focus();
            Guid contextTarget = Hit(ToDocument(local)) ?? _session.Document.Window.Id;
            if (!_session.SelectedIds.Contains(contextTarget)) { _session.TrySelect([contextTarget]); }
            return;
        }
        if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) { return; }

        _session.Realization.EnsureLayout();
        Point2D document = ToDocument(local);
        Focus();
        var selected = _session.SelectedIds;
        bool multiple = args.KeyModifiers.HasFlag(AKeyModifiers.Control);
        if (!multiple && selected.Length == 1 && TryFindHandle(selected[0], local) is { } handle)
        {
            Begin(args, GestureKind.Resize, selected[0], handle: handle);
            return;
        }

        Guid? hit = Hit(document);
        var design = _session.Realization;
        if (_session.Document.Window.Content is { } root && (hit is null || hit == root.Id) &&
            design.Visuals[root.Id] is Canvas canvas && design.IsShown(canvas) &&
            design.TryConvertPoint(null, canvas, document, out var canvasPoint) &&
            DesignPlacement.Contains(DesignRealization.LocalBounds(canvas), canvasPoint) && Begin(args, GestureKind.Marquee, root.Id))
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
        var placeholder = PlaceholderAt(document) is { } badge && badge.Id == id ? badge.MenuAnchor : (Point2D?)null;
        if (Begin(args, GestureKind.Move, id) && placeholder is not null && _gesture is { } started)
        {
            _gesture = started with { PlaceholderAnchor = placeholder };
        }
    }

    protected override void OnPointerMoved(PointerEventArgs args)
    {
        base.OnPointerMoved(args);
        if (_gesture is { } gesture)
        {
            if (ReferenceEquals(args.Pointer, gesture.Pointer))
            {
                UpdateGesture(Surface(args.GetPosition(this)), args.KeyModifiers);
                args.Handled = true;
            }
            return;
        }
        Hover(args);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs args)
    {
        base.OnPointerReleased(args);
        if (_gesture is not { } gesture || !ReferenceEquals(args.Pointer, gesture.Pointer)) { return; }
        var released = gesture.Kind == GestureKind.Pan ? PointerUpdateKind.MiddleButtonReleased : PointerUpdateKind.LeftButtonReleased;
        if (args.GetCurrentPoint(this).Properties.PointerUpdateKind != released) { return; }
        CompleteGesture(Surface(args.GetPosition(this)), args.KeyModifiers);
        args.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs args)
    {
        base.OnPointerCaptureLost(args);
        if (_gesture is { } gesture && ReferenceEquals(args.Pointer, gesture.Pointer)) { ClearGesture(restorePan: true); }
    }

    private static Point2D Surface(Avalonia.Point point) => new(point.X, point.Y);

    private void Hover(PointerEventArgs args)
    {
        bool hand = Mode == DesignerMode.Design && PlaceholderAt(ToDocument(Surface(args.GetPosition(this)))) is not null;
        if (hand != _handCursor)
        {
            _handCursor = hand;
            Cursor = hand ? new Cursor(StandardCursorType.Hand) : null;
        }
    }

    private bool _handCursor;

    private Guid? Hit(Point2D document)
    {
        var realization = _session.Realization;
        for (Avalonia.StyledElement? visual = realization.HitTest(document); visual is not null; visual = visual.Parent)
        {
            if (visual is not AvaloniaControl control || !realization.Ids.TryGetValue(control, out Guid id)) { continue; }
            if (control is TextBlock && realization.Model.Get(id) is { Edge.SlotId: "content" } node &&
                realization.Visuals.GetValueOrDefault(node.ParentId) is Button)
            {
                return node.ParentId;
            }
            return id;
        }
        return null;
    }

    private bool Begin(PointerPressedEventArgs args, GestureKind kind,
        Guid id = default, string? typeId = null, ResizeHandle? handle = null)
    {
        if (_gesture is not null) { return false; }
        args.Pointer.Capture(this);
        if (!ReferenceEquals(args.Pointer.Captured, this)) { return false; }
        Focus();
        _gesture = new(kind, args.Pointer, _revision, Surface(args.GetPosition(this)), _view, _session.SelectedIds, id, typeId, handle,
            args.KeyModifiers.HasFlag(AKeyModifiers.Control));
        LastInteractionError = null;
        args.Handled = true;
        return true;
    }

    private void UpdateGesture(Point2D viewport, AKeyModifiers keys)
    {
        if (_gesture is not { } gesture) { return; }
        if (gesture.Revision != _revision || _revision != _session.DocumentRevision ||
            gesture.Kind != GestureKind.Pan && _view != gesture.StartView)
        {
            CancelGesture();
            return;
        }

        try
        {
            if (gesture.Kind == GestureKind.Pan)
            {
                ApplyView(gesture.StartView with { Pan = gesture.StartView.Pan + (viewport - gesture.StartPointer) });
                return;
            }

            Vector2D travel = viewport - gesture.StartPointer;
            if (double.Hypot(travel.X, travel.Y) * DisplayScale < 3)
            {
                SetDraft(null);
                SetMarquee(null);
                return;
            }
            if (!gesture.Moved) { _gesture = gesture with { Moved = true }; }
            Point2D startDocument = ToDocument(gesture.StartPointer);
            Point2D endDocument = ToDocument(viewport);
            _session.Realization.EnsureLayout();
            if (gesture.Kind == GestureKind.Marquee)
            {
                var size = _session.Realization.ViewportSize;
                double x = Math.Clamp(endDocument.X, 0, size.Width);
                double y = Math.Clamp(endDocument.Y, 0, size.Height);
                SetMarquee(new(Math.Min(startDocument.X, x), Math.Min(startDocument.Y, y),
                    Math.Abs(startDocument.X - x), Math.Abs(startDocument.Y - y)));
                return;
            }
            if (!DesignPlacement.Contains(SurfaceBounds, viewport))
            {
                SetDraft(null);
                return;
            }

            bool bypass = keys.HasFlag(AKeyModifiers.Shift);
            SetDraft(gesture.Kind switch
            {
                GestureKind.Toolbox => MakeDrop(endDocument, gesture.TypeId!, bypass),
                GestureKind.Move => MoveDraft(gesture, startDocument, endDocument, bypass, keys.HasFlag(AKeyModifiers.Alt)),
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

    private void CompleteGesture(Point2D viewport, AKeyModifiers keys)
    {
        if (_gesture is null) { return; }
        UpdateGesture(viewport, keys);
        if (_gesture is not { } gesture) { return; }
        var draft = _draft;
        var marquee = _marquee;
        ClearGesture(restorePan: false);
        if (ReferenceEquals(gesture.Pointer.Captured, this)) { gesture.Pointer.Capture(null); }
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
            _session.Realization.Model.Nodes.ContainsKey(gesture.Id))
        {
            ElementActivated?.Invoke(this, new(gesture.Id, Camera.Transform(below), placeholder: true));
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
            if (design.Blocked(id) || design.Model.Get(id).Slot.Layout != DesignLayoutKind.Canvas || !design.IsShown(visual)) { continue; }
            var bounds = design.GetClippedBounds(visual, DesignRealization.LocalBounds(visual));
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
        var drop = DesignPlacement.Find(_session, document, typeId, null, _options, bypass, _view.Zoom, DisplayScale, InteractionOptions, _artboardGrid);
        LastInteractionError = drop is null ? DesignPlacement.PlacementHint(_session.Registry.Get(typeId)) ??
            "Drop inside a container with free space or right-click the Toolbox control and choose Insert into…" : null;
        return drop is null ? null : DropDraft(new DesignEdit.Place(typeId, drop.Site,
            drop.Properties.SetItems(drop.InitialProperties)), drop);
    }

    internal DesignEdit? CreateToolboxInsert(string typeId)
    {
        if (Mode != DesignerMode.Design || _gesture is not null) { return null; }
        _session.Realization.EnsureLayout();
        var design = _session.Realization;
        var size = design.ViewportSize;
        var point = new Point2D(Math.Min(64, size.Width / 2), Math.Min(64, size.Height / 2));
        if (_session.SelectedIds.Length == 1 && design.Visuals.TryGetValue(_session.SelectedIds[0], out var target))
        {
            var bounds = design.GetClippedBounds(target, DesignRealization.LocalBounds(target));
            if (bounds.Width > 0 && bounds.Height > 0) { point = new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2); }
        }
        return MakeDrop(point, typeId, bypass: false)?.Edit;
    }

    private GestureDraft? MoveDraft(Gesture gesture, Point2D start, Point2D end, bool bypass, bool reparent)
    {
        var design = _session.Realization;
        var node = design.Model.Get(gesture.Id);
        if (!reparent && node.Slot.Layout == DesignLayoutKind.Canvas && design.Visuals[node.ParentId] is Canvas canvas &&
            design.TryConvertPoint(null, canvas, start, out var startLocal) &&
            design.TryConvertPoint(null, canvas, end, out var endLocal) && design.IsShown(canvas))
        {
            var group = gesture.Selection.Contains(gesture.Id) && TryCanvasSelection(gesture.Selection, out var sharedCanvas) &&
                ReferenceEquals(canvas, sharedCanvas)
                ? gesture.Selection : [gesture.Id];
            if (!DesignPlacement.TryBounds(design, design.Visuals[gesture.Id], canvas, out var moving))
            {
                return null;
            }
            foreach (Guid item in group)
            {
                if (item == gesture.Id || !DesignPlacement.TryBounds(design, design.Visuals[item], canvas, out var bounds)) { continue; }
                double x = Math.Min(moving.X, bounds.X), y = Math.Min(moving.Y, bounds.Y);
                moving = new(x, y, Math.Max(moving.Right, bounds.Right) - x, Math.Max(moving.Bottom, bounds.Bottom) - y);
            }
            Vector2D delta = endLocal - startLocal;
            var rectangle = new Rect2D(moving.X + delta.X, moving.Y + delta.Y, moving.Width, moving.Height);
            var others = design.Model.Get(node.ParentId).Element.Children.Where(child => !group.Contains(child.Element.Id));
            var content = DesignRealization.LocalBounds(canvas);
            var snap = DesignPlacement.Snap(design, canvas, others, rectangle, _options, bypass, _view.Zoom, DisplayScale,
                content, InteractionOptions, _artboardGrid);
            delta += snap.Delta;
            if (InteractionOptions.Direction == DragDirection.Horizontal) { delta = new(delta.X, 0); }
            if (InteractionOptions.Direction == DragDirection.Vertical) { delta = new(0, delta.Y); }
            var edit = CanvasMove(group, delta);
            var outlines = new List<Point2D[]>();
            foreach (Guid item in group)
            {
                AvaloniaControl visual = design.Visuals[item];
                if (!design.IsShown(visual) ||
                    !DesignPlacement.TryQuad(design, visual, canvas, DesignRealization.LocalBounds(visual), out var quad)) { continue; }
                for (int i = 0; i < quad.Length; i++) { quad[i] += delta; }
                if (ConvertQuad(design, canvas, quad)) { outlines.Add(quad); }
            }
            return new(edit, [.. outlines], ToDocumentLines(design, canvas, snap.Guides));
        }

        var drop = DesignPlacement.Find(_session, end, node.Element.TypeId, gesture.Id, _options, bypass, _view.Zoom, DisplayScale,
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
        var properties = _session.Realization.Model.Get(id).Element.Properties;
        if (delta.X != 0)
        {
            bool right = properties.ContainsKey(BuiltInDesignControls.Right);
            string key = right ? BuiltInDesignControls.Right : BuiltInDesignControls.Left;
            edits.Add(new DesignEdit.SetProperty(id, key, new DesignLiteral<double>(AuthoredDouble(visual, key) + (right ? -delta.X : delta.X))));
        }
        if (delta.Y != 0)
        {
            bool bottom = properties.ContainsKey(BuiltInDesignControls.Bottom);
            string key = bottom ? BuiltInDesignControls.Bottom : BuiltInDesignControls.Top;
            edits.Add(new DesignEdit.SetProperty(id, key, new DesignLiteral<double>(AuthoredDouble(visual, key) + (bottom ? -delta.Y : delta.Y))));
        }
    }

    /// <summary>The authored canvas offset, read from the document so that an absent value counts as zero.</summary>
    private double AuthoredDouble(AvaloniaControl visual, string id)
    {
        var design = _session.Realization;
        if (!design.Ids.TryGetValue(visual, out var element) ||
            !design.Model.Get(element).Element.Properties.TryGetValue(id, out var value)) { return 0; }
        return design.Model.Resources.Resolve<double>(value);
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
        design.EnsureLayout();
        if (!DesignPlacement.TryBounds(design, design.Visuals[primary], canvas, out var anchor)) { return null; }
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        foreach (Guid id in selection.AsSpan()[..^1])
        {
            if (!DesignPlacement.TryBounds(design, design.Visuals[id], canvas, out var bounds)) { return null; }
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

    internal DesignEdit? CreateDistributionEdit(bool horizontal)
    {
        var selection = _session.SelectedIds;
        if (selection.Length < 3 || !TryCanvasSelection(selection, out var canvas)) { return null; }
        var design = _session.Realization;
        design.EnsureLayout();
        var items = new List<(Guid Id, double Start, double Extent)>();
        foreach (Guid id in selection)
        {
            if (!DesignPlacement.TryBounds(design, design.Visuals[id], canvas, out var bounds)) { return null; }
            items.Add(horizontal ? (id, bounds.X, bounds.Width) : (id, bounds.Y, bounds.Height));
        }
        var ordered = items.OrderBy(item => item.Start).ToArray();
        double gap = (ordered[^1].Start - ordered[0].Start - ordered[..^1].Sum(item => item.Extent)) / (ordered.Length - 1);
        double position = ordered[0].Start + ordered[0].Extent + gap;
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        foreach (var item in ordered[1..^1])
        {
            double offset = position - item.Start;
            AddCanvasOffset(edits, item.Id, horizontal ? new(offset, 0) : new(0, offset));
            position += item.Extent + gap;
        }
        return edits.Count > 0 ? new DesignEdit.Batch("Distribute controls", edits.ToImmutable()) : null;
    }

    internal DesignEdit? CreateResizeEdit(bool horizontal, double delta)
    {
        if (_gesture is not null || _session.SelectedIds.Length != 1) { return null; }
        Guid id = _session.SelectedIds[0];
        _session.Realization.EnsureLayout();
        foreach (var handle in Handles(id))
        {
            if ((horizontal && handle is { X: 1, Y: 0 }) || (!horizontal && handle is { X: 0, Y: 1 }))
            {
                return Resize(id, handle, horizontal ? new(delta, 0) : new(0, delta), bypass: true)?.Edit;
            }
        }
        return null;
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
                AvaloniaControl visual = design.Visuals[id];
                positions.Add(id, new(node.Element.Properties.ContainsKey(BuiltInDesignControls.Right)
                    ? AuthoredDouble(visual, BuiltInDesignControls.Right) - offset : AuthoredDouble(visual, BuiltInDesignControls.Left) + offset,
                    node.Element.Properties.ContainsKey(BuiltInDesignControls.Bottom)
                    ? AuthoredDouble(visual, BuiltInDesignControls.Bottom) - offset : AuthoredDouble(visual, BuiltInDesignControls.Top) + offset));
            }
        }
        return new(selection) { CanvasPositions = positions.ToImmutable() };
    }

    private GestureDraft? ResizeDraft(Gesture gesture, Point2D start, Point2D end, bool bypass)
    {
        var handle = gesture.Handle!.Value;
        var design = _session.Realization;
        var visual = design.Visuals[gesture.Id];
        design.EnsureLayout();
        if (!design.IsShown(visual) ||
            !design.TryConvertPoint(null, visual, start, out var startLocal) ||
            !design.TryConvertPoint(null, visual, end, out var endLocal)) { return null; }

        return Resize(gesture.Id, handle, endLocal - startLocal, bypass);
    }

    private GestureDraft? Resize(Guid id, ResizeHandle handle, Vector2D delta, bool bypass)
    {
        var design = _session.Realization;
        var visual = design.Visuals[id];
        var old = DesignRealization.LocalBounds(visual);
        double width = old.Width + handle.X * delta.X;
        double height = old.Height + handle.Y * delta.Y;
        var node = design.Model.Get(id);
        var canvas = node.Slot.Layout == DesignLayoutKind.Canvas ? (Canvas)design.Visuals[node.ParentId] : null;
        if (!bypass && _options.SnapToGrid)
        {
            var spacing = canvas is null ? new Vector2D(_options.GridSpacing, InteractionOptions.VerticalSpacing ?? _options.GridSpacing) :
                DesignPlacement.Lattice(design, canvas, _options, InteractionOptions, _artboardGrid, default).Step;
            if (InteractionOptions.AttractionPixels is double radius && design.TryGetTransform(visual, null, out var transform))
            {
                double ResizeAxis(double size, double original, double sign, double offset, double origin, double step, double pixels)
                {
                    double fixedEdge = offset + (sign < 0 ? original : 0);
                    double moving = fixedEdge + sign * size;
                    return size + sign * (WorkspaceGrid.Attract(moving, origin, step, pixels * _view.Zoom * DisplayScale, radius) - moving);
                }
                bool translated = transform is { M11: 1, M22: 1, M12: 0, M21: 0 };
                if (handle.X != 0 && delta.X != 0) { width = ResizeAxis(width, old.Width, handle.X, translated ? transform.OffsetX : 0,
                    _artboardGrid.Origin.X, spacing.X, double.Hypot(transform.M11, transform.M21)); }
                if (handle.Y != 0 && delta.Y != 0) { height = ResizeAxis(height, old.Height, handle.Y, translated ? transform.OffsetY : 0,
                    _artboardGrid.Origin.Y, spacing.Y, double.Hypot(transform.M12, transform.M22)); }
            }
            else
            {
                if (handle.X != 0 && delta.X != 0) { width = DesignPlacement.Round(width, spacing.X); }
                if (handle.Y != 0 && delta.Y != 0) { height = DesignPlacement.Round(height, spacing.Y); }
            }
        }
        width = Math.Clamp(width, visual.MinWidth, Math.Max(visual.MinWidth, visual.MaxWidth));
        height = Math.Clamp(height, visual.MinHeight, Math.Max(visual.MinHeight, visual.MaxHeight));
        double left = handle.X < 0 ? old.Width - width : 0;
        double top = handle.Y < 0 ? old.Height - height : 0;
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        if (handle.X != 0 && width != old.Width)
        {
            edits.Add(new DesignEdit.SetProperty(id, BuiltInDesignControls.Width, new DesignLiteral<double?>(width)));
        }
        if (handle.Y != 0 && height != old.Height)
        {
            edits.Add(new DesignEdit.SetProperty(id, BuiltInDesignControls.Height, new DesignLiteral<double?>(height)));
        }
        if (canvas is not null &&
            design.TryConvertPoint(visual, canvas, default, out var origin) &&
            design.TryConvertPoint(visual, canvas, new(left, top), out var anchor))
        {
            Vector2D shift = anchor - origin;
            AddCanvasOffset(edits, id, new(
                shift.X + (node.Element.Properties.ContainsKey(BuiltInDesignControls.Right) ? width - old.Width : 0),
                shift.Y + (node.Element.Properties.ContainsKey(BuiltInDesignControls.Bottom) ? height - old.Height : 0)));
        }
        if (edits.Count == 0 || !DesignPlacement.TryQuad(design, visual, null, new(left, top, width, height), out var quad))
        {
            return null;
        }
        return new(new DesignEdit.Batch("Resize control", edits.ToImmutable()), [quad], [],
            Label: FormattableString.Invariant($"{width:G8} × {height:G8}"));
    }

    private GestureDraft? DropDraft(DesignEdit edit, DesignDrop drop)
    {
        var design = _session.Realization;
        if (!DesignPlacement.TryQuad(design, drop.Parent, null, drop.Preview, out var region)) { return null; }
        Point2D[]? footprint = drop.Footprint is { } bounds &&
            DesignPlacement.TryQuad(design, drop.Parent, null, bounds, out var quad) ? quad : null;
        return new(edit, [region], drop.Parent is { } parent ? ToDocumentLines(design, parent, drop.Guides) : [], footprint, drop.Label);
    }

    private static LineSegment2D[] ToDocumentLines(DesignRealization design, AvaloniaControl visual, IEnumerable<LineSegment2D> lines)
    {
        if (!design.TryGetTransform(visual, null, out var transform)) { return []; }
        return [.. lines.Select(line => new LineSegment2D(transform.Transform(line.Start), transform.Transform(line.End)))];
    }

    private static bool ConvertQuad(DesignRealization design, AvaloniaControl visual, Point2D[] quad)
    {
        if (!design.TryGetTransform(visual, null, out var transform)) { return false; }
        for (int index = 0; index < quad.Length; index++) { quad[index] = transform.Transform(quad[index]); }
        return true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs args)
    {
        base.OnPointerWheelChanged(args);
        if (args.Handled || Mode != DesignerMode.Design || _gesture is not null || args.Delta.Y == 0 && args.Delta.X == 0) { return; }
        var local = Surface(args.GetPosition(this));
        if (InteractionOptions.WheelScrolls && !args.KeyModifiers.HasFlag(AKeyModifiers.Control))
        {
            View = _view with { Pan = _view.Pan + new Vector2D(Math.Clamp(args.Delta.X, -12, 12) * 40,
                Math.Clamp(args.Delta.Y, -12, 12) * 40) };
            args.Handled = true;
            return;
        }
        if (args.Delta.Y == 0) { return; }
        double zoom = Math.Clamp(_view.Zoom * Math.Pow(InteractionOptions.WheelStep, Math.Clamp(args.Delta.Y, -12, 12)), MinimumZoom, MaximumZoom);
        var point = ToDocument(local);
        View = new(zoom, new(local.X - point.X * zoom, local.Y - point.Y * zoom));
        args.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs args)
    {
        base.OnKeyDown(args);
        if (args.Handled || Mode != DesignerMode.Design || UseDesignerKeymap) { return; }
        if (args.Key == AKey.Escape && CancelGesture()) { args.Handled = true; return; }
        if (_gesture is not null || args.KeyModifiers != AKeyModifiers.None) { return; }
        Vector2D direction = args.Key switch
        {
            AKey.Left => new(-1, 0),
            AKey.Right => new(1, 0),
            AKey.Up => new(0, -1),
            AKey.Down => new(0, 1),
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

    private ResizeHandle? TryFindHandle(Guid id, Point2D surfacePoint)
    {
        double radius = ResizeHandleHitRadius;
        ResizeHandle? nearest = null;
        double distance = double.PositiveInfinity;
        foreach (var handle in Handles(id))
        {
            var displayed = Camera.Transform(handle.Point);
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
            !design.IsShown(visual) || !design.TryGetTransform(visual, null, out var toDocument) ||
            !toDocument.TryInvert(out _)) { yield break; }
        var placement = DesignRealization.LocalBounds(visual);

        var descriptor = _session.Registry.Get(node.Element.TypeId);
        bool canvas = node.Slot.Layout == DesignLayoutKind.Canvas && design.Visuals[node.ParentId] is Canvas;
        bool untransformed = visual.RenderTransform is null;
        bool width = visual.MaxWidth != visual.MinWidth && descriptor.Properties.Any(item => item.Id == BuiltInDesignControls.Width && item.IsRealized) &&
            (canvas || untransformed && visual.HorizontalAlignment is Avalonia.Layout.HorizontalAlignment.Left or Avalonia.Layout.HorizontalAlignment.Stretch);
        bool height = visual.MaxHeight != visual.MinHeight && descriptor.Properties.Any(item => item.Id == BuiltInDesignControls.Height && item.IsRealized) &&
            (canvas || untransformed && visual.VerticalAlignment is Avalonia.Layout.VerticalAlignment.Top or Avalonia.Layout.VerticalAlignment.Stretch);

        for (int y = canvas ? -1 : 0; y <= 1; y++)
        {
            for (int x = canvas ? -1 : 0; x <= 1; x++)
            {
                if (x == 0 && y == 0 || x != 0 && !width || y != 0 && !height) { continue; }
                var local = new Point2D(placement.Width * (x + 1) / 2, placement.Height * (y + 1) / 2);
                yield return new(x, y, toDocument.Transform(local));
            }
        }
    }

    private void DrawAdornments(PdContext context)
    {
        if (_preview is not null || _revision != _session.DocumentRevision) { return; }
        var design = _session.Realization;
        var viewport = design.ViewportSize;
        var camera = Camera;
        context.PushClip(new Rect2D(_view.Pan.X, _view.Pan.Y, viewport.Width * LocalZoom, viewport.Height * LocalZoom));
        var selection = _session.SelectedIds;
        if (ShowRulers) { RulerLabels(); }
        foreach (Guid id in selection)
        {
            if (design.Visuals.TryGetValue(id, out var visual) && design.IsShown(visual) &&
                DesignPlacement.TryQuad(design, visual, null, DesignRealization.LocalBounds(visual), out var quad))
            {
                Outline(quad, _adornmentPalette.SelectionOutline);
                if (ShowLayoutGuides && id == selection[^1])
                {
                    var at = camera.Transform(quad[3]);
                    Text(FormattableString.Invariant($"{visual.Bounds.Width:G6} × {visual.Bounds.Height:G6}"),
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
            var services = TextServices;
            double spacing = Math.Pow(10, Math.Floor(Math.Log10(48 / _view.Zoom)));
            double interval = spacing * (spacing * _view.Zoom < 24 ? 5 : 2);
            Point2D end = camera.Transform(new Point2D(viewport.Width, viewport.Height));
            double nextHorizontal = _view.Pan.X, nextVertical = _view.Pan.Y;
            for (int index = 1; index <= 100; index++)
            {
                double logical = index * interval;
                if (logical >= Math.Max(viewport.Width, viewport.Height)) { break; }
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

        void LayoutGuides(AvaloniaControl visual)
        {
            if (visual.Parent is AvaloniaControl parent && design.IsShown(parent))
            {
                var content = DesignPlacement.Inset(DesignRealization.LocalBounds(parent), DesignRealization.ContentInsets(parent));
                if (DesignPlacement.TryQuad(design, parent, null, content, out var parentQuad)) { Outline(parentQuad, _adornmentPalette.LayoutOverlay); }
                if (DesignPlacement.TryBounds(design, visual, parent, out var child))
                {
                    MeasureGap(parent, new(content.X, child.Y), new(child.X, child.Y), child.X - content.X);
                    MeasureGap(parent, new(child.X, content.Y), new(child.X, child.Y), child.Y - content.Y);
                }
            }
            if ((visual as Grid ?? visual.Parent as Grid) is not { } grid || !design.IsShown(grid)) { return; }
            var tracks = DesignRealization.Tracks(grid);
            var area = DesignRealization.LocalBounds(grid);
            double x = area.X;
            foreach (double width in tracks.Columns.Take(128))
            {
                x += width;
                Line(grid, new(x, area.Y), new(x, area.Bottom));
            }
            double y = area.Y;
            foreach (double height in tracks.Rows.Take(128))
            {
                y += height;
                Line(grid, new(area.X, y), new(area.Right, y));
            }
        }

        void MeasureGap(AvaloniaControl parent, Point2D a, Point2D b, double distance)
        {
            if (distance <= 0 || distance * _view.Zoom < 20 || !Line(parent, a, b) ||
                !design.TryConvertPoint(parent, null, new(double.Lerp(a.X, b.X, .5), double.Lerp(a.Y, b.Y, .5)), out var middle))
            {
                return;
            }
            Point2D center = camera.Transform(middle);
            Text(distance.ToString("G6", System.Globalization.CultureInfo.InvariantCulture), new(center.X + 3, center.Y + 3));
        }

        bool Line(AvaloniaControl space, Point2D a, Point2D b)
        {
            if (!design.TryConvertPoint(space, null, a, out var start) || !design.TryConvertPoint(space, null, b, out var end))
            {
                return false;
            }
            context.DrawLine(new(camera.Transform(start), camera.Transform(end)), _adornmentPalette.LayoutOverlay, GuideStroke);
            return true;
        }

        void Text(string label, Point2D point)
        {
            var services = TextServices;
            TextLayout text = services.Engine.Layout(label, services.Fonts, services.DefaultFormat, default);
            var ink = text.Measurement.InkBounds;
            context.FillRectangle(new(point.X - 2, point.Y - 1, ink.Width + 4, ink.Height + 2), _adornmentPalette.HintBackground);
            context.DrawText(text, new(point.X - ink.X, point.Y - ink.Y), _adornmentPalette.HintText);
        }
    }

    private enum GestureKind { Toolbox, Move, Resize, Pan, Marquee }
    private readonly record struct ResizeHandle(int X, int Y, Point2D Point);
    private sealed record Gesture(GestureKind Kind, IPointer Pointer, long Revision, Point2D StartPointer,
        DesignerView StartView, ImmutableArray<Guid> Selection, Guid Id, string? TypeId, ResizeHandle? Handle,
        bool Additive, bool Moved = false, Point2D? PlaceholderAnchor = null);
    private sealed record GestureDraft(DesignEdit Edit, Point2D[][] Outlines, LineSegment2D[] Guides,
        Point2D[]? Footprint = null, string? Label = null);
}
