using System.Globalization;
using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;

namespace PD.Controls;

public readonly record struct PlotViewport(ParameterInterval Horizontal, ParameterInterval Vertical);
public readonly record struct PlotAppearance(DrawingBrush Brush, StrokeStyle Stroke);

public sealed record PlotAxisAppearance(
    DrawingBrush? GridBrush = null, DrawingBrush? LabelBrush = null, StrokeStyle? GridStroke = null);

internal sealed record PlotPresentation(string Format = "G6", bool MinorGrid = true, string HorizontalTitle = "",
    string VerticalTitle = "");

internal sealed class PlotSurface<T>(Control owner, Func<PlotViewport> readView, Action<PlotViewport> setView,
    Func<T> read, Action<T> write, Func<IEditSink?> sink, Func<Point2D, bool> choose,
    Func<T, Point2D, T> move, Action<T, T> committed, string editDescription)
{
    private Gesture? _gesture;
    private readonly Dictionary<string, TextLayout?> _labels = new(StringComparer.Ordinal);
    private ControlTextServices? _labelServices;
    private TextFormat? _labelFormat;
    internal PlotFrame? Recording { get; private set; }
    internal PlotPresentation? Presentation { get; set; }

    internal void Connect()
    {
        owner.AddHandler(InputEvents.PointerPressed, Press);
        owner.AddHandler(InputEvents.PointerWheel, Wheel);
        owner.AddHandler(InputEvents.DragUpdated, (_, e) => Move(e.Position));
        owner.AddHandler(InputEvents.DragCompleted, (_, e) => { Move(e.Position); Finish(true); });
        owner.AddHandler(InputEvents.DragCanceled, (_, _) => Finish(false));
        owner.AddHandler(InputEvents.KeyPressed, (_, e) =>
        {
            if (e.Input.LogicalKey == Key.Escape && Cancel()) { e.Handled = true; }
        });
    }

    internal PlotFrame Record(Rect2D bounds)
    {
        Rect2D area = PlotFrame.PlotBounds(bounds);
        if (Presentation is { } settings)
        {
            double left = Math.Min(34, area.Width / 6);
            double top = settings.VerticalTitle.Length == 0 ? 0 : Math.Min(18, area.Height / 4);
            double bottom = settings.HorizontalTitle.Length == 0 ? 0 : Math.Min(18, area.Height / 4);
            area = new(area.X + left, area.Y + top, area.Width - left, area.Height - top - bottom);
        }
        Recording = new(area, readView(), read(), bounds);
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
        if (Presentation is { } presentation)
        {
            frame.AdaptiveAxes(owner, context, grid, labels, horizontal, vertical, Label, appearance, presentation);
        }
        else { frame.Axes(owner, context, grid, labels, horizontal, vertical, Label, appearance); }
    }

    internal void LabelIn(DrawingContext graphics, string text, Rect2D bounds, DrawingBrush brush)
    {
        if (Presentation is null || Label(text) is not { } layout) { return; }
        var ink = layout.Measurement.InkBounds;
        if (ink.Width <= bounds.Width && ink.Height <= bounds.Height)
        {
            graphics.DrawText(layout, new(bounds.X - ink.X, bounds.Y - ink.Y), brush);
        }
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

    internal bool TryGetPresented(out PlotFrame frame)
    {
        frame = default;
        if ((owner.Input?.PresentedSnapshot ?? owner.Tree?.Snapshot)?.Find(owner)?.InteractionState is not PlotFrame current)
        {
            return false;
        }
        frame = current;
        return frame.Token is T state && EqualityComparer<T>.Default.Equals(read(), state) &&
            frame.View == readView() && frame.IsUsable;
    }

    internal bool Cancel()
    {
        if (_gesture is not { } gesture) { return false; }
        try { Finish(false); }
        finally { _ = owner.Input?.CancelDrag(gesture.Pointer, owner); }
        return true;
    }

    private void Press(object? sender, PointerEventArgs e)
    {
        if (_gesture is not null || owner.Input is not { } input ||
            !TryGetPresented(out PlotFrame frame) || !e.TryGetPosition(owner, out Point2D local) ||
            !frame.Contains(local) || e.Snapshot?.Find(owner)?.Inverse is not Affine2D inverse) { return; }
        bool pan = e.ChangedButton == PointerButton.Middle;
        if (!pan && (e.ChangedButton != PointerButton.Primary || !choose(local))) { return; }
        _ = owner.TryFocus();
        if (!input.TryBeginDrag(e.Sample.Id, owner, e.ChangedButton)) { return; }
        var edit = pan ? null : WorkspaceEditing.Begin(editDescription, read(), read, write, sink());
        _gesture = new(e.Sample.Id, frame, inverse, local, edit);
        e.Handled = true;
    }

    private void Move(Point2D viewport)
    {
        if (_gesture is not { } gesture) { return; }
        Point2D local = gesture.Inverse.Transform(viewport);
        if (gesture.Edit is { } edit)
        {
            edit.Update(move(edit.Original, gesture.Frame.ToGraph(local)));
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

    private void Wheel(object? sender, PointerEventArgs e)
    {
        if (_gesture is not null || e.WheelDeltaY == 0 || !TryGetPresented(out PlotFrame frame) ||
            !e.TryGetPosition(owner, out Point2D local) || !frame.Contains(local)) { return; }
        double factor = Math.Pow(1.2, -Math.Clamp(e.WheelDeltaY, -12, 12));
        Point2D anchor = frame.ToGraph(local);
        if (Zoom(frame.View.Horizontal, anchor.X, factor, out var x) && Zoom(frame.View.Vertical, anchor.Y, factor, out var y))
        {
            setView(new(x, y));
            e.Handled = true;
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

    private sealed record Gesture(PointerId Pointer, PlotFrame Frame, Affine2D Inverse, Point2D Start,
        EditTransaction<T>? Edit);
}

internal readonly record struct PlotFrame(Rect2D Bounds, PlotViewport View, object? Token, Rect2D Content)
{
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

    internal void AdaptiveAxes(Control owner, DrawingContext context, bool showGrid, bool showLabels,
        string horizontal, string vertical, Func<string, TextLayout?> layout, PlotAxisAppearance? appearance,
        PlotPresentation presentation)
    {
        var bounds = Bounds;
        var content = Content;
        var foreground = appearance?.LabelBrush ?? owner.Foreground;
        var grid = appearance?.GridBrush ?? owner.BorderBrush ?? foreground;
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

    internal void Axes(Control owner, DrawingContext context, bool showGrid, bool showLabels, string horizontal, string vertical,
        Func<string, TextLayout?> layout, PlotAxisAppearance? appearance)
    {
        if (!IsUsable) { return; }
        var foreground = appearance?.LabelBrush ?? owner.Foreground;
        var line = appearance?.GridBrush ?? (foreground is null && appearance is null ? null : owner.BorderBrush ?? foreground);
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
    internal static (ImmutableArray<double> Major, ImmutableArray<double> Minor) Create(ParameterInterval axis, double pixels)
    {
        double divisions = Math.Clamp(Math.Floor(pixels / 85), 2, 12);
        double raw = axis.Width / divisions;
        if (raw <= 0 || !double.IsFinite(raw)) { return ([axis.Minimum, axis.Maximum], []); }
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double normalized = raw / magnitude;
        double step = (normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10) * magnitude;
        if (!(step > 0 && double.IsFinite(step))) { step = raw; }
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

