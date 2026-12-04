using System.Globalization;
using PD.Controls;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Themes;

namespace PD.Designer.App;

internal static class AppearanceEditors
{
    internal static LayoutElement Inspector<T>(PropertyEditorContext context,
        Func<T?, (LayoutElement Panel, Func<T> Read)> fields, Action<string> report) where T : class
    {
        var result = new StackPanel { Spacing = 4 };
        var body = new StackPanel { Visibility = PD.Core.Visibility.Collapsed, Spacing = 4 };
        var open = new ToggleButton { Content = new TextBlock { Text = "Edit " + context.Row.Descriptor.Name } };
        Styling.SetClasses(open, ["property-category"]);
        T? original = context.Row.Value.EffectiveValue as T;
        var (editor, read) = fields(original);
        body.AddChild(editor);
        var apply = new Button { Content = new TextBlock { Text = "Apply" } };
        apply.AddHandler(ButtonBase.ActivatedEvent, (_, _) =>
        {
            try
            {
                T updated = read();
                if (Equals(original, updated)) { return; }
                if (!context.TryCommit(updated, out var error) && error is not null) { report(error); }
            }
            catch (Exception error) when (error is ArgumentException or FormatException or ArithmeticException)
            {
                report(error.Message);
            }
        });
        body.AddChild(apply);
        open.CheckedChanged += (_, e) => body.Visibility = e.NewValue ? PD.Core.Visibility.Visible : PD.Core.Visibility.Collapsed;
        result.AddChild(open);
        result.AddChild(body);
        return result;
    }

    internal static (LayoutElement Panel, Func<GridAppearance> Read) Grid(GridAppearance? value)
    {
        var current = value ?? new();
        var fields = new Fields();
        var pattern = fields.Choice("Pattern", current.Pattern);
        var xSpacing = fields.Number("Horizontal spacing", current.HorizontalSpacing);
        var ySpacing = fields.Number("Vertical spacing", current.VerticalSpacing);
        var originX = fields.Number("Origin X", current.Origin.X);
        var originY = fields.Number("Origin Y", current.Origin.Y);
        var offsetX = fields.Number("Offset X", current.Offset.X);
        var offsetY = fields.Number("Offset Y", current.Offset.Y);
        var majorX = fields.Integer("Horizontal major interval", current.HorizontalMajorInterval);
        var majorY = fields.Integer("Vertical major interval", current.VerticalMajorInterval);
        var minorX = fields.Integer("Horizontal subdivisions", current.HorizontalSubdivisions);
        var minorY = fields.Integer("Vertical subdivisions", current.VerticalSubdivisions);
        var majorColor = fields.Color("Major color", current.MajorColor);
        var minorColor = fields.Color("Minor color", current.MinorColor);
        var opacity = fields.Number("Opacity", current.Opacity);
        var line = fields.Number("Line thickness", current.LineThickness);
        var dot = fields.Number("Dot diameter", current.DotDiameter);
        var crossWidth = fields.Number("Cross width", current.CrossSize.Width);
        var crossHeight = fields.Number("Cross height", current.CrossSize.Height);
        var emphasis = fields.Number("Major mark scale", current.MajorEmphasis);
        var density = fields.Number("Minimum spacing in physical pixels", current.MinimumSpacingPixels);
        var horizontal = fields.Check("Show horizontal lines", current.ShowHorizontal);
        var vertical = fields.Check("Show vertical lines", current.ShowVertical);
        var minor = fields.Check("Show minor marks", current.ShowMinor);
        var clip = fields.Check("Clip to viewport", current.ClipToViewport);
        return (fields.Panel, () =>
        {
            var grid = new GridAppearance(pattern(), xSpacing(), ySpacing(), new(originX(), originY()), new(offsetX(), offsetY()),
                majorX(), majorY(), minorX(), minorY(), horizontal(), vertical(), minor(), majorColor(), minorColor(), opacity(),
                line(), dot(), new(crossWidth(), crossHeight()), emphasis(), density(), clip());
            return grid.IsValid ? grid : throw new FormatException("Grid sizes and intervals must be positive. Use opacity from zero to one.");
        });
    }

    internal static (LayoutElement Panel, Func<NumericPresentation> Read) Number(NumericPresentation? value)
    {
        var fields = new Fields();
        return (fields.Panel, NumberFields(fields, value ?? new(), ""));
    }

    internal static (LayoutElement Panel, Func<PlotPresentationOptions> Read) Plot(PlotPresentationOptions? value)
    {
        var current = value ?? new();
        var fields = new Fields();
        var horizontalTitle = fields.Text("Horizontal title", current.HorizontalTitle);
        var verticalTitle = fields.Text("Vertical title", current.VerticalTitle);
        var horizontal = NumberFields(fields, current.HorizontalNumbers ?? new(), "Horizontal ");
        var vertical = NumberFields(fields, current.VerticalNumbers ?? new(), "Vertical ");
        var major = fields.Color("Adaptive major grid color", current.MajorGridColor);
        var minor = fields.Color("Adaptive minor grid color", current.MinorGridColor);
        var region = fields.Color("Region color", current.RegionColor);
        var minorGrid = fields.Check("Show minor grid", current.ShowMinorGrid);
        var legend = fields.Check("Show channel legend", current.ShowLegend);
        var headers = fields.Check("Show region headers", current.ShowRegionHeaders);
        var shading = fields.Check("Shade regions", current.ShadeRegions);
        var coordinates = fields.Check("Show evaluation coordinates", current.ShowCoordinates);
        return (fields.Panel, () =>
        {
            var presentation = new PlotPresentationOptions(horizontal(), vertical(), horizontalTitle(), verticalTitle(),
                minorGrid(), legend(), headers(), shading(), coordinates(), major(), minor(), region());
            return presentation.IsValid ? presentation : throw new FormatException("Axis titles can contain up to 128 characters.");
        });
    }

    private static Func<NumericPresentation> NumberFields(Fields fields, NumericPresentation value, string prefix)
    {
        var notation = fields.Choice(prefix + "notation", value.Notation);
        var precision = fields.Integer(prefix + "precision", value.Precision);
        var unit = fields.Text(prefix + "unit suffix", value.Unit);
        return () =>
        {
            var format = new NumericPresentation(notation(), precision(), unit());
            return format.IsValid ? format : throw new FormatException("Enter precision up to 17 and a unit suffix of at most 64 characters.");
        };
    }

    private sealed class Fields
    {
        internal StackPanel Panel { get; } = new() { Spacing = 4 };

        private T Field<T>(string label, T control) where T : Control
        {
            control.AccessibleName = label;
            Panel.AddChild(new TextBlock { Text = label, Wrap = PD.Rendering.Text.TextWrap.WordOrGrapheme });
            Panel.AddChild(control);
            return control;
        }

        internal Func<string> Text(string label, string initial)
        {
            var input = Field(label, new TextBox { Text = initial });
            return () => input.Text;
        }

        internal Func<double> Number(string label, double value)
        {
            var read = Text(label, value.ToString("R", CultureInfo.InvariantCulture));
            return () => double.TryParse(read(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number)
                ? number : throw new FormatException($"Enter a finite number for {label}.");
        }

        internal Func<int> Integer(string label, int value)
        {
            var read = Text(label, value.ToString(CultureInfo.InvariantCulture));
            return () => int.TryParse(read(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
                ? number : throw new FormatException($"Enter a whole number for {label}.");
        }

        internal Func<ColorRgba32?> Color(string label, ColorRgba32? color)
        {
            var read = Text(label + " (#RRGGBBAA or blank)", color is { } value ? PropertyValueText.Format(value) : "");
            return () => string.IsNullOrWhiteSpace(read()) ? null :
                PropertyValueText.TryParse(typeof(ColorRgba32), read(), out var parsed) ? (ColorRgba32?)parsed :
                throw new FormatException($"Enter a hexadecimal color for {label}.");
        }

        internal Func<T> Choice<T>(string label, T value) where T : struct, Enum
        {
            T[] values = Enum.GetValues<T>();
            var input = Field(label, new ComboBox { Items = [.. values.Select(choice => new SelectionItem(choice.ToString()))],
                SelectedIndex = Array.IndexOf(values, value) });
            return () => input.SelectedIndex >= 0 ? values[input.SelectedIndex] : value;
        }

        internal Func<bool> Check(string label, bool value)
        {
            var input = new CheckBox { IsChecked = value, Content = new TextBlock { Text = label }, AccessibleName = label };
            Panel.AddChild(input);
            return () => input.IsChecked;
        }
    }
}
