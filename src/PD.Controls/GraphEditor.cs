using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using PD.Geometry;
using PD.Rendering;

namespace PD.Controls;

public readonly record struct GraphPointSelection(string SeriesId, int PointIndex);
public enum GraphPointKind { ControlPoint, InterpolationPoint, ScalarCoefficient }

public abstract record GraphSeries(string Id, PlotAppearance Appearance);
public sealed record ScalarGraphSeries(string Id, IScalarFunction Function, PlotAppearance Appearance,
    ScalarPlotErrorBound? ErrorBound = null) : GraphSeries(Id, Appearance);
public sealed record ParametricGraphSeries(string Id, Curve2D Curve, PlotAppearance Appearance)
    : GraphSeries(Id, Appearance);

public sealed class GraphEditor : PdControl
{
    public static readonly StyledProperty<PlotPresentationOptions?> PlotAppearanceProperty = AvaloniaProperty.Register<GraphEditor, PlotPresentationOptions?>(
        nameof(PlotAppearance), null, validate: value => value is null or { IsValid: true });
    public static readonly StyledProperty<GridAppearance?> GridAppearanceProperty = AvaloniaProperty.Register<GraphEditor, GridAppearance?>(
        nameof(GridAppearance), null, validate: value => value is null or { IsValid: true });
    public static readonly StyledProperty<bool> ShowGridProperty = AvaloniaProperty.Register<GraphEditor, bool>(nameof(ShowGrid), true);
    public static readonly StyledProperty<bool> ShowAxisLabelsProperty = AvaloniaProperty.Register<GraphEditor, bool>(nameof(ShowAxisLabels), true);
    public static readonly StyledProperty<string> HorizontalUnitProperty = AvaloniaProperty.Register<GraphEditor, string>(
        nameof(HorizontalUnit), "", validate: value => value is not null);
    public static readonly StyledProperty<string> VerticalUnitProperty = AvaloniaProperty.Register<GraphEditor, string>(
        nameof(VerticalUnit), "", validate: value => value is not null);
    public static readonly StyledProperty<double?> PositionProperty = AvaloniaProperty.Register<GraphEditor, double?>(
        nameof(Position), null, validate: value => value is null || double.IsFinite(value.Value));

    static GraphEditor()
    {
        AffectsRender<GraphEditor>(PlotAppearanceProperty, GridAppearanceProperty, ShowGridProperty, ShowAxisLabelsProperty,
            HorizontalUnitProperty, VerticalUnitProperty, PositionProperty);
    }

    private readonly PlotSurface<ImmutableArray<GraphSeries>> _surface;
    private readonly SharedRegionPlot _shared;
    private readonly ConditionalWeakTable<Curve2D, Path2D> _paths = new();
    private ImmutableArray<GraphSeries> _series = [];
    private PlotViewport _view = new(new(0, 1), new(0, 1));
    private GraphPointSelection? _selection;
    private string? _selectedSeries;
    public double? Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public GraphEditor()
    {
        Focusable = true;
        _shared = new(this, () => _view, SetViewport, () => EditSink);
        _surface = new(this, () => _view, SetViewport, () => _series, SetSeries, () => EditSink,
            Choose, (series, point) => _selection is { } selected ? Move(series, selected, point) : series,
            (a, b) => WorkspaceEditing.Notify(EditCommitted, this, a, b), "Move graph point", () => SharedRegions is null,
            anchor: pressed => _selection is { } selected && TryGetPoint(selected, out var point, out _) ? point : null);
        _surface.Connect();
        AddHandler(KeyDownEvent, KeyPress);
    }

    internal IEnumerable<Point2D> SnapPoints()
    {
        foreach (var series in _series)
        {
            if (series is ScalarGraphSeries scalar)
            {
                yield return new(scalar.Function.Domain.Minimum, 0);
                yield return new(scalar.Function.Domain.Maximum, 0);
            }
            else if (series is ParametricGraphSeries parametric && series.Id != _selection?.SeriesId)
            {
                yield return parametric.Curve.Start;
                yield return parametric.Curve.End;
            }
            for (int i = 0; TryPoint(series, i, out var point, out _); i++)
            {
                if (_selection != new GraphPointSelection(series.Id, i)) { yield return point; }
            }
        }
    }

    public bool ShowGrid { get => GetValue(ShowGridProperty); set => SetValue(ShowGridProperty, value); }
    internal double SelectionRadius { get; set; } = 8;
    internal bool UseDesignerKeymap
    {
        get => _shared.UseDesignerKeymap;
        set { _surface.UseDesignerKeymap = value; _shared.UseDesignerKeymap = value; }
    }
    internal SharedRegionPlot SharedPlot => _shared;
    internal bool CancelGesture() => _surface.Cancel() || _shared.CancelGesture();
    internal PlotNavigationOptions Navigation
    {
        get => _surface.Navigation;
        set { _surface.Navigation = value; _shared.Navigation = value; }
    }

    internal bool Frame(bool selection)
    {
        if (_surface.IsEditing || _shared.IsEditing) { return false; }
        if (!PlotFraming.TryFrame(Points(), _view, Navigation.FramePadding, out var view)) { return false; }
        SetViewport(view);
        return true;

        IEnumerable<Point2D> Points()
        {
            if (SharedRegions is { } shared)
            {
                foreach (var point in PlotFraming.Shared(shared, selection ? SelectedSharedChannelId : null,
                    selection ? SelectedSharedBoundaryId : null)) { yield return point; }
                yield break;
            }
            if (selection && _selection is { } chosen && TryGetPoint(chosen, out var selected, out _))
            {
                yield return selected;
                yield break;
            }
            foreach (var series in _series)
            {
                if (selection && series.Id != _selectedSeries) { continue; }
                for (int index = 0; TryPoint(series, index, out var point, out _); index++) { yield return point; }
                if (series is ScalarGraphSeries scalar)
                {
                    foreach (var point in PlotFraming.Evaluate(scalar.Function)) { yield return point; }
                }
                else if (series is ParametricGraphSeries parametric)
                {
                    yield return parametric.Curve.Start;
                    yield return parametric.Curve.End;
                }
            }
        }
    }
    public bool ShowAxisLabels { get => GetValue(ShowAxisLabelsProperty); set => SetValue(ShowAxisLabelsProperty, value); }
    public string HorizontalUnit { get => GetValue(HorizontalUnitProperty); set => SetValue(HorizontalUnitProperty, value); }
    public string VerticalUnit { get => GetValue(VerticalUnitProperty); set => SetValue(VerticalUnitProperty, value); }
    public PlotPresentationOptions? PlotAppearance { get => GetValue(PlotAppearanceProperty); set => SetValue(PlotAppearanceProperty, value); }
    public GridAppearance? GridAppearance { get => GetValue(GridAppearanceProperty); set => SetValue(GridAppearanceProperty, value); }
    public string? SelectedSharedChannelId { get => _shared.SelectedChannelId; set => _shared.SelectChannel(value); }
    public string? SelectedSharedBoundaryId { get => _shared.SelectedBoundaryId; set => _shared.SelectBoundary(value); }
    public ImmutableHashSet<string> HiddenSharedChannels { get => _shared.HiddenChannels; set => _shared.HideChannels(value); }
    private PlotAxisAppearance? _axisAppearance;

    public PlotAxisAppearance? AxisAppearance
    {
        get { VerifyAccess(); return _axisAppearance; }
        set { VerifyAccess(); if (_axisAppearance != value) { _axisAppearance = value; InvalidateRender(); } }
    }

    public IEditSink? EditSink { get; set; }

    public SharedRegionModel? SharedRegions
    {
        get { VerifyAccess(); return _shared.Model; }
        set { VerifyAccess(); _surface.Cancel(); _shared.Install(value); }
    }

    public ImmutableArray<PlotAppearance> SharedRegionStyles
    {
        get { VerifyAccess(); return _shared.Styles; }
        set
        {
            VerifyAccess();
            if (value.IsDefault || value.Any(style => !style.IsValid))
            {
                throw new ArgumentException("Supply initialized channel appearances.", nameof(value));
            }
            _shared.Styles = value;
            InvalidateRender();
        }
    }

    public string? SharedRegionEditError => _shared.Error;
    public event EventHandler<ValueChangedEventArgs<SharedRegionModel?>>? SharedRegionEditCommitted
    {
        add => _shared.EditCommitted += value;
        remove => _shared.EditCommitted -= value;
    }
    public event EventHandler<ValueChangedEventArgs<string?>>? SharedRegionErrorChanged
    {
        add => _shared.ErrorChanged += value;
        remove => _shared.ErrorChanged -= value;
    }

    public bool TryMoveSharedBoundary(string boundaryId, double coordinate)
    {
        VerifyAccess();
        return _shared.TryMove(boundaryId, coordinate);
    }

    public PlotViewport Viewport
    {
        get { VerifyAccess(); return _view; }
        set { VerifyAccess(); PlotFrame.Validate(value); _surface.Cancel(); _shared.Cancel(); SetViewport(value); }
    }

    public ImmutableArray<GraphSeries> Series
    {
        get { VerifyAccess(); return _series; }
        set
        {
            VerifyAccess();
            if (value.IsDefault) { throw new ArgumentException("Use an initialized series array.", nameof(value)); }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (GraphSeries series in value)
            {
                if (series is null || string.IsNullOrWhiteSpace(series.Id) || !ids.Add(series.Id) ||
                    !series.Appearance.IsValid ||
                    series is not (ParametricGraphSeries { Curve: not null } or ScalarGraphSeries { Function: not null }))
                {
                    throw new ArgumentException("Series need unique IDs, a definition and a stroke appearance.", nameof(value));
                }
            }
            _surface.Cancel();
            SetSeries(value);
        }
    }

    public string? SelectedSeriesId
    {
        get { VerifyAccess(); return _selectedSeries; }
        set
        {
            VerifyAccess();
            if (value is not null && Find(_series, value) < 0) { throw new ArgumentException("Unknown series.", nameof(value)); }
            _surface.Cancel();
            Select(value, _selection?.SeriesId == value ? _selection : null);
        }
    }

    public GraphPointSelection? Selection
    {
        get { VerifyAccess(); return _selection; }
        set
        {
            VerifyAccess();
            if (value is { } point && !TryGetPoint(point, out _, out _))
            {
                throw new ArgumentException("Unknown graph point.", nameof(value));
            }
            _surface.Cancel();
            Select(value?.SeriesId ?? _selectedSeries, value);
        }
    }

    public event EventHandler<ValueChangedEventArgs<string?>>? SelectedSeriesChanged;
    public event EventHandler<ValueChangedEventArgs<GraphPointSelection?>>? SelectionChanged;
    public event EventHandler<ValueChangedEventArgs<PlotViewport>>? ViewportChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<GraphSeries>>>? SeriesChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<GraphSeries>>>? EditCommitted;

    public bool TryGraphToLocal(Point2D graph, out Point2D local) => Convert(graph, toLocal: true, out local);
    public bool TryLocalToGraph(Point2D local, out Point2D graph) => Convert(local, toLocal: false, out graph);

    public bool TryGetPoint(GraphPointSelection selection, out Point2D graph, out GraphPointKind kind)
    {
        VerifyAccess();
        graph = default;
        kind = default;
        int index = Find(_series, selection.SeriesId);
        return index >= 0 && TryPoint(_series[index], selection.PointIndex, out graph, out kind);
    }

    public bool TryMovePoint(GraphPointSelection selection, Point2D graph)
        => CommitPointEdit("Move graph point", () => Move(_series, selection, graph));

    internal bool DeleteInterpolationPoint()
    {
        if (_selection is not { } selected) { return false; }
        int index = Find(_series, selected.SeriesId);
        if (index < 0 || _series[index] is not ParametricGraphSeries { Curve: CatmullRomCurve2D curve } series ||
            curve.Points.Count <= (curve.IsClosed ? 3 : 2)) { return false; }
        var next = new CatmullRomCurve2D(
            [.. curve.Points.Where((_, position) => position != selected.PointIndex)], curve.Parameterization, curve.Boundary);
        bool committed = CommitPointEdit("Delete graph interpolation point", () => _series.SetItem(index, series with { Curve = next }));
        if (committed) { Select(selected.SeriesId, null); }
        return committed;
    }

    private bool CommitPointEdit(string label, Func<ImmutableArray<GraphSeries>> next)
    {
        VerifyAccess();
        _surface.Cancel();
        using var edit = WorkspaceEditing.Begin(label, _series, () => _series, SetSeries, EditSink);
        bool committed = false;
        InteractionDispatch.Current.Run(() =>
        {
            if (edit.Update(next()) && edit.Commit())
            {
                committed = true;
                WorkspaceEditing.Notify(EditCommitted, this, edit.Original, edit.Current);
            }
        });
        return committed;
    }

    protected override Size MeasureOverride(Size availableSize) => new(220, 145);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        try { _shared.Cancel(); _surface.Cancel(); }
        finally { base.OnDetachedFromVisualTree(e); }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlotAppearanceProperty || change.Property == GridAppearanceProperty)
        {
            // Input uses the same frame as drawing, so presentation changes apply before the next render.
            _surface.ReferencePresentation = PlotAppearance;
            _surface.GridAppearance = GridAppearance;
            _shared.ConfigurePresentation(PlotAppearance, GridAppearance);
        }
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (SharedRegions is not null)
        {
            _shared.ConfigurePresentation(PlotAppearance, GridAppearance);
            _shared.Draw(context, bounds, ShowGrid, ShowAxisLabels, HorizontalUnit, VerticalUnit, AxisAppearance, Position);
            return;
        }
        _surface.ReferencePresentation = PlotAppearance;
        _surface.GridAppearance = GridAppearance;
        var frame = _surface.Record(bounds);
        if (!frame.IsUsable) { return; }
        _surface.Axes(frame, context, ShowGrid, ShowAxisLabels, HorizontalUnit, VerticalUnit, AxisAppearance);
        _surface.DrawLegend(frame, context, _series.Select(series =>
            (series.Id, series.Id, series.Appearance.Brush, _selectedSeries == series.Id, false)));
        if (!frame.TryTransform(out var transform))
        {
            if (PdForeground is { } ink) { _surface.LabelIn(context, "Viewport is too narrow to draw curves.", frame.Bounds, ink); }
            return;
        }
        context.PushClip(frame.Bounds);
        var scope = new PlotStrokeScope(context, transform);
        scope.Use(PlotStrokeWidthMode.GraphCoordinates);
        foreach (GraphSeries series in _series)
        {
            var appearance = series.Appearance;
            scope.Use(appearance.WidthMode);
            var stroke = appearance.Stroke;
            if ((_surface.Presentation is not null || PlotAppearance is not null) && _selectedSeries == series.Id && stroke.Width <= double.MaxValue / 1.5)
            {
                appearance = appearance with { Stroke = new(stroke.Width * 1.5, stroke.Cap, stroke.Join, stroke.MiterLimit) };
            }
            if (series is ScalarGraphSeries scalar) { frame.DrawScalar(context, scalar.Function, appearance, scalar.ErrorBound); }
            else if (series is ParametricGraphSeries curve)
            {
                Path2D path = _paths.GetValue(curve.Curve, CurvePath);
                context.StrokePath(path, appearance.Brush, appearance.Stroke);
            }
        }
        scope.Close();
        foreach (GraphSeries series in _series)
        {
            for (int index = 0; TryPoint(series, index, out var point, out _); index++)
            {
                if (!TryPlace(frame, point, out var local) || !frame.Contains(local)) { continue; }
                PlotFrame.Handle(context, local, PdIndicatorBrush ?? series.Appearance.Brush, _selection == new GraphPointSelection(series.Id, index));
            }
        }
        if (Position is double position && position >= _view.Horizontal.Minimum &&
            position <= _view.Horizontal.Maximum && (PdIndicatorBrush ?? PdForeground) is { } indicator)
        {
            double x = frame.ToLocal(new(position, _view.Vertical.Minimum)).X;
            context.DrawLine(new(new(x, frame.Bounds.Y), new(x, frame.Bounds.Bottom)), indicator, new(1.5));
        }
        context.Pop();
    }

    internal void SetPlotPresentation(PlotPresentation presentation)
    {
        _surface.Presentation = presentation;
        _shared.Presentation = presentation;
        InvalidateRender();
    }

    internal void ZoomPlot(double factor)
    {
        if (SharedRegions is not null) { _shared.Zoom(factor); }
        else { _surface.Cancel(); _surface.ZoomBy(factor); }
    }
    internal bool ReadPlotPoint(Point2D local, out Point2D point)
    {
        if (SharedRegions is not null) { return _shared.TryRead(local, out point); }
        point = default;
        if (!_surface.TryGetPresented(out var frame) || !frame.Contains(local)) { return false; }
        point = frame.ToGraph(local);
        return true;
    }

    private void SetViewport(PlotViewport value)
    {
        var previous = _view;
        _view = value;
        InvalidateRender();
        WorkspaceEditing.Notify(ViewportChanged, this, previous, value);
    }

    private void SetSeries(ImmutableArray<GraphSeries> value)
    {
        if (_series == value) { return; }
        InteractionDispatch.Current.Run(() =>
        {
            var previous = _series;
            _series = value;
            InvalidateRender();
            GraphPointSelection? selection = _selection is { } point && TryGetPoint(point, out _, out _) ? point : null;
            string? id = _selectedSeries is { } selected && Find(value, selected) >= 0 ? selected : null;
            Select(id, selection);
            WorkspaceEditing.Notify(SeriesChanged, this, previous, value);
        });
    }

    private void Select(string? id, GraphPointSelection? point)
    {
        InteractionDispatch.Current.Run(() =>
        {
            var previousId = _selectedSeries;
            var previousPoint = _selection;
            (_selectedSeries, _selection) = (id, point);
            InvalidateRender();
            WorkspaceEditing.Notify(SelectedSeriesChanged, this, previousId, id);
            WorkspaceEditing.Notify(SelectionChanged, this, previousPoint, point);
        });
    }

    private bool Convert(Point2D value, bool toLocal, out Point2D result)
    {
        VerifyAccess();
        result = default;
        if (!_surface.TryGetPresented(out var frame)) { return false; }
        try { result = toLocal ? frame.ToLocal(value) : frame.ToGraph(value); return true; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    private bool Choose(Point2D local)
    {
        if (!_surface.TryGetPresented(out var frame)) { return false; }
        GraphPointSelection? point = null;
        double best = SelectionRadius;
        for (int index = _series.Length - 1; index >= 0; index--)
        {
            GraphSeries series = _series[index];
            for (int handle = 0; TryPoint(series, handle, out var graph, out _); handle++)
            {
                if (!TryPlace(frame, graph, out var position) || !frame.Contains(position)) { continue; }
                double distance = PlotFrame.Distance(local, position);
                if (distance < best) { best = distance; point = new(series.Id, handle); }
            }
        }
        if (point is { } selected) { Select(selected.SeriesId, selected); return true; }

        string? id = null;
        Point2D coordinate = frame.ToGraph(local);
        for (int i = _series.Length - 1; i >= 0; i--)
        {
            var series = _series[i];
            double distance;
            try
            {
                distance = series switch
                {
                    ScalarGraphSeries scalar when coordinate.X >= scalar.Function.Domain.Minimum &&
                        coordinate.X <= scalar.Function.Domain.Maximum => PlotFrame.Distance(local,
                            frame.ToLocal(new(coordinate.X, scalar.Function.Evaluate(coordinate.X).Value))),
                    ParametricGraphSeries parametric => GeometryQueries2D.ClosestPoint(parametric.Curve, local,
                        new(0.5, 20, 4096), frame.Transform).DistanceUpperBound,
                    _ => double.PositiveInfinity
                };
            }
            catch (ArithmeticException) { continue; }
            catch (GeometryConvergenceException) { continue; }
            if (distance < best) { id = series.Id; best = distance; }
        }
        Select(id, null);
        return false;
    }

    private void KeyPress(object? sender, KeyEventArgs e)
    {
        if (UseDesignerKeymap || e.Handled ||
            e.KeyModifiers != KeyModifiers.None && !(Navigation.AxisModifiers && e.KeyModifiers == KeyModifiers.Shift)) { return; }
        Vector2D direction = e.Key switch
        {
            Key.Left => new(-1, 0), Key.Right => new(1, 0), Key.Down => new(0, -1), Key.Up => new(0, 1), _ => default
        };
        if (direction != default) { e.Handled = NudgePoint(direction, e.KeyModifiers == KeyModifiers.Shift); }
    }

    internal bool NudgePoint(Vector2D direction, bool large)
    {
        if (SharedRegions is not null) { return _shared.NudgeBoundary(direction.X, large); }
        if (_selection is not { } point || !TryGetPoint(point, out var current, out _) ||
            !_surface.TryGetPresented(out var frame) || _surface.IsEditing) { return false; }
        double step = large ? Navigation.LargeNudge : 1;
        var destination = current + new Vector2D(direction.X * frame.View.Horizontal.Width / frame.Bounds.Width * step,
            direction.Y * frame.View.Vertical.Width / frame.Bounds.Height * step);
        return TryMovePoint(point, large ? destination : _surface.SnapPoint(destination));
    }

    private static bool TryPlace(PlotFrame frame, Point2D point, out Point2D local)
    {
        local = default;
        if (point.X < frame.View.Horizontal.Minimum || point.X > frame.View.Horizontal.Maximum ||
            point.Y < frame.View.Vertical.Minimum || point.Y > frame.View.Vertical.Maximum) { return false; }
        local = frame.ToLocal(point);
        return true;
    }

    private static Path2D CurvePath(Curve2D source)
    {
        var cuts = source.Breakpoints.Where(parameter => source.ContinuityAt(parameter) < 0).ToArray();
        if (cuts.Length == 0) { return new([new(source.Start, [new CurvePathSegment2D(source)])]); }
        var contours = new List<PathContour2D>(cuts.Length + 1);
        double first = source.Domain.Minimum;
        foreach (double last in cuts.Append(source.Domain.Maximum))
        {
            var part = source.Slice(new(first, last));
            contours.Add(new(part.Start, [new CurvePathSegment2D(part)]));
            first = last;
        }
        return new(contours.ToArray());
    }

    private static int Find(ImmutableArray<GraphSeries> series, string id)
    {
        for (int index = 0; index < series.Length; index++) { if (series[index].Id == id) { return index; } }
        return -1;
    }

    private static bool TryPoint(GraphSeries series, int index, out Point2D point, out GraphPointKind kind)
    {
        point = default;
        kind = GraphPointKind.ControlPoint;
        if (index < 0) { return false; }
        switch (series)
        {
            case ParametricGraphSeries { Curve: SplineCurve2D spline } when index < spline.ControlPoints.Count:
                point = spline.ControlPoints[index];
                return true;
            case ParametricGraphSeries { Curve: CatmullRomCurve2D catmull } when index < catmull.Points.Count:
                kind = GraphPointKind.InterpolationPoint;
                point = catmull.Points[index];
                return true;
            case ParametricGraphSeries { Curve: SegmentCurve2D bezier }:
                Point2D[] controls = BezierControls(bezier);
                if (index >= controls.Length) { return false; }
                point = controls[index];
                return true;
            case ScalarGraphSeries { Function: ScalarSpline scalar } when index < scalar.Coefficients.Count:
                kind = GraphPointKind.ScalarCoefficient;
                SplineDefinition definition = scalar.Definition;
                int first = Math.Min(index + 1, definition.Knots.Count - definition.Degree);
                double x = definition.Knots[first];
                for (int i = 1; i < definition.Degree; i++)
                {
                    x = double.Lerp(x, definition.Knots[first + i], 1d / (i + 1));
                }
                point = new(Math.Clamp(x, scalar.Domain.Minimum, scalar.Domain.Maximum), scalar.Coefficients[index]);
                return true;
            default: return false;
        }
    }

    private static ImmutableArray<GraphSeries> Move(ImmutableArray<GraphSeries> series, GraphPointSelection selected,
        Point2D destination)
    {
        int index = Find(series, selected.SeriesId), point = selected.PointIndex;
        if (index < 0 || !TryPoint(series[index], point, out Point2D old, out _) || old == destination) { return series; }
        try
        {
            GraphSeries current = series[index];
            GraphSeries? updated = current switch
            {
                ParametricGraphSeries { Curve: SplineCurve2D curve } parametric => parametric with
                { Curve = new SplineCurve2D(curve.Definition, Replace(curve.ControlPoints, point, destination, curve.IsClosed), curve.IsClosed) },
                ParametricGraphSeries { Curve: CatmullRomCurve2D curve } parametric => parametric with
                { Curve = new CatmullRomCurve2D(Replace(curve.Points, point, destination), curve.Parameterization, curve.Boundary) },
                ParametricGraphSeries { Curve: SegmentCurve2D curve } parametric => parametric with
                { Curve = MoveBezier(curve, point, destination) },
                ScalarGraphSeries { Function: ScalarSpline scalar } function when old.Y != destination.Y => function with
                { Function = new ScalarSpline(scalar.Definition, Replace(scalar.Coefficients, point, destination.Y)) },
                _ => null
            };
            return updated is null ? series : series.SetItem(index, updated);
        }
        catch (ArgumentException) { return series; }
    }

    private static T[] Replace<T>(IReadOnlyList<T> items, int index, T value, bool closed = false)
    {
        T[] copy = items.ToArray();
        copy[index] = value;
        if (closed && EqualityComparer<T>.Default.Equals(items[0], items[^1]))
        {
            if (index == 0) { copy[^1] = value; }
            if (index == items.Count - 1) { copy[0] = value; }
        }
        return copy;
    }

    private static Point2D[] BezierControls(SegmentCurve2D curve) => curve.Segment switch
    {
        QuadraticBezierSegment2D q => [curve.Start, q.Control, q.End],
        CubicBezierSegment2D c => [curve.Start, c.Control1, c.Control2, c.End],
        RationalQuadraticBezierSegment2D c => [curve.Start, c.Control, c.End],
        _ => []
    };

    private static SegmentCurve2D MoveBezier(SegmentCurve2D curve, int index, Point2D point)
    {
        Point2D[] controls = Replace(BezierControls(curve), index, point, curve.IsClosed);
        return curve.Segment switch
        {
            QuadraticBezierSegment2D => new(controls[0], new QuadraticBezierSegment2D(controls[1], controls[2])),
            CubicBezierSegment2D => new(controls[0], new CubicBezierSegment2D(controls[1], controls[2], controls[3])),
            RationalQuadraticBezierSegment2D conic =>
                new(controls[0], new RationalQuadraticBezierSegment2D(controls[1], controls[2], conic.Weight)),
            _ => curve
        };
    }
}

