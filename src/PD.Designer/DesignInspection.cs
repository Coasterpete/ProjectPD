using System.Collections.Immutable;
using PD.Controls;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

using DrawingBrush = PD.Rendering.DrawingBrush;

namespace PD.Designer;

/// <summary>One inspector row: an authored value, its default, and whether the element stores it locally.</summary>
public sealed record DesignPropertyRow(string Id, string DisplayName, Type ValueType, object? Value, bool IsLocal, object? DefaultValue)
{
    public bool IsReadOnly { get; init; }

    /// <summary>The descriptor of an element property; null for names, sizes, slot values and resource keys.</summary>
    public DesignPropertyDescriptor? Property { get; init; }

    /// <summary>
    /// Why the value is stored but not shown by Avalonia, for legacy properties without an Avalonia equivalent.
    /// </summary>
    public string? Note => Property?.Target is DesignPropertyTarget.Preserved preserved ? preserved.Reason : null;
}

/// <summary>The editable property rows of one selected element or of the window.</summary>
public interface IDesignInspection
{
    event EventHandler? Changed;
    IReadOnlyList<DesignPropertyRow> GetProperties();
    bool TrySetLocalValue(string rowId, object? value, out string? validationError);
    bool TryClearLocalValue(string rowId, out string? validationError);
}

internal sealed class DesignInspection(DesignerSession session, Guid id, long version) : IDesignInspection
{
    private const string Slot = "slot/";
    private const string Resource = "resource/";
    private const string Name = "designer/name";
    private const string Client = "designer/client-size";

    public event EventHandler? Changed
    {
        add => session.Changed += value;
        remove => session.Changed -= value;
    }

    public IReadOnlyList<DesignPropertyRow> GetProperties()
    {
        var document = session.Document;
        if (id == document.Window.Id)
        {
            var window = document.Window;
            return
            [
                LocalRow(Name, "Window name", typeof(string), window.Name, true, null),
                LocalRow(Client, "Client size", typeof(WindowSize), window.ClientSize, true, null),
                .. ReadSettings(window.Properties, DesignValues.WindowProperties, "", session.Realization.Model.Resources)
            ];
        }
        if (!session.Realization.Model.Nodes.TryGetValue(id, out var node)) { return []; }

        var descriptor = session.Registry.Get(node.Element.TypeId);
        var resources = session.Realization.Model.Resources;
        var rows = new List<DesignPropertyRow> { LocalRow(Name, "Name", typeof(string), node.Element.Name, node.Element.Name is not null, null) };
        if (node.Edge is { } edge)
        {
            rows.AddRange(ReadSettings(edge.Properties, node.Slot.Properties, Slot, session.Realization.Model.Resources));
        }
        foreach (var property in DesignModel.ApplicableProperties(descriptor, node.Slot))
        {
            bool local = node.Element.Properties.TryGetValue(property.Id, out var authored);
            object? value = local ? resources.Resolve(authored!, property.ValueType) : property.DefaultValue;
            rows.Add(new(property.Id, property.DisplayName, property.ValueType, value, local, property.DefaultValue) { Property = property });

            if (CanReference(property.ValueType) || resources.HasCompatibleResource(property.ValueType))
            {
                string? key = authored switch
                {
                    DesignResourceReference legacy => legacy.Key,
                    DesignResourceIdReference reference => session.Realization.Model.Resources.Entries[reference.Id].Name,
                    _ => null
                };
                rows.Add(LocalRow(Resource + property.Id, property.DisplayName + " key", typeof(string), key, key is not null, null));
            }
        }
        return rows;
    }

    public bool TrySetLocalValue(string rowId, object? value, out string? validationError) =>
        TryWrite(rowId, value, clear: false, out validationError);

    public bool TryClearLocalValue(string rowId, out string? validationError) =>
        TryWrite(rowId, null, clear: true, out validationError);

    private bool TryWrite(string rowId, object? value, bool clear, out string? error)
    {
        error = null;
        if (session.InspectionVersion != version)
        {
            error = "The inspector is no longer current.";
            return false;
        }
        if (GetProperties().FirstOrDefault(row => row.Id == rowId) is not { } row)
        {
            error = "The property or value is unavailable.";
            return false;
        }
        return TryPrepare(row, value, clear, out var edit, out error) && session.TryApply(edit!, out error);
    }

    internal bool TryPrepare(DesignPropertyRow descriptor, object? value, bool clear,
        out DesignEdit? edit, out string? error)
    {
        edit = null;
        error = null;
        if (session.InspectionVersion != version || descriptor.IsReadOnly ||
            !clear && !DesignValues.Accepts(descriptor.ValueType, value))
        {
            error = "The property or value is unavailable.";
            return false;
        }
        if (!clear && descriptor.Property?.Validate is { } validate && !validate(value))
        {
            error = $"{descriptor.DisplayName}: the value is outside its valid range.";
            return false;
        }
        string rowId = descriptor.Id;
        if (rowId == Name)
        {
            edit = new DesignEdit.Rename(id, string.IsNullOrWhiteSpace((string?)value) ? null : (string?)value);
        }
        else if (rowId == Client)
        {
            if (value is not WindowSize size)
            {
                error = "A window needs a positive client size.";
                return false;
            }
            edit = new DesignEdit.SetWindowSize(size);
        }
        else if (rowId.StartsWith(Resource, StringComparison.Ordinal))
        {
            DesignValue? authored = null;
            if (value is string key && !string.IsNullOrWhiteSpace(key))
            {
                authored = session.Realization.Model.Resources.FindResourceId(key) is Guid resource
                    ? new DesignResourceIdReference(resource) : new DesignResourceReference(key);
            }
            edit = new DesignEdit.SetProperty(id, rowId[Resource.Length..], authored);
        }
        else
        {
            DesignValue? authored = clear ? null : DesignValues.Box(descriptor.ValueType, value);
            edit = rowId.StartsWith(Slot, StringComparison.Ordinal)
                ? new DesignEdit.SetSlotProperty(id, rowId[Slot.Length..], authored)
                : new DesignEdit.SetProperty(id, rowId, authored);
        }
        return true;
    }

    private static bool CanReference(Type type)
    {
        Type raw = Nullable.GetUnderlyingType(type) ?? type;
        return raw == typeof(RasterImage) || raw == typeof(VectorAsset) || raw == typeof(DrawingBrush) ||
            raw == typeof(TextFormat) || raw == typeof(ControlTemplate) || raw == typeof(ControlIcon);
    }

    private static IEnumerable<DesignPropertyRow> ReadSettings(ImmutableDictionary<string, DesignValue> values,
        ImmutableArray<DesignSlotPropertyDescriptor> descriptors, string prefix, DesignResources resources)
    {
        foreach (var descriptor in descriptors)
        {
            bool local = values.TryGetValue(descriptor.Id, out var value);
            object? effective = local ? resources.Resolve(value!, descriptor.ValueType) : descriptor.DefaultValue;
            yield return LocalRow(prefix + descriptor.Id, descriptor.DisplayName, descriptor.ValueType,
                effective, local, descriptor.DefaultValue);
        }
    }

    private static DesignPropertyRow LocalRow(string id, string name, Type type, object? value, bool local, object? defaultValue) =>
        new(id, name, type, value, local, defaultValue);
}
