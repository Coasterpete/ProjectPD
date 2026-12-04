using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Controls;

public sealed class ControlTextServices
{
    public ControlTextServices(TextLayoutEngine engine, FontCollection fonts, TextFormat defaultFormat)
    {
        Engine = engine ?? throw new ArgumentNullException(nameof(engine));
        Fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
        DefaultFormat = defaultFormat ?? throw new ArgumentNullException(nameof(defaultFormat));
    }

    public TextLayoutEngine Engine { get; }
    public FontCollection Fonts { get; }
    public TextFormat DefaultFormat { get; }
}

public enum AccessibleRole
{
    Custom, Group, Text, Button, ToggleButton, CheckBox, RadioButton, TextBox, SpinButton,
    Slider, ProgressBar, ScrollBar, ScrollViewer, ListBox, ComboBox, Separator, Image,
    MenuBar, Menu, MenuItem, ToolBar, StatusBar, TabList, TabItem, Tree, TreeItem, PropertyGrid,
    PropertyRow, Splitter, Graph, Timeline, TitleBar, Dialog
}

public readonly record struct ControlAccessibility(
    AccessibleRole Role, string? Name, StyleStates States, bool IsFocusable);

public readonly record struct AccessibilityItem(string Id, string? ParentId,
    ControlAccessibility Accessibility, Rect2D? Bounds, string? Value);

public sealed class ControlTemplate
{
    private readonly Func<Control, ControlAppearance> _createAppearance;

    public ControlTemplate(Func<Control, ControlAppearance> createAppearance) =>
        _createAppearance = createAppearance ?? throw new ArgumentNullException(nameof(createAppearance));

    public static ControlTemplate FromDefinition(ControlAppearanceDefinition definition)
    {
        DeclarativeAppearance.Validate(definition);
        return new ControlTemplate(_ => new DeclarativeAppearance(definition));
    }

    internal ControlAppearance Create(Control owner) =>
        _createAppearance(owner) ?? throw new InvalidOperationException("The template returned no appearance.");
}

public abstract class ControlAppearance
{
    protected ControlAppearance() { }
    internal bool HasOwner { get; set; }
    public virtual Thickness GetContentInsets(Control owner) => default;
    public virtual void DrawBackground(DrawingContext context, Control owner, Rect2D bounds, Rect2D contentBounds) { }
    public virtual void DrawForeground(DrawingContext context, Control owner, Rect2D bounds, Rect2D contentBounds) { }
}

public abstract partial class Control : LayoutElement, IAccessibleVisual
{
    private StyleStates? _previewAppearanceState;
    private bool _showAppearanceBounds;

    internal void SetAppearancePreview(StyleStates? states, bool showBounds)
    {
        if (_previewAppearanceState == states && _showAppearanceBounds == showBounds) { return; }
        _previewAppearanceState = states;
        _showAppearanceBounds = showBounds;
        InvalidateRender();
    }

    internal int MatchedAppearanceVariant
    {
        get
        {
            if (_appearance is not DeclarativeAppearance appearance ||
                appearance.Select(_previewAppearanceState ?? Styling.GetStates(this)) is not { } variant) { return -1; }
            for (int index = appearance.Definition.Variants.Length - 1; index >= 0; index--)
            {
                if (ReferenceEquals(appearance.Definition.Variants[index], variant)) { return index; }
            }
            return -1;
        }
    }

    private const PropertyEffects ChromeLayout = PropertyEffects.Measure | PropertyEffects.Render;
    public static readonly Property<DrawingBrush?> BackgroundProperty = Appearance<Control, DrawingBrush?>(nameof(Background), null);
    public static readonly Property<DrawingBrush?> ForegroundProperty = Appearance<Control, DrawingBrush?>(nameof(Foreground),
        null, inheritance: true);
    public static readonly Property<DrawingBrush?> BorderBrushProperty = Appearance<Control, DrawingBrush?>(nameof(BorderBrush), null);
    public static readonly Property<DrawingBrush?> FocusBrushProperty = Appearance<Control, DrawingBrush?>(nameof(FocusBrush), null);
    public static readonly Property<DrawingBrush?> IndicatorBrushProperty = Appearance<Control, DrawingBrush?>(nameof(IndicatorBrush), null);
    public static readonly Property<double> BorderThicknessProperty = Appearance<Control, double>(nameof(BorderThickness), 0,
        ChromeLayout, IsExtent);
    public static readonly Property<double> CornerRadiusProperty = Appearance<Control, double>(nameof(CornerRadius), 0,
        validate: IsExtent);
    public static readonly Property<double> ShadowDepthProperty = Appearance<Control, double>(nameof(ShadowDepth), 0,
        validate: value => double.IsFinite(value) && value is >= 0 and <= 24);
    public static readonly Property<double> FocusThicknessProperty = Appearance<Control, double>(nameof(FocusThickness), 0,
        ChromeLayout, IsExtent);
    public static readonly Property<TextFormat?> TextFormatProperty = Appearance<Control, TextFormat?>(nameof(TextFormat),
        null, ChromeLayout, inheritance: true);
    public static readonly Property<ControlTextServices?> TextServicesProperty =
        Property<ControlTextServices?>.Register<Control>(nameof(TextServices),
            new(null, ChromeLayout, null, PropertyValueOptions.Inherits));
    public static readonly Property<ControlTemplate?> TemplateProperty = Appearance<Control, ControlTemplate?>(nameof(Template),
        null, ChromeLayout);
    public static readonly Property<string?> AccessibleNameProperty =
        Property<string?>.Register<Control>(nameof(AccessibleName), new(null));
    public static readonly Property<AccessibleRole?> AccessibleRoleOverrideProperty =
        Property<AccessibleRole?>.Register<Control>(nameof(AccessibleRoleOverride),
            new(null, validate: role => role is null || Enum.IsDefined(role.Value)));

    private static readonly PropertyKey<bool> FocusedKey = Flag(nameof(IsFocused));
    private static readonly PropertyKey<bool> PressedKey = Flag(nameof(IsPressed));
    private static readonly PropertyKey<bool> SelectedKey = Flag(nameof(IsSelected));
    private static readonly PropertyKey<bool> CheckedState = Flag("CheckedState");
    public static readonly Property<bool> IsFocusedProperty = FocusedKey.Property;
    public static readonly Property<bool> IsPressedProperty = PressedKey.Property;
    public static readonly Property<bool> IsSelectedProperty = SelectedKey.Property;

    private ControlTemplate? _selectedTemplate;
    private ControlAppearance? _appearance;
    private ControlTextServices? _cachedServices;
    private TextFormat? _cachedFormat;
    private string? _cachedText;
    private LayoutTextOptions _textOptions;
    private TextLayout? _cachedLayout;

    static Control()
    {
        Styling.ControlStates = visual => visual is Control control ? control.ControlStates : StyleStates.None;
        Styling.IsStateIndependent = property => property == TemplateProperty;
    }

    protected Control()
    {
        AddHandler(InputEvents.FocusGained, (_, _) => SetFocused(true), handledEventsToo: true);
        AddHandler(InputEvents.FocusLost, (_, _) => SetFocused(false), handledEventsToo: true);
    }

    public DrawingBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public DrawingBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public DrawingBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public DrawingBrush? FocusBrush { get => GetValue(FocusBrushProperty); set => SetValue(FocusBrushProperty, value); }
    public DrawingBrush? IndicatorBrush { get => GetValue(IndicatorBrushProperty); set => SetValue(IndicatorBrushProperty, value); }
    public double BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public double CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public double ShadowDepth { get => GetValue(ShadowDepthProperty); set => SetValue(ShadowDepthProperty, value); }
    public double FocusThickness { get => GetValue(FocusThicknessProperty); set => SetValue(FocusThicknessProperty, value); }
    public TextFormat? TextFormat { get => GetValue(TextFormatProperty); set => SetValue(TextFormatProperty, value); }
    public ControlTextServices? TextServices { get => GetValue(TextServicesProperty); set => SetValue(TextServicesProperty, value); }
    public ControlTemplate? Template { get => GetValue(TemplateProperty); set => SetValue(TemplateProperty, value); }
    public string? AccessibleName { get => GetValue(AccessibleNameProperty); set => SetValue(AccessibleNameProperty, value); }
    public AccessibleRole? AccessibleRoleOverride
    {
        get => GetValue(AccessibleRoleOverrideProperty);
        set => SetValue(AccessibleRoleOverrideProperty, value);
    }
    public bool IsFocused => GetValue(IsFocusedProperty);
    public bool IsPressed => GetValue(IsPressedProperty);
    public bool IsSelected => GetValue(IsSelectedProperty);

    public virtual bool TryFocus() => Input?.TryFocus(this) == true;

    public ControlAccessibility GetAccessibility() => new(AccessibleRoleOverride ?? DefaultAccessibleRole,
        AccessibleName ?? GetDefaultAccessibleName(), Styling.GetStates(this), IsAccessibilityFocusable);

    public virtual ImmutableArray<AccessibilityItem> GetAccessibilityItems() => [];

    protected virtual AccessibleRole DefaultAccessibleRole => AccessibleRole.Custom;
    protected virtual string? GetDefaultAccessibleName() => null;
    protected void SetPressed(bool value) { if (IsPressed != value) { SetValue(PressedKey, value); } }
    protected void SetSelected(bool value) { if (IsSelected != value) { SetValue(SelectedKey, value); } }
    protected void SetCheckedState(bool value)
    {
        if (GetValue(CheckedState.Property) != value) { SetValue(CheckedState, value); }
    }

    internal static PropertyEdit SelectedEdit(Control control, bool value) => PropertyEdit.Write(control, SelectedKey, value);
    internal void SetFocused(bool value) { if (IsFocused != value) { SetValue(FocusedKey, value); } }

    internal virtual bool IsAccessibilityFocusable => Focusable;
    internal virtual StyleStates ControlStates =>
        (IsFocused ? StyleStates.Focused : StyleStates.None) |
        (IsPressed ? StyleStates.Pressed : StyleStates.None) |
        (IsSelected ? StyleStates.Selected : StyleStates.None) |
        (GetValue(CheckedState.Property) ? StyleStates.Checked : StyleStates.None);

    internal InputManager? Input => Tree is { } tree ? InputManager.GetForTree(tree) : null;
    internal ControlRoot? Root => Tree?.Root as ControlRoot;

    internal override bool AffectsValueCascade(PropertyDefinition property) =>
        property == IsFocusedProperty || property == IsPressedProperty || property == IsSelectedProperty ||
        property == CheckedState.Property || base.AffectsValueCascade(property);

    internal override bool NeedsPropertyBatch => true;

    internal override Action? StageEffectiveValues(PropertyBatch batch)
    {
        ControlTemplate? selected = Template;
        if (ReferenceEquals(selected, _selectedTemplate)) { return null; }
        ControlAppearance? appearance = selected?.Create(this);
        if (appearance is not null && (appearance.HasOwner || !batch.Reserve(appearance)))
        {
            throw new InvalidOperationException("A template must return a fresh appearance for every application.");
        }
        return () =>
        {
            if (appearance is not null) { appearance.HasOwner = true; }
            _selectedTemplate = selected;
            _appearance = appearance;
        };
    }

    protected sealed override Size2D MeasureOverride(LayoutConstraint available)
    {
        Thickness insets = Insets();
        Size2D desired = MeasureContent(new(Remaining(available.Width, insets.Horizontal),
            Remaining(available.Height, insets.Vertical)));
        return new(desired.Width + insets.Horizontal, desired.Height + insets.Vertical);
    }

    protected sealed override void ArrangeOverride(Rect2D contentBounds) => ArrangeContent(Inset(contentBounds, Insets()));

    protected sealed override void OnRender(DrawingContext context, Rect2D localBounds)
    {
        Rect2D content = GetContentBounds(localBounds);
        if (_appearance is DeclarativeAppearance authored)
        {
            StyleStates states = _previewAppearanceState ?? Styling.GetStates(this);
            var variant = authored.Select(states);
            if (variant is null || !authored.Definition.ReplaceDefaultBackground) { DrawChrome(context, localBounds); }
            DeclarativeAppearance.Draw(context, variant, AppearanceSlot.Background, localBounds, content);
            DeclarativeAppearance.Draw(context, variant, AppearanceSlot.Foreground, localBounds, content);
            OnRenderContent(context, content);
            if ((states & StyleStates.Focused) != 0)
            {
                if (variant is null || !authored.Definition.ReplaceDefaultFocus) { DrawDefaultFocus(context, localBounds); }
                DeclarativeAppearance.Draw(context, variant, AppearanceSlot.Focus, localBounds, content);
            }
            if (_showAppearanceBounds) { DrawAppearanceBounds(context, localBounds, content, variant); }
            return;
        }
        if (_appearance is { } appearance) { appearance.DrawBackground(context, this, localBounds, content); }
        else { DrawChrome(context, localBounds); }
        OnRenderContent(context, content);
        if (_appearance is { } foreground) { foreground.DrawForeground(context, this, localBounds, content); }
        else if (IsFocused) { DrawDefaultFocus(context, localBounds); }
    }

    private static void DrawAppearanceBounds(DrawingContext context, Rect2D interactive, Rect2D content, AppearanceVariant? variant)
    {
        context.StrokeRectangle(interactive, new SolidBrush(new(19, 98, 185)), new(1));
        context.StrokeRectangle(content, new SolidBrush(new(17, 120, 71)), new(1));
        if (variant is null) { return; }
        foreach (var layer in variant.Layers)
        {
            var (target, viewport) = DeclarativeAppearance.GetPlacement(layer, interactive, content);
            context.StrokeRectangle(target, new SolidBrush(new(148, 75, 25)), new(1));
            context.StrokeRectangle(viewport, new SolidBrush(new(118, 50, 150)), new(1));
        }
    }

    private void DrawDefaultFocus(DrawingContext context, Rect2D bounds)
    {
        if (FocusBrush is { } brush)
        {
            Stroke(context, Inset(bounds, new Thickness(BorderThickness)), brush, FocusThickness, CornerRadius);
        }
    }

    protected virtual Size2D MeasureContent(LayoutConstraint available)
    {
        double width = 0, height = 0;
        foreach (Visual child in ChildNodes)
        {
            if (child is not LayoutElement element) { continue; }
            Size2D desired = MeasureChild(element, available);
            width = Math.Max(width, desired.Width);
            height = Math.Max(height, desired.Height);
        }
        return new(width, height);
    }

    protected virtual void ArrangeContent(Rect2D bounds)
    {
        foreach (Visual child in ChildNodes)
        {
            if (child is LayoutElement element) { ArrangeChild(element, bounds); }
        }
    }

    protected virtual void OnRenderContent(DrawingContext context, Rect2D bounds) { }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        if (IsFocused || IsPressed)
        {
            ApplyEdits([PropertyEdit.Write(this, FocusedKey, false), PropertyEdit.Write(this, PressedKey, false)]);
        }
        base.OnDetachedFromTree(tree);
    }

    internal override void OnEffectivePropertyChanged(PropertyDefinition property)
    {
        base.OnEffectivePropertyChanged(property);
        if (property == IsFocusedProperty || property == IsPressedProperty || property == IsSelectedProperty ||
            property == IsPointerOverProperty || property == IsEffectivelyEnabledProperty || property == CheckedState.Property)
        {
            if (_appearance is not null || (property == IsFocusedProperty && FocusBrush is not null)) { InvalidateRender(); }
        }
    }

    internal Rect2D GetContentBounds(Rect2D localBounds) => Inset(Inset(localBounds, Padding), Insets());

    internal bool IsOwnedInput(Visual? source)
    {
        for (Visual? node = source; node is not null; node = node.Parent)
        {
            if (ReferenceEquals(node, this)) { return true; }
            if (node.Focusable) { return false; }
        }
        return false;
    }

    internal static bool IsExtent(double value) => double.IsFinite(value) && value >= 0;
    internal static bool IsPositive(double value) => double.IsFinite(value) && value > 0;

    internal static Property<T> Appearance<TOwner, T>(string name, T defaultValue,
        PropertyEffects effects = PropertyEffects.Render, Func<T, bool>? validate = null, bool inheritance = false)
        where TOwner : PropertyObject => Property<T>.Register<TOwner>(name, new(defaultValue, effects, validate,
            PropertyValueOptions.Styleable | (inheritance ? PropertyValueOptions.Inherits : PropertyValueOptions.None))
        { IsAnimatable = typeof(T) == typeof(DrawingBrush) });

    internal static double? Remaining(double? constraint, double used) =>
        constraint is double value ? Math.Max(0, value - used) : null;

    internal static Rect2D Inset(Rect2D rect, Thickness padding) =>
        new(rect.X + Math.Min(rect.Width, padding.Left), rect.Y + Math.Min(rect.Height, padding.Top),
            Math.Max(0, rect.Width - padding.Horizontal), Math.Max(0, rect.Height - padding.Vertical));

    internal TextLayout? LayoutText(string text, TextWrap wrap = TextWrap.None, double? width = null)
    {
        if (TextServices is not { } services) { return null; }
        TextFormat format = TextFormat ?? services.DefaultFormat;
        LayoutTextOptions options = new(wrap, width);
        if (!ReferenceEquals(services, _cachedServices) || !ReferenceEquals(format, _cachedFormat) ||
            text != _cachedText || options != _textOptions)
        {
            if (RealizationDiagnostics.Current is { } work) { work.TextLayouts++; }
            _cachedLayout = services.Engine.Layout(text, services.Fonts, format, new(width, wrap));
            (_cachedServices, _cachedFormat, _cachedText, _textOptions) = (services, format, text, options);
        }
        return _cachedLayout;
    }

    internal static Size2D TextSize(TextLayout? layout) =>
        layout is null ? default : new(layout.Measurement.AdvanceWidth, layout.Measurement.LogicalBounds.Height);

    private Thickness Insets() => _appearance?.GetContentInsets(this) ?? new Thickness(BorderThickness + FocusThickness);

    private void DrawChrome(DrawingContext context, Rect2D bounds)
    {
        double radius = Radius(bounds, CornerRadius);
        if (Background is { } background)
        {
            if (ShadowDepth > 0 && bounds.Width > 0 && bounds.Height > 0)
            {
                for (int layer = 3; layer >= 1; layer--)
                {
                    double spread = ShadowDepth * layer / 3;
                    var shadow = new Rect2D(bounds.X - spread, bounds.Y - spread / 2,
                        bounds.Width + 2 * spread, bounds.Height + 2 * spread);
                    double rounded = Radius(shadow, radius + spread);
                    context.FillRoundedRectangle(new(shadow, new(rounded, rounded)), ShadowPaint);
                }
            }
            if (radius > 0) { context.FillRoundedRectangle(new(bounds, new(radius, radius)), background); }
            else { context.FillRectangle(bounds, background); }
        }
        if (BorderBrush is { } border) { Stroke(context, bounds, border, BorderThickness, radius); }
    }

    private static readonly DrawingBrush ShadowPaint = new SolidBrush(new(12, 21, 35, 18));

    private static void Stroke(DrawingContext context, Rect2D bounds, DrawingBrush brush, double thickness, double radius)
    {
        double width = Math.Min(thickness, Math.Min(bounds.Width, bounds.Height));
        if (width <= 0) { return; }
        Rect2D inner = Inset(bounds, new Thickness(width / 2));
        var style = new StrokeStyle(width);
        radius = Radius(inner, radius);
        if (radius > 0) { context.StrokeRoundedRectangle(new(inner, new(radius, radius)), brush, style); }
        else { context.StrokeRectangle(inner, brush, style); }
    }

    private static double Radius(Rect2D bounds, double radius) => Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2);
    private static PropertyKey<bool> Flag(string name) => Property<bool>.RegisterReadOnly<Control>(name, new(false));
    private readonly record struct LayoutTextOptions(TextWrap Wrap, double? Width);
}

public abstract class ContentControl : Control
{
    protected ContentControl() : this(new ContentPresenter()) { }

    internal ContentControl(ContentPresenter presenter)
    {
        Presenter = presenter;
        AddFrameworkChild(presenter);
        ProtectChildren = true;
    }

    internal ContentPresenter Presenter { get; }
    public LayoutElement? Content
    {
        get => Presenter.Content;
        set => Presenter.ReplaceSingleChild(value);
    }

    protected override Size2D MeasureContent(LayoutConstraint available) => MeasureChild(Presenter, available);
    protected override void ArrangeContent(Rect2D bounds) => ArrangeChild(Presenter, bounds);
    protected override string? GetDefaultAccessibleName() =>
        Content is TextBlock { Text.Length: > 0 } text ? text.Text : base.GetDefaultAccessibleName();
}

internal class ContentPresenter : LayoutElement
{
    internal ContentPresenter()
    {
        HitTestMode = HitTestMode.ChildrenOnly;
        ClipToBounds = true;
        ProtectChildren = true;
    }

    internal LayoutElement? Content => ChildNodes.Count == 0 ? null : (LayoutElement)ChildNodes[0];
    protected override Size2D MeasureOverride(LayoutConstraint available) =>
        Content is { } child ? MeasureChild(child, available) : default;
    protected override void ArrangeOverride(Rect2D contentBounds)
    {
        if (Content is { } child) { ArrangeChild(child, contentBounds); }
    }
}
