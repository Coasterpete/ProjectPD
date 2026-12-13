using System.Globalization;
using System.Collections.Immutable;
using Avalonia.Input;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Text;

namespace PD.Controls;

public readonly record struct PlotViewport(ParameterInterval Horizontal, ParameterInterval Vertical);
/// <summary>How a plot curve's stroke width is measured.</summary>
public enum PlotStrokeWidthMode
{
    /// <summary>The width is in graph coordinates and follows the plot's horizontal and vertical scales.</summary>
    GraphCoordinates = 0,
    /// <summary>The width is in display-independent units of the control and stays constant while the plot zooms or pans.</summary>
    Fixed = 1
}

public readonly record struct PlotAppearance(DrawingBrush Brush, StrokeStyle Stroke)
{
    /// <summary>The unit of <see cref="Stroke"/>. The default keeps the graph-coordinate behavior of earlier versions.</summary>
    public PlotStrokeWidthMode WidthMode { get; init; }

    internal bool IsValid => Brush is not null && Stroke is not null && Enum.IsDefined(WidthMode);
}

/// <summary>
/// Draws plot strokes under the plot transform. Graph-coordinate strokes use an ordinary transform. Fixed strokes use a
/// geometry scope, so their width stays in the control's display-independent units under independent axis scaling.
/// </summary>
internal sealed class PlotStrokeScope(DrawingContext context, Affine2D transform)
{
    private PlotStrokeWidthMode? _mode;

    internal void Use(PlotStrokeWidthMode mode)
    {
        if (_mode == mode) { return; }
        if (_mode is not null) { context.Pop(); }
        if (mode == PlotStrokeWidthMode.Fixed) { context.PushGeometryTransform(transform); }
        else { context.PushTransform(transform); }
        _mode = mode;
    }

    internal void Close()
    {
        if (_mode is null) { return; }
        context.Pop();
        _mode = null;
    }
}

public sealed record PlotAxisAppearance(
    DrawingBrush? GridBrush = null, DrawingBrush? LabelBrush = null, StrokeStyle? GridStroke = null);

public sealed record PlotPresentationOptions(NumericPresentation? HorizontalNumbers = null,
    NumericPresentation? VerticalNumbers = null, string HorizontalTitle = "", string VerticalTitle = "",
    bool ShowMinorGrid = true, bool ShowLegend = true, bool ShowRegionHeaders = true,
    bool ShadeRegions = true, bool ShowCoordinates = true, ColorRgba32? MajorGridColor = null,
    ColorRgba32? MinorGridColor = null, ColorRgba32? RegionColor = null)
{
    public bool IsValid => HorizontalNumbers is null or { IsValid: true } && VerticalNumbers is null or { IsValid: true } &&
        HorizontalTitle is { Length: <= 128 } && VerticalTitle is { Length: <= 128 };
}

internal sealed record PlotPresentation(string Format = "G6", bool MinorGrid = true, string HorizontalTitle = "",
    string VerticalTitle = "");

internal enum PlotPointSnap { Off, Grid, Interval }

internal sealed record PlotNavigationOptions(bool AxisModifiers = false, double WheelStep = 1.2,
    bool InvertWheel = false, double FramePadding = .05, PlotPointSnap PointSnap = PlotPointSnap.Off,
    double SnapX = 1, double SnapY = 1, double LargeNudge = 10, WorkspaceGrid? Workspace = null);

/// <summary>
/// Shared plot framing, navigation and point dragging for the graph, timeline and shared-region editors.
/// </summary>
/// <remarks>
/// Rendering and input use the same frame, computed from the control's current arranged bounds and current view. The
/// legacy runtime reused the frame stored in the last presented snapshot, which could be stale after a re-layout and
/// produced pointer offsets. A drag keeps the offset between the pointer and the grabbed handle, so a point never jumps
/// to the pointer on the first move.
/// </remarks>
internal sealed class PlotSurface<T>(PdControl owner, Func<PlotViewport> readView, Action<PlotViewport> setView,
    Func<T> read, Action<T> write, Func<IEditSink?> sink, Func<Point2D, bool> choose,
    Func<T, Point2D, T> move, Action<T, T> committed, string editDescription,
    Func<bool>? enabled = null, Action<string?>? reportEdit = null, Func<Point2D, Point2D?>? anchor = null)
{
    private Gesture? _gesture;
    private readonly Dictionary<string, TextLayout?> _labels = new(StringComparer.Ordinal);
    private ControlTextServices? _labelServices;
    private TextFormat? _labelFormat;
    internal PlotFrame? Recording { get; private set; }
    internal double LegendOffset { get; set; }
    internal PlotPresentation? Presentation { get; set; }
    internal PlotPresentationOptions? ReferencePresentation { get; set; }
    internal GridAppearance? GridAppearance { get; set; }
    internal PlotNavigationOptions Navigation { get; set; } = new();
    internal bool UseDesignerKeymap { get; set; }
    internal bool IsEditing => _gesture is not null;

    internal void Connect()
    {
        owner.AddHandler(InputElement.PointerPressedEvent, Press);
        owner.AddHandler(InputElement.PointerMovedEvent, Moved);
        owner.AddHandler(InputElement.PointerReleasedEvent, Released);
        owner.AddHandler(InputElement.PointerCaptureLostEvent, CaptureLost);
        owner.AddHandler(InputElement.PointerWheelChangedEvent, Wheel);
        owner.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (!UseDesignerKeymap && e.Key == Key.Escape && Cancel()) { e.Handled = true; }
        });
    }

    /// <summary>Computes the frame for <paramref name="bounds"/> from the current view and presentation.</summary>
    internal PlotFrame Compute(Rect2D bounds)
    {
        Rect2D area = PlotFrame.PlotBounds(bounds);
        if (ReferencePresentation is { } reference)
        {
            double left = Math.Min(24, area.Width / 6);
            double top = Math.Min((reference.ShowLegend ? 24 : 0) + (reference.ShowRegionHeaders ? 20 : 0) +
                (reference.VerticalTitle.Length > 0 ? 16 : 13), area.Height * .35);
            double bottom = Math.Min(20, area.Height / 5);
            area = new(area.X + left, area.Y + top, area.Width - left, area.Height - top - bottom);
        }
        else if (Presentation is { } settings)
        {
            double left = Math.Min(34, area.Width / 6);
            double top = settings.VerticalTitle.Length == 0 ? 0 : Math.Min(18, area.Height / 4);
            double bottom = settings.HorizontalTitle.Length == 0 ? 0 : Math.Min(18, area.Height / 4);
            area = new(area.X + left, area.Y + top, area.Width - left, area.Height - top - bottom);
        }
        var frame = new PlotFrame(area, readView(), read(), bounds);
        // Legend regions are laid out while drawing. Reuse them only for an identical frame.
        if (Recording is { } recorded && recorded.Bounds == frame.Bounds && recorded.Content == frame.Content &&
            recorded.View == frame.View) { frame = frame with { Legend = recorded.Legend }; }
        return frame;
    }

    internal PlotFrame Record(Rect2D bounds)
    {
        Recording = Compute(bounds) with { Legend = default };
        return Recording.Value;
    }

    internal void Axes(PlotFrame frame, DrawingContext context, bool grid, bool labels, string horizontal, string vertical,
        PlotAxisAppearance? appearance = null)
    {
        if (_labelServices != owner.TextServices || _labelFormat != owner.TextFormat)
        {
            _labels.Clear();
            (_labelServices, _labelFormat) = (owner.TextServices, owner.TextFormat);
        }
        if (ReferencePresentation is not null || GridAppearance is not null)
        {
            frame.PresentAxes(owner, context, grid, labels, horizontal, vertical, Label, appearance,
                ReferencePresentation ?? new(), GridAppearance, Navigation.Workspace);
        }
        else if (Presentation is { } presentation)
        {
            frame.AdaptiveAxes(owner, context, grid, labels, horizontal, vertical, Label, appearance, presentation);
        }
        else { frame.Axes(owner, context, grid, labels, horizontal, vertical, Label, appearance); }
    }

    internal void LabelIn(DrawingContext graphics, string text, Rect2D bounds, DrawingBrush brush)
    {
        if (Presentation is null && ReferencePresentation is null || Label(text) is not { } layout) { return; }
        var ink = layout.Measurement.InkBounds;
        if (ink.Width <= bounds.Width && ink.Height <= bounds.Height)
        {
            graphics.DrawText(layout, new(bounds.X - ink.X, bounds.Y - ink.Y), brush);
        }
    }

    internal void DrawLegend(PlotFrame frame, DrawingContext context,
        IEnumerable<(string Id, string Text, DrawingBrush Brush, bool Selected, bool Hidden)> entries)
    {
        if (ReferencePresentation is not { ShowLegend: true } || owner.PdForeground is not { } ink ||
            frame.Bounds.Y - frame.Content.Y < 21) { return; }

        double y = frame.Content.Y + 3 + LegendOffset;
        double x = frame.Bounds.X;
        var regions = ImmutableArray.CreateBuilder<(string, Rect2D)>();
        foreach (var (id, text, brush, selected, hidden) in entries)
        {
            var layout = Label(text);
            double width = 30 + (layout?.Measurement.InkBounds.Width ?? 0);
            if (x + width > frame.Content.Right - 4) { break; }
            var item = new Rect2D(x, y, width, 18);
            regions.Add((id, item));
            if (selected && owner.PdIndicatorBrush is { } accent)
            {
                context.StrokeRoundedRectangle(new(item, new(4, 4)), accent, new(1));
            }
            context.DrawLine(new(new(x + 5, y + 9), new(x + 20, y + 9)), hidden ? ink : brush, new(hidden ? .75 : 2.4));
            LabelIn(context, text, new(x + 25, y + 3, Math.Max(0, width - 25), 15), ink);
            if (hidden) { context.DrawLine(new(new(x + 24, y + 9), new(x + width - 3, y + 9)), ink, new(.7)); }
            x += width + 4;
        }
        Recording = frame with { Legend = regions.ToImmutable() };
    }

    internal void ZoomBy(double factor)
    {
        PlotViewport current = readView();
        if (Zoom(current.Horizontal, double.Lerp(current.Horizontal.Minimum, current.Horizontal.Maximum, .5), factor, out var x) &&
            Zoom(current.Vertical, double.Lerp(current.Vertical.Minimum, current.Vertical.Maximum, .5), factor, out var y))
        {
            setView(new(x, y));
        }
    }

    private TextLayout? Label(string text)
    {
        if (_labels.TryGetValue(text, out TextLayout? cached)) { return cached; }
        if (_labels.Count == 128) { _labels.Clear(); }
        return _labels[text] = owner.LayoutText(text);
    }

    /// <summary>Gets the frame that maps the control's current local coordinates to graph coordinates.</summary>
    internal bool TryGetPresented(out PlotFrame frame)
    {
        frame = Compute(owner.LocalBounds);
        return frame.IsUsable;
    }

    internal bool Cancel()
    {
        if (_gesture is not { } gesture) { return false; }
        try { Finish(false); }
        finally
        {
            if (gesture.Pointer.Captured == owner) { gesture.Pointer.Capture(null); }
        }
        return true;
    }

    private void Press(object? sender, PointerPressedEventArgs e)
    {
        if (e.Handled || enabled?.Invoke() == false || _gesture is not null || !TryGetPresented(out PlotFrame frame)) { return; }
        var position = e.GetPosition(owner);
        Point2D local = new(position.X, position.Y);
        if (!frame.Contains(local)) { return; }
        var kind = e.GetCurrentPoint(owner).Properties.PointerUpdateKind;
        bool pan = kind == PointerUpdateKind.MiddleButtonPressed;
        if (!pan && kind != PointerUpdateKind.LeftButtonPressed) { return; }
        _ = owner.TryFocus();
        if (!pan && !choose(local)) { return; }
        Vector2D grab = default;
        Point2D original = frame.ToGraph(local);
        if (!pan && anchor?.Invoke(frame.ToGraph(local)) is { } held)
        {
            original = held;
            Point2D at = frame.ToLocal(held);
            if (double.IsFinite(at.X) && double.IsFinite(at.Y)) { grab = new(at.X - local.X, at.Y - local.Y); }
        }
        var edit = pan ? null : WorkspaceEditing.Begin(editDescription, read(), read, write, sink());
        _gesture = new(e.Pointer, frame, local, grab, edit, original,
            !pan && Navigation.Workspace is { Snap: true, Landmarks: { } targets } ? new SnapTargets(targets()) : null,
            pan ? PointerUpdateKind.MiddleButtonReleased : PointerUpdateKind.LeftButtonReleased);
        e.Pointer.Capture(owner);
        e.Handled = true;
    }

    private void Moved(object? sender, PointerEventArgs e)
    {
        if (_gesture is not { } gesture || e.Pointer != gesture.Pointer) { return; }
        var position = e.GetPosition(owner);
        Move(new(position.X, position.Y), e.KeyModifiers);
        e.Handled = true;
    }

    private void Released(object? sender, PointerReleasedEventArgs e)
    {
        if (_gesture is not { } gesture || e.Pointer != gesture.Pointer ||
            e.GetCurrentPoint(owner).Properties.PointerUpdateKind != gesture.ReleaseKind) { return; }
        var position = e.GetPosition(owner);
        Move(new(position.X, position.Y), e.KeyModifiers);
        Finish(true);
        gesture.Pointer.Capture(null);
        e.Handled = true;
    }

    private void CaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_gesture is { } gesture && e.Pointer == gesture.Pointer) { Finish(false); }
    }

    private void Move(Point2D local, KeyModifiers modifiers)
    {
        if (_gesture is not { } gesture) { return; }
        if (gesture.Edit is { } edit)
        {
            if (local == gesture.Start)
            {
                edit.Update(edit.Original);
                return;
            }
            Point2D point = gesture.Frame.ToGraph(new(local.X + gesture.Grab.X, local.Y + gesture.Grab.Y));
            if (Navigation.Workspace is { } workspace)
            {
                double scale = WorkspaceGrid.DeviceScale(owner);
                var frame = gesture.Frame;
                point = workspace.Adjust(point, gesture.Original, GridAppearance?.Origin ?? default,
                    scale * frame.Bounds.Width / frame.View.Horizontal.Width,
                    scale * frame.Bounds.Height / frame.View.Vertical.Width, modifiers.HasFlag(KeyModifiers.Shift), gesture.Targets);
            }
            else if (!modifiers.HasFlag(KeyModifiers.Shift)) { point = SnapPoint(point); }
            if (reportEdit is null) { edit.Update(move(edit.Original, point)); }
            else
            {
                try
                {
                    edit.Update(move(edit.Original, point));
                    reportEdit(null);
                }
                catch (Exception error) when (error is ArgumentException or ArithmeticException)
                {
                    edit.Update(edit.Original);
                    reportEdit(error.Message);
                }
            }
        }
        else
        {
            var start = gesture.Frame.ToGraph(gesture.Start);
            var position = gesture.Frame.ToGraph(local);
            var view = gesture.Frame.View;
            if (TryShift(view.Horizontal, start.X - position.X, out var x) &&
                TryShift(view.Vertical, start.Y - position.Y, out var y)) { setView(new(x, y)); }
        }
    }

    private void Finish(bool commit)
    {
        if (_gesture is not { } gesture) { return; }
        _gesture = null;
        if (gesture.Edit is { } edit)
        {
            if (commit)
            {
                if (edit.Commit()) { committed(edit.Original, edit.Current); }
            }
            else { edit.Cancel(); }
        }
        else if (!commit) { setView(gesture.Frame.View); }
    }

    private void Wheel(object? sender, PointerWheelEventArgs e)
    {
        double deltaX = e.Delta.X, deltaY = e.Delta.Y;
        if (e.Handled || enabled?.Invoke() == false || _gesture is not null ||
            deltaY == 0 && (!Navigation.AxisModifiers || deltaX == 0) || !TryGetPresented(out PlotFrame frame)) { return; }
        var position = e.GetPosition(owner);
        Point2D local = new(position.X, position.Y);
        if (!frame.Contains(local)) { return; }
        var modifiers = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta);
        bool horizontalPan = Navigation.AxisModifiers && (deltaX != 0 || modifiers == KeyModifiers.Shift);
        double direction = Navigation.InvertWheel ? -1 : 1;
        if (horizontalPan)
        {
            double units = deltaX != 0 ? deltaX : -deltaY;
            if (TryShift(frame.View.Horizontal, Math.Clamp(units, -12, 12) * direction * (frame.View.Horizontal.Width / 12), out var shifted))
            {
                setView(frame.View with { Horizontal = shifted });
                e.Handled = true;
            }
            return;
        }
        double factor = Math.Pow(Navigation.WheelStep, -direction * Math.Clamp(deltaY, -12, 12));
        Point2D graphAnchor = frame.ToGraph(local);
        var x = frame.View.Horizontal;
        var y = frame.View.Vertical;
        bool horizontalOnly = Navigation.AxisModifiers && modifiers == KeyModifiers.Control;
        bool verticalOnly = Navigation.AxisModifiers && modifiers == (KeyModifiers.Control | KeyModifiers.Shift);
        if ((verticalOnly || Zoom(x, graphAnchor.X, factor, out x)) && (horizontalOnly || Zoom(y, graphAnchor.Y, factor, out y)))
        {
            setView(new(x, y));
            e.Handled = true;
        }
    }

    internal Point2D SnapPoint(Point2D value)
    {
        if (Navigation.PointSnap == PlotPointSnap.Off) { return value; }
        if (Navigation.PointSnap == PlotPointSnap.Grid && GridAppearance is not { IsValid: true })
        {
            var view = readView();
            double stepX = PlotTicks.Spacing(view.Horizontal, Recording?.Bounds.Width ?? 480, 85) / 5;
            double stepY = PlotTicks.Spacing(view.Vertical, Recording?.Bounds.Height ?? 280, 85) / 5;
            return new(Snap(value.X, 0, stepX), Snap(value.Y, 0, stepY));
        }
        if (Navigation.PointSnap == PlotPointSnap.Grid && GridAppearance is { } grid)
        {
            return new(Snap(value.X, grid.Origin.X + grid.Offset.X, grid.HorizontalSpacing / grid.HorizontalSubdivisions),
                Snap(value.Y, grid.Origin.Y + grid.Offset.Y, grid.VerticalSpacing / grid.VerticalSubdivisions));
        }
        return new(Snap(value.X, 0, Navigation.SnapX), Snap(value.Y, 0, Navigation.SnapY));

        static double Snap(double value, double origin, double step)
        {
            double result = Math.Round((value - origin) / step, MidpointRounding.AwayFromZero) * step + origin;
            return double.IsFinite(result) ? result : value;
        }
    }

    private static bool TryShift(ParameterInterval axis, double delta, out ParameterInterval next) =>
        TryInterval(axis.Minimum + delta, axis.Maximum + delta, out next);

    private static bool Zoom(ParameterInterval axis, double center, double factor, out ParameterInterval next) =>
        TryInterval(center + (axis.Minimum - center) * factor, center + (axis.Maximum - center) * factor, out next);

    private static bool TryInterval(double first, double last, out ParameterInterval next)
    {
        next = default;
        if (last <= first || !double.IsFinite(last - first)) { return false; }
        next = new(first, last);
        return true;
    }

    private sealed record Gesture(IPointer Pointer, PlotFrame Frame, Point2D Start, Vector2D Grab,
        EditTransaction<T>? Edit, Point2D Original, SnapTargets? Targets, PointerUpdateKind ReleaseKind);
}

internal readonly record struct PlotFrame(Rect2D Bounds, PlotViewport View, object? Token, Rect2D Content)
{
    internal ImmutableArray<(string Id, Rect2D Bounds)> Legend { get; init; }
    internal bool IsUsable => Bounds.Width > 0 && Bounds.Height > 0;
    internal static Rect2D PlotBounds(Rect2D bounds)
    {
        double left = Math.Min(52, bounds.Width / 3);
        double bottom = Math.Min(25, bounds.Height / 3);
        return new(bounds.X + left, bounds.Y, bounds.Width - left, bounds.Height - bottom);
    }

    internal bool Contains(Point2D local) =>
        local.X >= Bounds.X && local.X <= Bounds.Right && local.Y >= Bounds.Y && local.Y <= Bounds.Bottom;

    internal Point2D ToLocal(Point2D p) => new(
        Bounds.X + (p.X - View.Horizontal.Minimum) / View.Horizontal.Width * Bounds.Width,
        Bounds.Y + (View.Vertical.Maximum - p.Y) / View.Vertical.Width * Bounds.Height);

    internal Point2D ToGraph(Point2D p) => new(
        View.Horizontal.Minimum + (p.X - Bounds.X) / Bounds.Width * View.Horizontal.Width,
        View.Vertical.Maximum - (p.Y - Bounds.Y) / Bounds.Height * View.Vertical.Width);

    internal Affine2D Transform
    {
        get
        {
            double sx = Bounds.Width / View.Horizontal.Width, sy = -Bounds.Height / View.Vertical.Width;
            return new(sx, 0, 0, sy, Bounds.X - View.Horizontal.Minimum * sx, Bounds.Y - View.Vertical.Maximum * sy);
        }
    }

    internal bool TryTransform(out Affine2D transform)
    {
        try { transform = Transform; return true; }
        catch (ArgumentOutOfRangeException) { transform = default; return false; }
    }

    internal static void Validate(PlotViewport view)
    {
        view.Horizontal.RequirePositive(nameof(view));
        view.Vertical.RequirePositive(nameof(view));
    }

    internal void PresentAxes(PdControl owner, DrawingContext context, bool showGrid, bool showLabels,
        string horizontal, string vertical, Func<string, TextLayout?> layout, PlotAxisAppearance? appearance,
        PlotPresentationOptions options, GridAppearance? gridAppearance, WorkspaceGrid? workspace = null)
    {
        if (!IsUsable) { return; }
        Rect2D plot = Bounds;
        Rect2D content = Content;
        DrawingBrush? labels = workspace?.AxisLabels ?? appearance?.LabelBrush ?? owner.PdForeground;
        DrawingBrush? tickInk = workspace?.TickMarks ?? labels;
        DrawingBrush? major = appearance?.GridBrush ?? new SolidBrush(options.MajorGridColor ?? new(119, 135, 159, 107));
        DrawingBrush minor = new SolidBrush(options.MinorGridColor ?? new(122, 142, 166, 52));
        var majorStroke = appearance?.GridStroke ?? new StrokeStyle(.75);
        var minorStroke = new StrokeStyle(.5);
        if (workspace is not null && gridAppearance is { } authored)
        {
            var resolved = workspace.Resolve(authored, this);
            gridAppearance = resolved;
            if (showGrid && resolved.IsValid && TryTransform(out var projection))
            {
                double ox = plot.X + (resolved.Origin.X - View.Horizontal.Minimum) * projection.M11;
                double oy = plot.Y + (resolved.Origin.Y - View.Vertical.Maximum) * projection.M22;
                if (double.IsFinite(ox) && double.IsFinite(oy))
                {
                    var display = WorkspaceGrid.Project(resolved, new(ox, oy), projection.M11, -projection.M22);
                    if (display.IsValid) { context.DrawGrid(plot, display); }
                }
            }
        }
        else if (showGrid && gridAppearance is { } grid && TryTransform(out var transform))
        {
            context.PushClip(plot);
            context.PushTransform(transform);
            context.DrawGrid(new(View.Horizontal.Minimum, View.Vertical.Minimum, View.Horizontal.Width, View.Vertical.Width), grid);
            context.Pop();
            context.Pop();
        }
        Axis(View.Horizontal, options.HorizontalNumbers ?? new(), true);
        Axis(View.Vertical, options.VerticalNumbers ?? new(), false);
        if (labels is null) { return; }
        context.DrawLine(new(new(plot.X, plot.Y), new(plot.X, plot.Bottom)), labels, new(.8));
        context.DrawLine(new(new(plot.X, plot.Bottom), new(plot.Right, plot.Bottom)), labels, new(.8));
        if (showLabels)
        {
            Title(TitleText(options.HorizontalTitle, horizontal), (plot.X + plot.Right) / 2, plot.Bottom + 20, center: true);
            Title(TitleText(options.VerticalTitle, vertical), content.X + 5, content.Y + 3, center: false);
        }

        void Axis(ParameterInterval axis, NumericPresentation format, bool isHorizontal)
        {
            double extent = isHorizontal ? plot.Width : plot.Height;
            (ImmutableArray<double> Major, ImmutableArray<double> Minor) ticks;
            if (workspace is not null && gridAppearance is { } lattice)
            {
                double interval = isHorizontal ? lattice.HorizontalSpacing * lattice.HorizontalMajorInterval :
                    lattice.VerticalSpacing * lattice.VerticalMajorInterval;
                double origin = isHorizontal ? lattice.Origin.X : lattice.Origin.Y;
                ticks = (PlotTicks.Aligned(axis, origin, interval, extent), []);
                if (workspace.Zero && axis.Minimum <= 0 && axis.Maximum >= 0 && owner.PdIndicatorBrush is { } accent)
                {
                    Rule(Position(0), accent, new(1.3));
                }
            }
            else
            {
                var initial = PlotTicks.Create(axis, extent);
                var longest = initial.Major.Select(value => layout(format.Format(value))?.Measurement.InkBounds ?? default)
                    .Select(ink => isHorizontal ? ink.Width : ink.Height).DefaultIfEmpty(0).Max();
                ticks = PlotTicks.Create(axis, extent, Math.Max(isHorizontal ? 76 : 23, longest + 9));
            }
            if (showGrid && gridAppearance is null && options.ShowMinorGrid)
            {
                foreach (double value in ticks.Minor) { Rule(Position(value), minor, minorStroke); }
            }
            double occupied = double.NegativeInfinity;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (double value in isHorizontal ? ticks.Major : ticks.Major.Reverse())
            {
                double position = Position(value);
                if (showGrid && gridAppearance is null) { Rule(position, major, majorStroke); }
                if (workspace?.Ticks == true && tickInk is not null)
                {
                    context.DrawLine(isHorizontal ? new(new(position, plot.Bottom), new(position, plot.Bottom - 5)) :
                        new(new(plot.X, position), new(plot.X + 5, position)), tickInk, new(1));
                }
                if (!showLabels || labels is null) { continue; }
                string text = format.Format(value);
                if (!seen.Add(text) || layout(text) is not { } shaped) { continue; }
                Rect2D ink = shaped.Measurement.InkBounds;
                double x = isHorizontal ? Math.Clamp(position - ink.Width / 2, plot.X, Math.Max(plot.X, content.Right - ink.Width - 2))
                    : plot.X - ink.Width - 7;
                double y = isHorizontal ? plot.Bottom + 4 : Math.Clamp(position - ink.Height / 2, plot.Y, plot.Bottom);
                if ((isHorizontal ? x : y) < occupied || x < content.X + 2 || x + ink.Width > content.Right ||
                    y + ink.Height > (isHorizontal ? content.Bottom : plot.Bottom)) { continue; }
                context.DrawText(shaped, new(x - ink.X, y - ink.Y), labels);
                occupied = isHorizontal ? x + ink.Width + 6 : y + ink.Height + 4;
            }

            double Position(double value) => double.Lerp(isHorizontal ? plot.X : plot.Bottom,
                isHorizontal ? plot.Right : plot.Y, (value - axis.Minimum) / axis.Width);

            void Rule(double position, DrawingBrush brush, StrokeStyle pen) => context.DrawLine(isHorizontal
                ? new(new(position, plot.Y), new(position, plot.Bottom)) : new(new(plot.X, position), new(plot.Right, position)), brush, pen);
        }

        void Title(string text, double x, double y, bool center)
        {
            if (text.Length == 0 || layout(text) is not { } shaped) { return; }
            var ink = shaped.Measurement.InkBounds;
            if (center) { x -= ink.Width / 2; }
            if (x >= content.X && x + ink.Width <= content.Right && y + ink.Height <= content.Bottom)
            {
                context.DrawText(shaped, new(x - ink.X, y - ink.Y), labels);
            }
        }

        static string TitleText(string title, string unit) => title.Length == 0 ? unit : unit.Length == 0 ? title : $"{title} ({unit})";
    }

    internal void AdaptiveAxes(PdControl owner, DrawingContext context, bool showGrid, bool showLabels,
        string horizontal, string vertical, Func<string, TextLayout?> layout, PlotAxisAppearance? appearance,
        PlotPresentation presentation)
    {
        var bounds = Bounds;
        var content = Content;
        var foreground = appearance?.LabelBrush ?? owner.PdForeground;
        var grid = appearance?.GridBrush ?? owner.PdBorderBrush ?? foreground;
        var stroke = appearance?.GridStroke ?? new StrokeStyle(.5);
        DrawAxis(View.Horizontal, bounds.Width, horizontal, true);
        DrawAxis(View.Vertical, bounds.Height, vertical, false);
        if (!showLabels || foreground is null) { return; }
        DrawText(presentation.HorizontalTitle, (bounds.X + bounds.Right) / 2, content.Bottom - 16, true);
        DrawText(presentation.VerticalTitle, bounds.X + 2, content.Y + 2, false);

        void DrawAxis(ParameterInterval axis, double extent, string unit, bool isHorizontal)
        {
            var ticks = PlotTicks.Create(axis, extent);
            if (showGrid && grid is not null && presentation.MinorGrid)
            {
                foreach (double value in ticks.Minor) { Line(value, new StrokeStyle(Math.Max(double.Epsilon, stroke.Width * .45))); }
            }
            double occupied = double.NegativeInfinity;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (double value in isHorizontal ? ticks.Major : ticks.Major.Reverse())
            {
                double pos = Position(value);
                if (showGrid && grid is not null) { Line(value, stroke); }
                if (!showLabels || foreground is null) { continue; }
                string label = value.ToString(presentation.Format, CultureInfo.InvariantCulture) + (unit.Length == 0 ? "" : " " + unit);
                if (!seen.Add(label) || layout(label) is not { } shaped) { continue; }
                Rect2D ink = shaped.Measurement.InkBounds;
                double x = isHorizontal ?
                    Math.Clamp(pos - ink.Width * .5, content.X, Math.Max(content.X, content.Right - ink.Width)) : bounds.X - ink.Width - 5;
                double y = isHorizontal ? bounds.Bottom + 2 : Math.Max(bounds.Y, pos - ink.Height * .5);
                if ((isHorizontal ? x : y) < occupied || x < content.X || x + ink.Width > content.Right ||
                    y + ink.Height > content.Bottom) { continue; }
                context.DrawText(shaped, new(x - ink.X, y - ink.Y), foreground);
                occupied = isHorizontal ? x + ink.Width + 3 : y + ink.Height + 2;
            }

            double Position(double value)
            {
                double fraction = (value - axis.Minimum) / axis.Width;
                return isHorizontal ? double.Lerp(bounds.X, bounds.Right, fraction) : double.Lerp(bounds.Bottom, bounds.Y, fraction);
            }

            void Line(double value, StrokeStyle pen)
            {
                double at = Position(value);
                context.DrawLine(isHorizontal ? new(new(at, bounds.Y), new(at, bounds.Bottom)) :
                    new(new(bounds.X, at), new(bounds.Right, at)), grid!, pen);
            }
        }

        void DrawText(string value, double x, double y, bool center)
        {
            if (value.Length == 0 || layout(value) is not { } text) { return; }
            Rect2D ink = text.Measurement.InkBounds;
            if (center) { x -= ink.Width * .5; }
            if (x < content.X || x + ink.Width > content.Right || y + ink.Height > content.Bottom) { return; }
            context.DrawText(text, new(x - ink.X, y - ink.Y), foreground);
        }
    }

    internal void Axes(PdControl owner, DrawingContext context, bool showGrid, bool showLabels, string horizontal, string vertical,
        Func<string, TextLayout?> layout, PlotAxisAppearance? appearance)
    {
        if (!IsUsable) { return; }
        var foreground = appearance?.LabelBrush ?? owner.PdForeground;
        var line = appearance?.GridBrush ?? (foreground is null && appearance is null ? null : owner.PdBorderBrush ?? foreground);
        var pen = appearance?.GridStroke ?? new StrokeStyle(0.5);
        for (int i = 0; i <= 4; i++)
        {
            double fraction = i / 4d;
            double x = double.Lerp(Bounds.X, Bounds.Right, fraction);
            double y = double.Lerp(Bounds.Bottom, Bounds.Y, fraction);
            if (showGrid && line is not null)
            {
                context.DrawLine(new(new(x, Bounds.Y), new(x, Bounds.Bottom)), line, pen);
                context.DrawLine(new(new(Bounds.X, y), new(Bounds.Right, y)), line, pen);
            }
            if (!showLabels || foreground is null) { continue; }
            double gy = double.Lerp(View.Vertical.Minimum, View.Vertical.Maximum, fraction);
            if (layout(Format(gy, vertical)) is { } text)
            {
                context.DrawText(text, new(Math.Max(0, Bounds.X - 50), Math.Clamp(y - 7, Bounds.Y, Bounds.Bottom)), foreground);
            }
        }

        if (!showLabels || foreground is null) { return; }
        ReadOnlySpan<int> priority = [0, 4, 2, 1, 3];
        Span<(double Left, double Right)> placed = stackalloc (double, double)[5];
        int count = 0;
        var used = new HashSet<string>(StringComparer.Ordinal);
        double labelTop = Bounds.Bottom + 2;
        foreach (int tick in priority)
        {
            double fraction = tick / 4d;
            string label = Format(double.Lerp(View.Horizontal.Minimum, View.Horizontal.Maximum, fraction), horizontal);
            if (used.Contains(label) || layout(label) is not { } text) { continue; }
            Rect2D ink = text.Measurement.InkBounds;
            if (ink.Width <= 0 || ink.Height <= 0 || ink.Width > Content.Width || ink.Height > Content.Bottom - labelTop) { continue; }
            double x = double.Lerp(Bounds.X, Bounds.Right, fraction);
            double left = Math.Clamp(x - ink.Width / 2, Content.X, Math.Max(Content.X, Content.Right - ink.Width));
            double right = left + ink.Width;
            bool overlap = false;
            foreach (var previous in placed[..count])
            {
                if (left < previous.Right + 3 && right + 3 > previous.Left) { overlap = true; break; }
            }
            if (overlap) { continue; }
            used.Add(label);
            placed[count++] = (left, right);
            context.DrawText(text, new(left - ink.X, labelTop - ink.Y), foreground);
        }

        static string Format(double value, string unit)
        {
            string label = value.ToString("G4", CultureInfo.InvariantCulture);
            return unit.Length > 0 ? label + " " + unit : label;
        }
    }

    internal void DrawScalar(DrawingContext context, IScalarFunction function, PlotAppearance appearance,
        ScalarPlotErrorBound? certificate = null)
    {
        double left = Math.Max(View.Horizontal.Minimum, function.Domain.Minimum);
        double right = Math.Min(View.Horizontal.Maximum, function.Domain.Maximum);
        if (right <= left) { return; }
        context.DrawScalarFunction(function, new(left, right), appearance.Brush, appearance.Stroke, certificate);
    }

    internal static double Distance(Point2D a, Point2D b)
    {
        double x = a.X - b.X, y = a.Y - b.Y;
        return double.Hypot(x, y);
    }

    internal static void Handle(DrawingContext context, Point2D point, DrawingBrush brush, bool selected)
    {
        double radius = selected ? 4.5 : 3;
        context.FillEllipse(new(new(point.X - radius, point.Y - radius, radius * 2, radius * 2)), brush);
    }
}

internal static class PlotTicks
{
    internal static ImmutableArray<double> Aligned(ParameterInterval axis, double origin, double step, double extent)
    {
        if (!(step > 0) || !double.IsFinite(step)) { return []; }
        step *= Math.Max(1, Math.Ceiling(axis.Width / step / Math.Clamp(extent / 12, 2, 128)));
        double first = Math.Ceiling((axis.Minimum - origin) / step);
        var result = ImmutableArray.CreateBuilder<double>();
        for (int i = 0; i <= 128; i++)
        {
            double tick = Math.FusedMultiplyAdd(first + i, step, origin);
            if (!double.IsFinite(tick) || tick > axis.Maximum) { break; }
            if (tick >= axis.Minimum && (result.Count == 0 || tick > result[^1])) { result.Add(tick); }
        }
        return result.ToImmutable();
    }

    internal static double Spacing(ParameterInterval axis, double pixels, double minimumLabelSpacing)
    {
        double divisions = Math.Clamp(Math.Floor(pixels / minimumLabelSpacing), 2, 12);
        double raw = axis.Width / divisions;
        if (raw <= 0 || !double.IsFinite(raw)) { return raw; }
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double normalized = raw / magnitude;
        double step = (normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10) * magnitude;
        return step > 0 && double.IsFinite(step) ? step : raw;
    }

    internal static (ImmutableArray<double> Major, ImmutableArray<double> Minor) Create(ParameterInterval axis, double pixels,
        double minimumLabelSpacing = 85)
    {
        double step = Spacing(axis, pixels, minimumLabelSpacing);
        if (step <= 0 || !double.IsFinite(step)) { return ([axis.Minimum, axis.Maximum], []); }
        var major = AtSpacing(step);
        var minor = AtSpacing(step / 5).Where(value => !major.Contains(value)).ToImmutableArray();
        return (major.Length > 1 ? major : [axis.Minimum, axis.Maximum], minor);

        ImmutableArray<double> AtSpacing(double spacing)
        {
            if (spacing <= 0) { return []; }
            double remainder = axis.Minimum % spacing;
            double shift = remainder < 0 ? -remainder : remainder > 0 ? spacing - remainder : 0;
            double start = axis.Minimum + shift;
            var ticks = ImmutableArray.CreateBuilder<double>();
            for (int index = 0; index < 72; index++)
            {
                double tick = Math.FusedMultiplyAdd(index, spacing, start);
                if (!double.IsFinite(tick) || tick > axis.Maximum) { break; }
                if (tick >= axis.Minimum && (ticks.Count == 0 || tick > ticks[^1])) { ticks.Add(tick == 0 ? 0 : tick); }
            }
            return ticks.ToImmutable();
        }
    }
}

