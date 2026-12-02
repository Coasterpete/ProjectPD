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

public sealed partial class DesignerSurface
{
    private static readonly SolidBrush SelectionColor = new(new(29, 95, 170));
    private static readonly SolidBrush PreviewColor = new(new(16, 131, 117));
    private static readonly SolidBrush HandleColor = new(new(252, 252, 253));
    private static readonly StrokeStyle OutlineStroke = new(1.25);
    private static readonly StrokeStyle GuideStroke = new(0.75);
    private const double HandleSize = 7;

    private Gesture? _gesture;
    private GestureDraft? _draft;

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
        if (!multiple && !selected.IsEmpty && TryFindHandle(selected[^1], local) is { } handle)
        {
            Begin(args, frame, GestureKind.Resize, selected[^1], handle: handle);
            return;
        }

        Guid? hit = Hit(document);
        if (hit is null)
        {
            var size = _session.Document.Window.ClientSize;
            _session.TrySelect(DesignPlacement.Contains(new(0, 0, size.Width, size.Height), document)
                ? [_session.Document.Window.Id] : []);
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

        if (!selected.Contains(id)) { _session.TrySelect([id]); }
        args.Handled = true;
        Begin(args, frame, GestureKind.Move, id);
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
        _gesture = new(kind, args.Sample.Id, frame, args.Position, _view, _session.SelectedIds, id, typeId, handle);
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
                return;
            }
            if (!frame.Shell.TryConvertPoint(null, this, viewport, out var local) ||
                !DesignPlacement.Contains(frame.SurfaceBounds, local))
            {
                SetDraft(null);
                return;
            }

            Point2D startDocument = gesture.Frame.Inverse.Transform(gesture.StartPointer);
            Point2D endDocument = gesture.Frame.Inverse.Transform(viewport);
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
        }
    }

    private void CompleteGesture(Point2D viewport)
    {
        if (_gesture is null) { return; }
        UpdateGesture(viewport);
        var draft = _draft;
        ClearGesture(restorePan: false);
        if (draft is not null)
        {
            _session.TryApply(draft.Edit, out var failure);
            LastInteractionError = failure;
        }
        InteractionFinished?.Invoke(this, EventArgs.Empty);
    }

    private void ClearGesture(bool restorePan)
    {
        var active = _gesture;
        _gesture = null;
        if (restorePan && active is { Kind: GestureKind.Pan }) { ApplyView(active.StartView); }
        SetDraft(null);
    }

    private void SetDraft(GestureDraft? draft)
    {
        if (_draft is null && draft is null) { return; }
        _draft = draft;
        _adornments.InvalidateRender();
    }

    private GestureDraft? MakeDrop(Point2D document, string typeId, bool bypass)
    {
        var drop = DesignPlacement.Find(_session, document, typeId, null, _options, bypass, _view.Zoom, _displayScale);
        return drop is null ? null : DropDraft(new DesignEdit.Place(typeId, drop.Site, drop.Properties), drop);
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
            var group = gesture.Selection.Contains(gesture.Id) && gesture.Selection.All(id =>
                design.Model.Nodes.TryGetValue(id, out var other) && other.ParentId == node.ParentId)
                ? gesture.Selection : [gesture.Id];
            if (!DesignPlacement.TryBounds(design.Snapshot, design.Visuals[gesture.Id], canvas, out var moving))
            {
                return null;
            }
            Vector2D delta = endLocal - startLocal;
            var rectangle = new Rect2D(moving.X + delta.X, moving.Y + delta.Y, moving.Width, moving.Height);
            var others = design.Model.Get(node.ParentId).Element.Children.Where(child => !group.Contains(child.Element.Id));
            var content = DesignPlacement.Inset(canvasPlacement.LocalBounds, canvas.Padding);
            var snap = DesignPlacement.Snap(design, canvas, others, rectangle, _options, bypass, _view.Zoom, _displayScale, content);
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

        var drop = DesignPlacement.Find(_session, end, node.Element.TypeId, gesture.Id, _options, bypass, _view.Zoom, _displayScale);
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
        return new DesignEdit.Batch("Move controls", edits.ToImmutable());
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
        if (!bypass && _options.SnapToGrid && canvas is not null)
        {
            if (handle.X != 0 && delta.X != 0) { width = DesignPlacement.Round(width, _options.GridSpacing); }
            if (handle.Y != 0 && delta.Y != 0) { height = DesignPlacement.Round(height, _options.GridSpacing); }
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
        return new(new DesignEdit.Batch("Resize control", edits.ToImmutable()), [quad], []);
    }

    private GestureDraft? DropDraft(DesignEdit edit, DesignDrop drop) =>
        DesignPlacement.TryQuad(_session.Realization.Snapshot, drop.Parent, null, drop.Preview, out var quad)
            ? new(edit, [quad], []) : null;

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
        if (Mode != DesignerMode.Design || _gesture is not null || args.WheelDeltaY == 0 ||
            !TryFrame(out var frame) || !frame.Shell.TryConvertPoint(null, this, args.Position, out var local)) { return; }
        double zoom = Math.Clamp(_view.Zoom * Math.Pow(1.18, Math.Clamp(args.WheelDeltaY, -12, 12)), MinimumZoom, MaximumZoom);
        var point = frame.Inverse.Transform(args.Position);
        View = new(zoom, new(local.X - point.X * zoom, local.Y - point.Y * zoom));
        args.Handled = true;
    }

    private void KeyPressed(object? sender, KeyEventArgs args)
    {
        if (Mode != DesignerMode.Design) { return; }
        if (args.Input.LogicalKey == Key.Escape && CancelGesture()) { args.Handled = true; return; }
        if (_gesture is not null || args.Input.Modifiers != KeyModifiers.None) { return; }
        Vector2D direction = args.Input.LogicalKey switch
        {
            Key.Left => new(-1, 0),
            Key.Right => new(1, 0),
            Key.Up => new(0, -1),
            Key.Down => new(0, 1),
            _ => default
        };
        if (direction == default) { return; }
        var groups = _session.SelectedIds.Select(id => _session.Realization.Model.Nodes.GetValueOrDefault(id)).ToArray();
        if (groups.Length == 0 || groups[0] is not { Slot.Layout: DesignLayoutKind.Canvas } first ||
            groups.Any(item => item?.ParentId != first.ParentId)) { return; }
        _session.TryApply(CanvasMove(_session.SelectedIds, direction), out var error);
        LastInteractionError = error;
        args.Handled = true;
        InteractionFinished?.Invoke(this, EventArgs.Empty);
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
        const double radius = HandleSize / 2 + 2;
        foreach (var handle in Handles(id))
        {
            if (snapshot.TryConvertPoint(_layer, this, handle.Point, out var displayed) &&
                Math.Abs(displayed.X - surfacePoint.X) <= radius && Math.Abs(displayed.Y - surfacePoint.Y) <= radius)
            {
                return handle;
            }
        }
        return null;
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
            snapshot.ViewportSize.Width * _view.Zoom, snapshot.ViewportSize.Height * _view.Zoom));
        var selection = _session.SelectedIds;
        if (ShowRulers) { RulerLabels(); }
        foreach (Guid id in selection)
        {
            if (_session.Realization.Visuals.TryGetValue(id, out var visual) &&
                snapshot.TryGetPlacement(visual, out var placement) && placement.IsVisible &&
                DesignPlacement.TryQuad(snapshot, visual, null, placement.LocalBounds, out var quad))
            {
                Outline(quad, SelectionColor);
                if (ShowLayoutGuides && id == selection[^1])
                {
                    var at = camera.Transform(quad[3]);
                    Text(FormattableString.Invariant($"{placement.LocalBounds.Width:G6} × {placement.LocalBounds.Height:G6}"),
                        new(at.X + 4, at.Y + 3));
                    LayoutGuides(visual);
                }
            }
        }
        if (!selection.IsEmpty)
        {
            foreach (var handle in Handles(selection[^1]))
            {
                var point = camera.Transform(handle.Point);
                var rect = new Rect2D(point.X - HandleSize / 2, point.Y - HandleSize / 2, HandleSize, HandleSize);
                context.FillRectangle(rect, HandleColor);
                context.StrokeRectangle(rect, SelectionColor, OutlineStroke);
            }
        }
        if (_draft is { } draft)
        {
            foreach (var quad in draft.Outlines) { Outline(quad, PreviewColor); }
            foreach (var line in draft.Guides)
            {
                context.DrawLine(new(camera.Transform(line.Start), camera.Transform(line.End)), PreviewColor, GuideStroke);
            }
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
            if (_session.Services.TextServices is null) { return; }
            double spacing = Math.Pow(10, Math.Floor(Math.Log10(48 / _view.Zoom)));
            double interval = spacing * (spacing * _view.Zoom < 24 ? 5 : 2);
            for (int index = 1; index <= 100; index++)
            {
                double logical = index * interval;
                if (logical >= Math.Max(snapshot.ViewportSize.Width, snapshot.ViewportSize.Height)) { break; }
                string label = logical.ToString("G6", System.Globalization.CultureInfo.InvariantCulture);
                if (logical < snapshot.ViewportSize.Width)
                {
                    var at = camera.Transform(new Point2D(logical, 0));
                    Text(label, new(at.X + 2, at.Y + 1), paper: false);
                }
                if (logical < snapshot.ViewportSize.Height)
                {
                    var at = camera.Transform(new Point2D(0, logical));
                    Text(label, new(at.X + 3, at.Y + 2), paper: false);
                }
            }
        }

        void LayoutGuides(LayoutElement visual)
        {
            if (visual.Parent is LayoutElement parent && snapshot.TryGetPlacement(parent, out var host))
            {
                var content = DesignPlacement.Inset(host.LocalBounds, parent.Padding);
                if (DesignPlacement.TryQuad(snapshot, parent, null, content, out var parentQuad)) { Outline(parentQuad, PreviewColor); }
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
            context.DrawLine(new(camera.Transform(start), camera.Transform(end)), PreviewColor, GuideStroke);
            return true;
        }

        void Text(string label, Point2D point, bool paper = true)
        {
            if (_session.Services.TextServices is not { } services) { return; }
            TextLayout text = services.Engine.Layout(label, services.Fonts, services.DefaultFormat, default);
            var ink = text.Measurement.InkBounds;
            if (paper) { context.FillRectangle(new(point.X - 2, point.Y - 1, ink.Width + 4, ink.Height + 2), HandleColor); }
            context.DrawText(text, new(point.X - ink.X, point.Y - ink.Y), SelectionColor);
        }
    }

    private enum GestureKind { Toolbox, Move, Resize, Pan }
    private readonly record struct ResizeHandle(int X, int Y, Point2D Point);
    private readonly record struct PresentedFrame(VisualSnapshot Shell, LayoutElement Layer, long Revision,
        Rect2D SurfaceBounds, Affine2D SurfaceTransform, Affine2D Transform, Affine2D Inverse);
    private sealed record Gesture(GestureKind Kind, PointerId Pointer, PresentedFrame Frame, Point2D StartPointer,
        DesignerView StartView, ImmutableArray<Guid> Selection, Guid Id, string? TypeId, ResizeHandle? Handle);
    private sealed record GestureDraft(DesignEdit Edit, Point2D[][] Outlines, LineSegment2D[] Guides);
}
