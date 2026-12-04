namespace PD.Core;

public readonly record struct PropertyValueLayer(bool HasValue, object? Value);

public readonly record struct PropertyValueInspection(object? EffectiveValue,
    PropertyValueSource EffectiveSource, PropertyValueLayer Local, PropertyValueLayer Style,
    PropertyValueLayer Theme, PropertyValueLayer Inherited, object? RegisteredDefault)
{
    public bool HasBinding { get; init; }
    public PropertyValueLayer Bound { get; init; }
    public PropertyValueLayer Animated { get; init; }
}

public abstract partial class PropertyObject
{
    private EventHandler? _inspectionChanged;

    public event EventHandler? InspectionChanged
    {
        add { VerifyAccess(); VerifyMutationAllowed(); _inspectionChanged += value; }
        remove { VerifyAccess(); VerifyMutationAllowed(); _inspectionChanged -= value; }
    }

    internal static Func<Visual, PropertyDefinition, (PropertyValueLayer Style, PropertyValueLayer Theme)>?
        InspectStyleLayers { get; set; }

    public PropertyValueInspection InspectValue(PropertyDefinition property)
    {
        VerifyProperty(property);
        EffectiveValue effective = ReadEffective(property);
        PropertyValueLayer local = ReadLocal(property, out var authored) ? new(true, authored) : default;
        PropertyValueLayer style = default, theme = default, inherited = default;
        if (this is Visual visual)
        {
            if ((property.ValueOptions & PropertyValueOptions.Styleable) != 0 && InspectStyleLayers is { } inspect)
            {
                (style, theme) = inspect(visual, property);
            }
            if ((property.ValueOptions & PropertyValueOptions.Inherits) != 0)
            {
                for (Visual? ancestor = PropertyBatch.StyleParentOf(visual); ancestor is not null;
                    ancestor = PropertyBatch.StyleParentOf(ancestor))
                {
                    if (!property.TargetType.IsInstanceOfType(ancestor)) { continue; }
                    EffectiveValue candidate = ancestor.ReadUnanimated(property);
                    if (candidate.Source != PropertyValueSource.Default)
                    {
                        inherited = new(true, candidate.Value);
                        break;
                    }
                }
            }
        }
        return new(effective.Value, effective.Source, local, style, theme, inherited, property.DefaultValue)
        {
            HasBinding = _bindings?.ContainsKey(property) == true,
            Bound = ReadOverlay(property, PropertyValueSource.Binding, out var bound) ? new(true, bound) : default,
            Animated = ReadOverlay(property, PropertyValueSource.Animation, out var animated) ? new(true, animated) : default
        };
    }

    public bool TrySetLocalValue(PropertyDefinition property, object? value, out string? validationError)
    {
        VerifyProperty(property);
        VerifyMutationAllowed();
        Type type = Nullable.GetUnderlyingType(property.ValueType) ?? property.ValueType;
        if (property.IsReadOnly || (value is null ? type == property.ValueType && type.IsValueType : !type.IsInstanceOfType(value)))
        {
            validationError = property.IsReadOnly ? "The property is read-only." : "The value has the wrong type.";
            return false;
        }

        var batch = new PropertyBatch();
        try { batch.Prepare([new(this, property, value)]); }
        catch (ArgumentException error) { validationError = error.Message; return false; }
        validationError = null;
        batch.Commit(admit: batch.HasEdits);
        return true;
    }

    public void ClearLocalValue(PropertyDefinition property)
    {
        VerifyProperty(property);
        ApplyEdits([new(this, property, property.DefaultValue, Set: false)]);
    }

    private void PublishInspection()
    {
        if (_inspectionChanged is { } handlers)
        {
            InteractionDispatch.Current.Enqueue(() =>
            {
                Exception? failure = null;
                foreach (var handler in Delegate.EnumerateInvocationList(handlers))
                {
                    try { handler(this, EventArgs.Empty); }
                    catch (Exception error) { CallbackFailures.Record(ref failure, error); }
                }
                CallbackFailures.Throw(failure);
            });
        }
    }
}

