using PD.Core;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Controls;

/// <summary>Replaceable desktop reference themes for ProjectPD controls.</summary>
public static class ReferenceControlThemes
{
    public static readonly ResourceKey<DrawingBrush?> Window = new(nameof(Window));
    public static readonly ResourceKey<DrawingBrush?> Panel = new(nameof(Panel));
    public static readonly ResourceKey<DrawingBrush?> Field = new(nameof(Field));
    public static readonly ResourceKey<DrawingBrush?> Raised = new(nameof(Raised));
    public static readonly ResourceKey<DrawingBrush?> Text = new(nameof(Text));
    public static readonly ResourceKey<DrawingBrush?> MutedText = new(nameof(MutedText));
    public static readonly ResourceKey<DrawingBrush?> DisabledText = new(nameof(DisabledText));
    public static readonly ResourceKey<DrawingBrush?> Outline = new(nameof(Outline));
    public static readonly ResourceKey<DrawingBrush?> Divider = new(nameof(Divider));
    public static readonly ResourceKey<DrawingBrush?> Accent = new(nameof(Accent));
    public static readonly ResourceKey<DrawingBrush?> Selection = new(nameof(Selection));
    public static readonly ResourceKey<DrawingBrush?> Hover = new(nameof(Hover));
    public static readonly ResourceKey<DrawingBrush?> Pressed = new(nameof(Pressed));
    public static readonly ResourceKey<DrawingBrush?> Danger = new(nameof(Danger));
    public static readonly ResourceKey<DrawingBrush?> OnDanger = new(nameof(OnDanger));
    public static readonly ResourceKey<Thickness> FieldPadding = new(nameof(FieldPadding));
    public static readonly ResourceKey<Thickness> ButtonPadding = new(nameof(ButtonPadding));
    public static readonly ResourceKey<Thickness> PanelPadding = new(nameof(PanelPadding));
    public static readonly ResourceKey<double> Radius = new(nameof(Radius));
    public static readonly ResourceKey<double> RowHeight = new(nameof(RowHeight));
    public static readonly ResourceKey<double> ShadowDepth = new(nameof(ShadowDepth));
    public static readonly ResourceKey<TextFormat?> Heading = new(nameof(Heading));

    public static ControlTheme Light => Defaults.Light;
    public static ControlTheme Dark => Defaults.Dark;

    public static ControlTheme Create(bool dark, Func<ResourceDictionary, ResourceDictionary>? customize = null,
        TextFormat? heading = null)
    {
        var resources = ResourceDictionary.Empty
            .With(Window, Brush(0xEDF0F5, 0x161C25)).With(Panel, Brush(0xF9FAFC, 0x1F2835))
            .With(Field, Brush(0xFFFFFF, 0x141B25)).With(Raised, Brush(0xFFFFFF, 0x2A3545))
            .With(Text, Brush(0x233146, 0xE6EDF6)).With(MutedText, Brush(0x53647C, 0xB4C2D5))
            .With(DisabledText, Brush(0x596579, 0xA0ADBF)).With(Outline, Brush(0x8291A6, 0x657992))
            .With(Divider, Brush(0xC5CEDB, 0x425268)).With(Accent, Brush(0x205FC2, 0x82B6FF))
            .With(Selection, Brush(0xDCEAFF, 0x304F78)).With(Hover, Brush(0xE7EDF7, 0x374860))
            .With(Pressed, Brush(0xCBDDF9, 0x294263)).With(Danger, Brush(0xB4233A, 0xBC2E46))
            .With(OnDanger, new SolidBrush(new(255, 255, 255)))
            .With(FieldPadding, new Thickness(8, 1, 8, 1)).With(ButtonPadding, new Thickness(10, 4, 10, 4))
            .With(PanelPadding, new Thickness(8)).With(Radius, 5).With(RowHeight, 27)
            .With(ShadowDepth, 4).With(Heading, heading);

        var plot = new PlotPresentationOptions(MajorGridColor: dark ? new(111, 138, 179, 96) : new(112, 132, 158, 107),
            MinorGridColor: dark ? new(104, 130, 169, 49) : new(120, 137, 159, 49),
            RegionColor: dark ? new(93, 125, 177, 30) : new(85, 124, 177, 20));
        var styles = new StyleSheet(
            Rule<ControlRoot>(Bg(Window), Ink(Text)),
            Rule<Control>(Use(Control.IndicatorBrushProperty, Accent), Use(Control.FocusBrushProperty, Accent)),
            Rule<Control>("heading", Use(Control.TextFormatProperty, Heading)),
            Rule<Control>("secondary", Ink(MutedText)),
            Rule<ButtonBase>(Bg(Raised), Border(Divider), BorderWidth(), FocusWidth(), RadiusSetter(), Use(LayoutElement.PaddingProperty, ButtonPadding)),
            Rule<ButtonBase>("compact", Set(LayoutElement.PaddingProperty, new Thickness(4, 3, 4, 3))),
            Rule<ButtonBase>("icon-button", Set(Control.BackgroundProperty, null), Set(Control.BorderThicknessProperty, 0d),
                Set(LayoutElement.PaddingProperty, new Thickness(4, 3, 4, 3))),
            Rule<ToggleButton>("toolbar-toggle", Set(ToggleButton.MarkProperty, ToggleMark.None), Set(Control.BackgroundProperty, null),
                Set(Control.BorderThicknessProperty, 0d), Set(LayoutElement.PaddingProperty, new Thickness(5, 2, 5, 2))),
            Rule<ToggleButton>("property-category", Set(ToggleButton.MarkProperty, ToggleMark.Disclosure), Bg(Window),
                Set(Control.BorderThicknessProperty, 0d), Set(LayoutElement.PaddingProperty, new Thickness(5, 2, 5, 2))),
            Rule<ButtonBase>("caption", Set(Control.BackgroundProperty, null), Set(Control.BorderBrushProperty, null),
                Set(LayoutElement.PaddingProperty, new Thickness(5, 2, 5, 2))),
            Rule<ButtonBase>("tab", Bg(Window), Set(Control.BorderThicknessProperty, 0d), Set(Control.CornerRadiusProperty, 4d),
                Set(LayoutElement.PaddingProperty, new Thickness(5, 4, 5, 4))),
            Rule<CheckBox>(Set(Control.BackgroundProperty, null), Border(Outline), Set(Control.BorderThicknessProperty, 0d),
                Set(LayoutElement.PaddingProperty, new Thickness(4, 2, 4, 2))),
            Rule<RadioButton>(Set(Control.BackgroundProperty, null), Border(Outline), Set(Control.BorderThicknessProperty, 0d),
                Set(LayoutElement.PaddingProperty, new Thickness(4, 2, 4, 2))),
            Rule<TextBox>(Bg(Field), Border(Divider), BorderWidth(), FocusWidth(), RadiusSetter(), Use(LayoutElement.PaddingProperty, FieldPadding),
                Use(TextBox.CaretBrushProperty, Accent), Use(TextBox.SelectionBrushProperty, Selection)),
            Rule<NumericUpDown>(Set(NumericUpDown.PresentationProperty, new NumericPresentation()),
                Set(LayoutElement.PaddingProperty, new Thickness(1))),
            Rule<ComboBox>(Bg(Field), Border(Divider), BorderWidth(), RadiusSetter(), Use(LayoutElement.PaddingProperty, FieldPadding),
                Use(ItemsControl.ItemHeightProperty, RowHeight)),
            Rule<ListBox>(Bg(Field), Border(Divider), BorderWidth(), RadiusSetter(), Set(LayoutElement.PaddingProperty, new Thickness(4)),
                Use(ItemsControl.ItemHeightProperty, RowHeight)),
            Rule<ItemsControl>(FocusWidth(), Use(ItemsControl.SelectionBrushProperty, Selection), Use(ItemsControl.ActiveItemBrushProperty, Hover)),
            Rule<TreeView>(Bg(Panel), FocusWidth(), Set(LayoutElement.PaddingProperty, new Thickness(5)), Use(TreeView.ItemHeightProperty, RowHeight)),
            Rule<Slider>(Use(Slider.TrackBrushProperty, Outline), Use(Slider.ThumbBrushProperty, Accent),
                Set(Slider.TrackThicknessProperty, 4d), Set(Slider.ThumbLengthProperty, 15d), Set(Control.CornerRadiusProperty, 7d), FocusWidth()),
            Rule<ProgressBar>(Bg(Divider), Set(Control.CornerRadiusProperty, 4d)),
            Rule<ScrollBar>(Use(ScrollBar.ThumbBrushProperty, Outline), Set(Control.CornerRadiusProperty, 5d)),
            Rule<ScrollViewer>(Set(ScrollViewer.ScrollBarThicknessProperty, 12d)),
            Rule<Separator>(Ink(Divider)), Rule<GridSplitter>(Bg(Window), Ink(Outline), FocusWidth(), Use(Control.IndicatorBrushProperty, Outline)),
            Rule<SplitView>(Bg(Window), Set(SplitView.SplitterThicknessProperty, 7d)),
            Rule<WorkspaceHost>(Bg(Window), Set(LayoutElement.PaddingProperty, new Thickness(5))),
            Rule<TabControl>(Bg(Panel), Border(Divider), BorderWidth(), RadiusSetter(), Set(LayoutElement.PaddingProperty, new Thickness(3))),
            Rule<WindowTitleBar>(Bg(Panel), Ink(Text), Set(LayoutElement.PaddingProperty, new Thickness(9, 2, 9, 2))),
            Rule<MenuBar>(Bg(Window), Set(LayoutElement.PaddingProperty, new Thickness(5, 2, 5, 2))),
            Rule<MenuItem>(Set(Control.BackgroundProperty, null), Set(Control.BorderBrushProperty, null),
                Set(LayoutElement.PaddingProperty, new Thickness(8, 4, 8, 4))),
            Rule<ToolBar>(Bg(Panel), Set(ToolBar.ItemSpacingProperty, 5d),
                Set(LayoutElement.PaddingProperty, new Thickness(6, 3, 6, 3))),
            Rule<StatusBar>(Bg(Window), Ink(MutedText), Set(LayoutElement.PaddingProperty, new Thickness(9, 4, 9, 4))),
            Rule<PropertyGrid>(Bg(Panel), Use(LayoutElement.PaddingProperty, PanelPadding),
                Set(PropertyGrid.NumberPresentationProperty, new NumericPresentation()), Set(PropertyGrid.CompactRowsProperty, true)),
            Rule<Control>("popup", Bg(Raised), Border(Outline), BorderWidth(), RadiusSetter(), Use(Control.ShadowDepthProperty, ShadowDepth),
                Set(LayoutElement.PaddingProperty, new Thickness(6, 4, 6, 4))),
            Rule<GraphEditor>(Bg(Field), Border(Divider), BorderWidth(), FocusWidth(), RadiusSetter(), Set(LayoutElement.PaddingProperty, new Thickness(7)),
                Set(GraphEditor.PlotAppearanceProperty, plot)),
            Rule<TimelineEditor>(Bg(Field), Border(Divider), BorderWidth(), FocusWidth(), RadiusSetter(), Set(LayoutElement.PaddingProperty, new Thickness(7)),
                Set(TimelineEditor.PlotAppearanceProperty, plot)),
            Paint<ButtonBase>(StyleStates.Hovered, Bg(Hover)), Paint<ButtonBase>(StyleStates.Pressed, Bg(Pressed)),
            Paint<ButtonBase>(StyleStates.Checked, Bg(Selection)), Paint<ButtonBase>(StyleStates.Selected, Bg(Selection)),
            Paint<CheckBox>(StyleStates.Checked, Set(Control.BackgroundProperty, null)),
            Paint<RadioButton>(StyleStates.Checked, Set(Control.BackgroundProperty, null)),
            Paint<ToggleButton>(StyleStates.Checked, "property-category", Bg(Window)),
            Paint<ToggleButton>(StyleStates.Hovered, "property-category", Bg(Hover)),
            Paint<ComboBox>(StyleStates.Hovered, Use(Control.BorderBrushProperty, Accent)),
            Paint<ComboBox>(StyleStates.Focused, Use(Control.BorderBrushProperty, Accent)),
            Paint<TextBox>(StyleStates.Focused, Use(Control.BorderBrushProperty, Accent)),
            Paint<ScrollBar>(StyleStates.Hovered, Use(ScrollBar.ThumbBrushProperty, Accent)),
            Paint<GridSplitter>(StyleStates.Hovered, Bg(Selection)),
            Paint<ButtonBase>(StyleStates.Hovered, "caption-close", Bg(Danger), Ink(OnDanger)),
            Paint<ButtonBase>(StyleStates.Pressed, "caption-close", Bg(Danger), Ink(OnDanger)),
            Paint<Control>(StyleStates.Disabled, Ink(DisabledText)), Paint<Control>(StyleStates.CommandUnavailable, Ink(DisabledText)));
        return new(customize?.Invoke(resources) ?? resources, styles);

        SolidBrush Brush(uint light, uint darkColor)
        {
            uint color = dark ? darkColor : light;
            return new(new((byte)(color >> 16), (byte)(color >> 8), (byte)color));
        }
    }

    private static StyleSetter Bg(ResourceKey<DrawingBrush?> key) => Use(Control.BackgroundProperty, key);
    private static StyleSetter Ink(ResourceKey<DrawingBrush?> key) => Use(Control.ForegroundProperty, key);
    private static StyleSetter RadiusSetter() => Use(Control.CornerRadiusProperty, Radius);
    private static StyleSetter Border(ResourceKey<DrawingBrush?> key) => Use(Control.BorderBrushProperty, key);
    private static StyleSetter BorderWidth() => Set(Control.BorderThicknessProperty, 1d);
    private static StyleSetter FocusWidth() => Set(Control.FocusThicknessProperty, 1.5);
    private static StyleSetter Set<T>(Property<T> property, T value) => StyleSetter.Value(property, value);
    private static StyleSetter Use<T>(Property<T> property, ResourceKey<T> key) => StyleSetter.FromResource(property, key);
    private static Style Rule<T>(params StyleSetter[] values) where T : Visual => new(new(typeof(T)), values);
    private static Style Rule<T>(string styleClass, params StyleSetter[] values) where T : Visual => new(new(typeof(T), styleClass), values);
    private static Style Paint<T>(StyleStates state, params StyleSetter[] values) where T : Visual => new(new(typeof(T), requiredStates: state), values);
    private static Style Paint<T>(StyleStates state, string styleClass, params StyleSetter[] values) where T : Visual => new(new(typeof(T), styleClass, state), values);

    private static class Defaults
    {
        internal static readonly ControlTheme Light = Create(dark: false);
        internal static readonly ControlTheme Dark = Create(dark: true);
    }
}
