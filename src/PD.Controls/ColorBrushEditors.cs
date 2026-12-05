using System.Globalization;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Rendering;
using PD.Platform;

namespace PD.Controls;

public sealed partial class ColorEditor : Control
{
    private readonly TextBox _hex = EditorField.Create("Hexadecimal RGBA");
    private readonly TextBox _rgba = EditorField.Create("Red, green, blue, alpha (0–255)");
    private readonly TextBox _hsva = EditorField.Create("Hue (degrees), saturation, value, opacity (0–1)");
    private readonly Border _swatch = new() { Height = 20 };
    private readonly TextBlock _status = new();
    private readonly ColorPicker _picker;
    private ColorRgba32 _color = new(0, 0, 0);
    private double _hue;

    public ColorEditor()
    {
        var panel = new StackPanel { Spacing = 3 };
        panel.AddChild(_swatch);
        _picker = new(this) { Visibility = Visibility.Collapsed };
        panel.AddChild(_picker);
        Add("Hexadecimal", _hex, ReadHex);
        Add("RGBA", _rgba, ReadChannels);
        Add("HSVA", _hsva, ReadHsv);
        panel.AddChild(_status);
        AddFrameworkChild(panel);
        Refresh();

        void Add(string label, TextBox field, Func<string, ColorRgba32> parse)
        {
            panel.AddChild(new TextBlock { Text = label });
            panel.AddChild(field);
            EditorField.Bind(field, () =>
            {
                try
                {
                    string previous = field == _hex ? Hex(Color) : field == _rgba ? Channels(Color) : HsvText();
                    if (field.Text.Trim() != previous) { Commit(parse(field.Text.Trim())); }
                    Refresh();
                }
                catch (Exception error) when (error is FormatException or ArgumentException or OverflowException)
                {
                    _status.Text = error.Message;
                }
            });
        }
    }

    public ColorRgba32 Color
    {
        get { VerifyAccess(); return _color; }
        set
        {
            VerifyAccess();
            if (_color == value) { return; }
            _color = value;
            var hsv = ToHsv(value);
            if (hsv.Saturation > 0) { _hue = hsv.Hue; }
            Refresh();
        }
    }

    public IEditSink? EditSink { get; set; }
    public event EventHandler<ValueChangedEventArgs<ColorRgba32>>? EditCommitted;
    /// <summary>Raised with the draft color while a picker gesture is in progress.</summary>
    internal event Action<ColorRgba32>? PreviewChanged;
    /// <summary>Raised when a picker gesture ends, after any commit.</summary>
    internal event Action? PreviewEnded;
    internal bool ShowPicker
    {
        get => _picker.Visibility == Visibility.Visible;
        set => _picker.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ChooseColor(ColorRgba32 color) => Commit(color);

    private void Commit(ColorRgba32 value)
    {
        using var edit = WorkspaceEditing.Begin("Edit color", Color, () => Color, color => Color = color, EditSink);
        if (edit.Update(value) && edit.Commit()) { WorkspaceEditing.Notify(EditCommitted, this, edit.Original, value); }
    }

    private void Refresh()
    {
        _hex.Text = Hex(_color);
        _rgba.Text = Channels(_color);
        _hsva.Text = HsvText();
        _swatch.Background = new SolidBrush(_color);
        _picker.InvalidateRender();
        _status.Text = "";
    }

    private static string Hex(ColorRgba32 color) => $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}{color.Alpha:X2}";
    private static string Channels(ColorRgba32 color) =>
        FormattableString.Invariant($"{color.Red}, {color.Green}, {color.Blue}, {color.Alpha}");

    private string HsvText()
    {
        var hsv = ToHsv(_color);
        return FormattableString.Invariant($"{_hue:R}, {hsv.Saturation:R}, {hsv.Value:R}, {_color.Alpha / 255d:R}");
    }

    private static ColorRgba32 ReadHex(string text)
    {
        if (!text.StartsWith('#') || text.Length is not (7 or 9) ||
            !uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint number))
        {
            throw new FormatException("Enter #RRGGBB or #RRGGBBAA.");
        }
        if (text.Length == 7) { number = (number << 8) | 255; }
        return new((byte)(number >> 24), (byte)(number >> 16), (byte)(number >> 8), (byte)number);
    }

    private static ColorRgba32 ReadChannels(string text)
    {
        string[] channels = text.Split(',', StringSplitOptions.TrimEntries);
        if (channels.Length is not (3 or 4)) { throw new FormatException("Enter three or four byte channels."); }
        byte[] values = channels.Select(channel => byte.Parse(channel, NumberStyles.None, CultureInfo.InvariantCulture)).ToArray();
        return new(values[0], values[1], values[2], values.Length == 4 ? values[3] : (byte)255);
    }

    private ColorRgba32 ReadHsv(string text)
    {
        double[] values = EditorField.Numbers(text, 4);
        if (values[0] < 0 || values[0] > 360 || values.Skip(1).Any(value => value is < 0 or > 1))
        {
            throw new FormatException("Hue must be in [0, 360]. Saturation, value, and alpha must be in [0, 1].");
        }
        _hue = values[0] == 360 ? 0 : values[0];
        return FromHsv(_hue, values[1], values[2], Channel(values[3]));
    }

    private static ColorRgba32 FromHsv(double degrees, double saturation, double value, byte alpha)
    {
        double hue = degrees / 60;
        double chroma = saturation * value;
        double second = chroma * (1 - Math.Abs(hue % 2 - 1));
        double floor = value - chroma;
        var (r, g, b) = (int)hue switch
        {
            0 => (chroma, second, 0d),
            1 => (second, chroma, 0d),
            2 => (0d, chroma, second),
            3 => (0d, second, chroma),
            4 => (second, 0d, chroma),
            _ => (chroma, 0d, second)
        };
        return new(Channel(r + floor), Channel(g + floor), Channel(b + floor), alpha);
    }

    private static byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255, MidpointRounding.AwayFromZero);

    private static (double Hue, double Saturation, double Value) ToHsv(ColorRgba32 color)
    {
        double r = color.Red / 255d, g = color.Green / 255d, b = color.Blue / 255d;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        if (delta == 0) { return (0, 0, max); }
        double hue = max == r ? (g - b) / delta : max == g ? 2 + (b - r) / delta : 4 + (r - g) / delta;
        return (60 * (hue < 0 ? hue + 6 : hue), delta / max, max);
    }
}

public sealed partial class BrushEditor : Control
{
    private readonly ComboBox _kind = new() { Items = [new("None"), new("Solid"), new("Linear"), new("Radial")] };
    private readonly ComboBox _stops = new() { AccessibleName = "Gradient stop" };
    private readonly TextBox _offset = EditorField.Create("Gradient stop offset");
    private readonly TextBox _geometry = EditorField.Create("Linear x1, y1, x2, y2 or radial cx, cy, radius");
    private readonly ColorEditor _color = new();
    private readonly BrushPreview _sample;
    private readonly GradientGeometryPicker _geometryPicker;
    private readonly TextBlock _status = new();
    private DrawingBrush? _brush;
    private bool _refreshing;

    public BrushEditor()
    {
        _sample = new(this);
        _geometryPicker = new(this);
        var panel = new StackPanel { Spacing = 3 };
        panel.AddChild(_kind);
        panel.AddChild(_sample);
        panel.AddChild(new TextBlock { Text = "Gradient geometry" });
        panel.AddChild(_geometry);
        panel.AddChild(_geometryPicker);
        panel.AddChild(_stops);
        panel.AddChild(new TextBlock { Text = "Stop offset" });
        panel.AddChild(_offset);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        commands.AddChild(EditorField.Button("Add stop", () => ModifyStops(insert: true)));
        commands.AddChild(EditorField.Button("Delete stop", () => ModifyStops(insert: false)));
        panel.AddChild(commands);
        panel.AddChild(_color);
        panel.AddChild(_status);
        AddFrameworkChild(panel);

        _kind.SelectionChanged += (_, e) => { if (!_refreshing && e.NewValue >= 0) { SetKind(e.NewValue); } };
        _stops.SelectionChanged += (_, _) =>
        {
            if (_refreshing) { return; }
            RefreshStop(Stops(_brush));
            _sample.InvalidateRender();
        };
        _color.EditCommitted += (_, e) => TryCommit(() => WithColor(e.NewValue));
        _color.PreviewChanged += color => PreviewChanged?.Invoke(WithColor(color));
        _color.PreviewEnded += () => PreviewEnded?.Invoke();
        EditorField.Bind(_offset, () => TryCommit(() =>
        {
            var stops = Stops(_brush);
            int at = _stops.SelectedIndex;
            if (at < 0) { return _brush; }
            stops[at] = new(EditorField.Numbers(_offset.Text, 1)[0], stops[at].Color);
            return WithStops(stops);
        }));
        EditorField.Bind(_geometry, () => TryCommit(() =>
        {
            var stops = Stops(_brush);
            if (_brush is LinearGradientBrush)
            {
                var numbers = EditorField.Numbers(_geometry.Text, 4);
                return new LinearGradientBrush(new(numbers[0], numbers[1]), new(numbers[2], numbers[3]), stops);
            }
            if (_brush is RadialGradientBrush)
            {
                var numbers = EditorField.Numbers(_geometry.Text, 3);
                return new RadialGradientBrush(new(numbers[0], numbers[1]), numbers[2], stops);
            }
            return _brush;
        }));
        Refresh();
    }

    public DrawingBrush? Brush
    {
        get { VerifyAccess(); return _brush; }
        set
        {
            VerifyAccess();
            if (value is not (null or SolidBrush or LinearGradientBrush or RadialGradientBrush))
            {
                throw new ArgumentException("Use a solid, linear, or radial brush.", nameof(value));
            }
            _brush = value;
            Refresh();
        }
    }

    public IEditSink? EditSink { get; set; }
    public event EventHandler<ValueChangedEventArgs<DrawingBrush?>>? EditCommitted;
    /// <summary>Raised with the draft brush while a picker, stop, or geometry gesture is in progress.</summary>
    internal event Action<DrawingBrush?>? PreviewChanged;
    /// <summary>Raised when such a gesture ends, after any commit.</summary>
    internal event Action? PreviewEnded;
    internal bool ShowPickers
    {
        get => _color.ShowPicker;
        set
        {
            _color.ShowPicker = value;
            _geometryPicker.Visibility = value && Stops(_brush).Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal int SelectedStop => _stops.SelectedIndex;
    internal void ChooseColor(ColorRgba32 color) => _color.ChooseColor(color);

    private void SetKind(int kind) => TryCommit(() =>
    {
        var stops = Stops(_brush);
        if (stops.Length == 0) { stops = [new(0, _color.Color), new(1, _color.Color)]; }
        return kind switch
        {
            0 => null,
            1 => new SolidBrush(_color.Color),
            2 => new LinearGradientBrush(new(0, 0), new(1, 0), stops),
            _ => new RadialGradientBrush(new(0.5, 0.5), 0.5, stops)
        };
    });

    private void ModifyStops(bool insert) => TryCommit(() =>
    {
        var stops = Stops(_brush).ToList();
        int at = _stops.SelectedIndex;
        if (at < 0) { return _brush; }
        if (!insert)
        {
            if (stops.Count <= 2) { throw new ArgumentException("A gradient needs at least two stops."); }
            stops.RemoveAt(at);
        }
        else
        {
            if (at == stops.Count - 1) { at--; }
            double offset = double.Lerp(stops[at].Offset, stops[at + 1].Offset, 0.5);
            stops.Insert(at + 1, new(offset, _color.Color));
        }
        return WithStops([.. stops]);
    });

    private DrawingBrush WithColor(ColorRgba32 color)
    {
        var stops = Stops(_brush);
        if (stops.Length == 0) { return new SolidBrush(color); }
        int index = Math.Max(0, _stops.SelectedIndex);
        stops[index] = new(stops[index].Offset, color);
        return WithStops(stops)!;
    }

    private DrawingBrush? WithStops(GradientStop[] stops) => _brush switch
    {
        LinearGradientBrush line => new LinearGradientBrush(line.Start, line.End, stops),
        RadialGradientBrush radial => new RadialGradientBrush(radial.Center, radial.Radius, stops),
        _ => _brush
    };

    private void TryCommit(Func<DrawingBrush?> read)
    {
        try
        {
            DrawingBrush? next = read();
            if (Same(_brush, next)) { Refresh(); return; }
            using var edit = WorkspaceEditing.Begin("Edit brush", Brush, () => Brush, brush => Brush = brush, EditSink);
            if (edit.Update(next) && edit.Commit()) { WorkspaceEditing.Notify(EditCommitted, this, edit.Original, next); }
        }
        catch (Exception error) when (error is FormatException or ArgumentException or OverflowException)
        {
            Refresh();
            _status.Text = error.Message;
        }
    }

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            var stops = Stops(_brush);
            int index = Math.Clamp(_stops.SelectedIndex, 0, Math.Max(0, stops.Length - 1));
            _kind.SelectedIndex = _brush switch { SolidBrush => 1, LinearGradientBrush => 2, RadialGradientBrush => 3, _ => 0 };
            _stops.Items = [.. stops.Select((stop, i) => new SelectionItem(FormattableString.Invariant($"{i + 1}. {stop.Offset:R}")))];
            _stops.SelectedIndex = stops.Length == 0 ? -1 : index;
            _offset.IsEnabled = _geometry.IsEnabled = stops.Length != 0;
            RefreshStop(stops);
            _geometry.Text = _brush switch
            {
                LinearGradientBrush line => FormattableString.Invariant($"{line.Start.X:R}, {line.Start.Y:R}, {line.End.X:R}, {line.End.Y:R}"),
                RadialGradientBrush radial => FormattableString.Invariant($"{radial.Center.X:R}, {radial.Center.Y:R}, {radial.Radius:R}"),
                _ => ""
            };
            _sample.Brush = _brush;
            _sample.InvalidateRender();
            _geometryPicker.Visibility = ShowPickers && stops.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
            _geometryPicker.InvalidateRender();
            _status.Text = "";
        }
        finally { _refreshing = false; }
    }

    private void RefreshStop(GradientStop[] stops)
    {
        int index = Math.Clamp(_stops.SelectedIndex, 0, Math.Max(0, stops.Length - 1));
        _offset.Text = stops.Length == 0 ? "" : stops[index].Offset.ToString("R", CultureInfo.InvariantCulture);
        if (_brush is SolidBrush solid) { _color.Color = solid.Color; }
        else if (stops.Length != 0) { _color.Color = stops[index].Color; }
    }

    private static GradientStop[] Stops(DrawingBrush? brush) => brush switch
    {
        LinearGradientBrush line => line.Stops.ToArray(),
        RadialGradientBrush radial => radial.Stops.ToArray(),
        _ => []
    };

    private static bool Same(DrawingBrush? first, DrawingBrush? second) => (first, second) switch
    {
        (SolidBrush a, SolidBrush b) => a.Color == b.Color,
        (LinearGradientBrush a, LinearGradientBrush b) => a.Start == b.Start && a.End == b.End && a.Stops.SequenceEqual(b.Stops),
        (RadialGradientBrush a, RadialGradientBrush b) => a.Center == b.Center && a.Radius == b.Radius && a.Stops.SequenceEqual(b.Stops),
        _ => ReferenceEquals(first, second)
    };

    private sealed class BrushPreview : LayoutElement
    {
        private readonly BrushEditor _owner;
        private Drag? _drag;
        private DrawingBrush? _draft;
        internal DrawingBrush? Brush { get; set; }

        internal BrushPreview(BrushEditor owner)
        {
            _owner = owner;
            Focusable = true;
            AddHandler(InputEvents.PointerPressed, Press);
            AddHandler(InputEvents.DragUpdated, (_, args) => Update(args));
            AddHandler(InputEvents.DragCompleted, (_, args) =>
            {
                Update(args);
                var next = _draft;
                bool active = _drag is not null;
                Reset();
                if (next is not null) { _owner.TryCommit(() => next); }
                if (active) { _owner.PreviewEnded?.Invoke(); }
            });
            AddHandler(InputEvents.DragCanceled, (_, _) => End());
            AddHandler(InputEvents.KeyPressed, (_, args) =>
            {
                if (args.Input.LogicalKey != Key.Escape || _drag is not { } drag) { return; }
                End();
                if (Tree is { } tree) { _ = InputManager.GetForTree(tree)?.CancelDrag(drag.Pointer, this); }
                args.Handled = true;
            });
        }

        protected override Size2D MeasureOverride(LayoutConstraint available) => new(100, 33);

        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            if (bounds.Width <= 12 || bounds.Height < 12) { return; }
            DrawingBrush? brush = _draft ?? Brush;
            var stops = Stops(brush);
            double width = bounds.Width - 12;
            if (brush is { })
            {
                // The strip displays stop interpolation. The geometry fields retain the authored coordinates.
                var strip = stops.Length == 0 ? brush : new LinearGradientBrush(new(6, 0), new(width + 6, 0), stops);
                if (_owner.ShowPickers) { ColorEditor.Checkerboard(context, new(6, 0, width, bounds.Height - 9)); }
                context.FillRectangle(new(6, 0, width, bounds.Height - 9), strip);
            }
            for (int index = 0; index < stops.Length; index++)
            {
                var stop = stops[index];
                double x = 6 + stop.Offset * width;
                var mark = new Rect2D(x - 3, bounds.Height - 9, 6, 8);
                context.FillRectangle(mark, new SolidBrush(stop.Color));
                context.StrokeRectangle(mark, new SolidBrush(new(43, 53, 65)), new(index == _owner._stops.SelectedIndex ? 2 : 1));
            }
        }

        private void Press(object? sender, PointerEventArgs args)
        {
            if (args.ChangedButton != PointerButton.Primary || _drag is not null ||
                !args.TryGetPosition(this, out var point) || Tree is not { } tree ||
                InputManager.GetForTree(tree) is not { } input || input.PresentedSnapshot is not { } snapshot ||
                !snapshot.TryGetPlacement(this, out var placement)) { return; }
            var stops = Stops(Brush);
            double width = placement.LocalBounds.Width - 12;
            if (width <= 0 || stops.Length == 0) { return; }
            int index = Enumerable.Range(0, stops.Length).MinBy(i => Math.Abs(point.X - 6 - width * stops[i].Offset));
            if (Math.Abs(point.X - 6 - width * stops[index].Offset) > 11) { return; }
            _owner._stops.SelectedIndex = index;
            _ = input.TryFocus(this);
            if (input.TryBeginDrag(args.Sample.Id, this, args.ChangedButton))
            {
                _drag = new(args.Sample.Id, index, width, point.X, stops[index].Offset);
                args.Handled = true;
            }
        }

        private void Update(DragEventArgs args)
        {
            if (_drag is not { } drag || !args.TryGetPosition(this, out var point)) { return; }
            var stops = Stops(Brush);
            double minimum = drag.Index == 0 ? 0 : Math.BitIncrement(stops[drag.Index - 1].Offset);
            double maximum = drag.Index == stops.Length - 1 ? 1 : Math.BitDecrement(stops[drag.Index + 1].Offset);
            if (minimum > maximum) { return; }
            double offset = Math.Clamp(drag.Offset + (point.X - drag.Start) / drag.Width, minimum, maximum);
            stops[drag.Index] = new(offset, stops[drag.Index].Color);
            _draft = _owner.WithStops(stops);
            InvalidateRender();
            _owner.PreviewChanged?.Invoke(_draft);
        }

        private void End()
        {
            bool active = _drag is not null;
            Reset();
            if (active) { _owner.PreviewEnded?.Invoke(); }
        }

        private void Reset()
        {
            _drag = null;
            _draft = null;
            InvalidateRender();
        }

        private sealed record Drag(PointerId Pointer, int Index, double Width, double Start, double Offset);
    }
}

internal static class EditorField
{
    internal static TextBox Create(string name) => new() { AccessibleName = name, MinWidth = 125 };

    internal static void Bind(TextBox field, Action apply) =>
        field.AddHandler(InputEvents.KeyPressed, (_, e) =>
        {
            if (e.Input.LogicalKey == Key.Enter) { apply(); e.Handled = true; }
        });

    internal static Button Button(string title, Action apply)
    {
        var button = new Button { Content = new TextBlock { Text = title } };
        button.AddHandler(ButtonBase.ActivatedEvent, (_, _) => apply());
        return button;
    }

    internal static double[] Numbers(string text, int count)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != count) { throw new FormatException($"Enter {count} comma-separated values."); }
        return parts.Select(part =>
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value))
            {
                throw new FormatException("Enter finite numbers.");
            }
            return value;
        }).ToArray();
    }
}
