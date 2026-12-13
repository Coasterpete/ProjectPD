using Avalonia.Input;
using PD.Geometry;
using PD.Rendering;

namespace PD.Controls;

/// <summary>Appearance of an ordered sample stream. Width and marker radius are in DIPs.</summary>
public sealed record TelemetryStyle(string Label, ColorRgba32 Color, double Width = 1.5,
    double MarkerRadius = 0, bool Visible = true);

/// <summary>Automatic ranges use visible streams. Set either interval to frame that axis manually.</summary>
public sealed record TelemetryAxes(ParameterInterval? Horizontal = null, ParameterInterval? Vertical = null,
    double Padding = .05, string HorizontalUnit = "", string VerticalUnit = "",
    PlotPresentationOptions? Presentation = null);

/// <summary>Identifies one original sample, independently of any display transformation.</summary>
public readonly record struct TelemetrySample(string Series, int Index, Point2D Point);

/// <summary>
/// UI-thread plot for ordered binary64 data. Submit batches on the Avalonia dispatcher.
/// Wheel and middle drag navigate. Left drag changes ordinates only when editing is enabled.
/// </summary>
public sealed class TelemetryPlot : PdControl
{
    private sealed class StreamData(TelemetryStyle style)
    {
        internal TelemetryStyle Style = style;
        internal readonly List<Point2D> Points = [];
        internal double Min = double.PositiveInfinity, Max = double.NegativeInfinity;
        private int _first, _last;
        private Path2D? _path;

        internal void Replace(int index, Point2D point)
        {
            Points[index] = point;
            Min = double.PositiveInfinity;
            Max = double.NegativeInfinity;
            _path = null;
            foreach (var p in Points) { Include(p); }
        }

        private void Include(Point2D point)
        {
            Min = Math.Min(Min, point.Y);
            Max = Math.Max(Max, point.Y);
        }

        internal int Bound(double x, bool upper)
        {
            int a = 0, b = Points.Count;
            while (a < b)
            {
                int m = (a + b) / 2;
                if (Points[m].X < x || upper && Points[m].X == x) { a = m + 1; }
                else { b = m; }
            }
            return a;
        }

        // Retain both endpoints of any segment crossing the viewport. The bridge does
        // the physical-pixel conversion after projection, without resampling the data.
        internal Path2D Path(int first, int last)
        {
            if (_path != null && first == _first && last == _last) { return _path; }
            var segments = new PathSegment2D[last - first];
            for (int i = first; i < last; i++) { segments[i - first] = new LinePathSegment2D(Points[i + 1]); }
            _first = first;
            _last = last;
            return _path = new Path2D([new PathContour2D(Points[first], segments)]);
        }
    }

    private readonly Dictionary<string, StreamData> _streams = new(StringComparer.Ordinal);
    private readonly PlotSurface<TelemetrySample> _surface;
    private TelemetrySample _selected;
    private TelemetryAxes _axes = new();
    private PlotViewport _view = new(new(0, 1), new(0, 1));
    private bool _edit, _crosshair;
    private static readonly PlotPresentationOptions Defaults = new(ShowRegionHeaders: false);

    /// <summary>Creates an empty, read-only plot with automatic ranges.</summary>
    public TelemetryPlot()
    {
        Focusable = true;
        _surface = new(this, () => _view, ManualView, () => _selected, Replace, () => null,
            Select, (sample, p) => sample with { Point = new(sample.Point.X, p.Y) },
            (_, sample) => { Reframe(); SampleEdited?.Invoke(this, sample); }, "Move sample",
            anchor: _ => _selected.Point, reportEdit: _ => { });
        _surface.ReferencePresentation = Defaults;
        _surface.LegendOffset = 16;
        _surface.Navigation = new(AxisModifiers: true);
        _surface.Connect();
        PointerMoved += (_, e) =>
        {
            var local = e.GetPosition(this);
            SetCursor(TryInspect(new(local.X, local.Y), out var point) ? point : null);
        };
        PointerExited += (_, _) => SetCursor(null);
        PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
                !_surface.TryGetPresented(out var frame) || frame.Legend.IsDefaultOrEmpty) { return; }
            var p = e.GetPosition(this);
            foreach (var (id, rect) in frame.Legend)
            {
                if (p.X < rect.X || p.X > rect.Right || p.Y < rect.Y || p.Y > rect.Bottom ||
                    !_streams.TryGetValue(id, out var stream)) { continue; }
                SetSeries(id, stream.Style with { Visible = !stream.Style.Visible });
                e.Handled = true;
                break;
            }
        };
    }

    /// <summary>Raised once after a pointer edit commits.</summary>
    public event EventHandler<TelemetrySample>? SampleEdited;
    /// <summary>Raised as the cursor moves through or leaves the plotting area.</summary>
    public event EventHandler? CursorChanged;
    /// <summary>Current pointer coordinates in the axis units, or null outside the plot.</summary>
    public Point2D? CursorPosition { get; private set; }
    /// <summary>Current effective range including automatic padding.</summary>
    public PlotViewport Viewport => _view;
    /// <summary>Enables dragging the nearest visible sample vertically.</summary>
    public bool IsEditable
    {
        get => _edit;
        set { VerifyAccess(); if (!value) { _surface.Cancel(); } _edit = value; }
    }
    /// <summary>Show crosshair lines at the pointer.</summary>
    public bool ShowCrosshair
    {
        get => _crosshair;
        set { VerifyAccess(); _crosshair = value; InvalidateRender(); }
    }
    /// <summary>Axis ranges, names, formatting, units and legend settings.</summary>
    public TelemetryAxes Axes
    {
        get => _axes;
        set
        {
            VerifyAccess();
            ArgumentNullException.ThrowIfNull(value);
            if (!double.IsFinite(value.Padding) || value.Padding is < 0 or > 1 || value.Presentation is { IsValid: false } ||
                value.HorizontalUnit == null || value.VerticalUnit == null) { throw new ArgumentException("Invalid plot settings."); }
            PlotFrame.Validate(new(value.Horizontal ?? _view.Horizontal, value.Vertical ?? _view.Vertical));
            _surface.Cancel();
            _axes = value;
            _surface.ReferencePresentation = value.Presentation ?? Defaults;
            Reframe();
        }
    }

    /// <summary>Creates a series or changes its appearance without replacing its samples.</summary>
    public void SetSeries(string id, TelemetryStyle style)
    {
        VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(style);
        if (style.Label == null || !double.IsFinite(style.Width) || style.Width <= 0 ||
            !double.IsFinite(style.MarkerRadius) || style.MarkerRadius < 0) { throw new ArgumentException("Invalid series appearance."); }
        _surface.Cancel();
        if (_streams.TryGetValue(id, out var stream)) { stream.Style = style; }
        else { _streams.Add(id, new(style)); }
        Reframe();
    }

    /// <summary>Appends nondecreasing X samples atomically with one frame request per batch.</summary>
    public void Append(string id, ReadOnlySpan<Point2D> samples)
    {
        VerifyAccess();
        var stream = _streams[id];
        if (samples.IsEmpty) { return; }
        double last = stream.Points.Count == 0 ? double.NegativeInfinity : stream.Points[^1].X;
        foreach (var p in samples)
        {
            if (p.X < last) { throw new ArgumentException("Samples must be ordered by X.", nameof(samples)); }
            last = p.X;
        }
        double low = Math.Min(stream.Min, samples[0].Y), high = Math.Max(stream.Max, samples[0].Y);
        foreach (var p in samples) { low = Math.Min(low, p.Y); high = Math.Max(high, p.Y); }
        if (!double.IsFinite(high - low) || !double.IsFinite(last - (stream.Points.Count == 0 ? samples[0].X : stream.Points[0].X)))
        { throw new ArgumentException("The series span must be finite.", nameof(samples)); }
        stream.Points.AddRange(samples);
        stream.Min = low;
        stream.Max = high;
        if (_surface.IsEditing) { InvalidateRender(); } else { Reframe(); }
    }

    /// <summary>Returns an original point by insertion index.</summary>
    public Point2D Sample(string id, int index) => _streams[id].Points[index];
    /// <summary>Returns the number of stored samples.</summary>
    public int Count(string id) => _streams[id].Points.Count;
    /// <summary>Releases a stream and its cached geometry.</summary>
    public void RemoveSeries(string id)
    {
        VerifyAccess();
        _surface.Cancel();
        _streams.Remove(id);
        Reframe();
    }

    /// <summary>Converts a control-local position to axis coordinates.</summary>
    public bool TryInspect(Point2D local, out Point2D point)
    {
        point = default;
        if (!_surface.TryGetPresented(out var frame) || !frame.Contains(local)) { return false; }
        point = frame.ToGraph(local);
        return true;
    }

    private void Replace(TelemetrySample sample)
    {
        _streams[sample.Series].Replace(sample.Index, sample.Point);
        _selected = sample;
        InvalidateRender();
    }

    private bool Select(Point2D local)
    {
        if (!IsEditable || !_surface.TryGetPresented(out var frame)) { return false; }
        double distance = 8;
        double x = frame.ToGraph(local).X;
        double radius = distance / frame.Bounds.Width * _view.Horizontal.Width;
        TelemetrySample? best = null;
        foreach (var (id, stream) in _streams)
        {
            if (!stream.Style.Visible) { continue; }
            int end = stream.Bound(x + radius, true);
            for (int i = stream.Bound(x - radius, false); i < end; i++)
            {
                var point = stream.Points[i];
                if (point.Y < _view.Vertical.Minimum || point.Y > _view.Vertical.Maximum) { continue; }
                var at = frame.ToLocal(point);
                double d = double.Hypot(at.X - local.X, at.Y - local.Y);
                if (d <= distance) { best = new(id, i, point); distance = d; }
            }
        }
        if (best == null) { return false; }
        _selected = best.Value;
        return true;
    }

    private void SetCursor(Point2D? point)
    {
        if (point == CursorPosition) { return; }
        CursorPosition = point;
        if (ShowCrosshair) { InvalidateRender(); }
        CursorChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ManualView(PlotViewport view)
    {
        _axes = _axes with { Horizontal = view.Horizontal, Vertical = view.Vertical };
        _view = view;
        InvalidateRender();
    }

    private void Reframe()
    {
        double left = double.PositiveInfinity, right = double.NegativeInfinity, bottom = left, top = right;
        foreach (var stream in _streams.Values)
        {
            if (!stream.Style.Visible || stream.Points.Count == 0) { continue; }
            left = Math.Min(left, stream.Points[0].X);
            right = Math.Max(right, stream.Points[^1].X);
            bottom = Math.Min(bottom, stream.Min);
            top = Math.Max(top, stream.Max);
        }
        _view = new(_axes.Horizontal ?? Fit(left, right), _axes.Vertical ?? Fit(bottom, top));
        InvalidateRender();

        ParameterInterval Fit(double low, double high)
        {
            if (low > high) { return new(0, 1); }
            double pad = low == high ? Math.Max(1, Math.Abs(low) * .01) : (high - low) * _axes.Padding;
            double min = Math.Max(-double.MaxValue, low - pad), max = Math.Min(double.MaxValue, high + pad);
            if (double.IsFinite(max - min)) { return new(min, max); }
            if (double.IsFinite(high - low)) { return new(low, high); }
            return new(-double.MaxValue / 2, double.MaxValue / 2);
        }
    }

    /// <inheritdoc/>
    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        var frame = _surface.Record(bounds);
        if (!frame.IsUsable) { return; }
        _surface.Axes(frame, context, true, true, _axes.HorizontalUnit, _axes.VerticalUnit);
        _surface.DrawLegend(frame, context, _streams.Select(pair =>
            (pair.Key, pair.Value.Style.Label, (DrawingBrush)new SolidBrush(pair.Value.Style.Color), false, !pair.Value.Style.Visible)));
        if (!frame.TryTransform(out var transform)) { return; }
        context.PushClip(frame.Bounds);
        foreach (var stream in _streams.Values)
        {
            var style = stream.Style;
            if (!style.Visible || stream.Points.Count == 0) { continue; }
            var brush = new SolidBrush(style.Color);
            int first = Math.Max(0, stream.Bound(_view.Horizontal.Minimum, false) - 1);
            int last = Math.Min(stream.Points.Count - 1, stream.Bound(_view.Horizontal.Maximum, true));
            if (last > first)
            {
                context.PushGeometryTransform(transform);
                context.StrokePath(stream.Path(first, last), brush, new(style.Width));
                context.Pop();
            }
            if (style.MarkerRadius > 0)
            {
                double r = style.MarkerRadius;
                for (int i = first; i <= last; i++)
                {
                    var p = stream.Points[i];
                    if (p.X < _view.Horizontal.Minimum || p.X > _view.Horizontal.Maximum ||
                        p.Y < _view.Vertical.Minimum || p.Y > _view.Vertical.Maximum) { continue; }
                    var at = frame.ToLocal(p);
                    context.FillEllipse(new(new(at.X - r, at.Y - r, r * 2, r * 2)), brush);
                }
            }
        }
        if (ShowCrosshair && CursorPosition is { } cursor && (PdIndicatorBrush ?? PdForeground) is { } ink &&
            cursor.X >= _view.Horizontal.Minimum && cursor.X <= _view.Horizontal.Maximum &&
            cursor.Y >= _view.Vertical.Minimum && cursor.Y <= _view.Vertical.Maximum)
        {
            var at = frame.ToLocal(cursor);
            var b = frame.Bounds;
            context.DrawLine(new(new(b.X, at.Y), new(b.Right, at.Y)), ink, new(1));
            context.DrawLine(new(new(at.X, b.Y), new(at.X, b.Bottom)), ink, new(1));
            if (_surface.ReferencePresentation!.ShowCoordinates)
            { _surface.LabelIn(context, $"{cursor.X:R}, {cursor.Y:R}", new(b.X + 4, b.Y + 4, Math.Max(0, b.Width - 8), 20), ink); }
        }
        context.Pop();
    }
}
