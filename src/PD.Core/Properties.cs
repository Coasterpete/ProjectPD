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

/// <summary>Default, validation, and update effects for an authored property.</summary>
/// <remarks>Property values must be immutable. Validators must be free of mutation.</remarks>
public sealed class PropertyMetadata<T>
{
    public PropertyMetadata(T defaultValue, PropertyEffects effects = PropertyEffects.None,
        Func<T, bool>? validate = null)
    {
        const PropertyEffects all = PropertyEffects.Measure | PropertyEffects.Arrange |
            PropertyEffects.Render | PropertyEffects.HitTest;
        if ((effects & ~all) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(effects));
        }

        DefaultValue = defaultValue;
        Effects = effects;
        Validate = validate;
    }

    public T DefaultValue { get; }
    public PropertyEffects Effects { get; }
    public Func<T, bool>? Validate { get; }
}

public abstract class PropertyDefinition
{
    private static readonly Dictionary<(Type Owner, string Name), PropertyDefinition> Registry = [];
    private static readonly object RegistryLock = new();

    internal PropertyDefinition(string name, Type ownerType, Type targetType, Type valueType,
        object? defaultValue, PropertyEffects effects, bool attached, bool readOnly)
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
    }

    public string Name { get; }
    public Type OwnerType { get; }
    public Type TargetType { get; }
    public Type ValueType { get; }
    public object? DefaultValue { get; }
    public PropertyEffects Effects { get; }
    public bool IsAttached { get; }
    public bool IsReadOnly { get; }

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

    internal void Register()
    {
        lock (RegistryLock)
        {
            if (!Registry.TryAdd((OwnerType, Name), this))
            {
                throw new InvalidOperationException($"Property '{OwnerType.FullName}.{Name}' is already registered.");
            }
        }
    }
}

public sealed class Property<T> : PropertyDefinition
{
    private Property(string name, Type owner, Type target, PropertyMetadata<T> metadata,
        bool attached, bool readOnly)
        : base(name, owner, target, typeof(T), metadata.DefaultValue, metadata.Effects, attached, readOnly)
    {
        Metadata = metadata;
        PropertyObject.Validate(() => VerifyValue(metadata.DefaultValue));
        Register();
    }

    public PropertyMetadata<T> Metadata { get; }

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
public abstract class PropertyObject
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

    public T GetValue<T>(Property<T> property) =>
        TryGetLocalValue(property, out T? value) ? value! : property.Metadata.DefaultValue;

    public bool TryGetLocalValue<T>(Property<T> property, [MaybeNullWhen(false)] out T value)
    {
        VerifyProperty(property);
        if (_values is not null && _values.TryGetValue(property, out object? stored))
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

        object? stored = null;
        bool hadLocal = _values is not null && _values.TryGetValue(property, out stored);
        if (!set && !hadLocal) { return; }

        T old = hadLocal ? (T)stored! : property.Metadata.DefaultValue;
        bool equal;
        _validationDepth++;
        try
        {
            equal = EqualityComparer<T>.Default.Equals(old, value);
            if (equal && hadLocal == set) { return; }

            property.VerifyValue(value);
            ValidatePropertyValue(property, value);
        }
        finally { _validationDepth--; }

        NotificationDrain drain = _drain ??= new();
        if (drain.Admitted == MaximumCascadeChanges)
        {
            throw new InvalidOperationException("The property notification cascade exceeded 256 committed changes.");
        }

        object? next = set ? value : property.DefaultValue;
        drain.Pending.EnsureCapacity(drain.Pending.Count + 1);
        if (set) { (_values ??= [])[property] = next; }
        else { _values!.Remove(property); }

        drain.Admitted++;
        drain.Pending.Enqueue((this, new(property, hadLocal ? stored : property.DefaultValue, next, hadLocal, set)));
        bool outer = !drain.Active;
        drain.Active = true;
        Exception? deliveryFailure = null;
        InteractionDispatch interaction = InteractionDispatch.Current;
        if (outer) { interaction.Enter(); }
        try
        {
            if (!equal)
            {
                try { OnEffectivePropertyChanged(property); }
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
