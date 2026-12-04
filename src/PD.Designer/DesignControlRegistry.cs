using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;

namespace PD.Designer;

public enum DesignLayoutKind { Single, Canvas, Stack, Grid, Overlay, Dock, Ordered }

public sealed record DesignPropertyDescriptor(string Id, string DisplayName, PropertyDefinition Property);

public sealed record DesignSlotPropertyDescriptor(
    string Id, string DisplayName, Type ValueType, object? DefaultValue);

public sealed record DesignEventDescriptor(string Id, string DisplayName)
{
    public Type? HandlerEventArgsType { get; init; }
}
public sealed record DesignSlotChild(DesignChild Child, LayoutElement Visual);

public sealed record DesignSlotDescriptor(
    string Id, DesignLayoutKind Layout, int? Capacity,
    ImmutableArray<DesignSlotPropertyDescriptor> Properties,
    Action<LayoutElement, ImmutableArray<DesignSlotChild>> AttachChildren,
    Func<DesignElement, bool>? Accepts = null);

public sealed record DesignControlDescriptor(
    string TypeId, string DisplayName, string Category, Type RuntimeType,
    Func<LayoutElement> CreateVisual, ImmutableArray<DesignPropertyDescriptor> Properties,
    ImmutableArray<DesignSlotDescriptor> Slots, ImmutableArray<DesignEventDescriptor> Events,
    ControlIcon? Icon = null, Size2D? InitialCanvasSize = null,
    Func<DesignElement>? CreateInitialTemplate = null);

public sealed class DesignControlRegistry
{
    private readonly ImmutableDictionary<string, DesignControlDescriptor> _descriptors;

    public DesignControlRegistry(IEnumerable<DesignControlDescriptor> descriptors) : this(descriptors, false) { }

    private DesignControlRegistry(IEnumerable<DesignControlDescriptor> descriptors, bool isBuiltIn)
    {
        IsBuiltIn = isBuiltIn;
        ArgumentNullException.ThrowIfNull(descriptors);
        var entries = ImmutableDictionary.CreateBuilder<string, DesignControlDescriptor>(StringComparer.Ordinal);
        foreach (DesignControlDescriptor descriptor in descriptors)
        {
            Validate(descriptor);
            if (!entries.TryAdd(descriptor.TypeId, descriptor))
            {
                throw new ArgumentException($"Control type '{descriptor.TypeId}' is already registered.", nameof(descriptors));
            }
        }
        _descriptors = entries.ToImmutable();
    }

    internal bool IsBuiltIn { get; }

    public static DesignControlRegistry CreateBuiltIn() => new(BuiltInDesignControls.Descriptors(), true);
    internal static DesignControlRegistry CreateApplicationCatalog() =>
        new(BuiltInDesignControls.ApplicationDescriptors(), true);

    public ImmutableArray<DesignEventDescriptor> WindowEvents { get; } =
    [
        new("closing", "Closing") { HandlerEventArgsType = typeof(WindowClosingEventArgs) },
        new("closed", "Closed") { HandlerEventArgsType = typeof(EventArgs) },
        new("size-changed", "Size changed") { HandlerEventArgsType = typeof(WindowSizeChangedEventArgs) },
        new("scale-changed", "Scale changed") { HandlerEventArgsType = typeof(WindowScaleChangedEventArgs) }
    ];

    public DesignControlRegistry With(DesignControlDescriptor descriptor) => new(_descriptors.Values.Append(descriptor));

    public bool TryGet(string typeId, out DesignControlDescriptor? descriptor) =>
        _descriptors.TryGetValue(typeId, out descriptor);

    public ImmutableArray<DesignControlDescriptor> Search(string? query = null, string? category = null)
    {
        string term = query?.Trim() ?? "";
        return _descriptors.Values.Where(control =>
            (category is null || control.Category.Equals(category, StringComparison.OrdinalIgnoreCase)) &&
            (control.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             control.Category.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             control.TypeId.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(control => control.Category, StringComparer.Ordinal)
            .ThenBy(control => control.DisplayName, StringComparer.Ordinal)
            .ThenBy(control => control.TypeId, StringComparer.Ordinal)
            .ToImmutableArray();
    }

    internal DesignControlDescriptor Get(string id) =>
        TryGet(id, out var descriptor) ? descriptor! : throw new DesignRejection($"Unknown control type '{id}'.");

    private static void Validate(DesignControlDescriptor control)
    {
        ArgumentNullException.ThrowIfNull(control);
        ArgumentException.ThrowIfNullOrWhiteSpace(control.TypeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(control.DisplayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(control.Category);
        ArgumentNullException.ThrowIfNull(control.RuntimeType);
        ArgumentNullException.ThrowIfNull(control.CreateVisual);
        if (!typeof(LayoutElement).IsAssignableFrom(control.RuntimeType) || control.RuntimeType.IsAbstract ||
            control.RuntimeType.ContainsGenericParameters || control.Properties.IsDefault ||
            control.Slots.IsDefault || control.Events.IsDefault)
        {
            throw new ArgumentException("A control needs a concrete layout type and initialized descriptors.", nameof(control));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var properties = new HashSet<PropertyDefinition>();
        foreach (DesignPropertyDescriptor property in control.Properties)
        {
            ArgumentNullException.ThrowIfNull(property);
            ArgumentNullException.ThrowIfNull(property.Property);
            ArgumentException.ThrowIfNullOrWhiteSpace(property.DisplayName);
            if (string.IsNullOrWhiteSpace(property.Id) || !ids.Add(property.Id) ||
                !properties.Add(property.Property) || !property.Property.TargetType.IsAssignableFrom(control.RuntimeType) ||
                property.Property.IsReadOnly || !DesignValues.Supports(property.Property.ValueType))
            {
                throw new ArgumentException($"Invalid authored property '{property.Id}' for '{control.TypeId}'.", nameof(control));
            }
        }

        ids.Clear();
        foreach (DesignSlotDescriptor slot in control.Slots)
        {
            ArgumentNullException.ThrowIfNull(slot);
            if (string.IsNullOrWhiteSpace(slot.Id) || !ids.Add(slot.Id) || !Enum.IsDefined(slot.Layout) ||
                slot.Capacity is <= 0 || (slot.Layout == DesignLayoutKind.Single && slot.Capacity != 1) ||
                slot.AttachChildren is null || slot.Properties.IsDefault)
            {
                throw new ArgumentException($"Invalid child slot '{slot.Id}' for '{control.TypeId}'.", nameof(control));
            }
            var slotIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (DesignSlotPropertyDescriptor property in slot.Properties)
            {
                ArgumentNullException.ThrowIfNull(property);
                ArgumentException.ThrowIfNullOrWhiteSpace(property.DisplayName);
                if (string.IsNullOrWhiteSpace(property.Id) || !slotIds.Add(property.Id) ||
                    !DesignValues.Supports(property.ValueType) ||
                    !DesignValues.Accepts(property.ValueType, property.DefaultValue))
                {
                    throw new ArgumentException($"Invalid slot property '{property.Id}'.", nameof(control));
                }
            }
        }

        ids.Clear();
        foreach (DesignEventDescriptor designEvent in control.Events)
        {
            ArgumentNullException.ThrowIfNull(designEvent);
            if (string.IsNullOrWhiteSpace(designEvent.Id) || !ids.Add(designEvent.Id) ||
                string.IsNullOrWhiteSpace(designEvent.DisplayName) ||
                (designEvent.HandlerEventArgsType is { } args &&
                 (!typeof(EventArgs).IsAssignableFrom(args) || args.ContainsGenericParameters)))
            {
                throw new ArgumentException("Invalid event descriptor.", nameof(control));
            }
        }
    }
}
