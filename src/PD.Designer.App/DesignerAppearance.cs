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

    internal DesignerAppearance()
    {
        _form = new(Assets);
        LightTheme = Shell(_form.Theme);
        DarkTheme = Shell(ReferenceControlThemes.Create(dark: true, heading: _form.Heading));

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
    internal TextFormat Heading => _form.Heading;
    internal ControlTheme Theme => _form.Theme;
    internal ControlTheme LightTheme { get; }
    internal ControlTheme DarkTheme { get; }


    internal ImmutableDictionary<string, DesignValue> CreateResources()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAADAAAAAaCAIAAAB+V0iAAAAAXklEQVR4nGPQCCrCimzru7Ciq0tCsaJnDy9hRaSazzDqoFEHUeqggbIYl/mjDhp1EMUOGiiLcZk/6qBRB1HsoIGyGJf5ow4adRDFDhooi3GZP+qgUQdR7KCBshiX+QDTAdz6ey0haQAAAABJRU5ErkJggg==";
        return ImmutableDictionary<string, DesignValue>.Empty
            .Add("accent", new DesignLiteral<DrawingBrush>(Accent))
            .Add("sample-vector", new DesignLiteral<VectorAsset>(RectangleIcon("Layout").Source))
            .Add("sample-image", new DesignLiteral<RasterImage>(Assets.Images.DecodeForAuthoring(Convert.FromBase64String(png))));
    }

    internal static VectorControlIcon RectangleIcon(string category)
    {
        var border = new VectorPaint(category switch
        {
            "Layout" => Accent,
            "Input" => new SolidBrush(new(44, 111, 88)),
            "Display" => new SolidBrush(new(99, 86, 144)),
            _ => FormAppearance.Ink
        });
        return new(new(new(0, 0, 16, 16), new([
            new VectorShape(new VectorGeometry.Rectangle(new(2, 3, 12, 10)), stroke: border, strokeStyle: new(1)),
            new VectorShape(new VectorGeometry.Line(new(new(4, 6), new(12, 6))), stroke: border, strokeStyle: new(1))
        ])));
    }
}
