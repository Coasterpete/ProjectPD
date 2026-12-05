using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;

namespace PD.Controls;

public sealed partial class ColorEditor
{
    internal static void Checkerboard(DrawingContext context, Rect2D area)
    {
        if (area.Width <= 0 || area.Height <= 0) { return; }
        var light = new SolidBrush(new(246, 247, 249));
        var dark = new SolidBrush(new(196, 202, 211));
        context.FillRectangle(area, light);
        double tile = Math.Max(7, Math.Max(area.Width, area.Height) / 32);
        for (int row = 0; row * tile < area.Height && row < 32; row++)
        {
            for (int column = (row + 1) % 2; column * tile < area.Width && column < 32; column += 2)
            {
                double x = column * tile, y = row * tile;
                context.FillRectangle(new(area.X + x, area.Y + y, Math.Min(tile, area.Width - x), Math.Min(tile, area.Height - y)), dark);
            }
        }
    }

    private sealed class ColorPicker : LayoutElement
    {
        private static readonly GradientStop[] Spectrum = [.. Enumerable.Range(0, 7).Select(i =>
            new GradientStop(i / 6d, FromHsv(i == 6 ? 0 : i * 60, 1, 1, 255)))];
        private readonly ColorEditor _owner;
        private Pick? _gesture;
        private (double Hue, double Saturation, double Value, byte Alpha)? _draft;

        internal ColorPicker(ColorEditor owner)
        {
            _owner = owner;
            Focusable = true;
            AddHandler(InputEvents.PointerPressed, Press);
            AddHandler(InputEvents.DragUpdated, (_, e) => Move(e));
            AddHandler(InputEvents.DragCanceled, (_, _) => End());
            AddHandler(InputEvents.DragCompleted, (_, e) =>
            {
                Move(e);
                var completed = _draft;
                var gesture = _gesture;
                bool current = gesture?.Original == _owner.Color;
                Reset();
                try
                {
                    if (!current || completed is not { } hsv || gesture is null) { return; }
                    _owner._hue = hsv.Hue;
                    _owner.Commit(DraftColor(gesture, hsv));
                    _owner.Refresh();
                }
                finally { if (gesture is not null) { _owner.PreviewEnded?.Invoke(); } }
            });
            AddHandler(InputEvents.KeyPressed, (_, e) =>
            {
                if (e.Input.LogicalKey == Key.Escape && _gesture is { } && Tree is { } tree &&
                    InputManager.GetForTree(tree) is { } input)
                {
                    _ = input.CancelDrag(_gesture.Pointer, this);
                    End();
                    e.Handled = true;
                }
            });
        }

        protected override Size2D MeasureOverride(LayoutConstraint available) => new(112, 117);

        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            if (bounds.Width <= 1 || bounds.Height <= 52) { return; }
            var (plane, hueBar, alphaBar) = Areas(bounds);
            var hsv = ToHsv(_owner.Color);
            var state = _draft ?? (_owner._hue, hsv.Saturation, hsv.Value, _owner.Color.Alpha);
            var pure = FromHsv(state.Item1, 1, 1, 255);
            context.FillRectangle(plane, Horizontal(plane, [new(0, new(255, 255, 255)), new(1, pure)]));
            context.FillRectangle(plane, new LinearGradientBrush(new(plane.X, plane.Y), new(plane.X, plane.Bottom),
                [new(0, new(0, 0, 0, 0)), new(1, new(0, 0, 0))]));
            context.FillRectangle(hueBar, Horizontal(hueBar, Spectrum));
            var color = FromHsv(state.Item1, state.Item2, state.Item3, 255);
            Checkerboard(context, alphaBar);
            context.FillRectangle(alphaBar, Horizontal(alphaBar,
                [new(0, new(color.Red, color.Green, color.Blue, 0)), new(1, color)]));
            Marker(new(plane.X + plane.Width * state.Item2, plane.Y + plane.Height * (1 - state.Item3)));
            Marker(new(hueBar.X + hueBar.Width * state.Item1 / 360, hueBar.Y + hueBar.Height / 2));
            Marker(new(alphaBar.X + alphaBar.Width * state.Item4 / 255, alphaBar.Y + alphaBar.Height / 2));

            void Marker(Point2D point)
            {
                var ellipse = new Ellipse2D(new(point.X - 3, point.Y - 3, 6, 6));
                context.StrokeEllipse(ellipse, new SolidBrush(new(20, 25, 30)), new(2));
                context.StrokeEllipse(ellipse, new SolidBrush(new(255, 255, 255)), new(.9));
            }
        }

        private void Press(object? sender, PointerEventArgs e)
        {
            if (e.ChangedButton != PointerButton.Primary || _gesture is not null ||
                Tree is not { } tree || InputManager.GetForTree(tree) is not { } input ||
                e.Snapshot?.TryGetPlacement(this, out var placement) != true || !e.TryGetPosition(this, out var point) ||
                placement.LocalBounds.Width <= 1 || placement.LocalBounds.Height <= 52) { return; }
            var (plane, hue, alpha) = Areas(placement.LocalBounds);
            int picker = point.Y < plane.Bottom + 2 ? 0 : point.Y < hue.Bottom + 2 ? 1 : 2;
            Rect2D area = picker == 0 ? plane : picker == 1 ? hue : alpha;
            var hsv = ToHsv(_owner.Color);
            if (!input.TryBeginDrag(e.Sample.Id, this, e.ChangedButton)) { return; }
            _ = input.TryFocus(this);
            _gesture = new(e.Sample.Id, picker, area, _owner.Color, _owner._hue, hsv.Saturation, hsv.Value);
            Point(point);
            e.Handled = true;
        }

        private void Move(DragEventArgs e)
        {
            if (_gesture is not null && e.TryGetPosition(this, out var point)) { Point(point); }
        }

        private void Point(Point2D point)
        {
            if (_gesture is not { } pick) { return; }
            double x = Math.Clamp((point.X - pick.Area.X) / pick.Area.Width, 0, 1);
            double y = Math.Clamp((point.Y - pick.Area.Y) / pick.Area.Height, 0, 1);
            var draft = (pick.Channel == 1 ? x == 1 ? 0 : x * 360 : pick.Hue,
                pick.Channel == 0 ? x : pick.Saturation, pick.Channel == 0 ? 1 - y : pick.Value,
                pick.Channel == 2 ? Channel(x) : pick.Original.Alpha);
            _draft = draft;
            InvalidateRender();
            _owner.PreviewChanged?.Invoke(DraftColor(pick, draft));
        }

        // The alpha strip keeps the original color channels. The plane and hue strip keep the original alpha.
        private static ColorRgba32 DraftColor(Pick pick, (double Hue, double Saturation, double Value, byte Alpha) hsv) =>
            pick.Channel == 2 ? new(pick.Original.Red, pick.Original.Green, pick.Original.Blue, hsv.Alpha)
                : FromHsv(hsv.Hue, hsv.Saturation, hsv.Value, hsv.Alpha);

        private void End()
        {
            bool active = _gesture is not null;
            Reset();
            if (active) { _owner.PreviewEnded?.Invoke(); }
        }

        private void Reset() { _gesture = null; _draft = null; InvalidateRender(); }

        private static (Rect2D Plane, Rect2D Hue, Rect2D Alpha) Areas(Rect2D bounds) =>
            (new(bounds.X, bounds.Y, bounds.Width, bounds.Height - 42),
                new(bounds.X, bounds.Bottom - 37, bounds.Width, 15), new(bounds.X, bounds.Bottom - 16, bounds.Width, 16));

        private static LinearGradientBrush Horizontal(Rect2D area, GradientStop[] stops) =>
            new(new(area.X, area.Y), new(area.Right, area.Y), stops);

        private sealed record Pick(PointerId Pointer, int Channel, Rect2D Area, ColorRgba32 Original, double Hue,
            double Saturation, double Value);
    }
}

public sealed partial class BrushEditor
{
    private sealed class GradientGeometryPicker : LayoutElement
    {
        private readonly BrushEditor _owner;
        private Gesture? _gesture;
        private DrawingBrush? _draft;

        internal GradientGeometryPicker(BrushEditor owner)
        {
            _owner = owner;
            Focusable = true;
            Visibility = Visibility.Collapsed;
            AddHandler(InputEvents.PointerPressed, Press);
            AddHandler(InputEvents.DragUpdated, (_, e) => Update(e));
            AddHandler(InputEvents.DragCanceled, (_, _) => End());
            AddHandler(InputEvents.DragCompleted, (_, e) =>
            {
                Update(e);
                var result = _draft;
                bool active = _gesture is not null;
                Clear();
                if (result is not null) { _owner.TryCommit(() => result); }
                if (active) { _owner.PreviewEnded?.Invoke(); }
            });
            AddHandler(InputEvents.KeyPressed, (_, e) =>
            {
                if (e.Input.LogicalKey == Key.Escape && _gesture is { } drag &&
                    Tree is { } tree && InputManager.GetForTree(tree) is { } input)
                {
                    _ = input.CancelDrag(drag.Pointer, this);
                    End();
                    e.Handled = true;
                }
            });
        }

        protected override Size2D MeasureOverride(LayoutConstraint available) => new(115, 94);

        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            DrawingBrush? brush = _draft ?? _owner.Brush;
            if (!TryHandles(brush, out var first, out var second) ||
                !TryMapping(bounds, first, second, out var map) || !map.TryInvert(out var inverse)) { return; }
            if (_gesture is { } gesture) { (map, inverse) = (gesture.ArtToLocal, gesture.LocalToArt); }
            ColorEditor.Checkerboard(context, bounds);
            context.PushClip(bounds);
            var a = inverse.Transform(new Point2D(bounds.X, bounds.Y));
            var b = inverse.Transform(new Point2D(bounds.Right, bounds.Bottom));
            context.PushTransform(map);
            context.FillRectangle(new(a.X, a.Y, b.X - a.X, b.Y - a.Y), brush!);
            context.Pop();
            var line = new SolidBrush(new(28, 43, 58));
            var light = new SolidBrush(new(244, 249, 255));
            var p = map.Transform(first);
            var q = map.Transform(second);
            context.DrawLine(new(p, q), light, new(3));
            context.DrawLine(new(p, q), line, new(1));
            Handle(p); Handle(q);
            context.Pop();

            void Handle(Point2D point)
            {
                var box = new Rect2D(point.X - 4, point.Y - 4, 8, 8);
                context.FillRectangle(box, light);
                context.StrokeRectangle(box, line, new(1));
            }
        }

        private void Press(object? sender, PointerEventArgs e)
        {
            if (e.ChangedButton != PointerButton.Primary || _gesture is not null || _owner.Brush is not { } brush ||
                !TryHandles(brush, out var first, out var second) || !e.TryGetPosition(this, out var point) ||
                e.Snapshot?.TryGetPlacement(this, out var placement) != true ||
                !TryMapping(placement.LocalBounds, first, second, out var map) || !map.TryInvert(out var inverse) ||
                Tree is not { } tree || InputManager.GetForTree(tree) is not { } input) { return; }
            double distance1 = PlotFrame.Distance(point, map.Transform(first));
            double distance2 = PlotFrame.Distance(point, map.Transform(second));
            if (Math.Min(distance1, distance2) > 12 || !input.TryBeginDrag(e.Sample.Id, this, e.ChangedButton)) { return; }
            _ = input.TryFocus(this);
            _gesture = new(e.Sample.Id, brush, distance1 <= distance2, inverse, map, point,
                [.. Stops(brush)]);
            e.Handled = true;
        }

        private void Update(DragEventArgs e)
        {
            if (_gesture is not { } gesture || !ReferenceEquals(gesture.Original, _owner.Brush) ||
                !e.TryGetPosition(this, out var local) || !TryHandles(gesture.Original, out var a, out var b))
            {
                _draft = null;
                return;
            }
            Vector2D delta = gesture.LocalToArt.Transform(local - gesture.Start);
            try
            {
                _draft = gesture.Original switch
                {
                    LinearGradientBrush when gesture.First && a + delta != b => new LinearGradientBrush(a + delta, b, gesture.Stops),
                    LinearGradientBrush when !gesture.First && b + delta != a => new LinearGradientBrush(a, b + delta, gesture.Stops),
                    RadialGradientBrush radial when gesture.First => new RadialGradientBrush(a + delta, radial.Radius, gesture.Stops),
                    RadialGradientBrush when b + delta != a => new RadialGradientBrush(a, PlotFrame.Distance(b + delta, a), gesture.Stops),
                    _ => gesture.Original
                };
            }
            catch (Exception error) when (error is ArgumentException or ArithmeticException) { _draft = null; }
            InvalidateRender();
            if (_draft is not null) { _owner.PreviewChanged?.Invoke(_draft); }
        }

        private void End()
        {
            bool active = _gesture is not null;
            Clear();
            if (active) { _owner.PreviewEnded?.Invoke(); }
        }

        private void Clear() { _gesture = null; _draft = null; InvalidateRender(); }

        private static bool TryHandles(DrawingBrush? brush, out Point2D first, out Point2D second)
        {
            first = second = default;
            if (brush is LinearGradientBrush linear) { (first, second) = (linear.Start, linear.End); return true; }
            if (brush is not RadialGradientBrush radial || !double.IsFinite(radial.Center.X + radial.Radius)) { return false; }
            first = radial.Center;
            second = new(first.X + radial.Radius, first.Y);
            return first != second;
        }

        private static bool TryMapping(Rect2D bounds, Point2D first, Point2D second, out Affine2D map)
        {
            map = default;
            double span = Math.Max(Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));
            double scale = Math.Min(bounds.Width, bounds.Height) * .64 / span;
            double x = bounds.X + bounds.Width * .5 - double.Lerp(first.X, second.X, .5) * scale;
            double y = bounds.Y + bounds.Height * .5 - double.Lerp(first.Y, second.Y, .5) * scale;
            if (scale <= 0 || !double.IsFinite(scale) || !double.IsFinite(x) || !double.IsFinite(y)) { return false; }
            map = new(scale, 0, 0, scale, x, y);
            return true;
        }

        private sealed record Gesture(PointerId Pointer, DrawingBrush Original, bool First, Affine2D LocalToArt,
            Affine2D ArtToLocal, Point2D Start, GradientStop[] Stops);
    }
}
