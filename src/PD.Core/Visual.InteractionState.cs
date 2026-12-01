namespace PD.Core;

public partial class Visual
{
    public static readonly Property<bool> IsEnabledProperty = Property<bool>.Register<Visual>(nameof(IsEnabled), new(true));
    private static readonly PropertyKey<bool> EnabledKey =
        Property<bool>.RegisterReadOnly<Visual>(nameof(IsEffectivelyEnabled), new(true));
    private static readonly PropertyKey<bool> PointerOverKey =
        Property<bool>.RegisterReadOnly<Visual>(nameof(IsPointerOver), new(false));
    public static readonly Property<bool> IsEffectivelyEnabledProperty = EnabledKey.Property;
    public static readonly Property<bool> IsPointerOverProperty = PointerOverKey.Property;

    public bool IsEnabled { get => GetValue(IsEnabledProperty); set => SetValue(IsEnabledProperty, value); }
    public bool IsEffectivelyEnabled => GetValue(IsEffectivelyEnabledProperty);
    public bool IsPointerOver => GetValue(IsPointerOverProperty);

    internal static Func<Visual, PropertyDefinition, EffectiveValue?>? ResolveStyle { get; set; }
    internal static Func<PropertyDefinition, bool>? IsStyleScopeInput { get; set; }
    internal virtual bool AffectsValueCascade(PropertyDefinition property) =>
        property == IsEnabledProperty || property == IsPointerOverProperty ||
        IsStyleScopeInput?.Invoke(property) == true;

    internal virtual bool IsEligibleTabStop => IsTabStop;

    internal bool IsInputEligible(VisualTree tree) => IsEffectivelyEnabled && IsVisibleIn(tree);

    internal static PropertyEdit EnabledEdit(Visual visual, bool enabled) => PropertyEdit.Write(visual, EnabledKey, enabled);
    internal static PropertyEdit HoverEdit(Visual visual, bool over) => PropertyEdit.Write(visual, PointerOverKey, over);

    internal bool ProtectChildren { get; set; }
    internal Visual? StyleParent { get; set; }
    internal Visual? StyleChild { get; set; }
}
