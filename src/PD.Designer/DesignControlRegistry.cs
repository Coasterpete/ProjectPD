using System.Collections.Immutable;
using AvaloniaControl = Avalonia.Controls.Control;

namespace PD.Designer;

public enum DesignLayoutKind { Single, Canvas, Stack, Grid, Overlay, Dock, Ordered }

/// <summary>How an authored property reaches the realized Avalonia control and the generated C#.</summary>
public abstract record DesignPropertyTarget
{
    private protected DesignPropertyTarget() { }

    /// <summary>An instance CLR property of the realized control, such as <c>Width</c> or <c>Content</c>.</summary>
    public sealed record Member(string Name) : DesignPropertyTarget;

    /// <summary>An attached property set through a static <c>Owner.SetName(control, value)</c> accessor.</summary>
    public sealed record Attached(Type Owner, string Name) : DesignPropertyTarget;

    /// <summary>A mapping that needs more than one assignment, such as grid tracks, items, fonts or transforms.</summary>
    public sealed record Composite(string Kind) : DesignPropertyTarget;

    /// <summary>
    /// A legacy value with no Avalonia equivalent. It is validated, preserved verbatim and reported, but not realized.
    /// </summary>
    public sealed record Preserved(string Reason) : DesignPropertyTarget;
}

public sealed record DesignPropertyDescriptor(string Id, string DisplayName, Type ValueType, object? DefaultValue = null)
{
    public DesignPropertyTarget Target { get; init; } = new DesignPropertyTarget.Preserved("This property has no Avalonia equivalent.");
    public Func<object?, bool>? Validate { get; init; }
    public bool IsAnimatable { get; init; }

    /// <summary>
    /// When true, an absent value realizes <see cref="DefaultValue"/> instead of the Avalonia default, because the
    /// legacy control's default differs from the Avalonia control that now realizes it.
    /// </summary>
    public bool RealizeDefault { get; init; }

    /// <summary>The member name shown in the inspector and used by generated C#.</summary>
    public string Name => Target switch
    {
        DesignPropertyTarget.Member member => member.Name,
        DesignPropertyTarget.Attached attached => attached.Owner.Name + "." + attached.Name,
        _ => DisplayName
    };

    public bool IsRealized => Target is not DesignPropertyTarget.Preserved;

    /// <summary>Compatibility with code written against the legacy property definitions.</summary>
    internal DesignPropertyDescriptor Property => this;
}

public sealed record DesignSlotPropertyDescriptor(string Id, string DisplayName, Type ValueType, object? DefaultValue);

public sealed record DesignEventDescriptor(string Id, string DisplayName)
{
    /// <summary>The event arguments type of the generated handler signature.</summary>
    public Type? HandlerEventArgsType { get; init; }

    /// <summary>The CLR event connected by generated code, or null when the legacy event has no Avalonia equivalent.</summary>
    public string? ClrEvent { get; init; }
}

public sealed record DesignSlotChild(DesignChild Child, AvaloniaControl Visual);

public sealed record DesignSlotDescriptor(
    string Id, DesignLayoutKind Layout, int? Capacity,
    ImmutableArray<DesignSlotPropertyDescriptor> Properties,
    Action<AvaloniaControl, ImmutableArray<DesignSlotChild>> AttachChildren,
    Func<DesignElement, bool>? Accepts = null);

public sealed record DesignControlDescriptor(
    string TypeId, string DisplayName, string Category, Type RuntimeType,
    Func<AvaloniaControl> CreateVisual, ImmutableArray<DesignPropertyDescriptor> Properties,
    ImmutableArray<DesignSlotDescriptor> Slots, ImmutableArray<DesignEventDescriptor> Events,
    ControlIcon? Icon = null, PD.Geometry.Size2D? InitialCanvasSize = null,
    Func<DesignElement>? CreateInitialTemplate = null)
{
    /// <summary>True when the realized type comes from ProjectPD rather than Avalonia.</summary>
    public bool RequiresProjectPD => RuntimeType.Assembly != typeof(AvaloniaControl).Assembly;
}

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
    internal static DesignControlRegistry CreateApplicationCatalog() => new(BuiltInDesignControls.ApplicationDescriptors(), true);

    public ImmutableArray<DesignEventDescriptor> WindowEvents { get; } =
    [
        new("opened", "Opened") { HandlerEventArgsType = typeof(EventArgs), ClrEvent = "Opened" },
        new("closing", "Closing") { HandlerEventArgsType = typeof(Avalonia.Controls.WindowClosingEventArgs), ClrEvent = "Closing" },
        new("closed", "Closed") { HandlerEventArgsType = typeof(EventArgs), ClrEvent = "Closed" },
        new("size-changed", "Size changed") { HandlerEventArgsType = typeof(Avalonia.Controls.SizeChangedEventArgs), ClrEvent = "SizeChanged" },
        new("scale-changed", "Scale changed") { HandlerEventArgsType = typeof(EventArgs), ClrEvent = "ScalingChanged" }
    ];

    public DesignControlRegistry With(DesignControlDescriptor descriptor) => new(_descriptors.Values.Append(descriptor));

    public IEnumerable<DesignControlDescriptor> All => _descriptors.Values;

    public bool TryGet(string typeId, out DesignControlDescriptor? descriptor) => _descriptors.TryGetValue(typeId, out descriptor);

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
        if (!typeof(AvaloniaControl).IsAssignableFrom(control.RuntimeType) || control.RuntimeType.IsAbstract ||
            control.RuntimeType.ContainsGenericParameters || control.Properties.IsDefault ||
            control.Slots.IsDefault || control.Events.IsDefault)
        {
            throw new ArgumentException("A control needs a concrete Avalonia control type and initialized descriptors.", nameof(control));
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (DesignPropertyDescriptor property in control.Properties)
        {
            ArgumentNullException.ThrowIfNull(property);
            ArgumentException.ThrowIfNullOrWhiteSpace(property.DisplayName);
            if (string.IsNullOrWhiteSpace(property.Id) || !ids.Add(property.Id) || !DesignValues.Supports(property.ValueType) ||
                !DesignValues.Accepts(property.ValueType, property.DefaultValue) || !AvaloniaRealization.CanTarget(control.RuntimeType, property))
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
                    !DesignValues.Supports(property.ValueType) || !DesignValues.Accepts(property.ValueType, property.DefaultValue))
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
                (designEvent.HandlerEventArgsType is { } args && (!typeof(EventArgs).IsAssignableFrom(args) || args.ContainsGenericParameters)))
            {
                throw new ArgumentException("Invalid event descriptor.", nameof(control));
            }
        }
    }
}
