using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;
using ProjectPD.ApplicationSupport;

namespace PD.Designer.App;

internal sealed class DesignerAppearance
{
    internal static readonly ColorRgba32 Background = FormAppearance.Background;
    internal static readonly SolidBrush Chosen = FormAppearance.Chosen;
    internal static readonly SolidBrush Paper = FormAppearance.Paper;
    private static readonly SolidBrush Accent = FormAppearance.Accent;
    private readonly FormAppearance _form;
    internal AssetServices Assets { get; } = SkiaAssetServices.Create();
    internal ImmutableArray<FontFace> ShellFonts { get; }
    internal ControlTextServices ShellText { get; }
    internal TextFormat Heading { get; }

    internal DesignerAppearance()
    {
        _form = new(Assets);
        var regular = LoadShellFont("Regular");
        var bold = LoadShellFont("Bold");
        ShellFonts = [regular, bold, LoadShellFont("Light"), LoadShellFont("Medium"), LoadShellFont("SemiBold"),
            _form.Text.DefaultFormat.Font.Face!, _form.Heading.Font.Face!];
        ShellText = new(Assets.Text, Assets.CreateFontCollection(ShellFonts.AsSpan(), includeSystemFonts: true,
            automaticSystemFallback: false), ShellFormat(new(regular, 13)));
        Heading = ShellFormat(new(bold, 15));
        LightTheme = Shell(ReferenceControlThemes.Create(dark: false, heading: Heading));
        DarkTheme = Shell(ReferenceControlThemes.Create(dark: true, heading: Heading, customize: resources => resources
            .With(ReferenceControlThemes.Window, Ink(0x191C22)).With(ReferenceControlThemes.Panel, Ink(0x23272F))
            .With(ReferenceControlThemes.Field, Ink(0x1B1F26)).With(ReferenceControlThemes.Raised, Ink(0x2B303A))
            .With(ReferenceControlThemes.Divider, Ink(0x363D49)).With(ReferenceControlThemes.Outline, Ink(0x596476))
            .With(ReferenceControlThemes.Accent, Ink(0x78ADFF)).With(ReferenceControlThemes.Selection, Ink(0x294672))
            .With(ReferenceControlThemes.Hover, Ink(0x333C4C)).With(ReferenceControlThemes.Pressed, Ink(0x273750))));
        ContrastTheme = Shell(ReferenceControlThemes.Create(dark: true, heading: Heading, customize: resources => resources
            .With(ReferenceControlThemes.Window, Ink(0x000000)).With(ReferenceControlThemes.Panel, Ink(0x111111))
            .With(ReferenceControlThemes.Field, Ink(0x000000)).With(ReferenceControlThemes.Raised, Ink(0x171717))
            .With(ReferenceControlThemes.Text, Ink(0xFFFFFF)).With(ReferenceControlThemes.MutedText, Ink(0xFFFFFF))
            .With(ReferenceControlThemes.Divider, Ink(0xFFFFFF)).With(ReferenceControlThemes.Outline, Ink(0xFFFFFF))
            .With(ReferenceControlThemes.Accent, Ink(0xFFE359)).With(ReferenceControlThemes.Selection, Ink(0x21488D))
            .With(ReferenceControlThemes.Hover, Ink(0x345684)).With(ReferenceControlThemes.Pressed, Ink(0x244A78))));

        static ControlTheme Shell(ControlTheme reference) => new(reference.Resources, new StyleSheet([
            .. reference.Styles.Styles,
            new Style(new(typeof(Button), "toolbox-item"),
                StyleSetter.Value(Control.BackgroundProperty, null),
                StyleSetter.Value(Control.BorderThicknessProperty, 0d),
                StyleSetter.Value(LayoutElement.PaddingProperty, new Thickness(5, 3, 5, 3))),
            new Style(new(typeof(Button), "toolbox-item", StyleStates.Hovered),
                StyleSetter.FromResource(Control.BackgroundProperty, ReferenceControlThemes.Hover)),
            new Style(new(typeof(Button), "tool-selected"),
                StyleSetter.FromResource(Control.BackgroundProperty, ReferenceControlThemes.Selection))]));
    }

    internal ControlTextServices Text => _form.Text;
    internal ControlTheme Theme => _form.Theme;
    internal ControlTheme LightTheme { get; }
    internal ControlTheme DarkTheme { get; }
    internal ControlTheme ContrastTheme { get; }

    internal static TextFormat ShellFormat(FontDescription font, TextDirection direction = TextDirection.Auto,
        TextAlignment alignment = TextAlignment.Start) => new(font, ["Noto Sans"], direction, alignment);

    private FontFace LoadShellFont(string weight)
    {
        string name = $"ProjectPD.Fonts.OverpassMono-{weight}.ttf";
        using Stream stream = typeof(DesignerAppearance).Assembly.GetManifestResourceStream(name) ??
            throw new FileNotFoundException($"The bundled font {name} was not found.");
        return Assets.Fonts.Load(stream);
    }

    internal static SolidBrush Ink(uint rgb) => new(new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));


    internal ImmutableDictionary<string, DesignValue> CreateResources()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAADAAAAAaCAIAAAB+V0iAAAAAXklEQVR4nGPQCCrCimzru7Ciq0tCsaJnDy9hRaSazzDqoFEHUeqggbIYl/mjDhp1EMUOGiiLcZk/6qBRB1HsoIGyGJf5ow4adRDFDhooi3GZP+qgUQdR7KCBshiX+QDTAdz6ey0haQAAAABJRU5ErkJggg==";
        return ImmutableDictionary<string, DesignValue>.Empty
            .Add("accent", new DesignLiteral<DrawingBrush>(Accent))
            .Add("sample-vector", new DesignLiteral<VectorAsset>(RectangleIcon("Layout").Source))
            .Add("sample-image", new DesignLiteral<RasterImage>(Assets.Images.DecodeForAuthoring(Convert.FromBase64String(png))));
    }

    internal static VectorControlIcon RectangleIcon(string category, DrawingBrush? color = null)
    {
        var border = new VectorPaint(color ?? (category switch
        {
            "Layout" => Accent,
            "Input" => new SolidBrush(new(44, 111, 88)),
            "Display" => new SolidBrush(new(99, 86, 144)),
            _ => FormAppearance.Ink
        }));
        return new(new(new(0, 0, 16, 16), new([
            new VectorShape(new VectorGeometry.Rectangle(new(2, 3, 12, 10)), stroke: border, strokeStyle: new(1)),
            new VectorShape(new VectorGeometry.Line(new(new(4, 6), new(12, 6))), stroke: border, strokeStyle: new(1))
        ])));
    }
}
