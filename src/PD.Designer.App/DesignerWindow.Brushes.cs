using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private async Task EditBrush(DesignResource resource, object? authored, Func<object?, bool>? local = null)
    {
        var resolved = local is null ? (PD.Rendering.DrawingBrush)_session.Realization.Model.Resources.Get(resource.Id)
            : authored as PD.Rendering.DrawingBrush ?? new PD.Rendering.SolidBrush(new(48, 118, 205));
        var (originalMode, origin, end, radius, stops) = resolved switch
        {
            PD.Rendering.SolidBrush solid => (0, new Point2D(0, 0), new Point2D(1, 0), 1d,
                ImmutableArray.Create(new DesignGradientStop(0, authored is DesignSolidBrush design ? design.Color : new DesignLiteral<ColorRgba32>(solid.Color)))),
            PD.Rendering.LinearGradientBrush linear => (1, linear.Start, linear.End, 1d,
                authored is DesignLinearBrush design ? design.Stops : AuthoredStops(linear.Stops)),
            PD.Rendering.RadialGradientBrush radial => (2, radial.Center, new Point2D(1, 0), radial.Radius,
                authored is DesignRadialBrush design ? design.Stops : AuthoredStops(radial.Stops)),
            _ => throw new ArgumentException("Unsupported brush.")
        };
        var dialog = Dialog(resource.Name, out var panel);
        dialog.Width = 540;
        var kind = new ComboBox { ItemsSource = new[] { "Solid", "Linear gradient", "Radial gradient" }, SelectedIndex = originalMode };
        var swatch = new Border { Height = 72 };
        var details = new StackPanel { Spacing = 4 };
        var geometry = new StackPanel { Spacing = 4 };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var pickers = new Dictionary<TextBox, Control>();
        var rows = new List<(DesignGradientStop Original, TextBox Offset, TextBox Color)>();
        var x = Number(origin.X); var y = Number(origin.Y);
        var endX = Number(end.X); var endY = Number(end.Y); var radiusBox = Number(radius);
        foreach (var stop in stops) { Insert(stop); }

        var initial = resource with { Value = Build() };
        var add = new Button { Content = "Add stop" };
        DialogCommand(dialog, "resource.gradientAddStop", "Add stop", () =>
        {
            if (rows.Count >= 256) { feedback.Text = "This gradient already has 256 stops."; return; }
            Insert(new(.5, new DesignLiteral<ColorRgba32>(new(255, 255, 255))));
            Refresh();
        }, existing: add);
        panel.Children.Add(kind);
        panel.Children.Add(swatch);
        panel.Children.Add(geometry);
        panel.Children.Add(details);
        panel.Children.Add(add);
        panel.Children.Add(feedback);
        panel.Children.Add(DialogButtons(dialog, "Apply", () =>
        {
            try
            {
                DesignValue next = Build();
                if (!DesignResourceSemantics.Equal(initial, resource with { Value = next }) &&
                    !(local is null ? Apply(new DesignEdit.SetResourceEntry(resource with { Value = next }))
                        : local(_session.Realization.Model.Resources.Compile(next.LiteralValue)))) { feedback.Text = _status.Text; return; }
                if (local is not null && authored is null && DesignResourceSemantics.Equal(initial, resource with { Value = next }) &&
                    !local(resolved)) { feedback.Text = _status.Text; return; }
                dialog.Close();
            }
            catch (Exception error) when (Recoverable(error)) { feedback.Text = error.Message; }
        }));
        kind.SelectionChanged += (_, _) =>
        {
            if (kind.SelectedIndex > 0 && rows.Count == 1)
            {
                Insert(new(1, new DesignLiteral<ColorRgba32>(new(255, 255, 255))));
            }
            Refresh();
        };
        foreach (var box in new[] { x, y, endX, endY, radiusBox }) { box.TextChanged += (_, _) => Preview(); }
        Refresh();
        await dialog.ShowDialog(this);

        void Insert(DesignGradientStop stop)
        {
            var color = _session.Realization.Model.Resources.Resolve<ColorRgba32>(stop.Color);
            var offset = Number(stop.Offset);
            var text = new TextBox { Text = $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}{color.Alpha:X2}" };
            rows.Add((stop, offset, text));
            pickers.Add(text, ColorField(text));
            text.TextChanged += (_, _) => Preview();
            offset.TextChanged += (_, _) => Preview();
        }

        void Refresh()
        {
            geometry.Children.Clear();
            foreach (var previous in details.Children.OfType<WrapPanel>()) { previous.Children.Clear(); }
            details.Children.Clear();
            int mode = kind.SelectedIndex;
            add.IsVisible = mode > 0;
            if (mode > 0)
            {
                geometry.Children.Add(Fields(mode == 1 ? "Start X and Y" : "Center X and Y", x, y));
                geometry.Children.Add(mode == 1 ? Fields("End X and Y", endX, endY) : Fields("Radius", radiusBox));
            }
            foreach (var item in mode == 0 ? rows.Take(1) : rows)
            {
                var line = new WrapPanel { ItemSpacing = 5 };
                if (mode > 0) { line.Children.Add(item.Offset); }
                var picker = pickers[item.Color];
                picker.Width = 178;
                line.Children.Add(picker);
                if (mode > 0)
                {
                    Action remove = () => { if (rows.Count > 2) { rows.Remove(item); pickers.Remove(item.Color); Refresh(); } };
                    var control = CommandButton("resource.gradientRemoveStop", "Remove", remove);
                    BindLocal(control, "resource.gradientRemoveStop", remove);
                    line.Children.Add(control);
                }
                details.Children.Add(line);
            }
            Preview();
        }

        DesignValue Build()
        {
            if (kind.SelectedIndex == 0) { return new DesignLiteral<DesignSolidBrush>(new(ColorValue(rows[0]))); }
            var values = rows.Select(row => new DesignGradientStop(Parse(row.Offset), ColorValue(row))).OrderBy(stop => stop.Offset).ToImmutableArray();
            var colorStops = values.Select(stop => new PD.Rendering.GradientStop(stop.Offset,
                _session.Realization.Model.Resources.Resolve<ColorRgba32>(stop.Color))).ToArray();
            var start = new Point2D(Parse(x), Parse(y));
            if (kind.SelectedIndex == 1)
            {
                var limit = new Point2D(Parse(endX), Parse(endY));
                _ = new PD.Rendering.LinearGradientBrush(start, limit, colorStops);
                return new DesignLiteral<DesignLinearBrush>(new(start, limit, values));
            }
            double extent = Parse(radiusBox);
            _ = new PD.Rendering.RadialGradientBrush(start, extent, colorStops);
            return new DesignLiteral<DesignRadialBrush>(new(start, extent, values));
        }

        DesignValue ColorValue((DesignGradientStop Original, TextBox Offset, TextBox Color) row)
        {
            if (!TryColor(row.Color.Text ?? "", out var color)) { throw new FormatException("Enter an RGB or RGBA hex color."); }
            return color == _session.Realization.Model.Resources.Resolve<ColorRgba32>(row.Original.Color)
                ? row.Original.Color : new DesignLiteral<ColorRgba32>(color);
        }

        void Preview()
        {
            try
            {
                var draft = Build().LiteralValue;
                var brush = (PD.Rendering.DrawingBrush?)_session.Realization.Model.Resources.Compile(draft);
                swatch.Background = AvaloniaRealization.Brush(brush);
                feedback.Text = "";
            }
            catch (Exception error) when (Recoverable(error)) { feedback.Text = error.Message; }
        }

        static ImmutableArray<DesignGradientStop> AuthoredStops(IReadOnlyList<PD.Rendering.GradientStop> stops) =>
            [.. stops.Select(stop => new DesignGradientStop(stop.Offset, new DesignLiteral<ColorRgba32>(stop.Color)))];
        static TextBox Number(double number) => new() { Text = number.ToString("R", CultureInfo.InvariantCulture), MinWidth = 88 };
        static double Parse(TextBox box) =>
            TryNumber(box.Text, out double value)
                ? value : throw new FormatException("Enter a finite number.");
        static Control Fields(string label, params TextBox[] editors)
        {
            var fields = new WrapPanel { ItemSpacing = 6, Children = { new TextBlock { Text = label } } };
            foreach (var editor in editors) { fields.Children.Add(editor); }
            return fields;
        }
    }
}
