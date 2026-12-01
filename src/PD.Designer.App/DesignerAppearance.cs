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

namespace PD.Designer.App;

internal sealed class DesignerAppearance
{
    internal static readonly ColorRgba32 Background = new(243, 244, 246);
    internal static readonly SolidBrush Chosen = new(new(217, 228, 242));
    internal static readonly SolidBrush Paper = new(new(252, 252, 253));
    private static readonly SolidBrush Surface = new(Background);
    private static readonly SolidBrush Ink = new(new(36, 42, 51));
    private static readonly SolidBrush Rule = new(new(166, 173, 185));
    private static readonly SolidBrush Accent = new(new(32, 103, 177));
    private readonly AssetServices _assets = SkiaAssetServices.Create();

    internal DesignerAppearance()
    {
        FontFace regular = Font("NotoSans-Regular");
        FontFace bold = Font("NotoSans-Bold");
        Text = new(_assets.Text, _assets.CreateFontCollection([regular, bold]), new(new(regular, 13)));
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
            Style<ProgressBar>(Set(Control.BackgroundProperty, Surface), Set(Control.BorderBrushProperty, Rule),
                Set(Control.BorderThicknessProperty, 1d)),
            Style<ScrollBar>(Set(ScrollBar.TrackBrushProperty, Surface), Set(ScrollBar.ThumbBrushProperty, Rule)),
            Style<TreeView>(Set(Control.BackgroundProperty, Paper)),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Hovered), Set(Control.BackgroundProperty, Chosen)),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Checked), Set(Control.BackgroundProperty, Chosen)),
            new Style(new(typeof(Control), requiredStates: StyleStates.Disabled),
                Set(Control.ForegroundProperty, new SolidBrush(new(112, 118, 127))))));
    }

    internal ControlTextServices Text { get; }
    internal TextFormat Heading { get; }
    internal ControlTheme Theme { get; }

    internal ImmutableDictionary<string, DesignValue> CreateResources()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAADAAAAAaCAIAAAB+V0iAAAAAXklEQVR4nGPQCCrCimzru7Ciq0tCsaJnDy9hRaSazzDqoFEHUeqggbIYl/mjDhp1EMUOGiiLcZk/6qBRB1HsoIGyGJf5ow4adRDFDhooi3GZP+qgUQdR7KCBshiX+QDTAdz6ey0haQAAAABJRU5ErkJggg==";
        return ImmutableDictionary<string, DesignValue>.Empty
            .Add("accent", new DesignLiteral<DrawingBrush>(Accent))
            .Add("sample-vector", new DesignLiteral<VectorAsset>(RectangleIcon("Layout").Source))
            .Add("sample-image", new DesignLiteral<RasterImage>(_assets.Images.Decode(Convert.FromBase64String(png))));
    }

    internal static VectorControlIcon RectangleIcon(string category)
    {
        var border = new VectorPaint(category switch
        {
            "Layout" => Accent,
            "Input" => new SolidBrush(new(44, 111, 88)),
            "Display" => new SolidBrush(new(99, 86, 144)),
            _ => Ink
        });
        return new(new(new(0, 0, 16, 16), new([
            new VectorShape(new VectorGeometry.Rectangle(new(2, 3, 12, 10)), stroke: border, strokeStyle: new(1)),
            new VectorShape(new VectorGeometry.Line(new(new(4, 6), new(12, 6))), stroke: border, strokeStyle: new(1))
        ])));
    }

    private FontFace Font(string name)
    {
        using Stream stream = typeof(DesignerAppearance).Assembly.GetManifestResourceStream($"ProjectPD.Fonts.{name}.ttf")!;
        return _assets.Fonts.Load(stream);
    }

    private static Style Style<T>(params StyleSetter[] setters) where T : Visual => new(new(typeof(T)), setters);
    private static StyleSetter Set<T>(Property<T> property, T value) => StyleSetter.Value(property, value);
}
