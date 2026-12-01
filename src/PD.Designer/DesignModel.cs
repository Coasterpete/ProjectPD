using System.Collections.Immutable;
using PD.Platform;

namespace PD.Designer;

internal sealed record DesignNode(DesignElement Element, Guid ParentId, DesignChild? Edge, DesignSlotDescriptor Slot);

internal sealed class DesignModel
{
    internal Dictionary<Guid, DesignNode> Nodes { get; } = [];
    internal HashSet<string> Names { get; } = new(StringComparer.Ordinal);

    internal static DesignModel Read(DesignDocument document, DesignControlRegistry registry)
    {
        var model = new DesignModel();
        if (document.Window is not { } window || document.Id == Guid.Empty || window.Id == Guid.Empty ||
            document.Id == window.Id || window.ClientSize.Width <= 0 || window.ClientSize.Height <= 0)
        {
            throw new DesignRejection("A design needs distinct document and window IDs and a positive client size.");
        }

        model.AddName(window.Name, required: true);
        foreach (var resource in document.Resources)
        {
            if (string.IsNullOrWhiteSpace(resource.Key) || resource.Value is null)
            {
                throw new DesignRejection("Resources need a key and a typed literal.");
            }
            _ = DesignValues.ReadLiteral(resource.Value);
        }
        ValidateWindow(window, document.Resources);

        var handlers = new HashSet<string>(StringComparer.Ordinal);
        if (window.Content is { } content) { Visit(content, window.Id, null, DesignValues.WindowSlot); }
        if (handlers.Overlaps(model.Names))
        {
            throw new DesignRejection("A handler name conflicts with a window or element name.");
        }
        return model;

        void Visit(DesignElement element, Guid parent, DesignChild? edge, DesignSlotDescriptor slot)
        {
            if (element is null || element.Id == Guid.Empty || element.Id == document.Id || element.Id == window.Id ||
                !model.Nodes.TryAdd(element.Id, new(element, parent, edge, slot)))
            {
                throw new DesignRejection("Element identities must be unique and every element must have one owner.");
            }

            if (element.Children.IsDefault || element.Properties is null ||
                element.EventHandlers is null || element.Metadata is null)
            {
                throw new DesignRejection("Element collections must be initialized.");
            }
            model.AddName(element.Name);
            var descriptor = registry.Get(element.TypeId);
            if (slot.Accepts?.Invoke(element) == false)
            {
                throw new DesignRejection($"'{descriptor.DisplayName}' is incompatible with slot '{slot.Id}'.");
            }

            foreach (var property in element.Properties)
            {
                var definition = FindProperty(descriptor, slot, property.Key);
                if (definition is null || property.Value is null)
                {
                    throw new DesignRejection($"Property '{property.Key}' does not apply to '{descriptor.DisplayName}' here.");
                }
                _ = DesignValues.Resolve(property.Value, definition.Property.ValueType, document.Resources);
            }
            foreach (var entry in element.EventHandlers)
            {
                if (entry.Value is null || !DesignValues.IsIdentifier(entry.Value) ||
                    !descriptor.Events.Any(item => item.Id == entry.Key))
                {
                    throw new DesignRejection($"Invalid handler declaration for '{entry.Key}'.");
                }
                handlers.Add(entry.Value);
            }

            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (DesignChild child in element.Children)
            {
                var childSlot = child is null ? null : descriptor.Slots.FirstOrDefault(item => item.Id == child.SlotId);
                if (childSlot is null || child!.Properties is null)
                {
                    throw new DesignRejection($"'{descriptor.DisplayName}' does not have the requested child slot.");
                }

                int count = counts.GetValueOrDefault(childSlot.Id) + 1;
                if (count > childSlot.Capacity) { throw new DesignRejection($"Slot '{childSlot.Id}' is full."); }
                counts[childSlot.Id] = count;
                foreach (var assignment in child.Properties)
                {
                    var definition = childSlot.Properties.FirstOrDefault(item => item.Id == assignment.Key);
                    if (definition is null || assignment.Value is null)
                    {
                        throw new DesignRejection($"Property '{assignment.Key}' does not apply to slot '{childSlot.Id}'.");
                    }
                    _ = DesignValues.Resolve(assignment.Value, definition.ValueType, document.Resources);
                }
                Visit(child.Element, element.Id, child, childSlot);
            }
        }
    }

    internal static DesignPropertyDescriptor? FindProperty(
        DesignControlDescriptor descriptor, DesignSlotDescriptor slot, string property)
    {
        var declared = descriptor.Properties.FirstOrDefault(item => item.Id == property);
        if (!BuiltInDesignControls.Applies(property, slot.Layout)) { return null; }
        return declared ?? BuiltInDesignControls.Attached.FirstOrDefault(item => item.Id == property);
    }

    internal DesignNode Get(Guid id) =>
        Nodes.TryGetValue(id, out var node) ? node : throw new DesignRejection("The selected element no longer exists.");

    internal bool Contains(Guid id, Guid windowId) => id == windowId || Nodes.ContainsKey(id);

    private static void ValidateWindow(DesignWindow window, ImmutableDictionary<string, DesignValue> resources)
    {
        foreach (var assignment in window.Properties)
        {
            var property = DesignValues.WindowProperties.FirstOrDefault(item => item.Id == assignment.Key);
            if (property is null || assignment.Value is null)
            {
                throw new DesignRejection($"Unknown window property '{assignment.Key}'.");
            }
            object? value = DesignValues.Resolve(assignment.Value, property.ValueType, resources);
            if ((assignment.Key == "title" && value is null) ||
                (value is WindowSize size && (size.Width <= 0 || size.Height <= 0)))
            {
                throw new DesignRejection($"Invalid value for '{property.DisplayName}'.");
            }
        }
        var minimum = DesignValues.Read<WindowSize?>(window.Properties, "minimum-client-size", resources, null);
        var maximum = DesignValues.Read<WindowSize?>(window.Properties, "maximum-client-size", resources, null);
        if (minimum is { } min && (window.ClientSize.Width < min.Width || window.ClientSize.Height < min.Height) ||
            maximum is { } max && (window.ClientSize.Width > max.Width || window.ClientSize.Height > max.Height))
        {
            throw new DesignRejection("The client size must lie within the window size limits.");
        }
    }

    private void AddName(string? name, bool required = false)
    {
        if (name is null && !required) { return; }
        if (name is null || !DesignValues.IsIdentifier(name) || !Names.Add(name))
        {
            throw new DesignRejection($"'{name}' is reserved, invalid, or already used.");
        }
    }
}
