using System.Collections.Immutable;
using PD.Controls;
using A = Avalonia.Controls;

namespace PD.Designer;

internal sealed record DesignNode(DesignElement Element, Guid ParentId, DesignChild? Edge, DesignSlotDescriptor Slot);

internal sealed class DesignModel(DesignResources resources)
{
    internal DesignResources Resources { get; } = resources;
    internal Dictionary<Guid, DesignNode> Nodes { get; } = [];
    internal HashSet<string> Names { get; } = new(StringComparer.Ordinal);

    internal static DesignModel Read(DesignDocument document, DesignControlRegistry registry, DesignResources? reusable = null,
        DesignDocument? sharedLibrary = null, DesignModel? previous = null)
    {
        DesignDocument scoped = DesignApplicationFeatures.WithLibrary(document, sharedLibrary);
        var model = new DesignModel(reusable?.Fork(scoped) ?? new DesignResources(scoped, registry));
        if (document.Window is not { } window || document.Id == Guid.Empty || window.Id == Guid.Empty ||
            document.Id == window.Id || window.ClientSize.Width <= 0 || window.ClientSize.Height <= 0)
        {
            throw new DesignRejection("A design needs distinct document and window IDs and a positive client size.");
        }

        if (previous != null)
        {
            model.Nodes.EnsureCapacity(previous.Nodes.Count);
            model.Names.EnsureCapacity(previous.Names.Count);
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
        model.Resources.Validate();
        ValidateWindow(window, model.Resources);

        var handlers = new HashSet<string>(StringComparer.Ordinal);
        ReadHandlers(window.EventHandlers, registry.WindowEvents);
        if (window.Content is { } content) { Visit(content, window.Id, null, DesignValues.WindowSlot, 1); }
        if (handlers.Overlaps(model.Names))
        {
            throw new DesignRejection("A handler name conflicts with a window or element name.");
        }
        DesignApplicationFeatures.Validate(document, model, registry);
        return model;

        void Visit(DesignElement element, Guid parent, DesignChild? edge, DesignSlotDescriptor slot, int depth)
        {
            if (depth > 64 || model.Nodes.Count >= 10_000) { throw new DesignRejection("The design exceeds its element count or depth limit."); }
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
            if (element.Properties.ContainsKey(BuiltInDesignControls.Left) && element.Properties.ContainsKey(BuiltInDesignControls.Right) ||
                element.Properties.ContainsKey(BuiltInDesignControls.Top) && element.Properties.ContainsKey(BuiltInDesignControls.Bottom))
            { throw new DesignRejection("Choose one Canvas anchor per axis."); }
            var descriptor = registry.Get(element.TypeId);
            if (element.TypeId == "pd.menu-item" && slot.Id != "items" ||
                element.TypeId == "pd.context-menu" && slot.Id != "context-menu")
            {
                throw new DesignRejection($"'{descriptor.DisplayName}' needs its corresponding menu slot.");
            }
            if (element.TypeId == "pd.menu-item" && !element.Children.IsEmpty &&
                DesignApplicationFeatures.Read(element.Properties, "kind", MenuItemKind.Command) == MenuItemKind.Separator)
            {
                throw new DesignRejection("A menu separator cannot contain child items.");
            }
            if (element.PlotResourceId is Guid plot)
            {
                var value = model.Resources.Get(plot);
                if (typeof(GraphEditor).IsAssignableFrom(descriptor.RuntimeType) ? value is not CompiledGraph :
                    !typeof(TimelineEditor).IsAssignableFrom(descriptor.RuntimeType) || value is not CompiledTimeline)
                {
                    throw new DesignRejection("The resource does not match the graph or timeline control.");
                }
            }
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
                object? resolved = model.Resources.Resolve(property.Value, definition.ValueType);
                if (definition.Validate is { } validate && !validate(resolved))
                {
                    throw new DesignRejection($"Property '{property.Key}' has a value outside its valid range.");
                }
            }
            ReadHandlers(element.EventHandlers, descriptor.Events);

            if (element.Children.IsEmpty) { return; }
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (DesignChild child in element.Children)
            {
                DesignSlotDescriptor? childSlot = null;
                if (child != null)
                {
                    foreach (var candidate in descriptor.Slots)
                    {
                        if (candidate.Id == child.SlotId) { childSlot = candidate; break; }
                    }
                }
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
                    _ = model.Resources.Resolve(assignment.Value, definition.ValueType);
                }
                Visit(child.Element, element.Id, child, childSlot, depth + 1);
            }
        }

        void ReadHandlers(System.Collections.Immutable.ImmutableDictionary<string, string> declarations,
            System.Collections.Immutable.ImmutableArray<DesignEventDescriptor> events)
        {
            foreach (var entry in declarations)
            {
                if (entry.Value is null || !DesignValues.IsIdentifier(entry.Value) ||
                    !events.Any(item => item.Id == entry.Key))
                {
                    throw new DesignRejection($"Invalid handler declaration for '{entry.Key}'.");
                }
                handlers.Add(entry.Value);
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

    /// <summary>The properties an element can author in its slot: its own, then the attached properties of the slot's layout.</summary>
    internal static IEnumerable<DesignPropertyDescriptor> ApplicableProperties(DesignControlDescriptor descriptor, DesignSlotDescriptor slot) =>
        descriptor.Properties.Concat(BuiltInDesignControls.Attached.Where(item => descriptor.Properties.All(own => own.Id != item.Id)))
            .Where(item => BuiltInDesignControls.Applies(item.Id, slot.Layout));

    internal DesignNode Get(Guid id) =>
        Nodes.TryGetValue(id, out var node) ? node : throw new DesignRejection("The selected element no longer exists.");

    internal bool Contains(Guid id, Guid windowId) => id == windowId || Nodes.ContainsKey(id);

    internal void ValidateRelationships(DesignDocument document, DesignControlRegistry registry)
    {
        foreach (var node in Nodes.Values)
        {
            var element = node.Element;
            var properties = element.Properties;
            var resources = Resources;
            var runtimeType = registry.Get(element.TypeId).RuntimeType;
            CheckExtent("min-width", "max-width");
            CheckExtent("min-height", "max-height");
            if (typeof(A.Primitives.RangeBase).IsAssignableFrom(runtimeType) || typeof(NumericUpDown).IsAssignableFrom(runtimeType))
            {
                double min = Read(properties, "minimum", resources, 0d);
                double max = Read(properties, "maximum", resources, 100d);
                if (min > max || !double.IsFinite(max - min))
                {
                    throw new DesignRejection($"Element {element.Id} has invalid range endpoints.");
                }
            }
            if (element.TypeId == "pd.grid")
            {
                var rows = Read(properties, "rows", resources, ImmutableArray<GridTrack>.Empty);
                var columns = Read(properties, "columns", resources, ImmutableArray<GridTrack>.Empty);
                foreach (var child in element.Children)
                {
                    CheckTrack(child.Element, BuiltInDesignControls.Row, BuiltInDesignControls.RowSpan, Math.Max(1, rows.Length));
                    CheckTrack(child.Element, BuiltInDesignControls.Column, BuiltInDesignControls.ColumnSpan, Math.Max(1, columns.Length));
                }
            }

            void CheckExtent(string minId, string maxId)
            {
                double min = Read(properties, minId, resources, 0d);
                double? max = Read<double?>(properties, maxId, resources, null);
                if (min < 0 || max < min) { throw new DesignRejection($"Element {element.Id} has invalid size limits."); }
            }

            void CheckTrack(DesignElement child, string positionId, string spanId, int count)
            {
                int position = Read(child.Properties, positionId, resources, 0);
                int span = Read(child.Properties, spanId, resources, 1);
                if (position < 0 || position >= count || span < 1 || span > count - position)
                {
                    throw new DesignRejection($"Grid child {child.Id} has a cell or span outside the authored tracks.");
                }
            }
        }
    }

    internal void ValidateBuiltInProperties(DesignDocument document, DesignControlRegistry builtIn)
    {
        foreach (var node in Nodes.Values)
        {
            if (node.Element.Properties.Count == 0 || !builtIn.TryGet(node.Element.TypeId, out var descriptor) ||
                node.Element.Properties.Keys.Any(key => FindProperty(descriptor!, node.Slot, key) is null)) { continue; }
            try
            {
                DesignRealization.ApplyProperties(descriptor!.CreateVisual(), node.Element, descriptor,
                    node.Slot, Resources);
            }
            catch (Exception error) when (error is DesignRejection or ArgumentException or InvalidOperationException)
            {
                throw new DesignRejection($"Element {node.Element.Id} ({node.Element.TypeId}): {error.Message}");
            }
        }
    }

    private static void ValidateWindow(DesignWindow window, DesignResources resources)
    {
        foreach (var assignment in window.Properties)
        {
            var property = DesignValues.WindowProperties.FirstOrDefault(item => item.Id == assignment.Key);
            if (property is null || assignment.Value is null)
            {
                throw new DesignRejection($"Unknown window property '{assignment.Key}'.");
            }
            object? value = resources.Resolve(assignment.Value, property.ValueType);
            if ((assignment.Key == "title" && (value is null || value is string title && title.Contains('\0'))) ||
                (value is WindowSize size && (size.Width <= 0 || size.Height <= 0)))
            {
                throw new DesignRejection($"Invalid value for '{property.DisplayName}'.");
            }
        }
        var minimum = Read<WindowSize?>(window.Properties, "minimum-client-size", resources, null);
        var maximum = Read<WindowSize?>(window.Properties, "maximum-client-size", resources, null);
        if (minimum is { } min && (window.ClientSize.Width < min.Width || window.ClientSize.Height < min.Height) ||
            maximum is { } max && (window.ClientSize.Width > max.Width || window.ClientSize.Height > max.Height))
        {
            throw new DesignRejection("The client size must lie within the window size limits.");
        }
    }

    private static T Read<T>(ImmutableDictionary<string, DesignValue> entries, string key, DesignResources resources, T fallback) =>
        entries.TryGetValue(key, out var value) ? resources.Resolve<T>(value) : fallback;

    private void AddName(string? name, bool required = false)
    {
        if (name is null && !required) { return; }
        if (name is null || !DesignValues.IsIdentifier(name)) { throw new DesignRejection(DesignValues.IdentifierError(name)); }
        if (!Names.Add(name)) { throw new DesignRejection($"The name '{name}' is already used in this design."); }
    }
}
