using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace PD.Designer;

/// <summary>One authored value that the Avalonia realization preserves but does not apply, or applies approximately.</summary>
public sealed record DesignCompatibilityNote(Guid? ElementId, string Message);

/// <summary>
/// The migration report of an authored document. Opening never changes a document: every legacy value stays in the
/// document and round-trips, and this report lists the values whose effect differs under Avalonia. The C# generator
/// writes the same information as comments and output notes.
/// </summary>
public static class DesignCompatibility
{
    private static readonly Regex PropertyPath = new(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.CultureInvariant);

    public static ImmutableArray<DesignCompatibilityNote> Analyze(DesignDocument document, DesignControlRegistry registry,
        DesignDocument? sharedLibrary = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(registry);
        var model = DesignModel.Read(document, registry, sharedLibrary: sharedLibrary);
        var notes = new List<DesignCompatibilityNote>();

        if (document.Window.Properties.TryGetValue("chrome", out var chrome) &&
            model.Resources.Resolve(chrome, typeof(WindowChromeMode)) is WindowChromeMode.Custom)
        {
            notes.Add(new(document.Window.Id, "Custom chrome removes the system title bar; Windows Snap Layouts on the maximize button are not available."));
        }
        foreach (var node in model.Nodes.Values.OrderBy(node => node.Element.Id))
        {
            var element = node.Element;
            var descriptor = registry.Get(element.TypeId);
            string label = element.Name ?? descriptor.DisplayName;
            foreach (var pair in element.Properties.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var property = DesignModel.FindProperty(descriptor, node.Slot, pair.Key);
                if (property?.Target is DesignPropertyTarget.Preserved preserved)
                {
                    notes.Add(new(element.Id, $"{label}: {property.DisplayName} is preserved but not applied. {preserved.Reason}"));
                }
                else if (pair.Key == "visibility" && model.Resources.Resolve(pair.Value, typeof(Visibility)) is Visibility.Hidden)
                {
                    notes.Add(new(element.Id, $"{label}: Hidden is applied as not visible; Avalonia does not reserve layout space for hidden controls."));
                }
                else if (pair.Key == "text-format" && model.Resources.Resolve(pair.Value, typeof(PD.Rendering.Text.TextFormat)) is
                    PD.Rendering.Text.TextFormat format && (!format.Font.Variations.IsDefaultOrEmpty || format.Tracking != 0))
                {
                    notes.Add(new(element.Id, $"{label}: font variations and tracking are preserved but not applied."));
                }
            }
            foreach (var entry in element.EventHandlers)
            {
                if (descriptor.Events.FirstOrDefault(item => item.Id == entry.Key) is { ClrEvent: null } unmatched)
                {
                    notes.Add(new(element.Id, $"{label}: the {unmatched.DisplayName} event has no Avalonia equivalent and is not connected."));
                }
            }
            if (node.Edge is { } edge)
            {
                if (edge.Properties.ContainsKey("header-template"))
                {
                    notes.Add(new(element.Id, $"{label}: the tab header appearance is preserved but Avalonia tabs use their theme."));
                }
                if (edge.Properties.TryGetValue("is-closable", out var closable) && closable.LiteralValue is true)
                {
                    notes.Add(new(element.Id, $"{label}: the closable tab setting is preserved; Avalonia tab items have no close button."));
                }
            }
        }

        foreach (var entry in document.ResourceLibrary.OrderBy(entry => entry.Value.Name, StringComparer.Ordinal))
        {
            switch (model.Resources.Get(entry.Key))
            {
                case CompiledStyle style:
                    foreach (string id in style.NotRealized)
                    {
                        notes.Add(new(null, $"Style {entry.Value.Name}: the {id} setter is preserved but has no Avalonia style setter."));
                    }
                    break;
                case ControlTemplate:
                    notes.Add(new(null, $"Appearance {entry.Value.Name}: declarative vector appearances are preserved but not applied."));
                    break;
            }
        }

        var features = document.Features;
        if (!features.IsEmpty)
        {
            foreach (var source in features.Sources.Where(source => !PropertyPath.IsMatch(source.Id)))
            {
                notes.Add(new(null, $"Binding source '{source.Id}' must be renamed to a property path, such as Customer.Name, before C# generation."));
            }
            foreach (var binding in features.Bindings)
            {
                var node = model.Get(binding.TargetId);
                var property = DesignModel.FindProperty(registry.Get(node.Element.TypeId), node.Slot, binding.PropertyId);
                if (property?.Target is not (DesignPropertyTarget.Member or DesignPropertyTarget.Attached))
                {
                    notes.Add(new(binding.TargetId, $"The binding of {property?.DisplayName ?? binding.PropertyId} has no single Avalonia property and is not generated."));
                }
                if (binding.UpdateTrigger == BindingUpdateTrigger.EditCommit && binding.Mode is BindingMode.TwoWay or BindingMode.OneWayToSource)
                {
                    notes.Add(new(binding.TargetId, "Edit-commit updates use Avalonia's LostFocus trigger."));
                }
            }
            foreach (var shortcut in features.Shortcuts)
            {
                if (AvaloniaRealization.Gesture(shortcut.Gesture) is null)
                {
                    notes.Add(new(shortcut.ScopeId, $"The {shortcut.Gesture.Modifiers}+{shortcut.Gesture.Key} shortcut has no Avalonia key gesture."));
                }
                else if (shortcut.Gesture.KeyKind == ShortcutKeyKind.Physical)
                {
                    notes.Add(new(shortcut.ScopeId, $"The physical-key shortcut for '{shortcut.CommandId}' uses Avalonia's logical key gesture."));
                }
            }
            if (!features.Transitions.IsEmpty)
            {
                notes.Add(new(null, "Transitions animate every change of their property; the legacy state triggers are preserved."));
            }
        }
        return [.. notes.Distinct()];
    }
}
