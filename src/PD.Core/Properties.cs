using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace PD.Core;

[Flags]
public enum PropertyEffects
{
    None = 0,
    Measure = 1,
    Arrange = 2,
    Render = 4,
    HitTest = 8
}

[Flags]
public enum PropertyValueOptions { None = 0, Styleable = 1, Inherits = 2 }

public enum PropertyValueSource { Default, Inherited, Theme, Style, Local, Binding, Animation }

/// <summary>Default, validation, and update effects for an authored property.</summary>
/// <remarks>Property values must be immutable. Validators must be free of mutation.</remarks>
public sealed class PropertyMetadata<T>
{
    public PropertyMetadata(T defaultValue, PropertyEffects effects = PropertyEffects.None,
        Func<T, bool>? validate = null)
        : this(defaultValue, effects, validate, PropertyValueOptions.None) { }

    public PropertyMetadata(T defaultValue, PropertyEffects effects, Func<T, bool>? validate,
        PropertyValueOptions valueOptions)
    {
        const PropertyEffects all = PropertyEffects.Measure | PropertyEffects.Arrange |
            PropertyEffects.Render | PropertyEffects.HitTest;
        if ((effects & ~all) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(effects));
        }
        if ((valueOptions & ~(PropertyValueOptions.Styleable | PropertyValueOptions.Inherits)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(valueOptions));
        }

        DefaultValue = defaultValue;
        Effects = effects;
        Validate = validate;
        ValueOptions = valueOptions;
    }

    public T DefaultValue { get; }
    public PropertyEffects Effects { get; }
    public Func<T, bool>? Validate { get; }
    public PropertyValueOptions ValueOptions { get; }
    public bool IsAnimatable { get; init; }
}

public abstract class PropertyDefinition
{
    private static readonly Dictionary<(Type Owner, string Name), PropertyDefinition> Registry = [];
    private static readonly Dictionary<Type, PropertyDefinition[]> LayeredRegistry = [];
    private static readonly object RegistryLock = new();

    internal PropertyDefinition(string name, Type ownerType, Type targetType, Type valueType,
        object? defaultValue, PropertyEffects effects, bool attached, bool readOnly, PropertyValueOptions valueOptions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        OwnerType = ownerType;
        TargetType = targetType;
        ValueType = valueType;
        DefaultValue = defaultValue;
        Effects = effects;
        IsAttached = attached;
        IsReadOnly = readOnly;
        ValueOptions = valueOptions;
    }

    public string Name { get; }
    public Type OwnerType { get; }
    public Type TargetType { get; }
    public Type ValueType { get; }
    public object? DefaultValue { get; }
    public PropertyEffects Effects { get; }
    public bool IsAttached { get; }
    public bool IsReadOnly { get; }
    public PropertyValueOptions ValueOptions { get; }

    internal abstract bool ValuesEqual(object? first, object? second);
    internal abstract bool IsAnimatable { get; }
    internal abstract void ValidateFor(PropertyObject owner, object? value, bool validateMetadata);

    /// <summary>Initializes the target hierarchy and returns its applicable registered properties.</summary>
    /// <remarks>External attached-property owners participate once their descriptors are registered.</remarks>
    public static IReadOnlyList<PropertyDefinition> GetRegisteredProperties(Type targetType)
    {
        ArgumentNullException.ThrowIfNull(targetType);
        if (!typeof(PropertyObject).IsAssignableFrom(targetType) || targetType.ContainsGenericParameters)
        {
            throw new ArgumentException("A closed PropertyObject type is required.", nameof(targetType));
        }

        var hierarchy = new Stack<Type>();
        for (Type? current = targetType; current is not null && current != typeof(PropertyObject);
            current = current.BaseType)
        {
            hierarchy.Push(current);
        }

        // Run constructors outside the registry lock. Registration can occur in those constructors.
        while (hierarchy.TryPop(out Type? current))
        {
            RuntimeHelpers.RunClassConstructor(current.TypeHandle);
        }

        lock (RegistryLock)
        {
            PropertyDefinition[] applicable = Registry.Values
                .Where(definition => definition.TargetType.IsAssignableFrom(targetType)).ToArray();
            Array.Sort(applicable, Compare);
            return Array.AsReadOnly(applicable);
        }
    }

    internal static int Compare(PropertyDefinition first, PropertyDefinition second)
    {
        int assembly = StringComparer.Ordinal.Compare(first.OwnerType.Assembly.GetName().Name,
            second.OwnerType.Assembly.GetName().Name);
        if (assembly != 0) { return assembly; }

        int type = StringComparer.Ordinal.Compare(first.OwnerType.FullName, second.OwnerType.FullName);
        return type != 0 ? type : StringComparer.Ordinal.Compare(first.Name, second.Name);
    }

    internal static PropertyDefinition[] GetLayeredProperties(Type targetType)
    {
        lock (RegistryLock)
        {
            if (LayeredRegistry.TryGetValue(targetType, out PropertyDefinition[]? properties)) { return properties; }
        }
        _ = GetRegisteredProperties(targetType);
        lock (RegistryLock)
        {
            PropertyDefinition[] properties = Registry.Values.Where(definition =>
                definition.ValueOptions != PropertyValueOptions.None &&
                definition.TargetType.IsAssignableFrom(targetType)).ToArray();
            Array.Sort(properties, Compare);
            LayeredRegistry[targetType] = properties;
            return properties;
        }
    }

    internal void Register()
    {
        lock (RegistryLock)
        {
            if (!Registry.TryAdd((OwnerType, Name), this))
            {
                throw new InvalidOperationException($"Property '{OwnerType.FullName}.{Name}' is already registered.");
            }
            if (ValueOptions != PropertyValueOptions.None) { LayeredRegistry.Clear(); }
        }
    }
}

public sealed class Property<T> : PropertyDefinition
{
    private Property(string name, Type owner, Type target, PropertyMetadata<T> metadata,
        bool attached, bool readOnly)
        : base(name, owner, target, typeof(T), metadata.DefaultValue, metadata.Effects, attached, readOnly,
            metadata.ValueOptions)
    {
        Metadata = metadata;
        PropertyObject.Validate(() => VerifyValue(metadata.DefaultValue));
        Register();
    }

    public PropertyMetadata<T> Metadata { get; }
    internal override bool IsAnimatable => Metadata.IsAnimatable;

    public static Property<T> Register<TOwner>(string name, PropertyMetadata<T> metadata)
        where TOwner : PropertyObject =>
        new(name, typeof(TOwner), typeof(TOwner), metadata ?? throw new ArgumentNullException(nameof(metadata)),
            attached: false, readOnly: false);

    public static Property<T> RegisterAttached<TOwner, TTarget>(string name, PropertyMetadata<T> metadata)
        where TOwner : PropertyObject where TTarget : PropertyObject =>
        new(name, typeof(TOwner), typeof(TTarget), metadata ?? throw new ArgumentNullException(nameof(metadata)),
            attached: true, readOnly: false);

    public static PropertyKey<T> RegisterReadOnly<TOwner>(string name, PropertyMetadata<T> metadata)
        where TOwner : PropertyObject =>
        new(new(name, typeof(TOwner), typeof(TOwner), metadata ?? throw new ArgumentNullException(nameof(metadata)),
            attached: false, readOnly: true));

    internal void VerifyValue(T value)
    {
        if (Metadata.Validate is { } validate && !validate(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), $"Invalid value for '{Name}'.");
        }
    }

    internal override bool ValuesEqual(object? first, object? second) =>
        EqualityComparer<T>.Default.Equals((T)first!, (T)second!);

    internal override void ValidateFor(PropertyObject owner, object? value, bool validateMetadata)
    {
        if (validateMetadata) { VerifyValue((T)value!); }
        owner.ValidateInstanceValue(this, (T)value!);
    }
}

public sealed class PropertyKey<T>
{
    internal PropertyKey(Property<T> property) => Property = property;
    public Property<T> Property { get; }
}

public readonly record struct LocalPropertyValue(PropertyDefinition Property, object? Value);

public readonly record struct PropertyChange(PropertyDefinition Property,
    object? OldValue, object? NewValue, bool HadLocalValue, bool HasLocalValue);

/// <summary>A thread-owned object with typed authored properties.</summary>
/// <remarks>
/// Use immutable values and replace a value to publish edits. Keep mutable editing state outside
/// the property store and invalidate the owning visual explicitly when that external state changes.
/// </remarks>
public abstract partial class PropertyObject
{
    private const int MaximumCascadeChanges = 256;

    [ThreadStatic] private static int _validationDepth;
    [ThreadStatic] private static NotificationDrain? _drain;

    private readonly Thread _owner = Thread.CurrentThread;
    private Dictionary<PropertyDefinition, object?>? _values;
    private Action<PropertyObject, PropertyChange>? _propertyChanged;

    protected PropertyObject() { }

    public bool CheckAccess() => Thread.CurrentThread == _owner;

    public event Action<PropertyObject, PropertyChange>? PropertyChanged
    {
        add { VerifyAccess(); VerifyMutationAllowed(); _propertyChanged += value; }
        remove { VerifyAccess(); VerifyMutationAllowed(); _propertyChanged -= value; }
    }

    public T GetValue<T>(Property<T> property)
    {
        VerifyProperty(property);
        return (T)ReadEffective(property).Value!;
    }

    public PropertyValueSource GetValueSource(PropertyDefinition property)
    {
        VerifyProperty(property);
        return ReadEffective(property).Source;
    }

    public bool TryGetLocalValue<T>(Property<T> property, [MaybeNullWhen(false)] out T value)
    {
        VerifyProperty(property);
        if (ReadLocal(property, out object? stored))
        {
            value = (T)stored!;
            return true;
        }

        value = default;
        return false;
    }

    public void SetValue<T>(Property<T> property, T value) => Change(property, value, set: true, hasKey: false);

    public void ClearValue<T>(Property<T> property)
    {
        ArgumentNullException.ThrowIfNull(property);
        Change(property, property.Metadata.DefaultValue, set: false, hasKey: false);
    }

    public IReadOnlyList<LocalPropertyValue> GetAuthoredValues()
    {
        VerifyAccess();
        if (_values is null) { return Array.Empty<LocalPropertyValue>(); }

        LocalPropertyValue[] result = _values.Where(pair => !pair.Key.IsReadOnly)
            .Select(pair => new LocalPropertyValue(pair.Key, pair.Value)).ToArray();
        Array.Sort(result, (first, second) => PropertyDefinition.Compare(first.Property, second.Property));
        return Array.AsReadOnly(result);
    }

    protected void SetValue<T>(PropertyKey<T> key, T value)
    {
        ArgumentNullException.ThrowIfNull(key);
        Change(key.Property, value, set: true, hasKey: true);
    }

    protected void ClearValue<T>(PropertyKey<T> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Change(key.Property, key.Property.Metadata.DefaultValue, set: false, hasKey: true);
    }

    protected virtual void ValidatePropertyValue<T>(Property<T> property, T value) { }
    internal void ValidateInstanceValue<T>(Property<T> property, T value) => ValidatePropertyValue(property, value);

    protected virtual void OnPropertyChanged(PropertyChange change) { }

    internal virtual void OnEffectivePropertyChanged(PropertyDefinition property) { }

    internal void VerifyAccess()
    {
        if (!CheckAccess())
        {
            throw new InvalidOperationException("The object belongs to another thread.");
        }
    }

    internal static void VerifyMutationAllowed()
    {
        if (_validationDepth != 0)
        {
            throw new InvalidOperationException("Retained state cannot change during property validation.");
        }
    }

    internal static void Validate(Action validate)
    {
        _validationDepth++;
        try { validate(); }
        finally { _validationDepth--; }
    }

    private void VerifyProperty(PropertyDefinition property)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(property);
        if (!property.TargetType.IsInstanceOfType(this))
        {
            throw new ArgumentException($"Property '{property.Name}' does not apply to this object.", nameof(property));
        }
    }

    private void Change<T>(Property<T> property, T value, bool set, bool hasKey)
    {
        VerifyProperty(property);
        VerifyMutationAllowed();
        if (property.IsReadOnly && !hasKey)
        {
            throw new InvalidOperationException($"Property '{property.Name}' is read-only.");
        }
        if (property.ValueOptions != PropertyValueOptions.None || NeedsPropertyBatch ||
            _boundValues?.ContainsKey(property) == true || _animatedValues?.ContainsKey(property) == true ||
            (this is Visual visual && visual.AffectsValueCascade(property)))
        {
            ApplyEdits([new(this, property, value, set, hasKey)]);
            return;
        }

        bool hadLocal = ReadCommittedLocal(property, out object? stored);
        T old = hadLocal ? (T)stored! : property.Metadata.DefaultValue;
        bool equal;
        _validationDepth++;
        try
        {
            equal = EqualityComparer<T>.Default.Equals(old, value);
            if (hadLocal == set && (!set || equal)) { return; }
            property.VerifyValue(value);
            ValidatePropertyValue(property, value);
        }
        finally { _validationDepth--; }
        CommitNotifications([new(this, new(property, old, value, hadLocal, set), !equal)], () =>
        {
            if (set) { (_values ??= [])[property] = value; }
            else { _values!.Remove(property); }
        }, admit: true, beforeNotifications: _inspectionChanged is null ? null : PublishInspection);
    }

    private static void CommitNotifications(List<PropertyNotification> changes, Action commit, bool admit,
        Action? beforeNotifications)
    {
        NotificationDrain drain = _drain ??= new();
        if (admit && drain.Admitted == MaximumCascadeChanges)
        {
            throw new InvalidOperationException("The property notification cascade exceeded 256 committed changes.");
        }
        drain.Pending.EnsureCapacity(drain.Pending.Count + changes.Count);
        commit();
        if (admit) { drain.Admitted++; }
        foreach (PropertyNotification change in changes)
        {
            drain.Pending.Enqueue((change.Owner, change.Change));
        }
        bool outer = !drain.Active;
        drain.Active = true;
        Exception? deliveryFailure = null;
        InteractionDispatch interaction = InteractionDispatch.Current;
        if (outer) { interaction.Enter(); }
        try
        {
            foreach (PropertyNotification change in changes)
            {
                if (!change.AffectsValue) { continue; }
                try { change.Owner.OnEffectivePropertyChanged(change.Change.Property); }
                catch (Exception failure) { CallbackFailures.Record(ref drain.Failure, failure); }
            }
            if (beforeNotifications is not null)
            {
                try { beforeNotifications(); }
                catch (Exception failure) { CallbackFailures.Record(ref drain.Failure, failure); }
            }

            if (outer)
            {
                while (drain.Pending.TryDequeue(out var notification))
                {
                    notification.Owner.Notify(notification.Change, ref drain.Failure);
                }
            }
        }
        finally
        {
            if (outer)
            {
                deliveryFailure = drain.Failure;
                drain.Reset();
                interaction.Exit(ref deliveryFailure);
            }
        }

        if (outer) { CallbackFailures.Throw(deliveryFailure); }
    }

    private void Notify(PropertyChange change, ref Exception? failure)
    {
        var observers = _propertyChanged;
        try { OnPropertyChanged(change); }
        catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }

        if (observers is null) { return; }

        foreach (var observer in Delegate.EnumerateInvocationList(observers))
        {
            try { observer(this, change); }
            catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
        }
    }

    private sealed class NotificationDrain
    {
        internal readonly Queue<(PropertyObject Owner, PropertyChange Change)> Pending = new();
        internal int Admitted;
        internal Exception? Failure;
        internal bool Active;

        internal void Reset()
        {
            Pending.Clear();
            Admitted = 0;
            Failure = null;
            Active = false;
        }
    }
}
