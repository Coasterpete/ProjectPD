using PD.Controls;
using PD.Core;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace ProjectPD.ApplicationSupport;

internal sealed class FormAppearance
{
    internal static readonly ColorRgba32 Background = new(243, 244, 246);
    internal static readonly SolidBrush Chosen = new(new(217, 228, 242));
    internal static readonly SolidBrush Paper = new(new(252, 252, 253));
    internal static readonly SolidBrush Accent = new(new(32, 103, 177));
    private static readonly SolidBrush Surface = new(Background);
    internal static readonly SolidBrush Ink = new(new(36, 42, 51));
    private static readonly SolidBrush Rule = new(new(166, 173, 185));

    internal FormAppearance(AssetServices assets)
    {
        FontFace regular = LoadFont(assets, "NotoSans-Regular");
        FontFace bold = LoadFont(assets, "NotoSans-Bold");
        Text = new(assets.Text, assets.CreateFontCollection([regular, bold]), new(new(regular, 13)));
        Heading = new(new(bold, 12));
        Theme = new(ResourceDictionary.Empty, new StyleSheet(
            Style<Control>(Set(Control.ForegroundProperty, Ink), Set(Control.IndicatorBrushProperty, Accent)),
            Style<TabControl>(Set(Control.BackgroundProperty, Surface)),
            Style<ButtonBase>(Set(Control.BackgroundProperty, Paper), Set(Control.BorderBrushProperty, Rule),
                Set(Control.BorderThicknessProperty, 1d), Set(Control.FocusBrushProperty, Accent),
                Set(Control.FocusThicknessProperty, 1d), Set(LayoutElement.PaddingProperty, new Thickness(2, 1, 2, 1))),
            Style<TextBox>(Set(Control.BackgroundProperty, Paper), Set(Control.BorderBrushProperty, Rule),
                Set(Control.BorderThicknessProperty, 1d), Set(TextBox.CaretBrushProperty, Accent),
                Set(LayoutElement.PaddingProperty, new Thickness(4, 0, 4, 0))),
            Style<ComboBox>(Set(Control.BackgroundProperty, Paper), Set(Control.BorderBrushProperty, Rule),
                Set(Control.BorderThicknessProperty, 1d)),
            Style<Slider>(Set(Slider.TrackBrushProperty, Rule), Set(Slider.ThumbBrushProperty, Accent)),
            Style<ProgressBar>(Set(Control.BackgroundProperty, Surface), Set(Control.BorderThicknessProperty, 1d)),
            Style<ScrollBar>(Set(ScrollBar.TrackBrushProperty, Surface), Set(ScrollBar.ThumbBrushProperty, Accent)),
            Style<TreeView>(Set(Control.BackgroundProperty, Paper)),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Hovered), Set(Control.BackgroundProperty, Chosen)),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Checked), Set(Control.BackgroundProperty, Chosen)),
            new Style(new(typeof(Control), requiredStates: StyleStates.Disabled),
                Set(Control.ForegroundProperty, new SolidBrush(new(112, 118, 127))))));
    }

    internal ControlTextServices Text { get; }
    internal TextFormat Heading { get; }
    internal ControlTheme Theme { get; }

    private static FontFace LoadFont(AssetServices assets, string name)
    {
        using Stream stream = typeof(FormAppearance).Assembly.GetManifestResourceStream($"ProjectPD.Fonts.{name}.ttf") ??
            throw new FileNotFoundException($"The bundled font {name} was not found.");
        return assets.Fonts.Load(stream);
    }

    private static Style Style<T>(params StyleSetter[] setters) where T : Visual => new(new(typeof(T)), setters);
    private static StyleSetter Set<T>(Property<T> property, T value) => StyleSetter.Value(property, value);
}
