using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using PD.Core;

namespace PD.Themes;

[Flags]
public enum StyleStates
{
    None = 0, Disabled = 1, Hovered = 2, Pressed = 4, Focused = 8, Selected = 16,
    Checked = 32, ReadOnly = 64, Expanded = 128, CommandUnavailable = 256
}

public sealed class ResourceKey<T>
{
    public ResourceKey(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
}

/// <summary>A shareable resource map. Referenced values must obey the property store's ownership rules.</summary>
public sealed class ResourceDictionary
{
    private readonly ImmutableDictionary<object, object?> _values;
    private ResourceDictionary(ImmutableDictionary<object, object?> values) => _values = values;

    public static ResourceDictionary Empty { get; } = new(ImmutableDictionary<object, object?>.Empty);

    public ResourceDictionary With<T>(ResourceKey<T> key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new(_values.SetItem(key, value));
    }

    public ResourceDictionary Without<T>(ResourceKey<T> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new(_values.Remove(key));
    }

    public ResourceDictionary WithOverlay(ResourceDictionary overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        return new(_values.SetItems(overlay._values));
    }

    public bool TryGet<T>(ResourceKey<T> key, [MaybeNullWhen(false)] out T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_values.TryGetValue(key, out object? stored))
        {
            value = (T)stored!;
            return true;
        }
        value = default;
        return false;
    }
}

public sealed class StyleSelector
{
    public StyleSelector(Type targetType, string? styleClass = null,
        StyleStates requiredStates = StyleStates.None, StyleStates excludedStates = StyleStates.None)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        if (!typeof(Visual).IsAssignableFrom(targetType) || targetType.ContainsGenericParameters)
        {
            throw new ArgumentException("Select a closed visual type.", nameof(targetType));
        }
        if (styleClass is not null && !Styling.IsClassToken(styleClass))
        {
            throw new ArgumentException("Use one nonempty class token.", nameof(styleClass));
        }
        const StyleStates all = StyleStates.Disabled | StyleStates.Hovered | StyleStates.Pressed |
            StyleStates.Focused | StyleStates.Selected | StyleStates.Checked | StyleStates.ReadOnly |
            StyleStates.Expanded | StyleStates.CommandUnavailable;
        if (((requiredStates | excludedStates) & ~all) != 0 || (requiredStates & excludedStates) != 0)
        {
            throw new ArgumentException("The selector has unknown or conflicting states.", nameof(requiredStates));
        }
        TargetType = targetType;
        StyleClass = styleClass;
        RequiredStates = requiredStates;
        ExcludedStates = excludedStates;
    }

    public Type TargetType { get; }
    public string? StyleClass { get; }
    public StyleStates RequiredStates { get; }
    public StyleStates ExcludedStates { get; }

    internal bool Matches(Visual visual, ImmutableArray<string> classes, StyleStates states) =>
        TargetType.IsInstanceOfType(visual) && (StyleClass is null || classes.Contains(StyleClass)) &&
        (states & RequiredStates) == RequiredStates && (states & ExcludedStates) == 0;
}

public sealed class StyleSetter
{
    private readonly Func<Visual, (bool Found, object? Value)> _resolve;

    private StyleSetter(PropertyDefinition property, Func<Visual, (bool, object?)> resolve)
    {
        ArgumentNullException.ThrowIfNull(property);
        if (property.IsReadOnly || (property.ValueOptions & PropertyValueOptions.Styleable) == 0)
        {
            throw new ArgumentException($"Property '{property.Name}' is not styleable.", nameof(property));
        }
        Property = property;
        _resolve = resolve;
    }

    public PropertyDefinition Property { get; }

    public static StyleSetter Value<T>(Property<T> property, T value)
    {
        var setter = new StyleSetter(property, _ => (true, value));
        PropertyObject.Validate(() => property.VerifyValue(value));
        return setter;
    }

    public static StyleSetter FromResource<T>(Property<T> property, ResourceKey<T> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return new(property, visual => Styling.TryFindResource(visual, key, out T? value) ? (true, value) : default);
    }

    internal (bool Found, object? Value) Resolve(Visual visual) => _resolve(visual);
}

public sealed class Style
{
    public Style(StyleSelector selector, params StyleSetter[] setters)
    {
        Selector = selector ?? throw new ArgumentNullException(nameof(selector));
        ArgumentNullException.ThrowIfNull(setters);
        foreach (StyleSetter setter in setters)
        {
            ArgumentNullException.ThrowIfNull(setter);
            if (!setter.Property.TargetType.IsAssignableFrom(selector.TargetType))
            {
                throw new ArgumentException($"Property '{setter.Property.Name}' cannot apply to the selector type.",
                    nameof(setters));
            }
            const PropertyEffects changesLayout = PropertyEffects.Measure | PropertyEffects.Arrange | PropertyEffects.HitTest;
            if ((selector.RequiredStates | selector.ExcludedStates) != 0 &&
                ((setter.Property.Effects & changesLayout) != 0 || Styling.IsStateIndependent?.Invoke(setter.Property) == true))
            {
                throw new ArgumentException($"Property '{setter.Property.Name}' requires a state-independent rule.",
                    nameof(setters));
            }
        }
        Setters = Array.AsReadOnly((StyleSetter[])setters.Clone());
    }

    public StyleSelector Selector { get; }
    public IReadOnlyList<StyleSetter> Setters { get; }
}

public sealed class StyleSheet
{
    private readonly Dictionary<PropertyDefinition, (StyleSelector Selector, StyleSetter Setter)[]> _byProperty;

    public StyleSheet(params Style[] styles)
    {
        ArgumentNullException.ThrowIfNull(styles);
        foreach (Style style in styles) { ArgumentNullException.ThrowIfNull(style); }
        Styles = Array.AsReadOnly((Style[])styles.Clone());
        _byProperty = Styles.SelectMany(style => style.Setters.Select(setter => (style.Selector, Setter: setter)))
            .Reverse().GroupBy(rule => rule.Setter.Property).ToDictionary(group => group.Key, group => group.ToArray());
    }

    public IReadOnlyList<Style> Styles { get; }

    internal (bool Found, object? Value) Resolve(Visual visual, PropertyDefinition property)
    {
        if (!_byProperty.TryGetValue(property, out var rules)) { return default; }
        ImmutableArray<string> classes = Styling.GetClasses(visual);
        StyleStates states = Styling.GetStates(visual);
        foreach (var (selector, setter) in rules)
        {
            if (!selector.Matches(visual, classes, states)) { continue; }
            var result = setter.Resolve(visual);
            if (result.Found) { return result; }
        }
        return default;
    }
}

public sealed class ControlTheme
{
    public ControlTheme(ResourceDictionary resources, StyleSheet styles)
    {
        Resources = resources ?? throw new ArgumentNullException(nameof(resources));
        Styles = styles ?? throw new ArgumentNullException(nameof(styles));
    }

    public ResourceDictionary Resources { get; }
    public StyleSheet Styles { get; }

    public ControlTheme WithOverlay(ControlTheme overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        return new(Resources.WithOverlay(overlay.Resources), new StyleSheet([.. Styles.Styles, .. overlay.Styles.Styles]));
    }
}

public static class Styling
{
    private sealed class Scope : PropertyObject;

    public static readonly Property<ImmutableArray<string>> ClassesProperty =
        Property<ImmutableArray<string>>.RegisterAttached<Scope, Visual>("Classes",
            new([], validate: classes => !classes.IsDefault && classes.All(IsClassToken)));
    public static readonly Property<StyleSheet?> StyleSheetProperty =
        Property<StyleSheet?>.RegisterAttached<Scope, Visual>("StyleSheet", new(null));
    public static readonly Property<ResourceDictionary?> ResourcesProperty =
        Property<ResourceDictionary?>.RegisterAttached<Scope, Visual>("Resources", new(null));
    public static readonly Property<ControlTheme?> ThemeProperty =
        Property<ControlTheme?>.RegisterAttached<Scope, Visual>("Theme", new(null));

    static Styling()
    {
        Visual.ResolveStyle = Resolve;
        PropertyObject.InspectStyleLayers = Inspect;
        Visual.IsStyleScopeInput = property => property == ClassesProperty || property == StyleSheetProperty ||
            property == ResourcesProperty || property == ThemeProperty;
    }

    internal static Func<Visual, StyleStates>? ControlStates { get; set; }
    internal static Func<PropertyDefinition, bool>? IsStateIndependent { get; set; }
    internal static bool IsClassToken(string? token) =>
        !string.IsNullOrEmpty(token) && !token.Any(char.IsWhiteSpace);

    public static ImmutableArray<string> GetClasses(Visual visual) => visual.GetValue(ClassesProperty);
    public static void SetClasses(Visual visual, ImmutableArray<string> classes) => visual.SetValue(ClassesProperty, classes);
    public static StyleSheet? GetStyleSheet(Visual visual) => visual.GetValue(StyleSheetProperty);
    public static void SetStyleSheet(Visual visual, StyleSheet? styleSheet) => SetScope(visual, StyleSheetProperty, styleSheet);
    public static ResourceDictionary? GetResources(Visual visual) => visual.GetValue(ResourcesProperty);
    public static void SetResources(Visual visual, ResourceDictionary? resources) => SetScope(visual, ResourcesProperty, resources);
    public static ControlTheme? GetTheme(Visual visual) => visual.GetValue(ThemeProperty);
    public static void SetTheme(Visual visual, ControlTheme? theme) => SetScope(visual, ThemeProperty, theme);

    public static StyleStates GetStates(Visual visual)
    {
        ArgumentNullException.ThrowIfNull(visual);
        StyleStates states = visual.IsEffectivelyEnabled ? StyleStates.None : StyleStates.Disabled;
        if (visual.IsPointerOver) { states |= StyleStates.Hovered; }
        return states | (ControlStates?.Invoke(visual) ?? StyleStates.None);
    }

    public static bool TryFindResource<T>(Visual visual, ResourceKey<T> key, [MaybeNullWhen(false)] out T value)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentNullException.ThrowIfNull(key);
        ControlTheme? theme = null;
        for (Visual? scope = visual; scope is not null; scope = PropertyObject.PropertyBatch.StyleParentOf(scope))
        {
            if (GetResources(scope) is { } resources && resources.TryGet(key, out value)) { return true; }
            theme ??= GetTheme(scope);
        }
        if (theme is not null) { return theme.Resources.TryGet(key, out value); }
        value = default;
        return false;
    }

    private static void SetScope<T>(Visual visual, Property<T?> property, T? value) where T : class
    {
        ArgumentNullException.ThrowIfNull(visual);
        if (value is null) { visual.ClearValue(property); }
        else { visual.SetValue(property, value); }
    }

    private static EffectiveValue? Resolve(Visual visual, PropertyDefinition property)
    {
        ControlTheme? theme = null;
        for (Visual? scope = visual; scope is not null; scope = PropertyObject.PropertyBatch.StyleParentOf(scope))
        {
            if (GetStyleSheet(scope) is { } sheet)
            {
                var rule = sheet.Resolve(visual, property);
                if (rule.Found) { return new(rule.Value, PropertyValueSource.Style); }
            }
            theme ??= GetTheme(scope);
        }
        if (theme is not null)
        {
            var rule = theme.Styles.Resolve(visual, property);
            if (rule.Found) { return new(rule.Value, PropertyValueSource.Theme); }
        }
        return null;
    }

    private static (PropertyValueLayer Style, PropertyValueLayer Theme) Inspect(Visual visual, PropertyDefinition property)
    {
        ControlTheme? theme = null;
        PropertyValueLayer style = default;
        for (Visual? scope = visual; scope is not null; scope = PropertyObject.PropertyBatch.StyleParentOf(scope))
        {
            if (!style.HasValue && GetStyleSheet(scope) is { } sheet)
            {
                var rule = sheet.Resolve(visual, property);
                if (rule.Found) { style = new(true, rule.Value); }
            }
            theme ??= GetTheme(scope);
        }
        if (theme is not null)
        {
            var rule = theme.Styles.Resolve(visual, property);
            if (rule.Found) { return (style, new(true, rule.Value)); }
        }
        return (style, default);
    }
}
