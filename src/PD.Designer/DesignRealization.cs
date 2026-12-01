using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Themes;

namespace PD.Designer;

internal sealed class DesignRealization : IDisposable
{
    private readonly VisualTree _tree;
    private readonly ControlRoot _root;
    private bool _ownsVisuals = true;
    internal DesignModel Model { get; }
    internal Dictionary<Guid, LayoutElement> Visuals { get; } = [];
    internal Dictionary<Visual, Guid> Ids { get; } = new(ReferenceEqualityComparer.Instance);
    internal VisualSnapshot Snapshot { get; private set; } = null!;

    private DesignRealization(IPlatformDispatcher dispatcher, DesignerPreviewServices services, DesignModel model)
    {
        Model = model;
        _root = new() { TextServices = services.TextServices };
        Styling.SetTheme(_root, services.Theme);
        _tree = new(dispatcher);
    }

    internal static DesignRealization Build(DesignDocument document, DesignControlRegistry registry,
        IPlatformDispatcher dispatcher, DesignerPreviewServices services, ConditionalWeakTable<LayoutElement, object> created)
    {
        var candidate = new DesignRealization(dispatcher, services, DesignModel.Read(document, registry));
        try
        {
            if (document.Window.Content is { } content)
            {
                candidate._root.Content = BuildElement(content);
            }
            candidate._tree.Root = candidate._root;
            candidate.Snapshot = candidate._tree.Update(new(document.Window.ClientSize.Width, document.Window.ClientSize.Height));
            return candidate;
        }
        catch (Exception failure)
        {
            try { candidate.Dispose(); }
            catch (Exception cleanup) { throw new AggregateException(failure, cleanup); }
            throw;
        }

        LayoutElement BuildElement(DesignElement element)
        {
            var descriptor = registry.Get(element.TypeId);
            LayoutElement visual = descriptor.CreateVisual() ??
                throw new DesignRejection($"The '{descriptor.DisplayName}' factory returned null.");
            if (!visual.CheckAccess() || visual.Tree is not null || visual.Parent is not null ||
                !created.TryAdd(visual, new object()))
            {
                throw new DesignRejection($"The '{descriptor.DisplayName}' factory must return a fresh, detached visual.");
            }
            candidate.Visuals.Add(element.Id, visual);
            candidate.Ids.Add(visual, element.Id);
            if (!descriptor.RuntimeType.IsInstanceOfType(visual))
            {
                throw new DesignRejection($"The '{descriptor.DisplayName}' factory returned an incompatible visual.");
            }

            ApplyProperties(visual, element, descriptor, candidate.Model.Get(element.Id).Slot, document.Resources);
            if (visual is GridPanel grid) { grid.CaptureTrackLayout = true; }

            var children = element.Children.Select(child => new DesignSlotChild(
                ResolveSlot(child, descriptor, document.Resources), BuildElement(child.Element))).ToArray();
            foreach (var slot in descriptor.Slots)
            {
                slot.AttachChildren(visual, [.. children.Where(child => child.Child.SlotId == slot.Id)]);
            }
            foreach (var child in children)
            {
                if (!OwnedBy(visual, child.Visual))
                {
                    throw new DesignRejection($"Slot '{child.Child.SlotId}' did not attach its authored child.");
                }
                if (visual is GridPanel gridParent) { ValidateGridCell(gridParent, child.Visual); }
            }
            return visual;
        }

        bool OwnedBy(LayoutElement owner, LayoutElement child)
        {
            for (Visual? visual = child.Parent; visual is not null; visual = visual.Parent)
            {
                if (ReferenceEquals(visual, owner)) { return true; }
                if (candidate.Ids.ContainsKey(visual)) { return false; }
            }
            return false;
        }
    }

    private static DesignChild ResolveSlot(DesignChild child, DesignControlDescriptor descriptor,
        ImmutableDictionary<string, DesignValue> resources)
    {
        var properties = child.Properties;
        foreach (var pair in properties)
        {
            if (pair.Value is not DesignResourceReference) { continue; }
            var slot = descriptor.Slots.First(item => item.Id == child.SlotId);
            Type type = slot.Properties.First(item => item.Id == pair.Key).ValueType;
            properties = properties.SetItem(pair.Key, DesignValues.Box(type, DesignValues.Resolve(pair.Value, type, resources)));
        }
        return child with { Properties = properties };
    }

    private static void ValidateGridCell(GridPanel grid, LayoutElement visual)
    {
        int rows = Math.Max(1, grid.Rows.Length), columns = Math.Max(1, grid.Columns.Length);
        if (GridPanel.GetRowSpan(visual) > rows - GridPanel.GetRow(visual) ||
            GridPanel.GetColumnSpan(visual) > columns - GridPanel.GetColumn(visual))
        {
            throw new DesignRejection("A grid cell and its spans must fit the authored tracks.");
        }
    }

    internal static void ApplyProperties(LayoutElement visual, DesignElement element,
        DesignControlDescriptor descriptor, DesignSlotDescriptor slot, ImmutableDictionary<string, DesignValue> resources)
    {
        var pending = element.Properties.Select(pair =>
        {
            var definition = DesignModel.FindProperty(descriptor, slot, pair.Key)!.Property;
            return (Property: definition, Value: DesignValues.Resolve(pair.Value, definition.ValueType, resources));
        }).ToArray();

        bool rangeBounds = visual is RangeControl && pending.Any(item =>
            item.Property == RangeControl.MinimumProperty || item.Property == RangeControl.MaximumProperty);
        if (rangeBounds && visual is RangeControl range)
        {
            double min = (double?)pending.FirstOrDefault(item => item.Property == RangeControl.MinimumProperty).Value ?? range.Minimum;
            double max = (double?)pending.FirstOrDefault(item => item.Property == RangeControl.MaximumProperty).Value ?? range.Maximum;
            range.SetRange(min, max);
        }

        foreach (var item in pending.OrderBy(item => PropertyOrder(item.Property)).ThenBy(item => item.Property.Name, StringComparer.Ordinal))
        {
            if (rangeBounds && (item.Property == RangeControl.MinimumProperty || item.Property == RangeControl.MaximumProperty)) { continue; }
            if (rangeBounds && item.Property == RangeControl.ValueProperty &&
                item.Value is double value && BitConverter.DoubleToInt64Bits(value) == long.MinValue)
            {
                // SetRange authors a local value. Clear the numeric-equal positive zero before
                // assigning the document's explicit negative zero.
                visual.ClearLocalValue(item.Property);
            }
            if (!visual.TrySetLocalValue(item.Property, item.Value, out string? error))
            {
                throw new DesignRejection($"{item.Property.Name}: {error}");
            }
        }

        if (rangeBounds)
        {
            foreach (var property in new[] { RangeControl.MinimumProperty, RangeControl.MaximumProperty, RangeControl.ValueProperty })
            {
                if (!pending.Any(item => item.Property == property)) { visual.ClearLocalValue(property); }
            }
        }
    }

    internal static int PropertyOrder(PropertyDefinition property)
    {
        if (property == ItemsControl.ItemsProperty || property == TextBox.MaxLengthProperty ||
            property == LayoutElement.MinWidthProperty || property == LayoutElement.MinHeightProperty) { return -1; }
        if (property == ItemsControl.SelectedIndexProperty || property == TextBox.TextProperty ||
            property == RangeControl.ValueProperty) { return 1; }
        return 0;
    }

    internal LayoutElement? ExtractContent()
    {
        LayoutElement? result = _root.Content;
        _tree.Root = null;
        _root.Content = null;
        _ownsVisuals = false;
        return result;
    }

    internal LayoutElement[] OwnableVisuals() => [.. Visuals.Values];

    public void Dispose()
    {
        try { _tree.Dispose(); }
        finally
        {
            if (_ownsVisuals)
            {
                try { _root.Content = null; }
                finally { DisposeVisuals(Visuals.Values.Reverse()); }
            }
        }
    }

    internal static void DisposeVisuals(IEnumerable<LayoutElement> visuals)
    {
        List<Exception>? errors = null;
        foreach (var visual in visuals)
        {
            if (visual is not IDisposable disposable) { continue; }
            try { disposable.Dispose(); }
            catch (Exception error) { (errors ??= []).Add(error); }
        }
        if (errors is not null) { throw new AggregateException(errors); }
    }
}
