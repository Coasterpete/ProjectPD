using System.Collections.Immutable;
using Avalonia.Input;
using PD.Geometry;
using PD.Rendering;

namespace PD.Controls;

internal sealed class SharedRegionPlot
{
    internal bool UseDesignerKeymap
    {
        get => _surface.UseDesignerKeymap;
        set => _surface.UseDesignerKeymap = value;
    }
    internal bool CancelGesture() => _surface.Cancel();
    internal double SelectionRadius { get; set; } = 8;
    private readonly PdControl _owner;
    private readonly Func<IEditSink?> _sink;
    private readonly PlotSurface<SharedRegionModel?> _surface;
    private string? _boundary;
    private string? _error;

    internal SharedRegionPlot(PdControl owner, Func<PlotViewport> readView, Action<PlotViewport> setView, Func<IEditSink?> sink)
    {
        _owner = owner;
        _sink = sink;
        _surface = new(owner, readView, setView, () => Model, Assign, sink, Choose,
            (model, point) => model is not null && _boundary is { } id ? model.MoveBoundary(id, point.X) : model,
            NotifyCommit, "Move shared boundary", () => Model is not null, Report,
            pressed => Model is { } model && model.Boundaries.FirstOrDefault(item => item.Id == _boundary) is { } boundary
                ? new Point2D(boundary.Coordinate, pressed.Y) : null);
        // Legend handling runs first, so a legend click never starts a boundary drag.
        owner.AddHandler(InputElement.PointerPressedEvent, LegendPressed);
        owner.AddHandler(InputElement.KeyDownEvent, LegendKey);
        _surface.Connect();
    }

    internal SharedRegionModel? Model { get; private set; }
    internal ImmutableArray<PlotAppearance> Styles { get; set; } = [];
    internal PlotFrame? Recording => _surface.Recording;
    internal PlotPresentation? Presentation { set => _surface.Presentation = value; }
    internal PlotNavigationOptions Navigation { set => _surface.Navigation = value with { PointSnap = PlotPointSnap.Off }; }
    internal bool IsEditing => _surface.IsEditing;
    internal string? Error => _error;
    internal string? SelectedChannelId { get; private set; }
    internal string? SelectedBoundaryId => _boundary;
    internal ImmutableHashSet<string> HiddenChannels { get; private set; } = ImmutableHashSet<string>.Empty;
    internal event EventHandler<ValueChangedEventArgs<SharedRegionModel?>>? EditCommitted;
    internal event EventHandler<ValueChangedEventArgs<string?>>? ErrorChanged;

    internal void Install(SharedRegionModel? model)
    {
        if (ReferenceEquals(model, Model)) { return; }
        Cancel();
        _boundary = null;
        Report(null);
        Assign(model);
        if (model is null || !model.Channels.Any(channel => channel.Id == SelectedChannelId)) { SelectedChannelId = null; }
    }

    internal void ConfigurePresentation(PlotPresentationOptions? options, GridAppearance? grid)
    {
        _surface.ReferencePresentation = options;
        _surface.GridAppearance = grid;
    }

    internal void SelectChannel(string? channelId)
    {
        _owner.VerifyAccess();
        if (SelectedChannelId == channelId) { return; }
        SelectedChannelId = channelId;
        _owner.InvalidateRender();
    }

    internal void SelectBoundary(string? boundaryId)
    {
        _owner.VerifyAccess();
        if (_boundary == boundaryId) { return; }
        _surface.Cancel();
        _boundary = boundaryId;
        _owner.InvalidateRender();
    }

    internal void HideChannels(ImmutableHashSet<string> channels)
    {
        _owner.VerifyAccess();
        ArgumentNullException.ThrowIfNull(channels);
        if (HiddenChannels.SetEquals(channels)) { return; }
        HiddenChannels = channels.WithComparer(StringComparer.Ordinal);
        _owner.InvalidateRender();
    }

    internal void Cancel() => _surface.Cancel();
    internal void Zoom(double factor) { Cancel(); _surface.ZoomBy(factor); }
    internal bool TryRead(Point2D local, out Point2D point)
    {
        point = default;
        if (!_surface.TryGetPresented(out var frame) || !frame.Contains(local)) { return false; }
        point = frame.ToGraph(local);
        return true;
    }

    internal bool TryMove(string boundaryId, double coordinate)
    {
        if (Model is not { } model) { return false; }
        Cancel();
        try
        {
            var next = model.MoveBoundary(boundaryId, coordinate);
            using var edit = WorkspaceEditing.Begin("Move shared boundary", Model, () => Model, Assign, _sink());
            if (!edit.Update(next) || !edit.Commit()) { return false; }
            Report(null);
            NotifyCommit(model, next);
            return true;
        }
        catch (Exception error) when (error is ArgumentException or ArithmeticException)
        {
            Report(error.Message);
            return false;
        }
    }

    internal void Draw(DrawingContext context, Rect2D bounds, bool grid, bool labels, string horizontal,
        string vertical, PlotAxisAppearance? axes, double? marker)
    {
        var model = Model!;
        var frame = _surface.Record(bounds);
        if (!frame.IsUsable) { return; }
        var options = _surface.ReferencePresentation;
        if (options is { ShadeRegions: true })
        {
            var shade = new SolidBrush(options.RegionColor ?? new(97, 128, 170, 18));
            for (int index = 0; index < model.Boundaries.Length - 1; index++)
            {
                if (Region(index) is { } region)
                {
                    if (model.Boundaries[index].Id == _boundary && _owner.PdIndicatorBrush is SolidBrush selected)
                    {
                        context.FillRectangle(region, new SolidBrush(selected.Color with { Alpha = 28 }));
                    }
                    else if (index % 2 != 0) { context.FillRectangle(region, shade); }
                }
            }
        }
        _surface.Axes(frame, context, grid, labels, horizontal, vertical, axes);
        if (!frame.TryTransform(out var transform)) { return; }
        var indicator = _owner.PdIndicatorBrush ?? _owner.PdForeground;
        var ink = axes?.LabelBrush ?? _owner.PdForeground;
        _surface.DrawLegend(frame, context, model.Channels.Select((channel, index) =>
            (channel.Id, channel.Name, ChannelPaint(index).Brush, SelectedChannelId == channel.Id, HiddenChannels.Contains(channel.Id))));
        if (options is { ShowRegionHeaders: true } && ink is not null && frame.Bounds.Y - bounds.Y >= 39)
        {
            for (int index = 0; index < model.Boundaries.Length - 1; index++)
            {
                if (Region(index) is not { Width: > 12 } region) { continue; }
                var header = new Rect2D(region.X, frame.Bounds.Y - 18, region.Width, 17);
                var headerBrush = new SolidBrush(options.RegionColor ?? new(97, 128, 170, 36));
                context.FillRoundedRectangle(new(header, new(3, 3)), headerBrush);
                _surface.LabelIn(context, $"Region {index + 1}", new(header.X + 5, header.Y + 3,
                    Math.Max(0, header.Width - 10), 13), ink);
            }
        }
        context.PushClip(frame.Bounds);
        var scope = new PlotStrokeScope(context, transform);
        scope.Use(PlotStrokeWidthMode.GraphCoordinates);
        for (int i = 0; i < model.Channels.Length; i++)
        {
            var channel = model.Channels[i];
            if (HiddenChannels.Contains(channel.Id)) { continue; }
            var appearance = ChannelPaint(i);
            scope.Use(appearance.WidthMode);
            var stroke = appearance.Stroke;
            if (SelectedChannelId == channel.Id && stroke.Width <= double.MaxValue / 1.45)
            {
                appearance = appearance with { Stroke = new(stroke.Width * 1.45, stroke.Cap, stroke.Join, stroke.MiterLimit) };
            }
            frame.DrawScalar(context, model.Function(channel.Id), appearance);
        }
        scope.Close();
        if (indicator is not null)
        {
            foreach (var boundary in model.Boundaries.Skip(1).SkipLast(1))
            {
                Line(boundary.Coordinate, boundary.Id == _boundary ? 2 : .65);
                if (options is not null && boundary.Coordinate >= frame.View.Horizontal.Minimum &&
                    boundary.Coordinate <= frame.View.Horizontal.Maximum)
                {
                    double x = frame.ToLocal(new(boundary.Coordinate, frame.View.Vertical.Minimum)).X;
                    PlotFrame.Handle(context, new(x, frame.Bounds.Y + 6), indicator, boundary.Id == _boundary);
                }
            }
            if (marker is double coordinate) { Line(coordinate, 1.5); }
        }
        context.Pop();
        if (options is { ShowCoordinates: true } && ink is not null && marker is double position &&
            position >= model.Domain.Minimum && position <= model.Domain.Maximum)
        {
            var channel = model.Channels.FirstOrDefault(channel => channel.Id == SelectedChannelId && !HiddenChannels.Contains(channel.Id))
                ?? model.Channels.FirstOrDefault(channel => !HiddenChannels.Contains(channel.Id));
            var numbers = options.HorizontalNumbers ?? new();
            string positionText = numbers.Format(position);
            string valueText = channel is null ? positionText : $"{positionText}  ·  {(options.VerticalNumbers ?? new()).Format(model.Function(channel.Id).Evaluate(position).Value)}";
            _surface.LabelIn(context, valueText, new(frame.Bounds.X, frame.Bounds.Bottom + 24,
                frame.Bounds.Width * .45, Math.Max(0, bounds.Bottom - frame.Bounds.Bottom - 24)), ink);
        }

        PlotAppearance ChannelPaint(int index) => index < Styles.Length ? Styles[index] :
            new(DefaultBrushes[index % DefaultBrushes.Length], new(.01));

        Rect2D? Region(int index)
        {
            double left = Math.Max(frame.View.Horizontal.Minimum, model.Boundaries[index].Coordinate);
            double right = Math.Min(frame.View.Horizontal.Maximum, model.Boundaries[index + 1].Coordinate);
            if (left >= right) { return null; }
            double x = frame.ToLocal(new(left, frame.View.Vertical.Minimum)).X;
            double end = frame.ToLocal(new(right, frame.View.Vertical.Minimum)).X;
            return new(x, frame.Bounds.Y, Math.Max(0, end - x), frame.Bounds.Height);
        }

        void Line(double coordinate, double width)
        {
            if (coordinate < frame.View.Horizontal.Minimum || coordinate > frame.View.Horizontal.Maximum) { return; }
            double x = frame.ToLocal(new(coordinate, frame.View.Vertical.Minimum)).X;
            context.DrawLine(new(new(x, frame.Bounds.Y), new(x, frame.Bounds.Bottom)), indicator!, new(width));
        }
    }

    private void LegendPressed(object? sender, PointerPressedEventArgs e)
    {
        if (Model is null || e.GetCurrentPoint(_owner).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            !_surface.TryGetPresented(out var frame) || frame.Legend.IsDefaultOrEmpty) { return; }
        var position = e.GetPosition(_owner);
        Point2D point = new(position.X, position.Y);
        foreach (var (id, bounds) in frame.Legend)
        {
            if (point.X < bounds.X || point.X > bounds.Right || point.Y < bounds.Y || point.Y > bounds.Bottom) { continue; }
            SelectChannel(id);
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) { ToggleChannel(id); }
            _ = _owner.TryFocus();
            e.Handled = true;
            return;
        }
    }

    private void LegendKey(object? sender, KeyEventArgs e)
    {
        if (UseDesignerKeymap || _surface.ReferencePresentation is not { ShowLegend: true } ||
            e.Source != _owner || e.KeyModifiers != KeyModifiers.Control) { return; }
        e.Handled = e.Key switch
        {
            Key.Space => ToggleSelectedChannel(), Key.Left => CycleChannel(-1), Key.Right => CycleChannel(1), _ => false
        };
    }

    internal bool CycleChannel(int step)
    {
        if (Model is not { Channels.Length: > 0 } model) { return false; }
        int index = model.Channels.IndexOf(model.Channels.FirstOrDefault(channel => channel.Id == SelectedChannelId)!);
        int next = index < 0 ? (step < 0 ? model.Channels.Length - 1 : 0) :
            (index + step + model.Channels.Length) % model.Channels.Length;
        SelectChannel(model.Channels[next].Id);
        return true;
    }

    internal bool ToggleSelectedChannel()
    {
        if (SelectedChannelId is not { } selected) { return false; }
        ToggleChannel(selected);
        return true;
    }

    internal bool NudgeBoundary(double direction, bool large)
    {
        if (direction == 0 || IsEditing || Model is not { } model ||
            model.Boundaries.FirstOrDefault(boundary => boundary.Id == SelectedBoundaryId) is not { } selected ||
            !_surface.TryGetPresented(out var frame)) { return false; }
        double step = large ? _surface.Navigation.LargeNudge : 1;
        return TryMove(selected.Id, selected.Coordinate + direction * frame.View.Horizontal.Width / frame.Bounds.Width * step);
    }

    private void ToggleChannel(string id) => HideChannels(HiddenChannels.Contains(id) ? HiddenChannels.Remove(id) : HiddenChannels.Add(id));

    private static readonly DrawingBrush[] DefaultBrushes =
    [new SolidBrush(new(64, 148, 234)), new SolidBrush(new(239, 122, 68)), new SolidBrush(new(52, 174, 123)),
        new SolidBrush(new(190, 117, 218)), new SolidBrush(new(214, 164, 57))];

    private bool Choose(Point2D local)
    {
        if (!_surface.TryGetPresented(out var frame) || Model is not { } model) { return false; }
        double nearest = SelectionRadius;
        _boundary = null;
        foreach (var boundary in model.Boundaries.Skip(1).SkipLast(1))
        {
            if (boundary.Coordinate < frame.View.Horizontal.Minimum || boundary.Coordinate > frame.View.Horizontal.Maximum) { continue; }
            double x = frame.ToLocal(new(boundary.Coordinate, frame.View.Vertical.Minimum)).X;
            if (Math.Abs(local.X - x) >= nearest) { continue; }
            nearest = Math.Abs(local.X - x);
            _boundary = boundary.Id;
        }
        _owner.InvalidateRender();
        return _boundary is not null;
    }

    private void Assign(SharedRegionModel? model)
    {
        if (ReferenceEquals(model, Model)) { return; }
        Model = model;
        _owner.InvalidateRender();
    }

    private void Report(string? error)
    {
        string? previous = _error;
        _error = error;
        if (previous != error) { WorkspaceEditing.Notify(ErrorChanged, _owner, previous, error); }
    }

    private void NotifyCommit(SharedRegionModel? before, SharedRegionModel? after) =>
        WorkspaceEditing.Notify(EditCommitted, _owner, before, after);
}
