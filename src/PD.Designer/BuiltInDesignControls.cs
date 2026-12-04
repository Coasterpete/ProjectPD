using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;

namespace PD.Designer;

internal static class BuiltInDesignControls
{
    internal const string Left = "layout.canvas.left";
    internal const string Top = "layout.canvas.top";
    internal const string Row = "layout.grid.row";
    internal const string Column = "layout.grid.column";
    internal const string RowSpan = "layout.grid.row-span";
    internal const string ColumnSpan = "layout.grid.column-span";
    internal const string Dock = "layout.dock.side";
    internal const string Width = "width";
    internal const string Height = "height";
    internal const string TabHeader = "header";
    internal const string TabHeaderTemplate = "header-template";

    internal static readonly ImmutableArray<DesignPropertyDescriptor> Attached =
    [
        new(Left, "Canvas left", Canvas.LeftProperty), new(Top, "Canvas top", Canvas.TopProperty),
        new(Row, "Grid row", GridPanel.RowProperty), new(Column, "Grid column", GridPanel.ColumnProperty),
        new(RowSpan, "Row span", GridPanel.RowSpanProperty), new(ColumnSpan, "Column span", GridPanel.ColumnSpanProperty),
        new(Dock, "Dock side", DockPanel.DockProperty),
        new("chrome.hit-role", "Native chrome hit role", WindowChrome.HitRoleProperty),
        new("tool-tip.text", "Tooltip", ToolTipService.TextProperty),
        new("tool-tip.delay", "Tooltip delay", ToolTipService.DelayProperty)
    ];

    private static readonly PropertyDefinition[] LayoutProperties =
    [
        LayoutElement.WidthProperty, LayoutElement.HeightProperty, LayoutElement.MinWidthProperty,
        LayoutElement.MinHeightProperty, LayoutElement.MaxWidthProperty, LayoutElement.MaxHeightProperty,
        LayoutElement.MarginProperty, LayoutElement.PaddingProperty, LayoutElement.HorizontalAlignmentProperty,
        LayoutElement.VerticalAlignmentProperty, Visual.VisibilityProperty, Visual.IsEnabledProperty,
        Visual.CursorProperty, Visual.TabIndexProperty, Visual.IsTabStopProperty, Visual.FocusableProperty,
        Visual.LocalTransformProperty, Visual.ZIndexProperty, Visual.ClipToBoundsProperty
    ];

    private static readonly PropertyDefinition[] Appearance =
    [
        Control.BackgroundProperty, Control.ForegroundProperty, Control.BorderBrushProperty,
        Control.BorderThicknessProperty, Control.CornerRadiusProperty, Control.ShadowDepthProperty, Control.TextFormatProperty, Control.AccessibleNameProperty,
        Control.TemplateProperty, Control.FocusBrushProperty, Control.FocusThicknessProperty
    ];

    private static readonly PropertyDefinition[] Range =
    [
        RangeControl.MinimumProperty, RangeControl.MaximumProperty, RangeControl.ValueProperty,
        RangeControl.StepProperty, RangeControl.LargeStepProperty, RangeControl.SnapToStepProperty,
        RangeControl.IsReadOnlyProperty
    ];

    private static readonly PropertyDefinition[] List =
    [
        ItemsControl.ItemsProperty, ItemsControl.SelectedIndexProperty,
        ItemsControl.ItemHeightProperty, ItemsControl.ItemSpacingProperty
    ];

    internal static ImmutableArray<DesignControlDescriptor> Descriptors() =>
    [
        Make<Button>("button", "Button", "Input", new(112, 34), [], [Content()], [new("activated", "Activated")], Label("Button")),
        Make<ToggleButton>("toggle-button", "ToggleButton", "Input", new(112, 34), [ToggleButton.IsCheckedProperty],
            [Content()], [new("activated", "Activated"), new("checked-changed", "Checked changed")], Label("Toggle")),
        Make<CheckBox>("check-box", "CheckBox", "Input", new(120, 30), [ToggleButton.IsCheckedProperty],
            [Content()], [new("checked-changed", "Checked changed")], Label("Check box")),
        Make<RadioButton>("radio-button", "RadioButton", "Input", new(120, 30), [],
            [Content()], [new("checked-changed", "Checked changed")], Label("Radio button")),
        Make<TextBox>("text-box", "TextBox", "Input", new(170, 34),
            [TextBox.TextProperty, TextBox.IsMultilineProperty, TextBox.IsReadOnlyProperty, TextBox.MaxLengthProperty],
            events: [new("text-changed", "Text changed")]),
        Make<NumericUpDown>("numeric-up-down", "NumericUpDown", "Input", new(125, 34),
            [.. Range, NumericUpDown.CultureNameProperty, NumericUpDown.DisplayFormatProperty,
                NumericUpDown.IsWheelAdjustmentEnabledProperty, NumericUpDown.FineStepProperty, NumericUpDown.PresentationProperty],
            events: [new("value-changed", "Value changed")]),
        Make<Slider>("slider", "Slider", "Input", new(160, 32),
            [.. Range, Slider.OrientationProperty, Slider.TrackThicknessProperty, Slider.ThumbLengthProperty,
             Slider.TrackBrushProperty, Slider.ThumbBrushProperty],
            events: [new("value-changed", "Value changed")]),
        Make<ScrollBar>("scroll-bar", "ScrollBar", "Input", new(22, 128),
            [.. Range, ScrollBar.OrientationProperty, ScrollBar.ViewportSizeProperty, ScrollBar.MinimumThumbLengthProperty,
             ScrollBar.TrackBrushProperty, ScrollBar.ThumbBrushProperty],
            events: [new("value-changed", "Value changed")]),
        Make<TextBlock>("text-block", "TextBlock", "Display", new(100, 26),
            [TextBlock.TextProperty, TextBlock.WrapProperty], initial: Values(("text", new DesignLiteral<string>("Text block")))),
        Make<ProgressBar>("progress-bar", "ProgressBar", "Display", new(150, 20),
            [.. Range, ProgressBar.OrientationProperty, Control.IndicatorBrushProperty], initial: Values(("value", new DesignLiteral<double>(35)))),
        Make<ImageView>("image-view", "ImageView", "Display", new(128, 86),
            [ImageView.SourceProperty, ImageView.FitProperty, ImageView.FilterProperty]),
        Make<VectorView>("vector-view", "VectorView", "Display", new(128, 86), [VectorView.SourceProperty, VectorView.FitProperty]),
        Make<Separator>("separator", "Separator", "Display", new(130, 8), [Separator.OrientationProperty, Separator.LineThicknessProperty]),
        Make<Border>("border", "Border", "Layout", new(190, 120),
            [Border.BackgroundProperty, Border.BorderBrushProperty, Border.BorderThicknessProperty],
            [Single("content", (parent, child) => ((Border)parent).Child = child)]),
        Make<Canvas>("canvas", "Canvas", "Layout", new(310, 220), [], [Panel(DesignLayoutKind.Canvas)]),
        Make<StackPanel>("stack-panel", "StackPanel", "Layout", new(210, 170),
            [StackPanel.OrientationProperty, StackPanel.SpacingProperty], [Panel(DesignLayoutKind.Stack)]),
        Make<GridPanel>("grid", "GridPanel", "Layout", new(260, 180),
            [GridPanel.RowsProperty, GridPanel.ColumnsProperty], [Panel(DesignLayoutKind.Grid)],
            initial: Values(("rows", Tracks()), ("columns", Tracks()))),
        Make<OverlayPanel>("overlay-panel", "OverlayPanel", "Layout", new(200, 140), [], [Panel(DesignLayoutKind.Overlay)]),
        Make<DockPanel>("dock-panel", "DockPanel", "Layout", new(250, 160),
            [DockPanel.LastChildFillProperty], [Panel(DesignLayoutKind.Dock)]),
        Make<SplitView>("split-view", "SplitView", "Layout", new(260, 175),
            [SplitView.DefinitionProperty, SplitView.SplitterThicknessProperty],
            [Single("first", (parent, child) => ((SplitView)parent).FirstContent = child),
             Single("second", (parent, child) => ((SplitView)parent).SecondContent = child)]),
        Make<ScrollViewer>("scroll-viewer", "ScrollViewer", "Layout", new(220, 150),
            [ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollViewer.VerticalScrollBarVisibilityProperty,
             ScrollViewer.ScrollBarThicknessProperty], [Content()]),
        Make<ListBox>("list-box", "ListBox", "Collections", new(160, 125), List,
            events: [new("selection-changed", "Selection changed")], initial: SampleItems()),
        Make<ComboBox>("combo-box", "ComboBox", "Collections", new(155, 34),
            [.. List, ComboBox.MaxDropDownHeightProperty], events: [new("selection-changed", "Selection changed")],
            initial: SampleItems()),
        Make<TabControl>("tab-control", "TabControl", "Collections", new(240, 165), [], [Tabs()]),
        Make<TreeView>("tree-view", "TreeView", "Collections", new(175, 135),
            [TreeView.ItemHeightProperty, TreeView.IndentationProperty]),
        Make<GraphEditor>("graph-editor", "GraphEditor", "Editors", new(275, 185),
            [GraphEditor.ShowGridProperty, GraphEditor.ShowAxisLabelsProperty,
             GraphEditor.HorizontalUnitProperty, GraphEditor.VerticalUnitProperty, GraphEditor.GridAppearanceProperty,
             GraphEditor.PlotAppearanceProperty]),
        Make<TimelineEditor>("timeline-editor", "TimelineEditor", "Editors", new(280, 180),
            [TimelineEditor.HorizontalUnitProperty, TimelineEditor.VerticalUnitProperty,
             TimelineEditor.ShowGridProperty, TimelineEditor.ShowAxisLabelsProperty, TimelineEditor.GridAppearanceProperty,
             TimelineEditor.PlotAppearanceProperty])
    ];

    internal static bool Applies(string id, DesignLayoutKind layout) => id switch
    {
        Left or Top => layout == DesignLayoutKind.Canvas,
        Row or Column or RowSpan or ColumnSpan => layout == DesignLayoutKind.Grid,
        Dock => layout == DesignLayoutKind.Dock,
        _ => true
    };

    internal static ImmutableArray<DesignControlDescriptor> ApplicationDescriptors()
    {
        ImmutableArray<DesignControlDescriptor> original = Descriptors();
        var descriptors = original.AddRange((ReadOnlySpan<DesignControlDescriptor>)
        [
            Make<MenuBar>("menu-bar", "Menu bar", "Application", new(300, 28), [], [MenuItems()]),
            Make<MenuItem>("menu-item", "Menu item", "Application", new(124, 24),
                [MenuItem.HeaderProperty, MenuItem.IconProperty, MenuItem.KindProperty,
                 MenuItem.IsCheckedProperty, MenuItem.AccessKeyProperty], [MenuItems()],
                [new("activating", "Activating"), new("activated", "Activated")],
                initial: Values(("header", new DesignLiteral<string>("Menu item")))),
            Make<ContextMenu>("context-menu", "Context menu", "Application", new(124, 24), [], [MenuItems()]),
            Make<ToolBar>("tool-bar", "Tool bar", "Application", new(270, 35), [ToolBar.OrientationProperty, ToolBar.ItemSpacingProperty],
                [Strip((owner, children) => ((ToolBar)owner).Items = children)]),
            Make<StatusBar>("status-bar", "Status bar", "Application", new(270, 25), [StatusBar.OrientationProperty],
                [Strip((owner, children) => ((StatusBar)owner).Items = children)]),
            Make<WindowTitleBar>("window-title-bar", "Window title bar", "Application", new(270, 35), [], [Content()]),
            Make<PropertyGrid>("property-grid", "Property grid", "Application", new(230, 165), []),
            Make<WorkspaceHost>("workspace-host", "Workspace host", "Application", new(330, 220), [], [Panes()]),
            Make<GridSplitter>("grid-splitter", "Grid splitter", "Layout", new(12, 90),
                [GridSplitter.AxisProperty, GridSplitter.TrackIndexProperty, GridSplitter.KeyboardStepProperty]),
            Make<GridLayer>("grid-layer", "Grid overlay", "Display", new(240, 165), [GridLayer.GridAppearanceProperty])
        ]);
        return [.. descriptors.Select(descriptor =>
        {
            var properties = descriptor.Properties.AddRange((ReadOnlySpan<DesignPropertyDescriptor>)
            [
                new("opacity", "Opacity", Visual.OpacityProperty),
                new("scale", "Scale", Visual.ScaleProperty),
                new("translation", "Translation", Visual.TranslationProperty),
                new("rotation-radians", "Rotation (radians)", Visual.RotationRadiansProperty)
            ]);
            var slots = descriptor.Slots;
            if (descriptor.RuntimeType != typeof(ContextMenu) && descriptor.RuntimeType != typeof(MenuItem))
            {
                slots = slots.Add(new("context-menu", DesignLayoutKind.Single, 1, [], (owner, children) =>
                {
                    if (!children.IsEmpty) { ContextMenu.SetMenu(owner, (ContextMenu)children[0].Visual); }
                },
                    child => child.TypeId == "pd.context-menu"));
            }
            if (descriptor.RuntimeType == typeof(GraphEditor))
            {
                properties = properties.Add(new("position", "Evaluation position", GraphEditor.PositionProperty));
            }
            return descriptor with { Properties = properties, Slots = slots };
        })];
    }

    private static DesignSlotDescriptor Strip(Action<LayoutElement, ImmutableArray<LayoutElement>> assign) =>
        new("items", DesignLayoutKind.Ordered, null, [], (owner, children) =>
            assign(owner, [.. children.Select(child => child.Visual)]), child =>
                child.TypeId is not ("pd.menu-item" or "pd.context-menu" or "pd.grid-splitter"));

    private static DesignSlotDescriptor MenuItems() =>
        new("items", DesignLayoutKind.Ordered, null, [], (owner, children) =>
        {
            ImmutableArray<MenuItem> items = [.. children.Select(child => (MenuItem)child.Visual)];
            switch (owner)
            {
                case MenuBar bar: bar.Items = items; break;
                case MenuItem item: item.Items = items; break;
                case ContextMenu menu: menu.Items = items; break;
            }
        }, child => child.TypeId == "pd.menu-item");

    private static DesignSlotDescriptor Panes() => new("panes", DesignLayoutKind.Ordered, null,
        [new(TabHeader, "Tab header", typeof(string), "Pane"),
         new(TabHeaderTemplate, "Header appearance", typeof(ControlTemplate), null),
         new("is-closable", "Closable", typeof(bool), false), new("dock-role", "Dock role", typeof(DockRole), DockRole.Document)],
        (_, _) => { }, child => child.TypeId is not ("pd.menu-item" or "pd.context-menu" or "pd.grid-splitter"));

    private static DesignControlDescriptor Make<T>(string id, string name, string category, Size2D size,
        PropertyDefinition[] specific, ImmutableArray<DesignSlotDescriptor> slots = default,
        ImmutableArray<DesignEventDescriptor> events = default, Func<DesignElement>? template = null,
        ImmutableDictionary<string, DesignValue>? initial = null) where T : LayoutElement, new()
    {
        string type = "pd." + id;
        PropertyDefinition[] common = typeof(Control).IsAssignableFrom(typeof(T)) ? [.. LayoutProperties, .. Appearance] : LayoutProperties;
        return new(type, name, category, typeof(T), () => new T(),
            [.. specific.Concat(common).Append(PD.Themes.Styling.ClassesProperty).Select(property =>
                new DesignPropertyDescriptor(PropertyId(property.Name), PropertyLabel(property.Name), property))],
            slots.IsDefault ? [] : slots, EventDescriptors<T>(events), InitialCanvasSize: size,
            CreateInitialTemplate: template is not null || initial is not null
                ? () =>
                {
                    DesignElement element = template?.Invoke() ?? Empty(type);
                    return element with { TypeId = type, Properties = initial ?? element.Properties };
                }
                : null);
    }

    private static ImmutableArray<DesignEventDescriptor> EventDescriptors<T>(ImmutableArray<DesignEventDescriptor> events)
    {
        var result = ImmutableArray.CreateBuilder<DesignEventDescriptor>();
        foreach (var entry in events.IsDefault ? [] : events)
        {
            result.Add(entry with { HandlerEventArgsType = entry.Id switch
            {
                "activated" => typeof(ActivationEventArgs),
                "activating" => typeof(ActivatingEventArgs),
                "checked-changed" => typeof(ValueChangedEventArgs<bool>),
                "value-changed" => typeof(ValueChangedEventArgs<double>),
                "text-changed" => typeof(ValueChangedEventArgs<string>),
                "selection-changed" => typeof(ValueChangedEventArgs<int>),
                _ => throw new InvalidOperationException($"Missing built-in event mapping for {entry.Id}.")
            }});
        }
        if (typeof(T) == typeof(TabControl) || typeof(T) == typeof(TreeView))
        {
            result.Add(new("selection-changed", "Selection changed") { HandlerEventArgsType = typeof(ValueChangedEventArgs<string>) });
        }
        result.AddRange((ReadOnlySpan<DesignEventDescriptor>)
        [
            new DesignEventDescriptor("pointer-pressed", "Pointer pressed") { HandlerEventArgsType = typeof(PointerEventArgs) },
            new DesignEventDescriptor("pointer-released", "Pointer released") { HandlerEventArgsType = typeof(PointerEventArgs) },
            new DesignEventDescriptor("key-pressed", "Key pressed") { HandlerEventArgsType = typeof(KeyEventArgs) },
            new DesignEventDescriptor("key-released", "Key released") { HandlerEventArgsType = typeof(KeyEventArgs) }
        ]);
        return result.ToImmutable();
    }

    private static string DisplayName(string name) => string.Concat(name.Select((ch, index) =>
        index > 0 && char.IsUpper(ch) ? " " + char.ToLowerInvariant(ch) : ch.ToString()));

    private static string PropertyId(string name) => DisplayName(name).ToLowerInvariant().Replace(' ', '-');

    private static string PropertyLabel(string name) => name switch
    {
        nameof(LayoutElement.HorizontalAlignment) => "Horizontal align.",
        nameof(LayoutElement.VerticalAlignment) => "Vertical align.",
        _ => DisplayName(name)
    };

    private static DesignSlotDescriptor Content() =>
        Single("content", (parent, child) => ((ContentControl)parent).Content = child);

    private static DesignSlotDescriptor Single(string id, Action<LayoutElement, LayoutElement?> set) =>
        new(id, DesignLayoutKind.Single, 1, [], (parent, children) => set(parent, children.IsEmpty ? null : children[0].Visual));

    private static DesignSlotDescriptor Panel(DesignLayoutKind layout) =>
        new("children", layout, null, [], (parent, children) =>
        {
            foreach (var child in children) { parent.AddChild(child.Visual); }
        });

    private static DesignSlotDescriptor Tabs() =>
        new("tabs", DesignLayoutKind.Ordered, null, [new(TabHeader, "Tab header", typeof(string), "Tab"),
                new(TabHeaderTemplate, "Header appearance", typeof(ControlTemplate), null),
                new("is-closable", "Closable", typeof(bool), false)],
            (parent, children) => ((TabControl)parent).Items = children.Select(child =>
                new TabItem(child.Child.Element.Id.ToString("N"),
                    child.Child.Properties.TryGetValue(TabHeader, out var header) ? (string)header.LiteralValue! : "Tab",
                    child.Visual)
                {
                    IsClosable = child.Child.Properties.GetValueOrDefault("is-closable")?.LiteralValue is true,
                    HeaderTemplate = child.Child.Properties.TryGetValue(TabHeaderTemplate, out var template)
                        ? (ControlTemplate?)template.LiteralValue : null
                }).ToImmutableArray());

    private static Func<DesignElement> Label(string text) => () => Empty("") with
    {
        Children = [new("content", Empty("pd.text-block") with
        {
            Properties = Values(("text", new DesignLiteral<string>(text)))
        }, EmptyValues)]
    };

    private static DesignLiteral<ImmutableArray<GridTrack>> Tracks() =>
        new([new(GridUnit.Star, 1), new(GridUnit.Star, 1)]);

    private static ImmutableDictionary<string, DesignValue> SampleItems() =>
        Values(("items", new DesignLiteral<ImmutableArray<SelectionItem>>([new("First option"), new("Second option")])));

    internal static ImmutableDictionary<string, DesignValue> EmptyValues { get; } =
        ImmutableDictionary.Create<string, DesignValue>(StringComparer.Ordinal);

    internal static DesignElement Empty(string type) => new(Guid.Empty, type, null, [], EmptyValues,
        ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, string>.Empty);

    internal static ImmutableDictionary<string, DesignValue> Values(params (string Id, DesignValue Value)[] values) =>
        values.ToImmutableDictionary(value => value.Id, value => value.Value, StringComparer.Ordinal);
}
