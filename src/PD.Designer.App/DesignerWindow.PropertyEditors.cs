using Avalonia.Controls;
using System.Collections.Immutable;
using PD.Controls;
using PD.Rendering;
using PD.Rendering.Text;
using System.Globalization;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private Control? SpecialEditor(Type type, DesignPropertyRow row, Func<object?, bool> commit)
    {
        string? label = row.Value switch
        {
            ImmutableArray<GridTrack> tracks => $"{tracks.Length} tracks",
            Thickness t => $"{t.Left:R}, {t.Top:R}, {t.Right:R}, {t.Bottom:R}",
            WindowSize size => $"{size.Width:R} × {size.Height:R}",
            SplitDefinition split => $"{split.Orientation} split",
            _ when type == typeof(WindowSize) => "Set size",
            TextFormat f => $"{f.Font.Family} · {f.Font.Size:R}",
            GridAppearance grid => grid.Pattern.ToString(),
            SolidBrush solid => ShellTheme.ColorText(solid.Color),
            LinearGradientBrush => "Linear gradient",
            RadialGradientBrush => "Radial gradient",
            ColorRgba32 c => ShellTheme.ColorText(c),
            _ when type == typeof(DrawingBrush) => "Choose brush",
            _ when type == typeof(TextFormat) => "Choose font",
            _ when type == typeof(GridAppearance) => "Runtime grid",
            _ when type == typeof(ColorRgba32) => "Choose color",
            _ => null
        };
        if (label is null) { return null; }
        Action edit = () => Run(() => type == typeof(DrawingBrush)
            ? EditBrush(new(Guid.NewGuid(), row.DisplayName, DesignResourceKind.Brush, DefaultResource(DesignResourceKind.Brush)), row.Value, commit)
            : EditFields(row.DisplayName, type, row.Value, commit));
        var button = CommandButton("inspector.edit", label + "…", edit);
        BindLocal(button, "inspector.edit", edit);
        return button;
    }

    private async Task EditFields(string title, Type type, object? original, Func<object?, bool> commit)
    {
        var dialog = Dialog(title, out var panel);
        var feedback = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var changes = new List<Func<bool>>();
        void Row(string name, Control field)
        {
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.6*") };
            Add(line, new TextBlock { Text = name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 0, 0);
            Add(line, field, 1, 0);
            Avalonia.Automation.AutomationProperties.SetName(field, name);
            panel.Children.Add(line);
        }
        TextBox Field(string name, string value, bool color = false)
        {
            var box = new TextBox { Text = value };
            changes.Add(() => box.Text != value);
            Row(name, color ? ColorField(box) : box);
            return box;
        }
        Func<double> Number(string name, double value)
        {
            var box = Field(name, value.ToString("R", CultureInfo.InvariantCulture));
            return () => TryNumber(box.Text, out double result) ? result : throw new FormatException($"Enter a finite number for {name}.");
        }
        Func<T> Choice<T>(string name, T value) where T : struct, Enum
        {
            var options = new ComboBox { ItemsSource = Enum.GetValues<T>(), SelectedItem = value };
            Row(name, options);
            changes.Add(() => !Equals(options.SelectedItem, value));
            return () => (T)options.SelectedItem!;
        }
        Func<ColorRgba32?> Color(string name, ColorRgba32? value)
        {
            var box = Field(name, value.HasValue ? ShellTheme.ColorText(value.Value) : "", true);
            return () => string.IsNullOrWhiteSpace(box.Text) ? null : TryColor(box.Text, out var c) ? c :
                throw new FormatException("Use #RRGGBB or #RRGGBBAA.");
        }
        Func<object> read;
        if (original is ImmutableArray<GridTrack> tracks)
        {
            dialog.Width = 670;
            var list = new StackPanel { Spacing = 6 };
            var entries = new List<Func<GridTrack>>();
            panel.Children.Add(Heading("Unit  ·  Value  ·  Minimum  ·  Maximum (blank for none)"));
            panel.Children.Add(list);
            void Track(GridTrack track)
            {
                var unit = new ComboBox { ItemsSource = Enum.GetValues<GridUnit>(), SelectedItem = track.Unit, Width = 110 };
                TextBox Box(string label, double? number) => new() { Width = 105, PlaceholderText = label,
                    Text = number?.ToString("R", CultureInfo.InvariantCulture) ?? "" };
                var value = Box("Value", track.Value);
                var min = Box("Minimum", track.Min);
                var max = Box("Maximum", track.Max);
                value.IsEnabled = track.Unit != GridUnit.Auto;
                unit.SelectionChanged += (_, _) =>
                {
                    value.IsEnabled = !Equals(unit.SelectedItem, GridUnit.Auto);
                    if (Equals(unit.SelectedItem, GridUnit.Star) && value.Text == "0") { value.Text = "1"; }
                };
                static double Parse(TextBox box) => TryNumber(box.Text, out double v) ? v : throw new FormatException("Enter finite track values.");
                Func<GridTrack> parse = () => new((GridUnit)unit.SelectedItem!, value.IsEnabled ? Parse(value) : 0,
                    Parse(min), string.IsNullOrWhiteSpace(max.Text) ? null : Parse(max));
                entries.Add(parse);
                var line = new WrapPanel { ItemSpacing = 6, Children = { unit, value, min, max } };
                line.Children.Add(ActionButton("Remove", () => { entries.Remove(parse); list.Children.Remove(line); }));
                list.Children.Add(line);
            }
            foreach (var track in tracks) { Track(track); }
            panel.Children.Add(ActionButton("Add track", () => Track(new(GridUnit.Star, 1))));
            changes.Add(() => !tracks.SequenceEqual(entries.Select(parse => parse())));
            read = () => entries.Select(parse => parse()).ToImmutableArray();
        }
        else if (original is Thickness t)
        {
            var left = Number("Left", t.Left);
            var top = Number("Top", t.Top);
            var right = Number("Right", t.Right);
            var bottom = Number("Bottom", t.Bottom);
            read = () => new Thickness(left(), top(), right(), bottom());
        }
        else if (original is SplitDefinition split)
        {
            var orientation = Choice("Orientation", split.Orientation);
            var collapsed = Choice("Collapsed pane", split.CollapsedPane);
            Func<GridTrack> Pane(string label, GridTrack track)
            {
                var unit = Choice(label + " sizing", track.Unit);
                var amount = Number(label + " value", track.Value);
                var min = Number(label + " minimum", track.Min);
                var max = Field(label + " maximum (optional)", track.Max?.ToString("R", CultureInfo.InvariantCulture) ?? "");
                return () => new GridTrack(unit(), unit() == GridUnit.Auto ? 0 : amount(), min(),
                    string.IsNullOrWhiteSpace(max.Text) ? null : TryNumber(max.Text, out double limit) ? limit :
                    throw new FormatException("Enter a finite maximum or leave it blank."));
            }
            var first = Pane("First", split.FirstTrack);
            var second = Pane("Second", split.SecondTrack);
            read = () => new SplitDefinition(orientation(), first(), second(), collapsed());
        }
        else if (type == typeof(WindowSize))
        {
            var size = original as WindowSize? ?? _session.Document.Window.ClientSize;
            var width = Number("Width", size.Width);
            var height = Number("Height", size.Height);
            read = () => new WindowSize(width(), height());
        }
        else if (type == typeof(GridAppearance))
        {
            var grid = original as GridAppearance ?? new();
            panel.Children.Add(Heading("Runtime grid · saved with the application"));
            var pattern = Choice("Pattern", grid.Pattern);
            var x = Number("X spacing", grid.HorizontalSpacing);
            var y = Number("Y spacing", grid.VerticalSpacing);
            var opacity = Number("Opacity (0–1)", grid.Opacity);
            var stroke = Number("Line thickness", grid.LineThickness);
            var dot = Number("Dot diameter", grid.DotDiameter);
            var major = Color("Major color", grid.MajorColor);
            var minor = Color("Minor color", grid.MinorColor);
            read = () =>
            {
                var next = grid with { Pattern = pattern(), HorizontalSpacing = x(), VerticalSpacing = y(),
                    Opacity = opacity(), LineThickness = stroke(), DotDiameter = dot(), MajorColor = major(), MinorColor = minor() };
                return next.IsValid ? next : throw new FormatException("Check opacity and positive spacing, diameter and thickness.");
            };
        }
        else if (type == typeof(TextFormat))
        {
            var text = original as TextFormat ?? ControlTextServices.Default.DefaultFormat;
            var font = text.Font;
            var family = Field("Family", font.Family);
            var sizeValue = Number("Size", font.Size);
            var weight = Field("Weight (1–1000)", font.Style.Weight.ToString());
            var slant = Choice("Slant", font.Style.Slant);
            var alignment = Choice("Alignment", text.Alignment);
            var spacing = Number("Line spacing", text.LineSpacingMultiplier);
            if (font.Face != null)
            {
                family.IsReadOnly = weight.IsReadOnly = true;
                panel.Children.Add(new TextBlock { Text = "The embedded face fixes family, weight and slant." });
            }
            read = () =>
            {
                if (!int.TryParse(weight.Text, out int w)) { throw new FormatException("Enter an integer weight."); }
                if (font.Face != null && font.Style.Slant != slant()) { throw new FormatException("The embedded face fixes the slant."); }
                var next = font.Face != null ? new FontDescription(font.Face, sizeValue(), font.Variations)
                    : new FontDescription(family.Text!, sizeValue(), new(w, slant(), font.Style.Stretch));
                return new TextFormat(next, [.. text.FallbackFamilies], text.Direction, alignment(), text.Language,
                    spacing(), text.Kerning, text.StandardLigatures, text.Tracking);
            };
        }
        else
        {
            var color = Color("RGBA", original as ColorRgba32?);
            read = () => color() ?? throw new FormatException("Choose a color.");
        }
        panel.Children.Add(feedback);
        panel.Children.Add(DialogButtons(dialog, "Apply", () =>
        {
            try
            {
                if (original is null || changes.Any(test => test()))
                {
                    if (!commit(read())) { feedback.Text = _status.Text; return; }
                }
                dialog.Close();
            }
            catch (Exception e) when (Recoverable(e)) { feedback.Text = e.Message; }
        }));
        await dialog.ShowDialog(this);
    }
}
