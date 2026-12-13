using System.Collections.Immutable;
using A = Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using AvaloniaControl = Avalonia.Controls.Control;

namespace PD.Designer;

/// <summary>
/// The built-in catalog. Type IDs and property IDs are the stable .pdform identifiers of the legacy catalog; each now
/// realizes an Avalonia control, or a ProjectPD control for mathematical content. A legacy property that Avalonia cannot
/// represent stays in the catalog as <see cref="DesignPropertyTarget.Preserved"/>, so existing documents still validate
/// and keep the value, and the import report lists it.
/// </summary>
internal static class BuiltInDesignControls
{
    internal const string Left = "layout.canvas.left";
    internal const string Top = "layout.canvas.top";
    internal const string Right = "layout.canvas.right";
    internal const string Bottom = "layout.canvas.bottom";
    internal const string Row = "layout.grid.row";
    internal const string Column = "layout.grid.column";
    internal const string RowSpan = "layout.grid.row-span";
    internal const string ColumnSpan = "layout.grid.column-span";
    internal const string Dock = "layout.dock.side";
    internal const string Width = "width";
    internal const string Height = "height";
    internal const string TabHeader = "header";
    internal const string TabHeaderTemplate = "header-template";

    private static DesignPropertyTarget Member(string name) => new DesignPropertyTarget.Member(name);
    private static DesignPropertyTarget Composite(string kind) => new DesignPropertyTarget.Composite(kind);
    private static DesignPropertyTarget Preserved(string reason) => new DesignPropertyTarget.Preserved(reason);

    private static DesignPropertyDescriptor P<T>(string id, string label, T? fallback, DesignPropertyTarget target,
        Func<object?, bool>? validate = null, bool animatable = false) =>
        new(id, label, typeof(T), fallback) { Target = target, Validate = validate, IsAnimatable = animatable };

    private static bool Extent(object? value) => value is null || value is double number && double.IsFinite(number) && number >= 0;
    private static bool Finite(object? value) => value is double number && double.IsFinite(number);

    internal static readonly ImmutableArray<DesignPropertyDescriptor> Attached =
    [
        P<double>(Left, "Canvas left", 0, new DesignPropertyTarget.Attached(typeof(A.Canvas), "Left"), Finite, true),
        P<double>(Top, "Canvas top", 0, new DesignPropertyTarget.Attached(typeof(A.Canvas), "Top"), Finite, true),
        P<double>(Right, "Anchor from right", 0, new DesignPropertyTarget.Attached(typeof(A.Canvas), "Right"), Finite),
        P<double>(Bottom, "Anchor from bottom", 0, new DesignPropertyTarget.Attached(typeof(A.Canvas), "Bottom"), Finite),
        P<int>(Row, "Grid row", 0, new DesignPropertyTarget.Attached(typeof(A.Grid), "Row")),
        P<int>(Column, "Grid column", 0, new DesignPropertyTarget.Attached(typeof(A.Grid), "Column")),
        P<int>(RowSpan, "Row span", 1, new DesignPropertyTarget.Attached(typeof(A.Grid), "RowSpan")),
        P<int>(ColumnSpan, "Column span", 1, new DesignPropertyTarget.Attached(typeof(A.Grid), "ColumnSpan")),
        P<DockSide>(Dock, "Dock side", DockSide.Left, new DesignPropertyTarget.Attached(typeof(A.DockPanel), "Dock")),
        P<WindowChromeHitRole>("chrome.hit-role", "Native chrome hit role", WindowChromeHitRole.Default,
            Preserved("Avalonia derives caption hit testing from the window decorations.")),
        P<string>("tool-tip.text", "Tooltip", null, new DesignPropertyTarget.Attached(typeof(A.ToolTip), "Tip")),
        P<TimeSpan>("tool-tip.delay", "Tooltip delay", TimeSpan.FromMilliseconds(400), new DesignPropertyTarget.Attached(typeof(A.ToolTip), "ShowDelay"))
    ];

    private static readonly ImmutableArray<DesignPropertyDescriptor> LayoutProperties =
    [
        P<double?>("width", "Width", null, Member("Width"), Extent, true),
        P<double?>("height", "Height", null, Member("Height"), Extent, true),
        P<double>("min-width", "Min width", 0, Member("MinWidth"), Extent),
        P<double>("min-height", "Min height", 0, Member("MinHeight"), Extent),
        P<double?>("max-width", "Max width", null, Member("MaxWidth"), Extent),
        P<double?>("max-height", "Max height", null, Member("MaxHeight"), Extent),
        P<Thickness>("margin", "Margin", default, Member("Margin"), animatable: true),
        P<Thickness>("padding", "Padding", default, Member("Padding"), animatable: true),
        P<LayoutAlignment>("horizontal-alignment", "Horizontal align.", LayoutAlignment.Stretch, Member("HorizontalAlignment")),
        P<LayoutAlignment>("vertical-alignment", "Vertical align.", LayoutAlignment.Stretch, Member("VerticalAlignment")),
        P<Visibility>("visibility", "Visibility", Visibility.Visible, Composite("visibility")),
        P<bool>("is-enabled", "Is enabled", true, Member("IsEnabled")),
        P<CursorShape?>("cursor", "Cursor", null, Member("Cursor")),
        P<int>("tab-index", "Tab index", 0, Member("TabIndex")),
        P<bool>("is-tab-stop", "Is tab stop", true, Member("IsTabStop")),
        P<bool>("focusable", "Focusable", false, Member("Focusable")),
        P<Affine2D>("local-transform", "Local transform", Affine2D.Identity, Composite("transform"), animatable: true),
        P<int>("z-index", "Z index", 0, Member("ZIndex")),
        P<bool>("clip-to-bounds", "Clip to bounds", false, Member("ClipToBounds"))
    ];

    private static readonly ImmutableArray<DesignPropertyDescriptor> Appearance =
    [
        P<DrawingBrush?>("background", "Background", null, Member("Background"), animatable: true),
        P<DrawingBrush?>("foreground", "Foreground", null, Member("Foreground"), animatable: true),
        P<DrawingBrush?>("border-brush", "Border brush", null, Member("BorderBrush"), animatable: true),
        P<double>("border-thickness", "Border thickness", 0, Member("BorderThickness"), Extent, true),
        P<double>("corner-radius", "Corner radius", 0, Member("CornerRadius"), Extent, true),
        P<double>("shadow-depth", "Shadow depth", 0, Preserved("Avalonia controls have no shadow depth; Border.BoxShadow is the closest feature."),
            value => value is double depth && double.IsFinite(depth) && depth is >= 0 and <= 24),
        P<TextFormat?>("text-format", "Text format", null, Composite("font")),
        P<string?>("accessible-name", "Accessible name", null, new DesignPropertyTarget.Attached(typeof(AutomationProperties), "Name")),
        P<ControlTemplate?>("template", "Template", null, Preserved("Declarative vector appearances have no Avalonia equivalent.")),
        P<DrawingBrush?>("focus-brush", "Focus brush", null, Preserved("Avalonia draws focus through its focus adorner.")),
        P<double>("focus-thickness", "Focus thickness", 0, Preserved("Avalonia draws focus through its focus adorner."), Extent)
    ];

    private static readonly ImmutableArray<DesignPropertyDescriptor> Range =
    [
        P<double>("minimum", "Minimum", 0, Member("Minimum"), Finite),
        P<double>("maximum", "Maximum", 100, Member("Maximum"), Finite),
        P<double>("value", "Value", 0, Member("Value"), Finite, true),
        P<double>("step", "Step", 1, Member("SmallChange"), value => value is double step && step > 0 && double.IsFinite(step)),
        P<double>("large-step", "Large step", 10, Member("LargeChange"), value => value is double step && step > 0 && double.IsFinite(step)),
        P<bool>("snap-to-step", "Snap to step", false, Composite("snap")),
        P<bool>("is-read-only", "Is read only", false, Preserved("Avalonia range controls have no read-only mode."))
    ];

    private static readonly ImmutableArray<DesignPropertyDescriptor> List =
    [
        P<ImmutableArray<SelectionItem>>("items", "Items", [], Composite("items")),
        P<int>("selected-index", "Selected index", -1, Member("SelectedIndex")),
        P<double>("item-height", "Item height", 28, Preserved("Avalonia item containers size to their content and style."), Extent),
        P<double>("item-spacing", "Item spacing", 0, Preserved("Avalonia item spacing is set by the items panel."), Extent)
    ];

    private static readonly ImmutableArray<DesignPropertyDescriptor> Plot =
    [
        P<bool>("show-grid", "Show grid", true, Member("ShowGrid")),
        P<bool>("show-axis-labels", "Show axis labels", true, Member("ShowAxisLabels")),
        P<string>("horizontal-unit", "Horizontal unit", "", Member("HorizontalUnit")),
        P<string>("vertical-unit", "Vertical unit", "", Member("VerticalUnit")),
        P<GridAppearance?>("grid-appearance", "Grid appearance", null, Member("GridAppearance")),
        P<PlotPresentationOptions?>("plot-appearance", "Plot appearance", null, Member("PlotAppearance"))
    ];

    private static DesignPropertyDescriptor Orientation(Orientation fallback = PD.Designer.Orientation.Horizontal) =>
        P<Orientation>("orientation", "Orientation", fallback, Member("Orientation"));

    /// <summary>
    /// The legacy tool and status bars are horizontal by default, unlike an Avalonia stack panel, so their default is
    /// realized and generated explicitly.
    /// </summary>
    private static DesignPropertyDescriptor StripOrientation() => Orientation() with { RealizeDefault = true };

    internal static ImmutableArray<DesignControlDescriptor> Descriptors() =>
    [
        Make<A.Button>("button", "Button", "Input", new(112, 34), [], [Content()], [Activated()], Label("Button")),
        Make<ToggleButton>("toggle-button", "ToggleButton", "Input", new(112, 34), [Checked()],
            [Content()], [Activated(), CheckedChanged()], Label("Toggle")),
        Make<A.CheckBox>("check-box", "CheckBox", "Input", new(120, 30), [Checked()],
            [Content()], [CheckedChanged()], Label("Check box")),
        Make<A.RadioButton>("radio-button", "RadioButton", "Input", new(120, 30), [],
            [Content()], [CheckedChanged()], Label("Radio button")),
        Make<A.TextBox>("text-box", "TextBox", "Input", new(170, 34),
            [P<string>("text", "Text", "", Member("Text")), P<bool>("is-multiline", "Is multiline", false, Composite("multiline")),
             P<bool>("is-read-only", "Is read only", false, Member("IsReadOnly")), P<int>("max-length", "Max length", 0, Member("MaxLength"))],
            events: [Event("text-changed", "Text changed", "TextChanged", typeof(A.TextChangedEventArgs))]),
        Make<PD.Controls.NumericUpDown>("numeric-up-down", "NumericUpDown", "Input", new(125, 34),
            [.. Range.Select(NumericRange), P<string?>("culture-name", "Culture name", null, Member("CultureName")),
             P<string?>("display-format", "Display format", null, Member("DisplayFormat")),
             P<bool>("is-wheel-adjustment-enabled", "Is wheel adjustment enabled", false, Member("IsWheelAdjustmentEnabled")),
             P<double?>("fine-step", "Fine step", null, Member("FineStep")),
             P<NumericPresentation?>("presentation", "Presentation", null, Member("Presentation"))],
            events: [Event("value-changed", "Value changed", "ValueChanged", typeof(PD.Controls.ValueChangedEventArgs<double>))]),
        Make<A.Slider>("slider", "Slider", "Input", new(160, 32),
            [.. Range, Orientation(), P<double>("track-thickness", "Track thickness", 4, Preserved("Set by the Avalonia slider theme.")),
             P<double>("thumb-length", "Thumb length", 14, Preserved("Set by the Avalonia slider theme.")),
             P<DrawingBrush?>("track-brush", "Track brush", null, Preserved("Set by the Avalonia slider theme.")),
             P<DrawingBrush?>("thumb-brush", "Thumb brush", null, Preserved("Set by the Avalonia slider theme."))],
            events: [RangeChanged()]),
        Make<ScrollBar>("scroll-bar", "ScrollBar", "Input", new(22, 128),
            [.. Range, Orientation(PD.Designer.Orientation.Vertical), P<double>("viewport-size", "Viewport size", 10, Member("ViewportSize"), Extent),
             P<double>("minimum-thumb-length", "Minimum thumb length", 16, Preserved("Set by the Avalonia scroll bar theme.")),
             P<DrawingBrush?>("track-brush", "Track brush", null, Preserved("Set by the Avalonia scroll bar theme.")),
             P<DrawingBrush?>("thumb-brush", "Thumb brush", null, Preserved("Set by the Avalonia scroll bar theme."))],
            events: [RangeChanged()]),
        Make<A.TextBlock>("text-block", "TextBlock", "Display", new(100, 26),
            [P<string>("text", "Text", "", Member("Text")), P<TextWrap>("wrap", "Wrap", TextWrap.None, Member("TextWrapping"))],
            initial: Values(("text", new DesignLiteral<string>("Text block")))),
        Make<A.ProgressBar>("progress-bar", "ProgressBar", "Display", new(150, 20),
            [.. Range, Orientation(), P<DrawingBrush?>("indicator-brush", "Indicator brush", null, Member("Foreground"))],
            initial: Values(("value", new DesignLiteral<double>(35)))),
        Make<A.Image>("image-view", "ImageView", "Display", new(128, 86),
            [P<RasterImage?>("source", "Source", null, Member("Source")), P<VectorFit>("fit", "Fit", VectorFit.Contain, Member("Stretch")),
             P<ImageFilter>("filter", "Filter", ImageFilter.Linear, Composite("image-filter"))]),
        Make<VectorView>("vector-view", "VectorView", "Display", new(128, 86),
            [P<VectorAsset?>("source", "Source", null, Member("Source")), P<VectorFit>("fit", "Fit", VectorFit.Contain, Member("Fit"))]),
        Make<A.Separator>("separator", "Separator", "Display", new(130, 8),
            [P<Orientation>("orientation", "Orientation", PD.Designer.Orientation.Horizontal, Composite("separator")),
             P<double>("line-thickness", "Line thickness", 1, Composite("separator"), Extent)]),
        Make<A.Border>("border", "Border", "Layout", new(190, 120), [],
            [Single("content", (parent, child) => ((A.Border)parent).Child = child)]),
        Make<A.Canvas>("canvas", "Canvas", "Layout", new(310, 220), [], [Panel(DesignLayoutKind.Canvas)]),
        Make<A.StackPanel>("stack-panel", "StackPanel", "Layout", new(210, 170),
            [Orientation(PD.Designer.Orientation.Vertical), P<double>("spacing", "Spacing", 0, Member("Spacing"), Extent)],
            [Panel(DesignLayoutKind.Stack)]),
        Make<A.Grid>("grid", "GridPanel", "Layout", new(260, 180),
            [P<ImmutableArray<GridTrack>>("rows", "Rows", [], Composite("rows")),
             P<ImmutableArray<GridTrack>>("columns", "Columns", [], Composite("columns"))], [Panel(DesignLayoutKind.Grid)],
            initial: Values(("rows", Tracks()), ("columns", Tracks()))),
        Make<A.Panel>("overlay-panel", "OverlayPanel", "Layout", new(200, 140), [], [Panel(DesignLayoutKind.Overlay)]),
        Make<A.DockPanel>("dock-panel", "DockPanel", "Layout", new(250, 160),
            [P<bool>("last-child-fill", "Last child fill", true, Member("LastChildFill"))], [Panel(DesignLayoutKind.Dock)]),
        Make<A.Grid>("split-view", "SplitView", "Layout", new(260, 175),
            [P<SplitDefinition>("definition", "Definition", SplitLayout.DefaultDefinition, Composite("split")),
             P<double>("splitter-thickness", "Splitter thickness", 6, Composite("split"), Extent)],
            [Single("first", (parent, child) => SplitLayout.SetPane((A.Grid)parent, child, first: true)),
             Single("second", (parent, child) => SplitLayout.SetPane((A.Grid)parent, child, first: false))],
            create: SplitLayout.Create),
        Make<A.ScrollViewer>("scroll-viewer", "ScrollViewer", "Layout", new(220, 150),
            [P<ScrollBarVisibility>("horizontal-scroll-bar-visibility", "Horizontal scroll bar visibility", ScrollBarVisibility.Auto,
                Member("HorizontalScrollBarVisibility")),
             P<ScrollBarVisibility>("vertical-scroll-bar-visibility", "Vertical scroll bar visibility", ScrollBarVisibility.Auto,
                Member("VerticalScrollBarVisibility")),
             P<double>("scroll-bar-thickness", "Scroll bar thickness", 12, Preserved("Set by the Avalonia scroll bar theme."))],
            [Content()]),
        Make<A.ListBox>("list-box", "ListBox", "Collections", new(160, 125), List, events: [SelectionChanged()], initial: SampleItems()),
        Make<A.ComboBox>("combo-box", "ComboBox", "Collections", new(155, 34),
            [.. List, P<double>("max-drop-down-height", "Max drop down height", 300, Member("MaxDropDownHeight"), Extent)],
            events: [SelectionChanged()], initial: SampleItems()),
        Make<A.TabControl>("tab-control", "TabControl", "Collections", new(240, 165), [], [Tabs()], [SelectionChanged()]),
        Make<A.TreeView>("tree-view", "TreeView", "Collections", new(175, 135),
            [P<double>("item-height", "Item height", 24, Preserved("Avalonia tree items size to their content and style."), Extent),
             P<double>("indentation", "Indentation", 16, Preserved("Set by the Avalonia tree view theme."), Extent)], events: [SelectionChanged()]),
        Make<GraphEditor>("graph-editor", "GraphEditor", "Editors", new(275, 185), Plot),
        Make<TimelineEditor>("timeline-editor", "TimelineEditor", "Editors", new(280, 180), Plot),
        Make<FunctionPicker>("function-picker", "Function Picker", "Editors", new(640, 430),
            [P("function", "Function", FunctionDefinition.Default(FunctionKind.Linear), Member("Definition"),
                value => value is FunctionDefinition definition && FunctionPicker.IsValid(definition)),
             P("function-category", "Function category", FunctionPickerCategory.All, Member("Category"))],
            events: [Event("function-changed", "Function changed", "DefinitionChanged", typeof(FunctionSelectionEventArgs))])
    ];

    internal static bool Applies(string id, DesignLayoutKind layout) => id switch
    {
        Left or Top or Right or Bottom => layout == DesignLayoutKind.Canvas,
        Row or Column or RowSpan or ColumnSpan => layout == DesignLayoutKind.Grid,
        Dock => layout == DesignLayoutKind.Dock,
        _ => true
    };

    internal static ImmutableArray<DesignControlDescriptor> ApplicationDescriptors()
    {
        ImmutableArray<DesignControlDescriptor> original = Descriptors();
        var descriptors = original.AddRange((ReadOnlySpan<DesignControlDescriptor>)
        [
            Make<A.Menu>("menu-bar", "Menu bar", "Application", new(300, 28), [], [MenuItems()]),
            Make<A.MenuItem>("menu-item", "Menu item", "Application", new(124, 24),
                [P<string>("header", "Header", "", Member("Header")), P<ControlIcon?>("icon", "Icon", null, Composite("icon")),
                 P<MenuItemKind>("kind", "Kind", MenuItemKind.Command, Composite("menu-kind")),
                 P<bool>("is-checked", "Is checked", false, Member("IsChecked")),
                 P<Key?>("access-key", "Access key", null, Composite("access-key"))], [MenuItems()],
                [new("activating", "Activating") { HandlerEventArgsType = typeof(RoutedEventArgs) }, Activated()],
                initial: Values(("header", new DesignLiteral<string>("Menu item")))),
            Make<A.ContextMenu>("context-menu", "Context menu", "Application", new(124, 24), [], [MenuItems()]),
            Make<A.StackPanel>("tool-bar", "Tool bar", "Application", new(270, 35),
                [StripOrientation(), P<double>("item-spacing", "Item spacing", 0, Member("Spacing"), Extent)],
                [Strip()], create: () => Classed(new A.StackPanel(), "pd-tool-bar")),
            Make<A.StackPanel>("status-bar", "Status bar", "Application", new(270, 25), [StripOrientation()], [Strip()],
                create: () => Classed(new A.StackPanel(), "pd-status-bar")),
            Make<A.Border>("window-title-bar", "Window title bar", "Application", new(270, 35), [],
                [Single("content", (parent, child) => ((A.Border)parent).Child = child)],
                create: () => Classed(new A.Border(), "pd-title-bar")),
            Make<PD.Controls.PropertyGrid>("property-grid", "Property grid", "Application", new(230, 165), []),
            Make<A.ContentControl>("workspace-host", "Workspace host", "Application", new(330, 220), [], [Panes()]),
            Make<A.GridSplitter>("grid-splitter", "Grid splitter", "Layout", new(12, 90),
                [P<GridResizeAxis>("axis", "Axis", GridResizeAxis.Columns, Member("ResizeDirection")),
                 P<int>("track-index", "Track index", 0, Preserved("Avalonia grid splitters resize the tracks beside their own cell.")),
                 P<double>("keyboard-step", "Keyboard step", 8, Member("KeyboardIncrement"), value => value is double step && step > 0 && double.IsFinite(step))]),
            Make<GridLayer>("grid-layer", "Grid overlay", "Display", new(240, 165),
                [P<GridAppearance>("grid-appearance", "Grid appearance", new GridAppearance(), Member("GridAppearance"))])
        ]);
        return [.. descriptors.Select(descriptor =>
        {
            var properties = descriptor.Properties.AddRange((ReadOnlySpan<DesignPropertyDescriptor>)
            [
                P<double>("opacity", "Opacity", 1, Member("Opacity"), value => value is double o && o is >= 0 and <= 1, true),
                P<Vector2D>("scale", "Scale", new Vector2D(1, 1), Composite("transform"), animatable: true),
                P<Vector2D>("translation", "Translation", default, Composite("transform"), animatable: true),
                P<double>("rotation-radians", "Rotation (radians)", 0, Composite("transform"), Finite, true)
            ]);
            var slots = descriptor.Slots;
            if (descriptor.TypeId is not ("pd.context-menu" or "pd.menu-item"))
            {
                slots = slots.Add(new("context-menu", DesignLayoutKind.Single, 1, [], (owner, children) =>
                {
                    if (!children.IsEmpty) { owner.ContextMenu = (A.ContextMenu)children[0].Visual; }
                }, child => child.TypeId == "pd.context-menu"));
            }
            if (descriptor.RuntimeType == typeof(GraphEditor))
            {
                properties = properties.Add(P<double?>("position", "Evaluation position", null, Member("Position"), animatable: true));
            }
            return descriptor with { Properties = properties, Slots = slots };
        })];
    }

    private static DesignPropertyDescriptor NumericRange(DesignPropertyDescriptor property) => property.Id switch
    {
        "step" => property with { Target = Member("Step") },
        "large-step" => property with { Target = Member("LargeStep") },
        "snap-to-step" => property with { Target = Member("SnapToStep") },
        "is-read-only" => property with { Target = Member("IsReadOnly") },
        _ => property
    };

    private static DesignPropertyDescriptor Checked() => P<bool>("is-checked", "Is checked", false, Member("IsChecked"));

    private static DesignEventDescriptor Event(string id, string name, string clr, Type args) =>
        new(id, name) { ClrEvent = clr, HandlerEventArgsType = args };

    private static DesignEventDescriptor Activated() => Event("activated", "Activated", "Click", typeof(RoutedEventArgs));
    private static DesignEventDescriptor CheckedChanged() => Event("checked-changed", "Checked changed", "IsCheckedChanged", typeof(RoutedEventArgs));
    private static DesignEventDescriptor RangeChanged() => Event("value-changed", "Value changed", "ValueChanged", typeof(RangeBaseValueChangedEventArgs));
    private static DesignEventDescriptor SelectionChanged() => Event("selection-changed", "Selection changed", "SelectionChanged", typeof(A.SelectionChangedEventArgs));

    private static ImmutableArray<DesignEventDescriptor> CommonEvents { get; } =
    [
        Event("pointer-pressed", "Pointer pressed", "PointerPressed", typeof(PointerPressedEventArgs)),
        Event("pointer-released", "Pointer released", "PointerReleased", typeof(PointerReleasedEventArgs)),
        Event("key-pressed", "Key pressed", "KeyDown", typeof(KeyEventArgs)),
        Event("key-released", "Key released", "KeyUp", typeof(KeyEventArgs))
    ];

    private static DesignSlotDescriptor Strip() =>
        new("items", DesignLayoutKind.Ordered, null, [], (owner, children) =>
        {
            foreach (var child in children) { ((A.Panel)owner).Children.Add(child.Visual); }
        }, child => child.TypeId is not ("pd.menu-item" or "pd.context-menu" or "pd.grid-splitter"));

    private static DesignSlotDescriptor MenuItems() =>
        new("items", DesignLayoutKind.Ordered, null, [], (owner, children) =>
        {
            var items = ((A.ItemsControl)owner).Items;
            foreach (var child in children) { items.Add(child.Visual); }
        }, child => child.TypeId == "pd.menu-item");

    private static DesignSlotDescriptor Panes() => new("panes", DesignLayoutKind.Ordered, null,
        [new(TabHeader, "Tab header", typeof(string), "Pane"),
         new(TabHeaderTemplate, "Header appearance", typeof(ControlTemplate), null),
         new("is-closable", "Closable", typeof(bool), false), new("dock-role", "Dock role", typeof(DockRole), DockRole.Document)],
        (parent, _) =>
        {
            var workspace = (A.ContentControl)parent;
            workspace.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            workspace.VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
        },
        child => child.TypeId is not ("pd.menu-item" or "pd.context-menu" or "pd.grid-splitter"));

    private static DesignControlDescriptor Make<T>(string id, string name, string category, Size2D size,
        ImmutableArray<DesignPropertyDescriptor> specific, ImmutableArray<DesignSlotDescriptor> slots = default,
        ImmutableArray<DesignEventDescriptor> events = default, Func<DesignElement>? template = null,
        ImmutableDictionary<string, DesignValue>? initial = null, Func<AvaloniaControl>? create = null) where T : AvaloniaControl, new()
    {
        string type = "pd." + id;
        var common = LayoutProperties.AddRange(Appearance);
        var classes = P<ImmutableArray<string>>("classes", "Classes", [], Composite("classes"));
        var all = specific.Concat(common.Where(item => !specific.Any(own => own.Id == item.Id))).Append(classes);
        return new(type, name, category, typeof(T), create ?? (() => new T()),
            [.. all.Select(property => Adapt(typeof(T), property))],
            slots.IsDefault ? [] : slots, [.. (events.IsDefault ? [] : events), .. CommonEvents], InitialCanvasSize: size,
            CreateInitialTemplate: template is not null || initial is not null
                ? () =>
                {
                    DesignElement element = template?.Invoke() ?? Empty(type);
                    return element with { TypeId = type, Properties = initial ?? element.Properties };
                }
                : null);
    }

    /// <summary>Marks a common property as preserved where the realized Avalonia type has no matching member.</summary>
    private static DesignPropertyDescriptor Adapt(Type runtime, DesignPropertyDescriptor property) =>
        AvaloniaRealization.CanTarget(runtime, property) ? property
            : property with { Target = Preserved($"{runtime.Name} has no {property.Name} in Avalonia.") };

    private static AvaloniaControl Classed(AvaloniaControl control, string name)
    {
        control.Classes.Add(name);
        return control;
    }

    private static DesignSlotDescriptor Content() =>
        Single("content", (parent, child) => ((A.ContentControl)parent).Content = child);

    private static DesignSlotDescriptor Single(string id, Action<AvaloniaControl, AvaloniaControl?> set) =>
        new(id, DesignLayoutKind.Single, 1, [], (parent, children) => set(parent, children.IsEmpty ? null : children[0].Visual));

    private static DesignSlotDescriptor Panel(DesignLayoutKind layout) =>
        new("children", layout, null, [], (parent, children) =>
        {
            foreach (var child in children) { ((A.Panel)parent).Children.Add(child.Visual); }
        });

    private static DesignSlotDescriptor Tabs() =>
        new("tabs", DesignLayoutKind.Ordered, null, [new(TabHeader, "Tab header", typeof(string), "Tab"),
                new(TabHeaderTemplate, "Header appearance", typeof(ControlTemplate), null),
                new("is-closable", "Closable", typeof(bool), false)], (parent, children) => AttachTabs(parent, children, "Tab"));

    private static void AttachTabs(AvaloniaControl parent, ImmutableArray<DesignSlotChild> children, string fallback)
    {
        var items = ((A.TabControl)parent).Items;
        foreach (var child in children)
        {
            string header = child.Child.Properties.TryGetValue(TabHeader, out var value) && value.LiteralValue is string text ? text : fallback;
            items.Add(new A.TabItem { Header = header, Content = child.Visual });
        }
    }

    private static Func<DesignElement> Label(string text) => () => Empty("") with
    {
        Children = [new("content", Empty("pd.text-block") with
        {
            Properties = Values(("text", new DesignLiteral<string>(text)))
        }, EmptyValues)]
    };

    private static DesignLiteral<ImmutableArray<GridTrack>> Tracks() => new([new(GridUnit.Star, 1), new(GridUnit.Star, 1)]);

    private static ImmutableDictionary<string, DesignValue> SampleItems() =>
        Values(("items", new DesignLiteral<ImmutableArray<SelectionItem>>([new("First option"), new("Second option")])));

    internal static ImmutableDictionary<string, DesignValue> EmptyValues { get; } =
        ImmutableDictionary.Create<string, DesignValue>(StringComparer.Ordinal);

    internal static DesignElement Empty(string type) => new(Guid.Empty, type, null, [], EmptyValues,
        ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, string>.Empty);

    internal static ImmutableDictionary<string, DesignValue> Values(params (string Id, DesignValue Value)[] values) =>
        values.ToImmutableDictionary(value => value.Id, value => value.Value, StringComparer.Ordinal);
}
