using System.Collections.Immutable;
using PD.Controls;

namespace PD.Designer;

internal sealed record DesignState(DesignDocument Document, ImmutableArray<Guid> Selection);

internal sealed class DesignDraft(DesignState original, DesignControlRegistry registry)
{
    internal DesignDocument Document { get; private set; } = original.Document;
    internal ImmutableArray<Guid> Selection { get; private set; } = original.Selection;
    private readonly HashSet<string> _removedAssets = new(StringComparer.Ordinal);

    internal void Apply(DesignEdit edit)
    {
        switch (edit)
        {
            case DesignEdit.SetMetadata metadata:
                if (string.IsNullOrWhiteSpace(metadata.Key)) { throw new DesignRejection("A metadata key is required."); }
                Update(metadata.Id, element => element with { Metadata = Set(element.Metadata, metadata.Key, metadata.Value) });
                break;
            case DesignEdit.SetFormFeatures features:
                Document = Document with { Features = features.Features ?? throw new DesignRejection("Form features are required.") };
                break;
            case DesignEdit.Place place:
                Place(place);
                break;
            case DesignEdit.Delete delete:
                Delete(delete.Ids);
                break;
            case DesignEdit.InsertFragment fragment:
                var names = UsedNames();
                var selection = ImmutableArray.CreateBuilder<Guid>(fragment.Children.Length);
                foreach (var (site, child) in fragment.Children)
                {
                    var copy = Clone(child.Element, names);
                    Insert(site, copy, child.Properties, false);
                    selection.Add(copy.Id);
                }
                Selection = selection.MoveToImmutable();
                break;
            case DesignEdit.Duplicate duplicate:
                Duplicate(duplicate);
                break;
            case DesignEdit.Rename rename:
                if (rename.Id == Document.Window.Id)
                {
                    SetWindow(Document.Window with { Name = rename.Name! });
                }
                else { Update(rename.Id, element => element with { Name = rename.Name }); }
                break;
            case DesignEdit.MoveTo move:
                Move(move);
                break;
            case DesignEdit.SetProperty property:
                SetProperty(property);
                break;
            case DesignEdit.SetSlotProperty property:
                SetSlotProperty(property);
                break;
            case DesignEdit.SetWindowSize size:
                SetWindow(Document.Window with { ClientSize = size.ClientSize });
                break;
            case DesignEdit.SetResource resource:
                Document = Document with { Resources = Set(Document.Resources, resource.Key, resource.Value) };
                break;
            case DesignEdit.SetResourceEntry resource:
                var previous = Document.ResourceLibrary.GetValueOrDefault(resource.Resource.Id);
                if (previous is not null)
                {
                    if (DesignResourceSemantics.Equal(previous, resource.Resource)) { break; }
                    _removedAssets.UnionWith(DesignResourceSemantics.AssetHashes(previous));
                }
                Document = Document with
                {
                    ResourceLibrary = Document.ResourceLibrary.Remove(resource.Resource.Id).Add(resource.Resource.Id, resource.Resource)
                };
                break;
            case DesignEdit.RemoveResourceEntry remove:
                RemoveResource(remove);
                break;
            case DesignEdit.DuplicateResourceEntry duplicate:
                if (Document.ResourceLibrary.ContainsKey(duplicate.NewId))
                {
                    throw new DesignRejection("The destination resource identity is already in use.");
                }
                Document = Document with
                {
                    ResourceLibrary = Document.ResourceLibrary.Add(duplicate.NewId,
                        DesignResourceEdits.Duplicate(RequireResource(duplicate.Id), duplicate.NewId, duplicate.Name))
                };
                break;
            case DesignEdit.PromoteResource promote:
                PromoteResource(promote);
                break;
            case DesignEdit.SetTheme theme:
                Document = Document with { ThemeId = theme.ThemeId };
                break;
            case DesignEdit.SetPlotResource plot:
                Update(plot.ElementId, element => element with { PlotResourceId = plot.ResourceId });
                break;
            case DesignEdit.SetAssetLicense asset:
                Document = Document with { AssetLicenses = Set(Document.AssetLicenses, asset.Sha256, asset.License) };
                break;
            case DesignEdit.SetEventHandler handler:
                if (handler.Id == Document.Window.Id)
                {
                    SetWindow(Document.Window with { EventHandlers = Set(Document.Window.EventHandlers, handler.EventId, handler.HandlerName) });
                }
                else
                {
                    Update(handler.Id, element => element with
                        { EventHandlers = Set(element.EventHandlers, handler.EventId, handler.HandlerName) });
                }
                break;
            case DesignEdit.Batch batch when !batch.Edits.IsDefault:
                foreach (var item in batch.Edits) { Apply(item); }
                break;
            default:
                throw new DesignRejection("The edit is invalid.");
        }
    }

    private DesignResource RequireResource(Guid id) => Document.ResourceLibrary.GetValueOrDefault(id) ??
        throw new DesignRejection($"Resource '{id}' does not exist.");

    private void RemoveResource(DesignEdit.RemoveResourceEntry edit)
    {
        var original = RequireResource(edit.Id);
        if (edit.ReplacementId is Guid replacement)
        {
            if (replacement == edit.Id || RequireResource(replacement).Kind != original.Kind)
            {
                throw new DesignRejection("Use a different replacement with the same resource category.");
            }
            Document = DesignResourceEdits.Rewrite(Document, value => value,
                (id, _) => id == edit.Id ? replacement : id);
        }
        // Final candidate validation permits reference removal in the same batch and rejects dangling references.
        _removedAssets.UnionWith(DesignResourceSemantics.AssetHashes(original));
        Document = Document with { ResourceLibrary = Document.ResourceLibrary.Remove(edit.Id) };
    }

    internal void PruneRemovedAssetLicenses()
    {
        if (_removedAssets.Count == 0 || Document.AssetLicenses.IsEmpty) { return; }
        foreach (var resource in Document.ResourceLibrary.Values)
        {
            _removedAssets.ExceptWith(DesignResourceSemantics.AssetHashes(resource));
        }
        Include(Document.Resources.Values);
        Include(Document.Window.Properties.Values);
        if (Document.Window.Content is { } root)
        {
            Include(root.Properties.Values);
            foreach (var element in Descendants(root))
            {
                Include(element.Properties.Values);
                foreach (var child in element.Children) { Include(child.Properties.Values); }
            }
            foreach (var child in root.Children) { Include(child.Properties.Values); }
        }
        if (_removedAssets.Count > 0)
        {
            Document = Document with { AssetLicenses = Document.AssetLicenses.RemoveRange(_removedAssets) };
        }

        void Include(IEnumerable<DesignValue> values)
        {
            foreach (var value in values)
            {
                if (DesignResourceSemantics.AssetHash(value) is { } hash) { _removedAssets.Remove(hash); }
            }
        }
    }

    private void PromoteResource(DesignEdit.PromoteResource edit)
    {
        if (!Document.Resources.TryGetValue(edit.LegacyKey, out var original) || Document.ResourceLibrary.ContainsKey(edit.Id))
        {
            throw new DesignRejection("Choose an existing legacy resource and a fresh identity.");
        }
        Document = DesignResourceEdits.Rewrite(Document,
            value => value is DesignResourceReference legacy && legacy.Key == edit.LegacyKey
                ? new DesignResourceIdReference(edit.Id) : value, (id, _) => id);
        Document = Document with
        {
            Resources = Document.Resources.Remove(edit.LegacyKey),
            ResourceLibrary = Document.ResourceLibrary.Add(edit.Id,
                new DesignResource(edit.Id, edit.Name, DesignResourceEdits.Kind(original), original))
        };
    }

    internal Func<DesignResourceKind, DesignResource?>? PlotFactory { get; init; }

    private void Place(DesignEdit.Place edit)
    {
        var descriptor = registry.Get(edit.TypeId);
        var slot = GetSlot(edit.Site);
        var template = descriptor.CreateInitialTemplate?.Invoke() ?? BuiltInDesignControls.Empty(edit.TypeId);
        if (template.TypeId != edit.TypeId) { throw new DesignRejection("The template type does not match the descriptor."); }

        if (edit.TypeId is "pd.graph-editor" or "pd.timeline-editor" && template.PlotResourceId == null &&
            PlotFactory?.Invoke(edit.TypeId == "pd.graph-editor" ? DesignResourceKind.Graph : DesignResourceKind.Timeline) is { } resource)
        {
            Apply(new DesignEdit.SetResourceEntry(resource));
            template = template with { PlotResourceId = resource.Id };
        }
        var properties = template.Properties;
        if (slot.Layout == DesignLayoutKind.Canvas && descriptor.InitialCanvasSize is { } size)
        {
            if (descriptor.Properties.Any(item => item.Id == BuiltInDesignControls.Width))
            {
                properties = properties.TryAddValue(BuiltInDesignControls.Width, new DesignLiteral<double?>(size.Width));
            }
            if (descriptor.Properties.Any(item => item.Id == BuiltInDesignControls.Height))
            {
                properties = properties.TryAddValue(BuiltInDesignControls.Height, new DesignLiteral<double?>(size.Height));
            }
        }
        var element = Clone(template with { Properties = properties.SetItems(edit.InitialProperties) }, UsedNames());
        Insert(edit.Site, element, BuiltInDesignControls.EmptyValues, edit.ReplaceOccupied);
        Selection = [element.Id];
    }

    private void Delete(ImmutableArray<Guid> ids)
    {
        var roots = SelectionRoots(ids);
        var removed = roots.SelectMany(root => Descendants(Find(root.Id)!.Value.Element)
            .Select(element => element.Id).Prepend(root.Id)).ToHashSet();
        foreach (var root in roots) { Remove(root.Id); }
        var features = Document.Features;
        if (removed.Count > 0 && !features.IsEmpty)
        {
            var paneIds = removed.Select(id => id.ToString("N")).ToHashSet(StringComparer.Ordinal);
            Document = Document with { Features = features with
            {
                Bindings = features.Bindings.RemoveAll(item => removed.Contains(item.TargetId)),
                Commands = features.Commands.RemoveAll(item => removed.Contains(item.TargetId)),
                Shortcuts = features.Shortcuts.RemoveAll(item => item.ScopeId is Guid scope && removed.Contains(scope)),
                Transitions = features.Transitions.RemoveAll(item => removed.Contains(item.TargetId)),
                Inspections = features.Inspections.RemoveAll(item => removed.Contains(item.TargetId)),
                CaptionButtons = features.CaptionButtons.RemoveAll(item => removed.Contains(item.TargetId)),
                Trees = features.Trees.RemoveAll(item => removed.Contains(item.TargetId)),
                Workspaces = [.. features.Workspaces.Where(item => !removed.Contains(item.TargetId)).Select(item => item with
                {
                    Layout = item.Layout with
                    {
                        Root = Prune(item.Layout.Root),
                        HiddenPaneIds = item.Layout.HiddenPaneIds.RemoveAll(paneIds.Contains)
                    }
                })]
            } };

            DockNode Prune(DockNode node) => node switch
            {
                DockGroup group => group with
                {
                    PaneIds = group.PaneIds.RemoveAll(paneIds.Contains),
                    SelectedPaneId = group.SelectedPaneId is { } active && paneIds.Contains(active) ? null : group.SelectedPaneId
                },
                DockSplit split => split with { First = Prune(split.First), Second = Prune(split.Second) },
                _ => node
            };
        }
        if (roots.Length > 0 && Selection.All(id => Find(id) is null && id != Document.Window.Id))
        {
            Selection = [roots[0].ParentId];
        }
    }

    private void Duplicate(DesignEdit.Duplicate edit)
    {
        var roots = SelectionRoots(edit.Ids);
        var copies = ImmutableArray.CreateBuilder<Guid>(roots.Length);
        var used = UsedNames();
        foreach (var root in roots)
        {
            var current = Find(root.Id)!.Value;
            if (current.Edge is null) { throw new DesignRejection("The window already has root content."); }
            var copy = Clone(current.Element, used, duplicate: true);
            var site = new DesignChildSite(current.ParentId, current.Edge.SlotId, current.Index + 1);
            if (edit.CanvasPositions is { } positions && positions.TryGetValue(root.Id, out var position) &&
                GetSlot(site).Layout == DesignLayoutKind.Canvas)
            {
                copy = copy with { Properties = copy.Properties
                    .SetItem(copy.Properties.ContainsKey(BuiltInDesignControls.Right) ? BuiltInDesignControls.Right : BuiltInDesignControls.Left, new DesignLiteral<double>(position.X))
                    .SetItem(copy.Properties.ContainsKey(BuiltInDesignControls.Bottom) ? BuiltInDesignControls.Bottom : BuiltInDesignControls.Top, new DesignLiteral<double>(position.Y)) };
            }
            Insert(site, copy, current.Edge.Properties, false);
            copies.Add(copy.Id);
        }
        if (copies.Count > 0) { Selection = copies.MoveToImmutable(); }
    }

    private void Move(DesignEdit.MoveTo edit)
    {
        var source = Require(edit.Id);
        var slot = GetSlot(edit.Site);
        if (edit.Site.ParentId == edit.Id || Descendants(source.Element).Any(element => element.Id == edit.Site.ParentId))
        {
            throw new DesignRejection("An element cannot be moved into its own subtree.");
        }
        string originalSlot = source.Edge?.SlotId ?? DesignValues.WindowSlot.Id;
        bool sameSlot = source.ParentId == edit.Site.ParentId && originalSlot == edit.Site.SlotId;
        if (sameSlot && source.Index == edit.Site.Index) { return; }

        var edgeProperties = source.Edge?.Properties ?? BuiltInDesignControls.EmptyValues;
        if (!sameSlot)
        {
            var oldSlot = GetSlot(new(source.ParentId, originalSlot, source.Index));
            edgeProperties = edgeProperties.RemoveRange(edgeProperties.Keys.Where(key =>
                !slot.Properties.Any(next => next.Id == key &&
                    oldSlot.Properties.Any(previous => previous.Id == key && previous.ValueType == next.ValueType))));
        }
        var element = source.Element with
        {
            Properties = source.Element.Properties.RemoveRange(source.Element.Properties.Keys.Where(id =>
                !BuiltInDesignControls.Applies(id, slot.Layout)))
        };
        Remove(edit.Id);
        Insert(edit.Site, element, edgeProperties, edit.ReplaceOccupied);
    }

    private void Insert(DesignChildSite site, DesignElement element,
        ImmutableDictionary<string, DesignValue> properties, bool replace)
    {
        var slot = GetSlot(site);
        if (site.ParentId == Document.Window.Id)
        {
            if (site.Index != 0 || Document.Window.Content is not null && !replace)
            {
                throw new DesignRejection("The window already has root content or the requested index is invalid.");
            }
            SetWindow(Document.Window with { Content = element });
            return;
        }

        Update(site.ParentId, parent =>
        {
            var positions = parent.Children.Select((child, index) => (child.SlotId, index))
                .Where(item => item.SlotId == site.SlotId).Select(item => item.index).ToArray();
            if (site.Index < 0 || site.Index > positions.Length)
            {
                throw new DesignRejection("The insertion index is outside the slot.");
            }
            var edge = new DesignChild(site.SlotId, element, properties);
            if (positions.Length >= slot.Capacity)
            {
                if (!replace || slot.Capacity != 1 || site.Index != 0)
                {
                    throw new DesignRejection($"Slot '{slot.Id}' is occupied.");
                }
                return parent with { Children = parent.Children.SetItem(positions[0], edge) };
            }
            int index = site.Index < positions.Length ? positions[site.Index]
                : positions.Length == 0 ? parent.Children.Length : positions[^1] + 1;
            return parent with { Children = parent.Children.Insert(index, edge) };
        });
    }

    private void SetProperty(DesignEdit.SetProperty property)
    {
        if (property.Id == Document.Window.Id)
        {
            if (!DesignValues.WindowProperties.Any(item => item.Id == property.PropertyId))
            {
                throw new DesignRejection("The window has no such property.");
            }
            SetWindow(Document.Window with
            {
                Properties = Set(Document.Window.Properties, property.PropertyId, property.Value)
            });
            return;
        }
        var node = Require(property.Id);
        var slot = GetSlot(new(node.ParentId, node.Edge?.SlotId ?? DesignValues.WindowSlot.Id, node.Index));
        if (DesignModel.FindProperty(registry.Get(node.Element.TypeId), slot, property.PropertyId) is null)
        {
            throw new DesignRejection("The element has no such authored property in its current slot.");
        }
        string? opposite = property.PropertyId switch
        {
            BuiltInDesignControls.Left => BuiltInDesignControls.Right, BuiltInDesignControls.Right => BuiltInDesignControls.Left,
            BuiltInDesignControls.Top => BuiltInDesignControls.Bottom, BuiltInDesignControls.Bottom => BuiltInDesignControls.Top,
            _ => null
        };
        Update(property.Id, element => element with { Properties = Set(
            opposite != null && property.Value != null ? element.Properties.Remove(opposite) : element.Properties,
            property.PropertyId, property.Value) });
    }

    private void SetSlotProperty(DesignEdit.SetSlotProperty property)
    {
        var node = Require(property.Id);
        if (node.Edge is not { } edge ||
            !GetSlot(new(node.ParentId, edge.SlotId, node.Index)).Properties.Any(item => item.Id == property.PropertyId))
        {
            throw new DesignRejection("This slot has no such property.");
        }
        Update(node.ParentId, parent =>
        {
            int index = parent.Children.IndexOf(edge);
            return parent with { Children = parent.Children.SetItem(index, edge with
                { Properties = Set(edge.Properties, property.PropertyId, property.Value) }) };
        });
    }

    private DesignSlotDescriptor GetSlot(DesignChildSite site)
    {
        if (site.ParentId == Document.Window.Id && site.SlotId == DesignValues.WindowSlot.Id)
        {
            return DesignValues.WindowSlot;
        }
        if (site.ParentId != Document.Window.Id &&
            registry.Get(Require(site.ParentId).Element.TypeId).Slots.FirstOrDefault(slot => slot.Id == site.SlotId) is { } found)
        {
            return found;
        }
        throw new DesignRejection($"Unknown destination slot '{site.SlotId}'.");
    }

    private void Remove(Guid id)
    {
        var node = Require(id);
        if (node.Edge is null) { SetWindow(Document.Window with { Content = null }); }
        else { Update(node.ParentId, parent => parent with { Children = parent.Children.Remove(node.Edge) }); }
    }

    private void Update(Guid id, Func<DesignElement, DesignElement> change)
    {
        var root = Document.Window.Content ?? throw new DesignRejection("The document is empty.");
        if (!UpdateNode(root, out var updated)) { throw new DesignRejection("The element no longer exists."); }
        SetWindow(Document.Window with { Content = updated });

        bool UpdateNode(DesignElement current, out DesignElement result)
        {
            result = current;
            if (current.Id == id)
            {
                result = change(current);
                return true;
            }
            for (int i = 0; i < current.Children.Length; i++)
            {
                var edge = current.Children[i];
                if (!UpdateNode(edge.Element, out var child)) { continue; }
                result = current with { Children = current.Children.SetItem(i, edge with { Element = child }) };
                return true;
            }
            return false;
        }
    }

    private DesignSlotPosition Require(Guid id) => Find(id) ?? throw new DesignRejection("The element no longer exists.");

    private DesignSlotPosition? Find(Guid id)
    {
        if (Document.Window.Content is not { } root) { return null; }
        return Visit(root, Document.Window.Id, null, 0);

        DesignSlotPosition? Visit(DesignElement element, Guid parent, DesignChild? edge, int index)
        {
            if (element.Id == id) { return new(element, parent, edge, index); }
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var child in element.Children)
            {
                int childIndex = counts.GetValueOrDefault(child.SlotId);
                if (Visit(child.Element, element.Id, child, childIndex) is { } found) { return found; }
                counts[child.SlotId] = childIndex + 1;
            }
            return null;
        }
    }

    private (Guid Id, Guid ParentId)[] SelectionRoots(ImmutableArray<Guid> ids)
    {
        if (ids.IsDefault) { throw new DesignRejection("The selected elements are invalid."); }
        var requested = ids.ToHashSet();
        var roots = new List<(Guid, Guid)>();
        if (Document.Window.Content is { } content) { Visit(content, Document.Window.Id); }
        if (requested.Count > 0) { throw new DesignRejection("The selection contains an obsolete element or the window."); }
        return [.. roots];

        void Visit(DesignElement element, Guid parent)
        {
            if (requested.Remove(element.Id))
            {
                roots.Add((element.Id, parent));
                foreach (var child in Descendants(element)) { requested.Remove(child.Id); }
                return;
            }
            foreach (var child in element.Children) { Visit(child.Element, element.Id); }
        }
    }

    private HashSet<string> UsedNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { Document.Window.Name };
        if (Document.Window.Content is { } root)
        {
            foreach (DesignElement node in Descendants(root).Prepend(root))
            {
                if (node.Name is { } name) { names.Add(name); }
                names.UnionWith(node.EventHandlers.Values);
            }
        }
        return names;
    }

    private static DesignElement Clone(DesignElement source, HashSet<string> used, bool duplicate = false)
    {
        var seen = new HashSet<DesignElement>(ReferenceEqualityComparer.Instance);
        var ids = new HashSet<Guid>();
        return Copy(source);

        DesignElement Copy(DesignElement element)
        {
            if (!seen.Add(element) || element.Id != Guid.Empty && !ids.Add(element.Id) || element.Children.IsDefault)
            {
                throw new DesignRejection("The initial template contains a repeated element or identity.");
            }
            string? name = element.Name;
            if (name is not null)
            {
                if (!DesignValues.IsIdentifier(name)) { throw new DesignRejection($"Invalid template name '{name}'."); }
                if (duplicate || !used.Add(name))
                {
                    string stem = name + "_Copy";
                    name = stem;
                    for (int index = 2; !used.Add(name); index++) { name = stem + index; }
                }
            }
            return element with
            {
                Id = Guid.NewGuid(),
                Name = name,
                Properties = Ordinal(element.Properties),
                EventHandlers = Ordinal(element.EventHandlers),
                Metadata = Ordinal(element.Metadata),
                Children = [.. element.Children.Select(child => child with
                    { Element = Copy(child.Element), Properties = Ordinal(child.Properties) })]
            };
        }
    }

    internal static DesignDocument Normalize(DesignDocument document) => document with
    {
        Resources = Ordinal(document.Resources),
        AssetLicenses = Ordinal(document.AssetLicenses),
        Window = document.Window with
        {
            Properties = Ordinal(document.Window.Properties),
            EventHandlers = Ordinal(document.Window.EventHandlers),
            Content = document.Window.Content is { } root ? Copy(root) : null
        }
    };

    private static DesignElement Copy(DesignElement element) => element with
    {
        Properties = Ordinal(element.Properties),
        EventHandlers = Ordinal(element.EventHandlers),
        Metadata = Ordinal(element.Metadata),
        Children = [.. element.Children.Select(child => child with { Element = Copy(child.Element), Properties = Ordinal(child.Properties) })]
    };

    private static ImmutableDictionary<string, T> Ordinal<T>(ImmutableDictionary<string, T> values) =>
        values.WithComparers(StringComparer.Ordinal);

    private static IEnumerable<DesignElement> Descendants(DesignElement element)
    {
        foreach (var child in element.Children)
        {
            yield return child.Element;
            foreach (var descendant in Descendants(child.Element)) { yield return descendant; }
        }
    }

    private void SetWindow(DesignWindow window) => Document = Document with { Window = window };

    private static ImmutableDictionary<string, DesignValue> Set(
        ImmutableDictionary<string, DesignValue> items, string key, DesignValue? value) =>
        value is null ? items.Remove(key) : items.SetItem(key, value);

    private static ImmutableDictionary<string, T> Set<T>(ImmutableDictionary<string, T> items, string key, T? value)
        where T : class => value is null ? items.Remove(key) : items.SetItem(key, value);

    internal static bool SameDocument(DesignDocument first, DesignDocument second) =>
        first.Id == second.Id && first.Window.Id == second.Window.Id && first.Window.Name == second.Window.Name &&
        first.Window.ClientSize == second.Window.ClientSize &&
        (first.Features == second.Features || first.Features.IsEmpty && second.Features.IsEmpty) &&
        SameMap(first.Window.Properties, second.Window.Properties, DesignValues.Equal) &&
        SameMap(first.Window.EventHandlers, second.Window.EventHandlers, (a, b) => a == b) &&
        SameMap(first.Resources, second.Resources, DesignValues.Equal) &&
        first.ThemeId == second.ThemeId &&
        (ReferenceEquals(first.ResourceLibrary, second.ResourceLibrary) ||
            first.ResourceLibrary.Count == second.ResourceLibrary.Count &&
            first.ResourceLibrary.All(pair => second.ResourceLibrary.TryGetValue(pair.Key, out var value) && DesignResourceSemantics.Equal(pair.Value, value))) &&
        SameMap(first.AssetLicenses, second.AssetLicenses, (a, b) => a == b) &&
        SameElement(first.Window.Content, second.Window.Content);

    private static bool SameElement(DesignElement? first, DesignElement? second)
    {
        if (ReferenceEquals(first, second)) { return true; }
        if (first is null || second is null || first.Id != second.Id || first.Name != second.Name ||
            first.TypeId != second.TypeId || first.PlotResourceId != second.PlotResourceId ||
            first.Children.Length != second.Children.Length ||
            !SameMap(first.Properties, second.Properties, DesignValues.Equal) ||
            !SameMap(first.EventHandlers, second.EventHandlers, (a, b) => a == b) ||
            !SameMap(first.Metadata, second.Metadata, (a, b) => a == b)) { return false; }
        for (int i = 0; i < first.Children.Length; i++)
        {
            var a = first.Children[i];
            var b = second.Children[i];
            if (a.SlotId != b.SlotId || !SameMap(a.Properties, b.Properties, DesignValues.Equal) ||
                !SameElement(a.Element, b.Element)) { return false; }
        }
        return true;
    }

    private static bool SameMap<T>(ImmutableDictionary<string, T> first, ImmutableDictionary<string, T> second,
        Func<T, T, bool> equals) =>
        ReferenceEquals(first, second) || first.Count == second.Count &&
            first.All(entry => second.TryGetValue(entry.Key, out var value) && equals(entry.Value, value));

    private readonly record struct DesignSlotPosition(DesignElement Element, Guid ParentId, DesignChild? Edge, int Index);
}

internal static class DesignPropertyMap
{
    internal static ImmutableDictionary<string, DesignValue> TryAddValue(
        this ImmutableDictionary<string, DesignValue> values, string id, DesignValue value) =>
        values.ContainsKey(id) ? values : values.Add(id, value);
}
