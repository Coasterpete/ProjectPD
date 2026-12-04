using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;

namespace PD.Designer;

internal sealed class IncrementalRealizationFailure(Exception inner) : Exception("Incremental preparation failed.", inner);

internal sealed partial class DesignRealization
{
    private sealed record PropertyPatch(LayoutElement Visual, PropertyDefinition Property, object? Value, bool Present);

    internal bool TryPatch(DesignDocument current, DesignDocument candidate, DesignControlRegistry registry,
        DesignerPreviewServices services, ConditionalWeakTable<LayoutElement, object> created,
        out string? path, out Exception? cleanup)
    {
        path = null;
        cleanup = null;
        if (!registry.IsBuiltIn || !ReferenceEquals(current.ResourceLibrary, candidate.ResourceLibrary) ||
            !ReferenceEquals(current.Resources, candidate.Resources) || current.ThemeId != candidate.ThemeId ||
            current.Window.ClientSize != candidate.Window.ClientSize ||
            services.Theme?.Styles.Styles.Any(style => style.Setters.Any(setter => setter.Property == Control.TemplateProperty)) == true)
        {
            return false;
        }

        RealizationDiagnostics.Current?.Probe?.Invoke("validation");
        var next = DesignModel.Read(candidate, registry, Model.Resources);
        next.ValidateRelationships(candidate, registry);
        List<PropertyPatch> patches = [];
        if (Diff(current.Window.Content, candidate.Window.Content))
        {
            try
            {
                foreach (var patch in patches)
                {
                    RealizationDiagnostics.Current?.Probe?.Invoke("assignment");
                    if (!patch.Present) { patch.Visual.ClearLocalValue(patch.Property); }
                    else if (!patch.Visual.TrySetLocalValue(patch.Property, patch.Value, out string? error))
                    {
                        throw new DesignRejection(error ?? "The property rejected its local value.");
                    }
                }
                var snapshot = patches.Count != 0 ? Prepare(candidate) : Snapshot;
                RealizationDiagnostics.Current?.Probe?.Invoke("publication");
                Snapshot = snapshot;
                Model = next;
                path = patches.Count == 0 ? "metadata" : "properties";
                return true;
            }
            catch (Exception error) { throw new IncrementalRealizationFailure(error); }
        }

        if (patches.Count != 0 || !TryFindChildChange(current.Window.Content, candidate.Window.Content, out var change) ||
            Visuals[change.ParentId] is not (Canvas or StackPanel or OverlayPanel))
        {
            return false;
        }

        return PatchChild(candidate, next, registry, created, change, out path, out cleanup);

        bool Diff(DesignElement? old, DesignElement? future)
        {
            if (ReferenceEquals(old, future)) { return true; }
            if (old is null || future is null || old.Id != future.Id || old.TypeId != future.TypeId ||
                old.PlotResourceId != future.PlotResourceId || old.Children.Length != future.Children.Length) { return false; }
            if (!ReferenceEquals(old.Properties, future.Properties))
            {
                var visual = Visuals[old.Id];
                var node = next.Get(future.Id);
                foreach (string key in old.Properties.Keys.Union(future.Properties.Keys, StringComparer.Ordinal))
                {
                    old.Properties.TryGetValue(key, out var previous);
                    future.Properties.TryGetValue(key, out var value);
                    if (DesignValues.Equal(previous, value)) { continue; }
                    var definition = DesignModel.FindProperty(registry.Get(future.TypeId), node.Slot, key)!.Property;
                    if (!CanPatch(visual, definition) || previous is DesignResourceReference || value is DesignResourceReference)
                    {
                        return false;
                    }
                    RealizationDiagnostics.Current?.Probe?.Invoke("resource resolution");
                    var before = visual.InspectValue(definition).Local;
                    object? effective = value is null ? null : next.Resources.Resolve(value, definition.ValueType);
                    if (before.Value is double prior && effective is double number && prior == number &&
                        BitConverter.DoubleToInt64Bits(prior) != BitConverter.DoubleToInt64Bits(number))
                    {
                        return false;
                    }
                    patches.Add(new(visual, definition, effective, value is not null));
                    if (patches.Count > 32) { return false; }
                }
            }

            for (int i = 0; i < old.Children.Length; i++)
            {
                var a = old.Children[i];
                var b = future.Children[i];
                if (a.SlotId != b.SlotId || !ReferenceEquals(a.Properties, b.Properties) || !Diff(a.Element, b.Element)) { return false; }
            }
            return true;
        }
    }

    private static bool CanPatch(LayoutElement visual, PropertyDefinition property)
    {
        if (visual is RangeControl or TextBox || visual is Control { Template: not null }) { return false; }
        return property == Canvas.LeftProperty || property == Canvas.TopProperty ||
            property == LayoutElement.WidthProperty || property == LayoutElement.HeightProperty ||
            property == TextBlock.TextProperty || property == Control.BackgroundProperty ||
            property == Control.BorderBrushProperty || property == Border.BackgroundProperty || property == Border.BorderBrushProperty;
    }

    private VisualSnapshot Prepare(DesignDocument document) =>
        _tree.Update(new(document.Window.ClientSize.Width, document.Window.ClientSize.Height));

    private readonly record struct ChildChange(Guid ParentId, int Index, DesignChild? Remove, DesignChild? Add);

    private static bool TryFindChildChange(DesignElement? old, DesignElement? next, out ChildChange change)
    {
        change = default;
        if (old is null || next is null || old.Id != next.Id || old.TypeId != next.TypeId ||
            old.Name != next.Name || old.PlotResourceId != next.PlotResourceId ||
            !ReferenceEquals(old.Properties, next.Properties) || !ReferenceEquals(old.EventHandlers, next.EventHandlers) ||
            !ReferenceEquals(old.Metadata, next.Metadata))
        {
            return false;
        }
        int start = 0;
        while (start < old.Children.Length && start < next.Children.Length &&
            ReferenceEquals(old.Children[start], next.Children[start])) { start++; }

        int suffix = 0;
        while (suffix < old.Children.Length - start && suffix < next.Children.Length - start &&
            ReferenceEquals(old.Children[^(suffix + 1)], next.Children[^(suffix + 1)])) { suffix++; }

        int removed = old.Children.Length - start - suffix;
        int added = next.Children.Length - start - suffix;
        if (removed > 1 || added > 1 || (removed == 0 && added == 0)) { return false; }
        DesignChild? before = removed == 1 ? old.Children[start] : null;
        DesignChild? after = added == 1 ? next.Children[start] : null;
        if (before is not null && after is not null && before.Element.Id == after.Element.Id)
        {
            return before.SlotId == after.SlotId && ReferenceEquals(before.Properties, after.Properties) &&
                TryFindChildChange(before.Element, after.Element, out change);
        }
        if ((before is not null && before.SlotId != "children") || (after is not null && after.SlotId != "children"))
        {
            return false;
        }
        // The designer interleaves attached slots with children in authored order.
        // Only the children slot is inserted into these panels' visual child collection.
        int visualIndex = 0;
        for (int index = 0; index < start; index++)
        {
            if (old.Children[index].SlotId == "children") { visualIndex++; }
        }
        change = new(old.Id, visualIndex, before, after);
        return true;
    }

    private bool PatchChild(DesignDocument candidate, DesignModel next, DesignControlRegistry registry,
        ConditionalWeakTable<LayoutElement, object> created, ChildChange change, out string? path, out Exception? cleanup)
    {
        path = null;
        cleanup = null;
        var staged = new Dictionary<Guid, LayoutElement>();
        var stagedIds = new Dictionary<Visual, Guid>(ReferenceEqualityComparer.Instance);
        var retired = new List<(Guid Id, LayoutElement Visual)>();
        if (change.Remove is { } old)
        {
            CollectRemoved(old.Element);
            if (retired.Any(entry => next.Nodes.ContainsKey(entry.Id))) { return false; }
        }

        var parent = Visuals[change.ParentId];
        LayoutElement? addition = null;
        bool committed = false;
        try
        {
            if (change.Add is { } add)
            {
                addition = BuildElement(add.Element, registry, next, created, staged, stagedIds);
                if (staged.Keys.Any(Visuals.ContainsKey))
                {
                    throw new DesignRejection("Incremental child preparation requires fresh visual identities.");
                }
            }
            if (retired.Count != 0) { parent.RemoveChild(retired[0].Visual); }
            RealizationDiagnostics.Current?.Probe?.Invoke("attachment");
            if (addition is not null) { parent.InsertChild(change.Index, addition); }
            var snapshot = Prepare(candidate);
            RealizationDiagnostics.Current?.Probe?.Invoke("publication");
            foreach (var entry in retired)
            {
                Visuals.Remove(entry.Id);
                Ids.Remove(entry.Visual);
            }
            foreach (var entry in staged)
            {
                Visuals.Add(entry.Key, entry.Value);
                Ids.Add(entry.Value, entry.Key);
            }
            Model = next;
            Snapshot = snapshot;
            committed = true;
            path = "children";
        }
        catch (Exception failure)
        {
            // The session discards this private tree and rebuilds the authoritative prior revision.
            try
            {
                if (addition?.Parent == parent) { parent.RemoveChild(addition); }
                foreach (var entry in retired) { Visuals.TryAdd(entry.Id, entry.Visual); }
            }
            catch (Exception restoration) { failure = new AggregateException(failure, restoration); }
            try { DisposeVisuals(staged.Values.Reverse()); }
            catch (Exception disposal) { failure = new AggregateException(failure, disposal); }
            throw new IncrementalRealizationFailure(failure);
        }

        if (committed)
        {
            try { DisposeVisuals(retired.AsEnumerable().Reverse().Select(entry => entry.Visual)); }
            catch (Exception error) { cleanup = error; }
        }
        return true;

        void CollectRemoved(DesignElement element)
        {
            retired.Add((element.Id, Visuals[element.Id]));
            foreach (var child in element.Children) { CollectRemoved(child.Element); }
        }
    }
}
