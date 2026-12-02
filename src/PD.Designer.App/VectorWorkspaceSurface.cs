using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Vector;

namespace PD.Designer.App;

internal sealed class VectorWorkspaceSurface : Control
{
    private static readonly DrawingBrush BackgroundPaint = new SolidBrush(new(250, 250, 250));
    private static readonly DrawingBrush GridPaint = new SolidBrush(new(219, 225, 229));
    private static readonly DrawingBrush MajorGridPaint = new SolidBrush(new(192, 205, 214));
    private static readonly DrawingBrush ControlPaint = new SolidBrush(new(40, 107, 170));
    private static readonly DrawingBrush InterpolationPaint = new SolidBrush(new(17, 128, 103));
    private static readonly DrawingBrush EvaluatedPaint = new SolidBrush(new(148, 82, 151));
    private static readonly DrawingBrush WhitePaint = new SolidBrush(new(255, 255, 255));
    private readonly Func<DesignVectorArtwork, VectorAsset> _compile;
    private DesignVectorArtwork _artwork;
    private DesignVectorArtwork? _draft;
    private VectorAsset _drawing;
    private Drag? _drag;
    private DesignerView _view = new(1, new(14, 14));
    private ImmutableArray<VectorPoint> _points = [];
    private readonly HashSet<Guid> _hidden = [];
    private readonly HashSet<Guid> _locked = [];

    internal VectorWorkspaceSurface(DesignVectorArtwork artwork, Func<DesignVectorArtwork, VectorAsset> compile)
    {
        _artwork = artwork;
        _compile = compile;
        _drawing = compile(artwork);
        Focusable = true;
        ClipToBounds = true;
        AccessibleName = "Vector drawing surface";
        AddHandler(InputEvents.PointerPressed, Pressed);
        AddHandler(InputEvents.DragUpdated, (_, args) => UpdateGesture(args));
        AddHandler(InputEvents.DragCompleted, (_, args) =>
        {
            UpdateGesture(args);
            var draft = _draft;
            var old = _drag;
            ClearGesture(restorePan: false);
            if (draft is not null && Committing?.Invoke(draft) == true)
            {
                SetArtwork(draft);
                if (old is { Creating: true }) { Select([old.Id]); }
            }
        });
        AddHandler(InputEvents.DragCanceled, (_, _) => ClearGesture(restorePan: true));
        AddHandler(InputEvents.PointerWheel, (_, args) =>
        {
            if (_drag is not null || args.WheelDeltaY == 0 || !args.TryGetPosition(this, out var local)) { return; }
            var at = FromLocal(local);
            double next = Math.Clamp(_view.Zoom * Math.Pow(1.2, Math.Clamp(args.WheelDeltaY, -12, 12)), .1, 20);
            _view = new(next, new(local.X - at.X * next, local.Y - at.Y * next));
            args.Handled = true;
            InvalidateRender();
        });
        AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (args.Input.LogicalKey != Key.Escape || _drag is not { } drag) { return; }
            ClearGesture(restorePan: true);
            if (Tree is { } tree) { _ = InputManager.GetForTree(tree)?.CancelDrag(drag.Pointer, this); }
            args.Handled = true;
        });
    }

    internal VectorTool Tool { get; set; }
    internal VectorTangentLink TangentLink { get; set; }
    internal bool Grid { get; set; } = true;
    internal bool Snap { get; set; }
    internal bool SnapToAlignment { get; set; }
    internal ImmutableArray<Guid> Selected { get; private set; } = [];
    internal event Action? SelectionChanged;
    internal event Action? PointSelectionChanged;
    internal event Action<string>? Rejected;
    internal Func<DesignVectorArtwork, bool>? Committing { get; set; }
    internal bool IsHidden(Guid id) => _hidden.Contains(id);
    internal bool IsLocked(Guid id) => _locked.Contains(id);
    internal VectorPoint? ActivePoint => _points.Length == 1 ? _points[0] : null;

    internal void ToggleLayer(Guid id, bool visibility)
    {
        if (id == _artwork.Root.Id || id == Guid.Empty) { return; }
        var layer = visibility ? _hidden : _locked;
        if (!layer.Remove(id)) { layer.Add(id); }
        _drawing = CompileVisible(_artwork);
        InvalidateRender();
    }

    internal bool CanEditLayer(Guid id)
    {
        var excluded = _locked.Concat(_hidden).ToHashSet();
        return Nodes(_artwork.Root, excluded).Any(entry => entry.Node.Id == id);
    }

    internal bool TryEditSelectedPoint(Point2D value)
    {
        Guid id = Selected.LastOrDefault();
        if (ActivePoint is not { } point || !CanEditLayer(id)) { return false; }
        var root = (DesignVectorGroup)Rewrite(_artwork.Root, node => node is DesignVectorShape shape && shape.Id == id
            ? VectorAuthoring.MovePoint(shape, point, value, TangentLink) : node);
        return Committing?.Invoke(_artwork with { Root = root }) == true;
    }

    internal void Fit()
    {
        if (Tree?.Snapshot?.TryGetPlacement(this, out var placement) != true) { return; }
        Rect2D bounds = placement.LocalBounds;
        var box = _artwork.Viewport;
        double zoom = Math.Clamp(Math.Min((bounds.Width - 40) / box.Width, (bounds.Height - 40) / box.Height), .1, 20);
        _view = new(zoom, new((bounds.Width - box.Width * zoom) / 2 - box.X * zoom,
            (bounds.Height - box.Height * zoom) / 2 - box.Y * zoom));
        InvalidateRender();
    }

    internal void Select(ImmutableArray<Guid> ids)
    {
        if (Selected.AsSpan().SequenceEqual(ids.AsSpan())) { return; }
        Selected = ids;
        _points = [];
        SelectionChanged?.Invoke();
        InvalidateRender();
    }

    internal void SetArtwork(DesignVectorArtwork value)
    {
        if (ReferenceEquals(value, _artwork)) { return; }
        _drawing = CompileVisible(value);
        _artwork = value;
        Select([.. Selected.Where(id => Nodes(value.Root).Any(entry => entry.Node.Id == id))]);
        if (!_points.IsEmpty && Nodes(value.Root).FirstOrDefault(entry => entry.Node.Id == Selected.LastOrDefault()).Node
            is DesignVectorShape shape)
        {
            _points = [.. VectorAuthoring.Points(shape).Where(point => _points.Any(previous => Address(previous) == Address(point)))];
            PointSelectionChanged?.Invoke();
        }
        InvalidateRender();
    }

    protected override Size2D MeasureContent(LayoutConstraint available) => new(430, 330);

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) { return; }
        context.FillRectangle(bounds, BackgroundPaint);
        context.PushClip(bounds);
        var viewport = _artwork.Viewport;
        if (Grid)
        {
            double pitch = 20 * _view.Zoom;
            if (pitch >= 4)
            {
                DrawGrid(true, _view.Pan.X, bounds.Width);
                DrawGrid(false, _view.Pan.Y, bounds.Height);
            }

            void DrawGrid(bool vertical, double offset, double limit)
            {
                double initial = Math.Floor(-offset / pitch);
                for (int i = 0; i <= 512; i++)
                {
                    double index = initial + i;
                    double position = index * pitch + offset;
                    if (position > limit) { break; }
                    bool major = index % 5 == 0;
                    context.DrawLine(vertical ? new(new(position, 0), new(position, bounds.Height))
                        : new(new(0, position), new(bounds.Width, position)), major ? MajorGridPaint : GridPaint, new(.6));
                }
            }
        }
        context.PushTransform(new(_view.Zoom, 0, 0, _view.Zoom, _view.Pan.X, _view.Pan.Y));
        context.DrawVectorAsset(_drawing, viewport, VectorFit.Stretch);
        context.Pop();

        var current = _draft ?? _artwork;
        foreach (var entry in Nodes(current.Root, _hidden))
        {
            if (!Selected.Contains(entry.Node.Id)) { continue; }
            Rect2D selectedBounds = Bounds(entry.Node);
            Point2D[] corners = [Local(entry.World.Transform(new Point2D(selectedBounds.X, selectedBounds.Y))),
                Local(entry.World.Transform(new Point2D(selectedBounds.Right, selectedBounds.Y))),
                Local(entry.World.Transform(new Point2D(selectedBounds.Right, selectedBounds.Bottom))),
                Local(entry.World.Transform(new Point2D(selectedBounds.X, selectedBounds.Bottom)))];
            for (int i = 0; i < 4; i++)
            {
                context.DrawLine(new(corners[i], corners[(i + 1) % 4]), ControlPaint, new(.7));
                context.StrokeRectangle(new(corners[i].X - 3, corners[i].Y - 3, 6, 6), ControlPaint, new(1));
            }
            if (entry.Node is not DesignVectorShape shape) { continue; }
            var points = VectorAuthoring.Points(shape).ToArray();
            DrawPolygons(shape, points, entry.World, context);
            foreach (var point in points)
            {
                Point2D position = Local(entry.World.Transform(point.Position));
                var rectangle = new Rect2D(position.X - 3.5, position.Y - 3.5, 7, 7);
                DrawingBrush color = point.Kind switch
                {
                    VectorPointKind.Control => ControlPaint,
                    VectorPointKind.Interpolation => InterpolationPaint,
                    VectorPointKind.Evaluated => EvaluatedPaint,
                    _ => ControlPaint
                };
                bool selected = _points.Any(item => Address(item) == Address(point));
                if (point.Kind is VectorPointKind.Interpolation or VectorPointKind.Evaluated)
                {
                    if (selected || point.Kind == VectorPointKind.Evaluated) { context.FillEllipse(new(rectangle), color); }
                    else { context.StrokeEllipse(new(rectangle), color, new(1.4)); }
                }
                else
                {
                    context.FillRectangle(rectangle, selected ? color : WhitePaint);
                    context.StrokeRectangle(rectangle, color, new(1.4));
                }
            }
        }
        context.Pop();
    }

    private void DrawPolygons(DesignVectorShape shape, VectorPoint[] points, Affine2D world, DrawingContext context)
    {
        if (shape.Geometry is not VectorGeometry.Path path) { return; }
        foreach (var group in points.Where(point => point.Kind is VectorPointKind.Control or VectorPointKind.Interpolation)
                     .GroupBy(point => (point.Contour, point.Segment)))
        {
            var contour = path.Shape.Contours[group.Key.Contour];
            var segment = contour.Segments[group.Key.Segment];
            IEnumerable<Point2D> poly = group.Select(point => point.Position);
            if (segment is QuadraticBezierSegment2D or CubicBezierSegment2D or RationalQuadraticBezierSegment2D)
            {
                Point2D start = group.Key.Segment == 0 ? contour.Start : contour.Segments[group.Key.Segment - 1].End;
                poly = poly.Prepend(start).Append(segment.End);
            }
            Point2D? last = null;
            foreach (var point in poly)
            {
                var local = Local(world.Transform(point));
                if (last is Point2D previous) { context.DrawLine(new(previous, local), MajorGridPaint, new(.85)); }
                last = local;
            }
        }
    }

    private void Pressed(object? sender, PointerEventArgs args)
    {
        if (_drag is not null || !args.TryGetPosition(this, out var local) ||
            Tree is not { } tree || InputManager.GetForTree(tree) is not { } input ||
            args.ChangedButton is not (PointerButton.Primary or PointerButton.Middle)) { return; }

        _ = TryFocus();
        Point2D start = FromLocal(local);
        if (args.ChangedButton == PointerButton.Middle)
        {
            if (input.TryBeginDrag(args.Sample.Id, this, args.ChangedButton))
            {
                _drag = new(args.Sample.Id, _view, local, start, Guid.Empty, false, true, default, [], false, false);
                args.Handled = true;
            }
            return;
        }

        Guid id = Guid.NewGuid();
        bool creating = Tool != VectorTool.Select;
        bool multi = (args.Sample.Modifiers & KeyModifiers.Control) != 0;
        bool snap = Snap && (args.Sample.Modifiers & KeyModifiers.Shift) == 0;
        Affine2D inverse = Affine2D.Identity;
        bool scaling = false;
        ImmutableArray<VectorPoint> points = [];
        if (!creating)
        {
            var excluded = _locked.Concat(_hidden).ToHashSet();
            var nodes = Nodes(_artwork.Root, excluded).Reverse().ToArray();
            var focused = nodes.FirstOrDefault(entry => entry.Node.Id == Selected.LastOrDefault());
            if (focused.Node is DesignVectorShape shape && focused.World.TryInvert(out inverse))
            {
                var hit = VectorAuthoring.Points(shape).Where(point => point.Kind != VectorPointKind.Evaluated)
                    .Select(point => (Point: point, Distance: Distance(local, Local(focused.World.Transform(point.Position)))))
                    .Where(item => item.Distance <= 10).OrderBy(item => item.Distance).ToArray();
                if (hit.Length != 0)
                {
                    var point = hit[0].Point;
                    points = multi ? (_points.Any(item => Address(item) == Address(point))
                        ? [.. _points.Where(item => Address(item) != Address(point))] : _points.Add(point))
                        : _points.Any(item => Address(item) == Address(point)) ? _points : [point];
                    _points = points;
                    PointSelectionChanged?.Invoke();
                    InvalidateRender();
                    if (multi) { args.Handled = true; return; }
                    id = shape.Id;
                }
            }
            if (points.IsEmpty)
            {
                var selectedNode = nodes.FirstOrDefault(entry => entry.Node.Id == Selected.LastOrDefault());
                if (selectedNode.Node is not null && selectedNode.Parent.TryInvert(out inverse))
                {
                    Rect2D bounds = Bounds(selectedNode.Node);
                    var corner = Local(selectedNode.World.Transform(new Point2D(bounds.Right, bounds.Bottom)));
                    if (Distance(local, corner) <= 10)
                    {
                        id = selectedNode.Node.Id;
                        scaling = true;
                    }
                }
                if (!scaling)
                {
                    var entry = nodes.FirstOrDefault(node => Hit(node, start));
                    if (entry.Node is null)
                    {
                        Select([]);
                        return;
                    }
                    id = entry.Node.Id;
                    if (!entry.Parent.TryInvert(out inverse)) { return; }
                    if (multi)
                    {
                        Select(Selected.Contains(id) ? Selected.Remove(id) : Selected.Add(id));
                        args.Handled = true;
                        return;
                    }
                    if (!Selected.Contains(id)) { Select([id]); }
                }
            }
        }
        if (input.TryBeginDrag(args.Sample.Id, this, args.ChangedButton))
        {
            _drag = new(args.Sample.Id, _view, local, snap && creating ? Snapped(start) : start, id, creating, false,
                inverse, points, scaling, snap);
            args.Handled = true;
        }
    }

    private void UpdateGesture(DragEventArgs args)
    {
        if (_drag is not { } drag || !args.TryGetPosition(this, out var local)) { return; }
        double dx = local.X - drag.Local.X, dy = local.Y - drag.Local.Y;
        if (drag.Panning)
        {
            _view = drag.View with { Pan = new(drag.View.Pan.X + dx, drag.View.Pan.Y + dy) };
            InvalidateRender();
            return;
        }
        if (Math.Abs(dx) + Math.Abs(dy) < 2) { ResetDraft(); return; }
        Point2D point = FromLocal(local);
        if (drag.Snap) { point = Snapped(point); }
        if (SnapToAlignment && drag.Points.IsEmpty && !drag.Scaling)
        {
            point = AlignedPoint(point, drag.Id);
        }
        try
        {
            DesignVectorGroup root;
            if (drag.Creating)
            {
                if (!_artwork.Root.Transform.TryInvert(out var inverse))
                {
                    throw new DesignRejection("The root transform is singular. Reset it before adding shapes.");
                }
                var created = VectorAuthoring.Create(drag.Id, Tool, inverse.Transform(drag.Start), inverse.Transform(point));
                root = _artwork.Root with { Children = _artwork.Root.Children.Add(created) };
            }
            else
            {
                var delta = drag.Inverse.Transform(point) - drag.Inverse.Transform(drag.Start);
                if (delta == default) { ResetDraft(); return; }
                root = (DesignVectorGroup)Rewrite(_artwork.Root, node =>
                {
                    if (node.Id != drag.Id) { return node; }
                    if (node is DesignVectorShape shape && !drag.Points.IsEmpty)
                    {
                        foreach (var handle in drag.Points)
                        {
                            shape = VectorAuthoring.MovePoint(shape, handle,
                                new(handle.Position.X + delta.X, handle.Position.Y + delta.Y), TangentLink);
                        }
                        return shape;
                    }
                    var transform = Affine2D.CreateTranslation(delta.X, delta.Y);
                    if (drag.Scaling)
                    {
                        var bounds = Bounds(node);
                        Point2D anchor = node.Transform.Transform(new Point2D(bounds.X, bounds.Y));
                        Point2D corner = node.Transform.Transform(new Point2D(bounds.Right, bounds.Bottom));
                        double horizontal = corner.X - anchor.X, vertical = corner.Y - anchor.Y;
                        double sx = horizontal == 0 ? 1 : Math.Max(.01, 1 + delta.X / horizontal);
                        double sy = vertical == 0 ? 1 : Math.Max(.01, 1 + delta.Y / vertical);
                        transform = Affine2D.CreateTranslation(-anchor.X, -anchor.Y).Then(Affine2D.CreateScale(sx, sy))
                            .Then(Affine2D.CreateTranslation(anchor.X, anchor.Y));
                    }
                    return Transform(node, transform);
                });
            }
            var proposed = _artwork with { Root = root };
            _drawing = CompileVisible(proposed);
            _draft = proposed;
            InvalidateRender();
        }
        catch (Exception error) when (error is ArgumentException or ArithmeticException or DesignRejection)
        {
            ResetDraft();
            Rejected?.Invoke(error.Message);
        }
    }

    private void ClearGesture(bool restorePan)
    {
        if (_drag is not { } drag) { return; }
        _drag = null;
        if (restorePan && drag.Panning) { _view = drag.View; }
        ResetDraft();
        InvalidateRender();
    }

    private void ResetDraft()
    {
        if (_draft is null) { return; }
        _draft = null;
        _drawing = CompileVisible(_artwork);
        InvalidateRender();
    }

    private Point2D AlignedPoint(Point2D point, Guid excluded)
    {
        double x = point.X, y = point.Y;
        double dx = 5 / _view.Zoom, dy = dx;
        foreach (var entry in Nodes(_artwork.Root, _hidden))
        {
            if (entry.Node.Id == excluded || entry.Node is not DesignVectorShape) { continue; }
            var bounds = Bounds(entry.Node);
            var start = entry.World.Transform(new Point2D(bounds.X, bounds.Y));
            var end = entry.World.Transform(new Point2D(bounds.Right, bounds.Bottom));
            foreach (var candidate in new[] { start, end, new Point2D(double.Lerp(start.X, end.X, .5), double.Lerp(start.Y, end.Y, .5)) })
            {
                double horizontal = Math.Abs(candidate.X - point.X), vertical = Math.Abs(candidate.Y - point.Y);
                if (horizontal < dx) { x = candidate.X; dx = horizontal; }
                if (vertical < dy) { y = candidate.Y; dy = vertical; }
            }
        }
        return new(x, y);
    }

    private bool Hit(NodeLocation entry, Point2D point)
    {
        if (entry.Node is not DesignVectorShape shape || shape.Opacity == 0 ||
            !entry.World.TryInvert(out var invert)) { return false; }
        if (shape.Geometry is VectorGeometry.Path path && path.Shape.Contours.Count != 0)
        {
            var options = new GeometryQueryOptions(Math.Max(.05, .75 / _view.Zoom), 18, 4096);
            if (shape.Fill is not null && GeometryQueries2D.ClassifyFill(path.Shape, invert.Transform(point), options)
                == FillClassification.Inside) { return true; }
            if (shape.Stroke is null) { return false; }
            try
            {
                return GeometryQueries2D.ClosestPoint(path.Shape, point, options, entry.World).Closest.DistanceUpperBound <= 7 / _view.Zoom;
            }
            catch (Exception error) when (error is ArgumentException or ArithmeticException or InvalidOperationException) { return false; }
        }
        var bounds = Bounds(shape);
        var p = invert.Transform(point);
        double margin = 6 / _view.Zoom;
        return p.X >= bounds.X - margin && p.X <= bounds.Right + margin &&
            p.Y >= bounds.Y - margin && p.Y <= bounds.Bottom + margin;
    }

    internal static Rect2D Bounds(DesignVectorNode node) => node switch
    {
        DesignVectorShape { Geometry: VectorGeometry.Path path } => GeometryQueries2D.GetConservativeBounds(path.Shape),
        DesignVectorShape { Geometry: VectorGeometry.Line line } => new(
            Math.Min(line.Shape.Start.X, line.Shape.End.X), Math.Min(line.Shape.Start.Y, line.Shape.End.Y),
            Math.Abs(line.Shape.Start.X - line.Shape.End.X), Math.Abs(line.Shape.Start.Y - line.Shape.End.Y)),
        DesignVectorShape { Geometry: VectorGeometry.Rectangle rect } => rect.Bounds,
        DesignVectorShape { Geometry: VectorGeometry.RoundedRectangle rect } => rect.Shape.Bounds,
        DesignVectorShape { Geometry: VectorGeometry.Ellipse ellipse } => ellipse.Shape.Bounds,
        DesignVectorGroup group => GroupBounds(group),
        _ => default
    };

    private static Rect2D GroupBounds(DesignVectorGroup group)
    {
        var corners = group.Children.SelectMany(child =>
        {
            var bounds = Bounds(child);
            return new Point2D[] { new(bounds.X, bounds.Y), new(bounds.Right, bounds.Y), new(bounds.Right, bounds.Bottom),
                new(bounds.X, bounds.Bottom) }.Select(child.Transform.Transform);
        }).ToArray();
        if (corners.Length == 0) { return default; }
        double x = corners.Min(point => point.X), y = corners.Min(point => point.Y);
        return new(x, y, corners.Max(point => point.X) - x, corners.Max(point => point.Y) - y);
    }

    internal static DesignVectorNode Transform(DesignVectorNode node, Affine2D map) => node switch
    {
        DesignVectorGroup group => group with { Transform = group.Transform.Then(map) },
        DesignVectorShape shape => shape with { Transform = shape.Transform.Then(map) },
        _ => node
    };

    internal static DesignVectorNode Rewrite(DesignVectorNode node, Func<DesignVectorNode, DesignVectorNode> edit)
    {
        if (node is DesignVectorGroup group)
        {
            for (int i = 0; i < group.Children.Length; i++)
            {
                var current = group.Children[i];
                var changed = Rewrite(current, edit);
                if (!ReferenceEquals(current, changed)) { group = group with { Children = group.Children.SetItem(i, changed) }; }
            }
            node = group;
        }
        return edit(node);
    }

    internal readonly record struct NodeLocation(DesignVectorNode Node, Affine2D World, Affine2D Parent);
    internal static IEnumerable<NodeLocation> Nodes(DesignVectorGroup root) => Walk(root, Affine2D.Identity);
    private static IEnumerable<NodeLocation> Nodes(DesignVectorGroup root, HashSet<Guid> excluded) =>
        Walk(root, Affine2D.Identity, excluded);

    private static IEnumerable<NodeLocation> Walk(DesignVectorNode node, Affine2D parent, HashSet<Guid>? excluded = null)
    {
        if (excluded?.Contains(node.Id) == true) { yield break; }
        var world = node.Transform.Then(parent);
        yield return new(node, world, parent);
        if (node is not DesignVectorGroup group) { yield break; }
        foreach (var child in group.Children)
        {
            foreach (var descendant in Walk(child, world, excluded)) { yield return descendant; }
        }
    }

    private VectorAsset CompileVisible(DesignVectorArtwork artwork)
    {
        if (_hidden.Count == 0) { return _compile(artwork); }
        return _compile(artwork with { Root = Filter(artwork.Root) });

        DesignVectorGroup Filter(DesignVectorGroup group) => group with
        {
            Children = [.. group.Children.Where(node => !_hidden.Contains(node.Id))
                .Select(node => node is DesignVectorGroup nested ? Filter(nested) : node)]
        };
    }

    private Point2D FromLocal(Point2D value) => new((value.X - _view.Pan.X) / _view.Zoom, (value.Y - _view.Pan.Y) / _view.Zoom);
    private Point2D Local(Point2D value) => new(value.X * _view.Zoom + _view.Pan.X, value.Y * _view.Zoom + _view.Pan.Y);
    private static Point2D Snapped(Point2D value) => new(Math.Round(value.X / 10) * 10, Math.Round(value.Y / 10) * 10);
    private static double Distance(Point2D a, Point2D b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
    private static (int Contour, int Segment, int Index) Address(VectorPoint point) => (point.Contour, point.Segment, point.Index);

    private sealed record Drag(PointerId Pointer, DesignerView View, Point2D Local, Point2D Start, Guid Id, bool Creating,
        bool Panning, Affine2D Inverse, ImmutableArray<VectorPoint> Points, bool Scaling, bool Snap);
}
