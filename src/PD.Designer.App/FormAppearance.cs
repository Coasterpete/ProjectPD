using PD.Controls;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace ProjectPD.ApplicationSupport;

internal sealed class FormAppearance
{
    internal static readonly ColorRgba32 Background = new(237, 240, 245);
    internal static readonly SolidBrush Chosen = new(new(217, 228, 242));
    internal static readonly SolidBrush Paper = new(new(252, 252, 253));
    internal static readonly SolidBrush Accent = new(new(32, 103, 177));
    internal static readonly SolidBrush Ink = new(new(36, 42, 51));

    internal FormAppearance(AssetServices assets, bool dark = false)
    {
        FontFace regular = LoadFont(assets, "NotoSans-Regular");
        FontFace bold = LoadFont(assets, "NotoSans-Bold");
        Text = new(assets.Text, assets.CreateFontCollection([regular, bold], includeSystemFonts: true,
            automaticSystemFallback: false), new(new(regular, 13)));
        Heading = new(new(bold, 15));
        Theme = ReferenceControlThemes.Create(dark, heading: Heading);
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

}
