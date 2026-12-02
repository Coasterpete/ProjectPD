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
        var ink = new SolidBrush(new(231, 234, 240));
        var face = new SolidBrush(new(45, 49, 57));
        var muted = new SolidBrush(new(154, 164, 177));
        var border = new SolidBrush(new(110, 119, 133));
        var selected = new SolidBrush(new(56, 82, 116));
        var accent = new SolidBrush(new(140, 192, 252));
        DarkTheme = new(_form.Theme.Resources, new StyleSheet([.. _form.Theme.Styles.Styles,
            Paint<Control>(Set(Control.ForegroundProperty, ink), Set(Control.IndicatorBrushProperty, accent)),
            Paint<TabControl>(Set(Control.BackgroundProperty, face)),
            Paint<ButtonBase>(Set(Control.BackgroundProperty, face), Set(Control.BorderBrushProperty, border),
                Set(Control.FocusBrushProperty, accent)),
            Paint<TextBox>(Set(Control.BackgroundProperty, face), Set(Control.BorderBrushProperty, border),
                Set(TextBox.CaretBrushProperty, accent), Set(TextBox.SelectionBrushProperty, selected)),
            Paint<ComboBox>(Set(Control.BackgroundProperty, face), Set(Control.BorderBrushProperty, border)),
            Paint<TreeView>(Set(Control.BackgroundProperty, face)),
            Paint<ScrollBar>(Set(ScrollBar.TrackBrushProperty, face), Set(ScrollBar.ThumbBrushProperty, border)),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Hovered),
                Set(Control.BackgroundProperty, selected)),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Checked),
                Set(Control.BackgroundProperty, selected)),
            new Style(new(typeof(Control), requiredStates: StyleStates.Disabled), Set(Control.ForegroundProperty, muted))]));
    }

    internal ControlTextServices Text => _form.Text;
    internal TextFormat Heading => _form.Heading;
    internal ControlTheme Theme => _form.Theme;
    internal ControlTheme DarkTheme { get; }

    private static Style Paint<T>(params StyleSetter[] setters) where T : Visual => new(new(typeof(T)), setters);
    private static StyleSetter Set<T>(Property<T> property, T value) => StyleSetter.Value(property, value);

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
