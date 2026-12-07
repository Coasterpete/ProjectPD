using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using PD.Geometry;
using PD.Rendering;

namespace PD.Controls;

public enum TimelineInterpolation { Eased, CubicHermite }
public sealed record TimelineKey(string Id, GraphKeyframe Keyframe,
    TimelineInterpolation OutgoingInterpolation = TimelineInterpolation.Eased, EasingFunction? Easing = null)
{
    public IScalarFunction? TransitionFunction { get; init; }
}
public sealed record TimelineRegion(string Id, string Name, ParameterInterval Domain)
{
    public IScalarFunction? Function { get; init; }
}

public sealed record TimelineChannel(string Id, string Name, ImmutableArray<TimelineKey> Keys,
    ImmutableArray<TimelineRegion> Regions, PlotAppearance Appearance)
{
    public PiecewiseScalarFunction BuildFunction()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Id);
        ArgumentNullException.ThrowIfNull(Name);
        if (Keys.IsDefault || Keys.Length < 2 || Regions.IsDefault)
        {
            throw new ArgumentException("A channel requires an initialized region list and at least two keys.");
        }
        GraphNumerics.ValidateKeys(Keys.Select(key => key.Keyframe).ToArray());
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in Keys)
        {
            if (string.IsNullOrWhiteSpace(key.Id) || !ids.Add(key.Id) || !Enum.IsDefined(key.OutgoingInterpolation))
            {
                throw new ArgumentException("Channel keys require unique IDs and a supported interpolation.");
            }
        }
        ids.Clear();
        double end = Keys[0].Keyframe.Coordinate;
        foreach (var region in Regions)
        {
            if (region is null || string.IsNullOrWhiteSpace(region.Id) || !ids.Add(region.Id) ||
                region.Domain.Width <= 0 || region.Domain.Minimum < end ||
                region.Domain.Maximum > Keys[^1].Keyframe.Coordinate)
            {
                throw new ArgumentException("Regions must have unique IDs and ordered, nonoverlapping boundaries inside the channel.");
            }
            end = region.Domain.Maximum;
        }

        var segments = new IScalarFunction[Keys.Length - 1];
        for (int i = 0; i < segments.Length; i++)
        {
            TimelineKey start = Keys[i];
            GraphKeyframe a = start.Keyframe, b = Keys[i + 1].Keyframe;
            segments[i] = start.TransitionFunction is null && start.OutgoingInterpolation == TimelineInterpolation.CubicHermite
                ? PiecewiseScalarFunction.Hermite(a, b)
                : FunctionSegment.Transition(new(a.Coordinate, b.Coordinate), a.Value, b.Value, start.TransitionFunction ?? start.Easing);
        }
        return new(segments);
    }

    public ScalarRegion GetRegionFunction(string regionId)
    {
        var region = Regions.FirstOrDefault(item => item.Id == regionId) ??
            throw new ArgumentException("Unknown timeline region.", nameof(regionId));
        return new(region.Function is { } function ? new FunctionSegment(region.Domain, function) : BuildFunction(), region.Domain);
    }
}

public enum TimelineSelectionKind { Keyframe, Region, RegionStart, RegionEnd }
public readonly record struct TimelineSelection(string ChannelId, TimelineSelectionKind Kind, string ItemId);

public sealed class TimelineEditor : PdControl
{
    public static readonly StyledProperty<PlotPresentationOptions?> PlotAppearanceProperty = AvaloniaProperty.Register<TimelineEditor, PlotPresentationOptions?>(
        nameof(PlotAppearance), null, validate: value => value is null or { IsValid: true });
    public static readonly StyledProperty<GridAppearance?> GridAppearanceProperty = AvaloniaProperty.Register<TimelineEditor, GridAppearance?>(
        nameof(GridAppearance), null, validate: value => value is null or { IsValid: true });
    public static readonly StyledProperty<string> HorizontalUnitProperty = AvaloniaProperty.Register<TimelineEditor, string>(
        nameof(HorizontalUnit), "", validate: value => value is not null);
    public static readonly StyledProperty<string> VerticalUnitProperty = AvaloniaProperty.Register<TimelineEditor, string>(
        nameof(VerticalUnit), "", validate: value => value is not null);

    public static readonly StyledProperty<bool> ShowGridProperty = AvaloniaProperty.Register<TimelineEditor, bool>(nameof(ShowGrid), true);
    public static readonly StyledProperty<bool> ShowAxisLabelsProperty = AvaloniaProperty.Register<TimelineEditor, bool>(nameof(ShowAxisLabels), true);

    static TimelineEditor()
    {
        AffectsRender<TimelineEditor>(PlotAppearanceProperty, GridAppearanceProperty, ShowGridProperty, ShowAxisLabelsProperty,
            HorizontalUnitProperty, VerticalUnitProperty);
    }

    public bool ShowGrid { get => GetValue(ShowGridProperty); set => SetValue(ShowGridProperty, value); }
    public bool ShowAxisLabels { get => GetValue(ShowAxisLabelsProperty); set => SetValue(ShowAxisLabelsProperty, value); }

    private readonly PlotSurface<ImmutableArray<TimelineChannel>> _surface;
    private readonly SharedRegionPlot _shared;
    private readonly ConditionalWeakTable<TimelineChannel, PiecewiseScalarFunction> _functions = new();
    private readonly ConditionalWeakTable<TimelineRegion, ScalarRegion> _regionFunctions = new();
    private ImmutableArray<TimelineChannel> _channels = [];
    private PlotViewport _view = new(new(0, 1), new(0, 1));
    private TimelineSelection? _selection;
    private double? _position;
    private double? _snapInterval;
    private double _snapOrigin;

    public TimelineEditor()
    {
        Focusable = true;
        _shared = new(this, () => _view, SetViewport, () => EditSink);
        _surface = new(this, () => _view, SetViewport, () => _channels, SetChannels, () => EditSink,
            Choose, (state, point) => _selection is { } selection ? Move(state, selection, point.X, point.Y) : state,
            (a, b) => WorkspaceEditing.Notify(EditCommitted, this, a, b), "Edit timeline", () => SharedRegions is null,
            anchor: Anchor);
        _surface.Connect();
    }

    public string HorizontalUnit { get => GetValue(HorizontalUnitProperty); set => SetValue(HorizontalUnitProperty, value); }
    internal double SelectionRadius { get; set; } = 8;
    internal SharedRegionPlot SharedPlot => _shared;
    internal bool UseDesignerKeymap
    {
        set { _surface.UseDesignerKeymap = value; _shared.UseDesignerKeymap = value; }
    }
    internal bool CancelGesture() => _surface.Cancel() || _shared.CancelGesture();
    internal PlotNavigationOptions Navigation
    {
        get => _surface.Navigation;
        set { _surface.Navigation = value with { PointSnap = PlotPointSnap.Off }; _shared.Navigation = value; }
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
            foreach (var channel in _channels)
            {
                if (selection && _selection is { } chosen && chosen.ChannelId != channel.Id) { continue; }
                if (selection && _selection is { Kind: TimelineSelectionKind.Keyframe } key)
                {
                    foreach (var item in channel.Keys.Where(item => item.Id == key.ItemId))
                    {
                        yield return new(item.Keyframe.Coordinate, item.Keyframe.Value);
                    }
                    continue;
                }
                foreach (var item in channel.Keys) { yield return new(item.Keyframe.Coordinate, item.Keyframe.Value); }
                foreach (var point in PlotFraming.Evaluate(Function(channel))) { yield return point; }
            }
        }
    }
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

    public ImmutableArray<TimelineChannel> Channels
    {
        get { VerifyAccess(); return _channels; }
        set
        {
            VerifyAccess();
            if (value.IsDefault) { throw new ArgumentException("Use an initialized channel array.", nameof(value)); }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var channel in value)
            {
                if (channel is null || !ids.Add(channel.Id) || !channel.Appearance.IsValid)
                {
                    throw new ArgumentException("Channels need a unique ID and a stroke appearance.", nameof(value));
                }
                _ = Function(channel);
            }
            _surface.Cancel();
            SetChannels(value);
        }
    }

    public TimelineSelection? Selection
    {
        get { VerifyAccess(); return _selection; }
        set
        {
            VerifyAccess();
            if (value is { } selection && !Contains(selection)) { throw new ArgumentException("Unknown timeline item.", nameof(value)); }
            _surface.Cancel();
            Select(value);
        }
    }

    public double? Position
    {
        get { VerifyAccess(); return _position; }
        set
        {
            VerifyAccess();
            if (value is double coordinate && !double.IsFinite(coordinate)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            _position = value;
            InvalidateRender();
        }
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

    public double? SnapInterval
    {
        get { VerifyAccess(); return _snapInterval; }
        set
        {
            VerifyAccess();
            if (value is double interval && !(interval > 0 && double.IsFinite(interval))) { throw new ArgumentOutOfRangeException(nameof(value)); }
            _snapInterval = value;
        }
    }
    public double SnapOrigin
    {
        get { VerifyAccess(); return _snapOrigin; }
        set
        {
            VerifyAccess();
            if (!double.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            _snapOrigin = value;
        }
    }

    public event EventHandler<ValueChangedEventArgs<TimelineSelection?>>? SelectionChanged;
    public event EventHandler<ValueChangedEventArgs<PlotViewport>>? ViewportChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<TimelineChannel>>>? ChannelsChanged;
    public event EventHandler<ValueChangedEventArgs<ImmutableArray<TimelineChannel>>>? EditCommitted;

    public bool TryMoveKey(string channelId, string keyId, double coordinate, double value) =>
        Commit(new(channelId, TimelineSelectionKind.Keyframe, keyId), coordinate, value);

    public bool TryMoveRegionBoundary(string channelId, string regionId, bool isStart, double coordinate) =>
        Commit(new(channelId, isStart ? TimelineSelectionKind.RegionStart : TimelineSelectionKind.RegionEnd, regionId),
            coordinate, 0);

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
        _surface.DrawLegend(frame, context, _channels.Select(channel =>
            (channel.Id, channel.Name, channel.Appearance.Brush, _selection?.ChannelId == channel.Id, false)));
        if (!frame.TryTransform(out var transform))
        {
            if (PdForeground is { } ink) { _surface.LabelIn(context, "Viewport is too narrow to draw curves.", frame.Bounds, ink); }
            return;
        }
        context.PushClip(frame.Bounds);
        foreach (var channel in _channels)
        {
            foreach (var region in channel.Regions)
            {
                double l = Math.Max(region.Domain.Minimum, _view.Horizontal.Minimum);
                double r = Math.Min(region.Domain.Maximum, _view.Horizontal.Maximum);
                if (l >= r) { continue; }
                double x = frame.ToLocal(new(l, _view.Vertical.Minimum)).X;
                double right = frame.ToLocal(new(r, _view.Vertical.Minimum)).X;
                DrawingBrush brush = PdIndicatorBrush ?? channel.Appearance.Brush;
                _surface.LabelIn(context, region.Name, new(x + 4, frame.Bounds.Y + 4, Math.Max(0, right - x - 8), 16), brush);
                if (_selection is { } selected && selected.ItemId == region.Id && selected.ChannelId == channel.Id &&
                    selected.Kind != TimelineSelectionKind.Keyframe)
                {
                    context.StrokeRectangle(new(x, frame.Bounds.Y, right - x, frame.Bounds.Height), brush, new(1));
                }
                else
                {
                    context.DrawLine(new(new(x, frame.Bounds.Y), new(x, frame.Bounds.Bottom)), brush, new(0.6));
                    context.DrawLine(new(new(right, frame.Bounds.Y), new(right, frame.Bounds.Bottom)), brush, new(0.6));
                }
            }
        }
        var scope = new PlotStrokeScope(context, transform);
        scope.Use(PlotStrokeWidthMode.GraphCoordinates);
        foreach (var channel in _channels)
        {
            scope.Use(channel.Appearance.WidthMode);
            frame.DrawScalar(context, Function(channel), channel.Appearance);
            foreach (var region in channel.Regions.Where(item => item.Function is not null))
            {
                frame.DrawScalar(context, _regionFunctions.GetValue(region, item => channel.GetRegionFunction(item.Id)), channel.Appearance);
            }
        }
        scope.Close();

        foreach (var channel in _channels)
        {
            foreach (var key in channel.Keys)
            {
                var graph = key.Keyframe;
                if (graph.Coordinate < _view.Horizontal.Minimum || graph.Coordinate > _view.Horizontal.Maximum ||
                    graph.Value < _view.Vertical.Minimum || graph.Value > _view.Vertical.Maximum) { continue; }
                var local = frame.ToLocal(new(graph.Coordinate, graph.Value));
                PlotFrame.Handle(context, local, PdIndicatorBrush ?? channel.Appearance.Brush,
                    _selection == new TimelineSelection(channel.Id, TimelineSelectionKind.Keyframe, key.Id));
            }
        }
        if (_position is double position && position >= _view.Horizontal.Minimum && position <= _view.Horizontal.Maximum &&
            (PdIndicatorBrush ?? PdForeground) is { } indicator)
        {
            double x = frame.ToLocal(new(position, _view.Vertical.Minimum)).X;
            context.DrawLine(new(new(x, frame.Bounds.Y), new(x, frame.Bounds.Bottom)), indicator, new(1.5));
        }
        context.Pop();
    }

    private PiecewiseScalarFunction Function(TimelineChannel channel) => _functions.GetValue(channel, value => value.BuildFunction());

    private bool Commit(TimelineSelection selection, double coordinate, double value)
    {
        VerifyAccess();
        if (!double.IsFinite(coordinate) || !double.IsFinite(value)) { return false; }
        return CommitChannels("Edit timeline", () => Move(_channels, selection, coordinate, value));
    }

    internal bool NudgeSelection(Vector2D direction, bool large)
    {
        if (SharedRegions is not null) { return _shared.NudgeBoundary(direction.X, large); }
        if (_selection is not { } selected || !_surface.TryGetPresented(out var frame) || _surface.IsEditing ||
            Anchor(default) is not { } current) { return false; }
        double step = large ? Navigation.LargeNudge : 1;
        return Commit(selected, current.X + direction.X * frame.View.Horizontal.Width / frame.Bounds.Width * step,
            current.Y + direction.Y * frame.View.Vertical.Width / frame.Bounds.Height * step);
    }

    internal bool DeleteKeyframe()
    {
        if (_selection is not { Kind: TimelineSelectionKind.Keyframe } selected ||
            _channels.FirstOrDefault(channel => channel.Id == selected.ChannelId) is not { Keys.Length: > 2 } channel) { return false; }
        var next = channel with { Keys = channel.Keys.RemoveAll(key => key.Id == selected.ItemId) };
        _ = Function(next); // Reject removal that would leave a region outside the channel's key domain.
        return CommitChannels("Delete timeline keyframe", () => _channels.Replace(channel, next));
    }

    private bool CommitChannels(string label, Func<ImmutableArray<TimelineChannel>> next)
    {
        _surface.Cancel();
        using var edit = WorkspaceEditing.Begin(label, _channels, () => _channels, SetChannels, EditSink);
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

    private void SetViewport(PlotViewport value)
    {
        var previous = _view;
        _view = value;
        InvalidateRender();
        WorkspaceEditing.Notify(ViewportChanged, this, previous, value);
    }

    private void SetChannels(ImmutableArray<TimelineChannel> value)
    {
        if (_channels == value) { return; }
        InteractionDispatch.Current.Run(() =>
        {
            var previous = _channels;
            _channels = value;
            if (_selection is { } selected && !Contains(selected)) { Select(null); }
            InvalidateRender();
            WorkspaceEditing.Notify(ChannelsChanged, this, previous, value);
        });
    }

    private void Select(TimelineSelection? value)
    {
        var previous = _selection;
        _selection = value;
        InvalidateRender();
        WorkspaceEditing.Notify(SelectionChanged, this, previous, value);
    }

    private bool Contains(TimelineSelection selection)
    {
        var channel = _channels.FirstOrDefault(item => item.Id == selection.ChannelId);
        return channel is not null && (selection.Kind switch
        {
            TimelineSelectionKind.Keyframe => channel.Keys.Any(key => key.Id == selection.ItemId),
            TimelineSelectionKind.Region or TimelineSelectionKind.RegionStart or TimelineSelectionKind.RegionEnd =>
                channel.Regions.Any(region => region.Id == selection.ItemId),
            _ => false
        });
    }

    /// <summary>The graph position of the selected handle, so a drag keeps its grab offset.</summary>
    private Point2D? Anchor(Point2D pressed)
    {
        if (_selection is not { } selection || _channels.FirstOrDefault(item => item.Id == selection.ChannelId) is not { } channel)
        {
            return null;
        }
        return selection.Kind switch
        {
            TimelineSelectionKind.Keyframe => channel.Keys.FirstOrDefault(key => key.Id == selection.ItemId) is { } key
                ? new Point2D(key.Keyframe.Coordinate, key.Keyframe.Value) : null,
            TimelineSelectionKind.RegionStart => channel.Regions.FirstOrDefault(region => region.Id == selection.ItemId) is { } start
                ? new Point2D(start.Domain.Minimum, pressed.Y) : null,
            TimelineSelectionKind.RegionEnd => channel.Regions.FirstOrDefault(region => region.Id == selection.ItemId) is { } end
                ? new Point2D(end.Domain.Maximum, pressed.Y) : null,
            _ => null
        };
    }

    private bool Choose(Point2D point)
    {
        if (!_surface.TryGetPresented(out var frame)) { return false; }
        double distance = SelectionRadius;
        TimelineSelection? selected = null;
        for (int i = _channels.Length - 1; i >= 0; i--)
        {
            var channel = _channels[i];
            foreach (var key in channel.Keys)
            {
                if (key.Keyframe.Coordinate < _view.Horizontal.Minimum || key.Keyframe.Coordinate > _view.Horizontal.Maximum ||
                    key.Keyframe.Value < _view.Vertical.Minimum || key.Keyframe.Value > _view.Vertical.Maximum) { continue; }
                double gap = PlotFrame.Distance(point, frame.ToLocal(new(key.Keyframe.Coordinate, key.Keyframe.Value)));
                if (gap >= distance) { continue; }
                distance = gap;
                selected = new(channel.Id, TimelineSelectionKind.Keyframe, key.Id);
            }
        }
        if (selected is not null) { Select(selected); return true; }

        double x = frame.ToGraph(point).X;
        for (int i = _channels.Length - 1; i >= 0; i--)
        {
            var channel = _channels[i];
            foreach (var region in channel.Regions)
            {
                double start = RegionDistance(region.Domain.Minimum);
                double end = RegionDistance(region.Domain.Maximum);
                double gap = Math.Min(start, end);
                if (gap >= distance) { continue; }
                distance = gap;
                selected = new(channel.Id, start <= end ? TimelineSelectionKind.RegionStart : TimelineSelectionKind.RegionEnd, region.Id);
            }
        }
        if (selected is not null) { Select(selected); return true; }
        foreach (var channel in _channels.Reverse())
        {
            var region = channel.Regions.FirstOrDefault(item => x >= item.Domain.Minimum && x <= item.Domain.Maximum);
            if (region is not null) { Select(new(channel.Id, TimelineSelectionKind.Region, region.Id)); return false; }
        }
        Select(null);
        return false;

        double RegionDistance(double boundary) => boundary < _view.Horizontal.Minimum || boundary > _view.Horizontal.Maximum
            ? double.PositiveInfinity
            : Math.Abs(frame.ToLocal(new(boundary, _view.Vertical.Minimum)).X - point.X);
    }

    private ImmutableArray<TimelineChannel> Move(ImmutableArray<TimelineChannel> state, TimelineSelection selection,
        double x, double y)
    {
        int i = -1;
        for (int index = 0; index < state.Length; index++) { if (state[index].Id == selection.ChannelId) { i = index; break; } }
        if (i < 0) { return state; }
        var channel = state[i];
        var keys = channel.Keys;
        var regions = channel.Regions;
        if (_snapInterval is double snap)
        {
            double rounded = Math.Round((x - _snapOrigin) / snap, MidpointRounding.AwayFromZero) * snap + _snapOrigin;
            if (double.IsFinite(rounded)) { x = rounded; }
        }
        if (selection.Kind == TimelineSelectionKind.Keyframe)
        {
            int j = -1;
            for (int index = 0; index < keys.Length; index++) { if (keys[index].Id == selection.ItemId) { j = index; break; } }
            if (j < 0) { return state; }
            double low = j > 0 ? Math.BitIncrement(keys[j - 1].Keyframe.Coordinate) : -double.MaxValue;
            double high = j < keys.Length - 1 ? Math.BitDecrement(keys[j + 1].Keyframe.Coordinate) : double.MaxValue;
            if (!regions.IsEmpty && j == 0) { high = Math.Min(high, regions[0].Domain.Minimum); }
            if (!regions.IsEmpty && j == keys.Length - 1) { low = Math.Max(low, regions[^1].Domain.Maximum); }
            if (low > high) { return state; }
            var key = keys[j].Keyframe with { Coordinate = Math.Clamp(x, low, high), Value = y };
            if (key == keys[j].Keyframe) { return state; }
            channel = channel with { Keys = keys.SetItem(j, keys[j] with { Keyframe = key }) };
        }
        else if (selection.Kind is TimelineSelectionKind.RegionStart or TimelineSelectionKind.RegionEnd)
        {
            int j = -1;
            for (int index = 0; index < regions.Length; index++) { if (regions[index].Id == selection.ItemId) { j = index; break; } }
            if (j < 0) { return state; }
            var region = regions[j];
            bool start = selection.Kind == TimelineSelectionKind.RegionStart;
            int adjacentIndex = j + (start ? -1 : 1);
            TimelineRegion? adjacent = adjacentIndex >= 0 && adjacentIndex < regions.Length ? regions[adjacentIndex] : null;
            bool shared = adjacent is not null && (start ? adjacent.Domain.Maximum == region.Domain.Minimum :
                adjacent.Domain.Minimum == region.Domain.Maximum);
            double low = start
                ? shared ? Math.BitIncrement(adjacent!.Domain.Minimum) : adjacent?.Domain.Maximum ?? keys[0].Keyframe.Coordinate
                : Math.BitIncrement(region.Domain.Minimum);
            double high = start ? Math.BitDecrement(region.Domain.Maximum)
                : shared ? Math.BitDecrement(adjacent!.Domain.Maximum) : adjacent?.Domain.Minimum ?? keys[^1].Keyframe.Coordinate;
            if (low > high) { return state; }
            x = Math.Clamp(x, low, high);
            var domain = start ? new ParameterInterval(x, region.Domain.Maximum) : new(region.Domain.Minimum, x);
            if (domain == region.Domain) { return state; }
            regions = regions.SetItem(j, region with { Domain = domain });
            if (shared)
            {
                var neighbor = adjacent!;
                regions = regions.SetItem(adjacentIndex, neighbor with
                {
                    Domain = start ? new(neighbor.Domain.Minimum, x) : new(x, neighbor.Domain.Maximum)
                });
            }
            channel = channel with { Regions = regions };
        }
        else { return state; }
        try { _ = Function(channel); }
        catch (ArgumentException) { return state; }
        catch (ArithmeticException) { return state; }
        return state.SetItem(i, channel);
    }
}

