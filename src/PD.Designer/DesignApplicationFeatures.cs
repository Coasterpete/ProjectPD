using System.Collections.Immutable;
using PD.Controls;
using PD.Geometry;
using PD.Rendering.Images;
using A = Avalonia.Controls;

namespace PD.Designer;

internal static class DesignApplicationFeatures
{
    internal static DesignDocument WithLibrary(DesignDocument document, DesignDocument? library)
    {
        if (document.Features.SharedResourceIds.IsEmpty) { return document; }
        if (library is null || library.Id == document.Id || library.Window.Content is not null ||
            !library.Features.IsEmpty || !library.Resources.IsEmpty)
        {
            throw new DesignRejection("This form needs its project's resource-only library.");
        }
        var ids = new HashSet<Guid>();
        foreach (Guid id in document.Features.SharedResourceIds)
        {
            if (!ids.Add(id) || !library.ResourceLibrary.ContainsKey(id))
            {
                throw new DesignRejection($"Shared resource {id:D} is missing or was declared twice.");
            }
        }
        if (document.ResourceLibrary.Keys.Any(library.ResourceLibrary.ContainsKey))
        {
            throw new DesignRejection("A local resource identity conflicts with the shared library.");
        }
        var dependencies = new Dictionary<Guid, List<Guid>>();
        _ = DesignResourceEdits.Rewrite(library, value => value, (id, use) =>
        {
            if (use.OwnerKind == DesignResourceOwnerKind.Resource)
            {
                if (!dependencies.TryGetValue(use.OwnerId, out var entries)) { dependencies.Add(use.OwnerId, entries = []); }
                entries.Add(id);
            }
            return id;
        });
        var pending = new Stack<Guid>(ids);
        while (pending.TryPop(out Guid id))
        {
            if (!dependencies.TryGetValue(id, out var entries)) { continue; }
            foreach (Guid dependency in entries)
            {
                if (ids.Add(dependency))
                {
                    if (!library.ResourceLibrary.ContainsKey(dependency))
                    {
                        throw new DesignRejection($"Shared resource {id:D} depends on missing resource {dependency:D}.");
                    }
                    pending.Push(dependency);
                }
            }
        }
        return document with
        {
            ResourceLibrary = document.ResourceLibrary.AddRange(library.ResourceLibrary.Where(item => ids.Contains(item.Key))),
            AssetLicenses = library.AssetLicenses.SetItems(document.AssetLicenses)
        };
    }

    internal static void Validate(DesignDocument document, DesignModel model, DesignControlRegistry registry)
    {
        var features = document.Features ?? throw new DesignRejection("A form needs its feature declarations.");
        if (features.IsEmpty) { return; }
        if (!Enum.IsDefined(features.StartupPlacement)) { throw new DesignRejection("Invalid startup placement."); }
        if (features.IconResourceId is Guid icon && model.Resources.Get(icon) is not RasterImage
            { PixelWidth: <= 256, PixelHeight: <= 256 })
        {
            throw new DesignRejection("A window icon must reference a raster resource no larger than 256 pixels per side.");
        }
        RequireUnique(features.Sources, item => item.Id);
        RequireUnique(features.Converters, item => item.Id);
        RequireUnique(features.Bindings, item => (item.TargetId, item.PropertyId));
        RequireUnique(features.Commands, item => item.TargetId);
        RequireUnique(features.Shortcuts, item => (item.ScopeId, item.Gesture));
        RequireUnique(features.Transitions, item => (item.TargetId, item.PropertyId));
        RequireUnique(features.Inspections, item => item.TargetId);
        RequireUnique(features.CaptionButtons, item => item.TargetId);
        RequireUnique(features.Workspaces, item => item.TargetId);
        RequireUnique(features.Trees, item => item.TargetId);

        foreach (var source in features.Sources) { Symbol(source.Id); Symbol(source.ValueTag); }
        foreach (var converter in features.Converters)
        {
            Symbol(converter.Id); Symbol(converter.SourceValueTag); Symbol(converter.TargetValueTag);
        }
        var sources = features.Sources.ToDictionary(source => source.Id, StringComparer.Ordinal);
        var converters = features.Converters.ToDictionary(converter => converter.Id, StringComparer.Ordinal);
        foreach (DesignBinding binding in features.Bindings)
        {
            DesignPropertyDescriptor property = TargetProperty(model, registry, binding.TargetId, binding.PropertyId);
            bool writable = binding.Mode is BindingMode.TwoWay or BindingMode.OneWayToSource;
            if (!Enum.IsDefined(binding.Mode) || !Enum.IsDefined(binding.UpdateTrigger) ||
                !sources.TryGetValue(binding.SourceId, out var source) || writable && !source.CanWrite)
            {
                throw new DesignRejection($"Invalid binding for '{binding.PropertyId}' from '{binding.SourceId}'.");
            }
            if (binding.ConverterId is { } id && (!converters.TryGetValue(id, out var converter) ||
                converter.SourceValueTag != source.ValueTag || writable && !converter.CanConvertBack))
            {
                throw new DesignRejection($"Converter '{id}' cannot support the binding.");
            }
            foreach (var value in new[] { binding.FallbackValue, binding.NullValue, binding.SampleValue })
            {
                if (value is not null) { _ = model.Resources.Resolve(value, property.ValueType); }
            }
        }
        foreach (DesignCommand command in features.Commands)
        {
            Symbol(command.CommandId);
            DesignNode node = Commandable(command.TargetId);
            if (node.Element.TypeId == "pd.menu-item" && (!node.Element.Children.IsEmpty ||
                Read(node.Element.Properties, "kind", MenuItemKind.Command) == MenuItemKind.Separator))
            {
                throw new DesignRejection("Only actionable menu leaves accept commands.");
            }
            if (command.Parameter is { } value) { ValidateParameter(value); }
        }
        foreach (DesignShortcut shortcut in features.Shortcuts)
        {
            Symbol(shortcut.CommandId);
            if (shortcut.ScopeId is Guid scope) { _ = model.Get(scope); }
            const KeyModifiers modifiers = KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta |
                KeyModifiers.CapsLock | KeyModifiers.NumLock | KeyModifiers.ScrollLock;
            if (shortcut.Gesture.Key == Key.Unknown || !Enum.IsDefined(shortcut.Gesture.Key) ||
                !Enum.IsDefined(shortcut.Gesture.KeyKind) || (shortcut.Gesture.Modifiers & ~modifiers) != 0)
            {
                throw new DesignRejection("A shortcut needs a defined key, key kind and modifiers.");
            }
            if (shortcut.Parameter is { } value) { ValidateParameter(value); }
        }
        foreach (DesignTransition transition in features.Transitions)
        {
            DesignPropertyDescriptor property = TargetProperty(model, registry, transition.TargetId, transition.PropertyId);
            const TransitionTriggers triggers = TransitionTriggers.Hover | TransitionTriggers.Press |
                TransitionTriggers.Enabled | TransitionTriggers.Theme | TransitionTriggers.Focus | TransitionTriggers.Selection |
                TransitionTriggers.Expanded;
            if (!property.IsAnimatable || transition.Options is not { Duration.Ticks: > 0 } options ||
                options.Triggers == 0 || (options.Triggers & ~triggers) != 0 || options.Easing?.Kind == EasingKind.Custom)
            {
                throw new DesignRejection($"Invalid state transition for '{transition.PropertyId}'.");
            }
            if (transition.Function is { } function)
            {
                try { _ = FunctionSegment.Transition(new(0, 1), 0, 1, model.Resources.Scalar(function, 1)); }
                catch (Exception error) when (error is ArgumentException or ArithmeticException)
                {
                    throw new DesignRejection($"Invalid function for '{transition.PropertyId}': {error.Message}");
                }
            }
        }
        foreach (var inspection in features.Inspections)
        {
            _ = Target(inspection.TargetId, typeof(PD.Controls.PropertyGrid));
            Symbol(inspection.SourceId);
            RequireUnique(inspection.SampleRows, row => row.Id);
            foreach (var row in inspection.SampleRows)
            {
                Symbol(row.Id);
                if (row.Label is null || row.SampleValue.LiteralType is null)
                {
                    throw new DesignRejection("Inspection samples need a label and a typed literal.");
                }
            }
        }
        foreach (var caption in features.CaptionButtons)
        {
            _ = Target(caption.TargetId, typeof(A.Button));
            if (!Enum.IsDefined(caption.Action) || features.Commands.Any(command => command.TargetId == caption.TargetId))
            {
                throw new DesignRejection("A caption button needs one valid action and no separate command.");
            }
        }
        foreach (var tree in features.Trees)
        {
            _ = Target(tree.TargetId, typeof(A.TreeView));
            var pending = new Stack<(DesignTreeItem Item, int Depth)>();
            foreach (var root in tree.Roots) { pending.Push((root, 1)); }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            while (pending.TryPop(out var node))
            {
                if (node.Depth > 64 || ids.Count == 10_000 || node.Item is null || string.IsNullOrWhiteSpace(node.Item.Id) ||
                    !ids.Add(node.Item.Id) || node.Item.Text is null || node.Item.Children.IsDefault)
                {
                    throw new DesignRejection("The sample tree exceeds its budget or has invalid node identities.");
                }
                foreach (var child in node.Item.Children) { pending.Push((child, node.Depth + 1)); }
                if (node.Item.IconResourceId is Guid resource) { _ = model.Resources.Resolve(new DesignResourceIdReference(resource), typeof(ControlIcon)); }
            }
        }
        foreach (var workspace in features.Workspaces)
        {
            var node = model.Get(workspace.TargetId);
            if (node.Element.TypeId != "pd.workspace-host")
            {
                throw new DesignRejection($"Element {workspace.TargetId:D} is incompatible with workspace declarations.");
            }
            ValidateWorkspace(Panes(node.Element), workspace.Layout);
        }

        DesignNode Commandable(Guid id)
        {
            DesignNode node = model.Get(id);
            Type runtime = registry.Get(node.Element.TypeId).RuntimeType;
            if (!typeof(A.Button).IsAssignableFrom(runtime) && !typeof(A.MenuItem).IsAssignableFrom(runtime))
            {
                throw new DesignRejection($"Element {id:D} is incompatible with command declarations.");
            }
            return node;
        }

        DesignNode Target(Guid id, Type type)
        {
            DesignNode node = model.Get(id);
            if (!type.IsAssignableFrom(registry.Get(node.Element.TypeId).RuntimeType))
            {
                throw new DesignRejection($"Element {id:D} is incompatible with {type.Name} declarations.");
            }
            return node;
        }

        void ValidateParameter(DesignValue value)
        {
            if (value.LiteralType is not { } type) { throw new DesignRejection("Command parameters must be typed literals."); }
            _ = model.Resources.Resolve(value, type);
        }
    }

    internal static DesignPropertyDescriptor TargetProperty(DesignModel model, DesignControlRegistry registry, Guid target, string id)
    {
        DesignNode node = model.Get(target);
        return DesignModel.FindProperty(registry.Get(node.Element.TypeId), node.Slot, id) ??
            throw new DesignRejection($"Property '{id}' does not exist on {target:D}.");
    }

    /// <summary>A workspace pane authored in a workspace host's <c>panes</c> slot.</summary>
    internal sealed record WorkspacePane(string Id, DockRole Role, DesignChild Child);

    internal static ImmutableArray<WorkspacePane> Panes(DesignElement host) =>
        [.. host.Children.Where(child => child.SlotId == "panes").Select(child =>
            new WorkspacePane(child.Element.Id.ToString("N"), Read(child.Properties, "dock-role", DockRole.Document), child))];

    internal static WorkspaceLayout DefaultWorkspace(ImmutableArray<WorkspacePane> panes)
    {
        ImmutableArray<string> documents = [.. panes.Where(pane => pane.Role == DockRole.Document).Select(pane => pane.Id)];
        ImmutableArray<string> tools = [.. panes.Where(pane => pane.Role == DockRole.Tool).Select(pane => pane.Id)];
        var documentGroup = new DockGroup("documents", DockRole.Document, documents, documents.FirstOrDefault());
        var toolGroup = new DockGroup("tools", DockRole.Tool, tools, tools.FirstOrDefault());
        return new(tools.IsEmpty ? documentGroup : documents.IsEmpty ? toolGroup :
            new DockSplit("workspace", new(Orientation.Horizontal, new(GridUnit.Star, 3), new(GridUnit.Star, 1)),
                documentGroup, toolGroup), []);
    }

    internal static IEnumerable<DockNode> Nodes(DockNode root)
    {
        var pending = new Stack<DockNode>([root]);
        while (pending.TryPop(out var node))
        {
            yield return node;
            if (node is DockSplit split) { pending.Push(split.Second); pending.Push(split.First); }
        }
    }

    /// <summary>The validation rules of the legacy workspace host: every pane occurs in exactly one group of its role.</summary>
    internal static void ValidateWorkspace(ImmutableArray<WorkspacePane> panes, WorkspaceLayout layout)
    {
        if (layout is null || layout.HiddenPaneIds.IsDefault || layout.Root is null)
        {
            throw new DesignRejection("Workspace arrays and root must be initialized.");
        }
        var byPane = panes.ToDictionary(pane => pane.Id, StringComparer.Ordinal);
        var hidden = layout.HiddenPaneIds.ToHashSet(StringComparer.Ordinal);
        if (hidden.Count != layout.HiddenPaneIds.Length || hidden.Any(id => id is null || !byPane.ContainsKey(id)))
        {
            throw new DesignRejection("Hidden IDs must name distinct workspace panes.");
        }
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<(DockNode? Node, int Depth)>([(layout.Root, 1)]);
        while (stack.TryPop(out var entry))
        {
            if (entry.Node is not { } node || entry.Depth > 64 || string.IsNullOrWhiteSpace(node.Id) || !nodes.Add(node.Id))
            {
                throw new DesignRejection("All docking nodes need distinct IDs.");
            }
            switch (node)
            {
                case DockGroup group when Enum.IsDefined(group.Role) && !group.PaneIds.IsDefault:
                    foreach (string id in group.PaneIds)
                    {
                        if (id is null || !byPane.TryGetValue(id, out var pane) || pane.Role != group.Role || !assigned.Add(id))
                        {
                            throw new DesignRejection("A pane must occur in exactly one group matching its role.");
                        }
                    }
                    if (group.SelectedPaneId is { } chosen && (!group.PaneIds.Contains(chosen) || hidden.Contains(chosen)))
                    {
                        throw new DesignRejection("The selected pane must be visible and belong to the group.");
                    }
                    break;
                case DockSplit split when Enum.IsDefined(split.Definition.Orientation) && Enum.IsDefined(split.Definition.CollapsedPane):
                    stack.Push((split.Second, entry.Depth + 1));
                    stack.Push((split.First, entry.Depth + 1));
                    break;
                default: throw new DesignRejection("Invalid docking node.");
            }
        }
        if (assigned.Count != byPane.Count) { throw new DesignRejection("Each pane needs a group."); }
    }

    internal static T Read<T>(ImmutableDictionary<string, DesignValue> values, string id, T fallback) =>
        values.TryGetValue(id, out DesignValue? value) && value.LiteralValue is T typed ? typed : fallback;

    private static void Symbol(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
        {
            throw new DesignRejection("Connection declarations require a nonempty symbol.");
        }
    }

    private static void RequireUnique<T, TKey>(ImmutableArray<T> entries, Func<T, TKey> key) where T : class
    {
        if (entries.IsDefault || entries.Any(item => item is null) ||
            entries.Select(key).Distinct().Count() != entries.Length)
        {
            throw new DesignRejection("Form declarations must be initialized and have unique keys.");
        }
    }
}
