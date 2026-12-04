using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using PD.Core;
using PD.Designer;
using PD.Geometry;
using PD.Input;
using PD.Platform;
using PD.Serialization;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private Point2D? _contextPastePoint;
    private readonly ConditionalWeakTable<DesignerSurface, object> _clipboardTracks = new();
    private bool CanCopyElements() => CanEditSelection() && Root.Clipboard is not null;

    private void TrackClipboardPointer(object? sender, PointerEventArgs args)
    {
        if (args.ChangedButton == PointerButton.Secondary)
        {
            _contextPastePoint = _surface.TryViewportToDocument(args.Position, out var point) ? point : null;
        }
    }

    private void CopyElements(bool cut) => RunAuthoring(() =>
    {
        if (!CanCopyElements() || Root.Clipboard is not { } clipboard) { return; }
        var selected = _session.SelectedIds.ToHashSet();
        var document = _session.Document;
        var children = ImmutableArray.CreateBuilder<DesignChild>();
        if (document.Window.Content is { } root) { Visit(new("content", root, BuiltInDesignControls.EmptyValues)); }
        if (children.Count == 0) { return; }
        var library = _applicationProject?.Library;
        var fragment = document with
        {
            Window = new(Guid.NewGuid(), "Clipboard", new(1, 1), BuiltInDesignControls.Empty("pd.canvas") with
            {
                Id = Guid.NewGuid(), Children = children.ToImmutable()
            }, BuiltInDesignControls.EmptyValues),
            Resources = ImmutableDictionary<string, DesignValue>.Empty,
            ResourceLibrary = ImmutableDictionary<Guid, DesignResource>.Empty,
            ThemeId = null,
            Features = new()
        };
        var legacy = fragment.Resources.ToBuilder();
        var entries = fragment.ResourceLibrary.ToBuilder();
        var pending = new Queue<Guid>();
        var assetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _ = DesignResourceEdits.Rewrite(fragment, Inspect, Enqueue);
        while (pending.TryDequeue(out Guid id))
        {
            if (entries.ContainsKey(id)) { continue; }
            var entry = document.ResourceLibrary.GetValueOrDefault(id) ??
                (document.Features.SharedResourceIds.Contains(id) ? library?.ResourceLibrary.GetValueOrDefault(id) : null) ??
                throw new IOException($"Clipboard resource '{id}' is unavailable.");
            entries.Add(id, entry);
            _ = DesignResourceEdits.Rewrite(fragment with
            {
                Window = fragment.Window with { Content = null },
                ResourceLibrary = fragment.ResourceLibrary.Add(id, entry)
            }, Inspect, Enqueue);
            assetIds.UnionWith(DesignResourceSemantics.AssetHashes(entry));
        }
        foreach (var child in children) { CollectAssets(child); }
        var licenses = (library?.AssetLicenses ?? ImmutableDictionary<string, DesignAssetLicense>.Empty)
            .SetItems(document.AssetLicenses).Where(pair => assetIds.Contains(pair.Key)).ToImmutableDictionary();
        string text = DesignerClipboardCodec.Write(fragment with
        {
            Resources = legacy.ToImmutable(), ResourceLibrary = entries.ToImmutable(), AssetLicenses = licenses
        }, library?.Id);
        if (!clipboard.TryWriteText(text))
        {
            Report("The clipboard is unavailable. The design was left intact.");
            return;
        }
        if (cut) { if (Apply(new DesignEdit.Delete([.. children.Select(child => child.Element.Id)]))) { Report("Cut selection"); } }
        else { Report("Copied selection"); }

        void Visit(DesignChild child)
        {
            if (selected.Contains(child.Element.Id)) { children.Add(child); }
            else { foreach (var descendant in child.Element.Children) { Visit(descendant); } }
        }
        Guid Enqueue(Guid id, DesignResourceUse _) { pending.Enqueue(id); return id; }
        DesignValue Inspect(DesignValue value)
        {
            if (value is DesignResourceReference reference && !legacy.ContainsKey(reference.Key))
            {
                var definition = document.Resources.GetValueOrDefault(reference.Key) ??
                    throw new IOException($"Clipboard resource '{reference.Key}' is unavailable.");
                legacy.Add(reference.Key, definition);
                if (DesignResourceSemantics.AssetHash(definition) is { } asset) { assetIds.Add(asset); }
            }
            return value;
        }
        void CollectAssets(DesignChild child)
        {
            foreach (var value in child.Properties.Values.Concat(child.Element.Properties.Values))
            {
                if (DesignResourceSemantics.AssetHash(value) is { } asset) { assetIds.Add(asset); }
            }
            foreach (var nested in child.Element.Children) { CollectAssets(nested); }
        }
    });

    private void PasteElements(bool inPlace, bool fromPointer = false) => RunAuthoring(() =>
    {
        if (!Designing || Root.Clipboard is not { } clipboard || !clipboard.TryReadText(out string? text))
        {
            Report("The Designer clipboard is unavailable.");
            return;
        }
        if (DesignerClipboardCodec.Read(text, _appearance.Assets) is not { } read) { return; }
        var source = read.Fragment;
        var target = _session.Document;
        var shared = _applicationProject?.Library;
        var targetNames = new HashSet<string>(target.ResourceLibrary.Values.Select(entry => entry.Name), StringComparer.Ordinal);
        if (shared is not null) { targetNames.UnionWith(shared.ResourceLibrary.Values.Select(entry => entry.Name)); }
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        var legacyKeys = target.Resources.Keys.ToHashSet(StringComparer.Ordinal);
        var legacy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in source.Resources.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            if (target.Resources.TryGetValue(key, out var existing) && Equals(existing, value)) { legacy.Add(key, key); continue; }
            string next = Unique(legacyKeys, key);
            legacy.Add(key, next);
            edits.Add(new DesignEdit.SetResource(next, value));
        }
        var resources = source.ResourceLibrary.Keys.ToDictionary(id => id, id => id);
        var localizing = new HashSet<Guid>();
        foreach (var (id, entry) in source.ResourceLibrary)
        {
            if (target.ResourceLibrary.TryGetValue(id, out var existing) && !DesignResourceSemantics.Equal(existing, entry))
            {
                resources[id] = Guid.NewGuid();
            }
            else if (shared?.ResourceLibrary.TryGetValue(id, out var libraryEntry) == true &&
                (read.Library != shared.Id || !target.Features.SharedResourceIds.Contains(id) ||
                 !DesignResourceSemantics.Equal(libraryEntry, entry)))
            {
                resources[id] = Guid.NewGuid();
                localizing.Add(id);
            }
        }
        var rewritten = Rewrite();
        // An otherwise identical resource needs its own identity when a dependency was remapped.
        while (true)
        {
            bool changed = false;
            foreach (var (id, entry) in rewritten.ResourceLibrary)
            {
                var existing = Existing(id);
                if (resources[id] == id && existing is not null && !DesignResourceSemantics.Equal(existing, entry))
                {
                    resources[id] = Guid.NewGuid();
                    changed = true;
                }
            }
            if (!changed) { break; }
            rewritten = Rewrite();
        }
        foreach (var (id, entry) in rewritten.ResourceLibrary.OrderBy(item => item.Key))
        {
            Guid next = resources[id];
            if (next == id && Existing(id) is not null) { continue; }
            string name = Unique(targetNames, entry.Name);
            edits.Add(new DesignEdit.SetResourceEntry(next == id ? entry with { Name = name } :
                DesignResourceEdits.Duplicate(entry, next, name)));
        }
        foreach (var (asset, license) in source.AssetLicenses)
        {
            if (!target.AssetLicenses.ContainsKey(asset)) { edits.Add(new DesignEdit.SetAssetLicense(asset, license)); }
        }

        var selected = Find(_session.SelectedIds.LastOrDefault());
        var parents = new[] { selected?.Element, selected?.Parent, target.Window.Content }
            .OfType<DesignElement>().DistinctBy(element => element.Id).ToArray();
        var fragment = rewritten.Window.Content!.Children;
        var assignments = ImmutableArray.CreateBuilder<(DesignChildSite, DesignChild)>();
        var removed = new HashSet<string>(StringComparer.Ordinal);
        var declared = target.Window.EventHandlers.Values.ToHashSet(StringComparer.Ordinal);
        if (target.Window.Content is { } content) { GatherHandlers(content); }
        DesignDrop? drop = fromPointer && !inPlace && _contextPastePoint is { } point
            ? _surface.FindClipboardDrop(point, fragment[0].Element.TypeId) : null;
        var selectedSites = new Dictionary<(Guid, string), int>();
        double left = fragment.Min(edge => Position(edge.Element, BuiltInDesignControls.Left));
        double top = fragment.Min(edge => Position(edge.Element, BuiltInDesignControls.Top));
        foreach (var child in fragment)
        {
            var element = FilterHandlers(child.Element);
            var descriptor = _registry.Get(element.TypeId);
            var candidate = SelectSite(child, descriptor);
            var properties = element.Properties.RemoveRange(element.Properties.Keys.Where(key => !BuiltInDesignControls.Applies(key, candidate.Slot.Layout)));
            removed.UnionWith(element.Properties.Keys.Except(properties.Keys));
            if (candidate.Slot.Layout != DesignLayoutKind.Canvas && drop is { } placement &&
                placement.Site.ParentId == candidate.Site.ParentId && placement.Site.SlotId == candidate.Site.SlotId)
            {
                properties = properties.SetItems(placement.Properties);
            }
            if (candidate.Slot.Layout == DesignLayoutKind.Canvas && !inPlace)
            {
                double x = Position(element, BuiltInDesignControls.Left), y = Position(element, BuiltInDesignControls.Top);
                double nextX = drop?.Properties.GetValueOrDefault(BuiltInDesignControls.Left) is DesignLiteral<double> dx ? dx.Value + (x - left) : x + 16;
                double nextY = drop?.Properties.GetValueOrDefault(BuiltInDesignControls.Top) is DesignLiteral<double> dy ? dy.Value + (y - top) : y + 16;
                properties = properties.SetItem(BuiltInDesignControls.Left, new DesignLiteral<double>(nextX))
                    .SetItem(BuiltInDesignControls.Top, new DesignLiteral<double>(nextY));
            }
            var edge = child.Properties.RemoveRange(child.Properties.Keys.Where(key => !candidate.Slot.Properties.Any(item => item.Id == key)));
            removed.UnionWith(child.Properties.Keys.Except(edge.Keys));
            assignments.Add((candidate.Site, child with { Element = element with { Properties = properties }, Properties = edge }));
        }
        edits.Add(new DesignEdit.InsertFragment(assignments.ToImmutable()));
        if (Apply(new DesignEdit.Batch("Paste controls", edits.ToImmutable())))
        {
            string message = inPlace ? "Pasted in place" : "Pasted selection";
            if (removed.Count > 0) { message += ". Omitted " + string.Join(", ", removed.Order(StringComparer.Ordinal)); }
            if (localizing.Count != 0 || read.Library is not null && read.Library != shared?.Id)
            {
                message += ". Referenced shared resources were copied locally where needed.";
            }
            Report(message);
        }

        DesignDocument Rewrite() => DesignResourceEdits.Rewrite(source,
            value => value is DesignResourceReference reference && legacy.TryGetValue(reference.Key, out var next)
                ? new DesignResourceReference(next) : value,
            (id, _) => resources.GetValueOrDefault(id, id));
        DesignResource? Existing(Guid id) => target.ResourceLibrary.GetValueOrDefault(id) ??
            (target.Features.SharedResourceIds.Contains(id) ? shared?.ResourceLibrary.GetValueOrDefault(id) : null);
        void GatherHandlers(DesignElement element)
        {
            declared.UnionWith(element.EventHandlers.Values);
            foreach (var child in element.Children) { GatherHandlers(child.Element); }
        }
        DesignElement FilterHandlers(DesignElement element)
        {
            if (source.Id == target.Id) { return element; }
            var discard = element.EventHandlers.Where(pair => !declared.Contains(pair.Value)).ToArray();
            removed.UnionWith(discard.Select(pair => pair.Value));
            return element with
            {
                EventHandlers = element.EventHandlers.RemoveRange(discard.Select(pair => pair.Key)),
                Children = [.. element.Children.Select(edge => edge with { Element = FilterHandlers(edge.Element) })]
            };
        }
        (DesignChildSite Site, DesignSlotDescriptor Slot) SelectSite(DesignChild child, DesignControlDescriptor descriptor)
        {
            if (target.Window.Content is null && fragment.Length == 1 &&
                DesignPlacement.Accepts(DesignValues.WindowSlot, null, descriptor, child.Element))
            {
                return (new(target.Window.Id, DesignValues.WindowSlot.Id, 0), DesignValues.WindowSlot);
            }
            var ordered = drop is not null && Find(drop.Site.ParentId) is { } node ? new[] { node.Element }.Concat(parents) : parents;
            foreach (var parent in ordered)
            {
                var owner = _session.Realization.Visuals.GetValueOrDefault(parent.Id);
                foreach (var slot in _registry.Get(parent.TypeId).Slots.OrderByDescending(slot => slot.Id == child.SlotId))
                {
                    int count = parent.Children.Count(edge => edge.SlotId == slot.Id);
                    var key = (parent.Id, slot.Id);
                    int added = selectedSites.GetValueOrDefault(key);
                    if (count + added >= slot.Capacity || !DesignPlacement.Accepts(slot, owner, descriptor, child.Element)) { continue; }
                    selectedSites[key] = added + 1;
                    int index = drop is { } at && at.Site.ParentId == parent.Id && at.Site.SlotId == slot.Id ? at.Site.Index + added : count + added;
                    return (new(parent.Id, slot.Id, index), slot);
                }
            }
            throw new IOException("The selected container has no available compatible slot for the clipboard selection.");
        }
    });

    private static double Position(DesignElement element, string key) =>
        element.Properties.GetValueOrDefault(key) is DesignLiteral<double> number ? number.Value : 0;

    private static string Unique(HashSet<string> occupied, string name)
    {
        if (occupied.Add(name)) { return name; }
        string stem = name + "_Copy";
        string result = stem;
        for (int i = 2; !occupied.Add(result); i++) { result = stem + i; }
        return result;
    }
}
