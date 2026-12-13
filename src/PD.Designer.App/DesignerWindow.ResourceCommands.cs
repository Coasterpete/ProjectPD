using Avalonia.Controls;
using Avalonia.Input;
using PD.Controls;
using PD.Geometry;
using PD.Serialization;

namespace PD.Designer.App;

using Key = Avalonia.Input.Key;
using KeyModifiers = Avalonia.Input.KeyModifiers;

internal sealed partial class DesignerWindow
{
    private readonly ComboBox _resourceKind = new() { ItemsSource = ResourceCatalog.Creatable, SelectedIndex = 0 };

    private void RegisterResourceCommands()
    {
        ShortcutScope[] resource = [ShortcutScope.Global, ShortcutScope.Resources];
        Register("resource.new", "New resource", "Resources", () => Run(NewResource), scopes: resource, protect: true);
        Register("resource.import", "Import resource…", "Resources", () => Run(ImportResource), scopes: resource, protect: true);
        Register("resource.manager", "Resource Manager…", "Resources", () => Run(OpenResourceManager), scopes: resource, protect: true);
        Register("resource.managerEdit", "Edit selected resource", "Resources", scopes: [ShortcutScope.Dialog]);
        Register("resource.newPlot", "Create and assign resource…", "Resources", scopes: [ShortcutScope.Inspector]);
        Register("resource.useShared", "Use project resource in this form", "Resources", scopes: [ShortcutScope.Dialog]);
        Register("resource.copyToProject", "Copy function to project library", "Resources", scopes: [ShortcutScope.Dialog]);
        Register("resource.importLibrary", "Import resource library…", "Resources", () => Run(ImportResourceDefinitions), scopes: resource, protect: true);
        Register("resource.exportLibrary", "Export resource library…", "Resources", () => Run(ExportResourceDefinitions), scopes: resource, protect: true);
        Register("resource.functionLibrary", "Function Library…", "Resources", () => Run(NewFunctionResource), scopes: resource, protect: true);
        Register("resource.functionEdit", "Choose function…", "Resources",
            scopes: [ShortcutScope.Dialog, ShortcutScope.Inspector, ShortcutScope.Graph, ShortcutScope.Timeline]);
        Register("resource.functionLink", "Assign function resource", "Resources", scopes: [ShortcutScope.Dialog]);
        Register("resource.functionFavorite", "Toggle favorite", "Resources", scopes: [ShortcutScope.Dialog]);
        Register("animation.transitions", "Control transitions…", "Animation", scopes: [ShortcutScope.Inspector]);
        Register("animation.removeTransition", "Remove transition", "Animation", scopes: [ShortcutScope.Dialog]);
        Register("resource.edit", "Edit focused resource…", "Resources", scopes: [ShortcutScope.Resources], protect: true);
        Register("resource.rename", "Rename…", "Resources", scopes: [ShortcutScope.Resources], protect: true);
        Register("resource.license", "Asset license…", "Resources", scopes: [ShortcutScope.Resources], protect: true);
        Register("resource.duplicate", "Duplicate resource", "Resources", scopes: [ShortcutScope.Resources], protect: true);
        Register("resource.delete", "Delete resource", "Resources", scopes: [ShortcutScope.Resources], protect: true);
        Register("resource.editAssigned", "Open assigned resource editor…", "Resources", () => Run(EditAssignedPlot),
            scopes: [ShortcutScope.Global, ShortcutScope.Artboard, ShortcutScope.Hierarchy, ShortcutScope.Inspector], protect: true);
        Register("resource.definition", "Edit resource definition…", "Resources", scopes: [ShortcutScope.Dialog], protect: true);
        Register("resource.applyDraft", "Apply resource draft", "Resources", scopes: [ShortcutScope.Graph, ShortcutScope.Timeline, ShortcutScope.Vector]);
        Register("resource.cancelDraft", "Close resource draft", "Resources", scopes: [ShortcutScope.Graph, ShortcutScope.Timeline, ShortcutScope.Vector]);
        ShortcutScope[] drafts = [ShortcutScope.Graph, ShortcutScope.Timeline, ShortcutScope.Vector];
        Register("resource.undoDraft", "Undo draft edit", "Resources", defaults: [.. drafts.Select(scope =>
            new DesignerShortcut(scope, Key.Z, KeyModifiers.Control))], scopes: drafts);
        Register("resource.redoDraft", "Redo draft edit", "Resources", defaults: [.. drafts.SelectMany(scope => new[]
        {
            new DesignerShortcut(scope, Key.Y, KeyModifiers.Control),
            new DesignerShortcut(scope, Key.Z, KeyModifiers.Control | KeyModifiers.Shift)
        })], scopes: drafts);
        Register("resource.gradientAddStop", "Add gradient stop", "Resources", scopes: [ShortcutScope.Dialog]);
        Register("resource.gradientRemoveStop", "Remove gradient stop", "Resources", scopes: [ShortcutScope.Dialog]);
        Register("editor.palette", "Editor command palette…", "Workspace", defaults: [new(ShortcutScope.Dialog, Key.K, KeyModifiers.Control)],
            scopes: [ShortcutScope.Dialog, ShortcutScope.Graph, ShortcutScope.Timeline, ShortcutScope.Vector]);
        foreach (var (prefix, category, scope, delete) in new[]
        {
            ("graph", "Graph", ShortcutScope.Graph, "Delete interpolation point"),
            ("timeline", "Timeline", ShortcutScope.Timeline, "Delete keyframe")
        })
        {
            Register(prefix + ".delete", delete, category, defaults: [new(scope, Key.Delete)], scopes: [scope], protect: true);
            Register(prefix + ".cancelGesture", "Cancel plot gesture", category, defaults: [new(scope, Key.Escape)], scopes: [scope]);
            Register(prefix + ".frameAll", "Frame all", category, defaults: [new(scope, Key.Home)], scopes: [scope]);
            Register(prefix + ".frameSelection", "Frame selection", category, defaults: [new(scope, Key.F)], scopes: [scope]);
            Register(prefix + ".zoomIn", "Zoom plot in", category, scopes: [scope]);
            Register(prefix + ".zoomOut", "Zoom plot out", category, scopes: [scope]);
            Register(prefix + ".shared.previous", "Select previous shared channel", category,
                defaults: [new(scope, Key.Left, KeyModifiers.Control)], scopes: [scope]);
            Register(prefix + ".shared.next", "Select next shared channel", category,
                defaults: [new(scope, Key.Right, KeyModifiers.Control)], scopes: [scope]);
            Register(prefix + ".shared.visibility", "Toggle selected shared channel visibility", category,
                defaults: [new(scope, Key.Space, KeyModifiers.Control)], scopes: [scope]);
            foreach (var (key, _) in PlotDirections)
            {
                Register(prefix + ".nudge" + key, $"Nudge selection {key.ToString().ToLowerInvariant()}", category,
                    defaults: [new(scope, key)], scopes: [scope], protect: true, repeat: true);
                Register(prefix + ".nudgeLarge" + key, $"Nudge selection {key.ToString().ToLowerInvariant()} by large step", category,
                    defaults: [new(scope, key, KeyModifiers.Shift)], scopes: [scope], protect: true, repeat: true);
            }
        }
        foreach (var scope in new[] { ShortcutScope.Graph, ShortcutScope.Timeline, ShortcutScope.Vector })
        {
            string prefix = scope.ToString().ToLowerInvariant();
            Register(prefix + ".grid", "Toggle grid", scope.ToString(), scopes: [scope]);
            Register(prefix + ".snap", "Toggle snapping", scope.ToString(), scopes: [scope]);
            Register(prefix + ".settings", "Grid settings…", scope.ToString(), scopes: [scope]);
            Register(prefix + ".coordinates", "Edit coordinates…", scope.ToString(), scopes: [scope]);
        }
        Register("vector.frameAll", "Frame all", "Vector", defaults: [new(ShortcutScope.Vector, Key.Home)], scopes: [ShortcutScope.Vector]);
        Register("vector.frameSelection", "Frame selection", "Vector", defaults: [new(ShortcutScope.Vector, Key.F)], scopes: [ShortcutScope.Vector]);
        foreach (VectorTool tool in Enum.GetValues<VectorTool>())
        {
            Register("vector.tool." + tool, $"Vector tool — {tool}", "Vector", scopes: [ShortcutScope.Vector]);
        }
        Register("vector.delete", "Delete selected vector shape", "Vector", defaults: [new(ShortcutScope.Vector, Key.Delete)],
            scopes: [ShortcutScope.Vector], protect: true);
        Register("vector.clear", "Clear vector selection", "Vector", defaults: [new(ShortcutScope.Vector, Key.Escape)], scopes: [ShortcutScope.Vector]);
    }

    private static readonly (Key Key, Vector2D Direction)[] PlotDirections =
        [(Key.Left, new(-1, 0)), (Key.Right, new(1, 0)), (Key.Up, new(0, 1)), (Key.Down, new(0, -1))];

    private async Task NewResource()
    {
        if (!Designing || _resourceKind.SelectedItem is not DesignResourceKind kind) { return; }
        if (kind == DesignResourceKind.Function) { await NewFunctionResource(); return; }
        var entry = new DesignResource(Guid.NewGuid(), UniqueResourceName(ResourceCatalog.DisplayName(kind)), kind, DefaultResource(kind));
        if (Apply(new DesignEdit.SetResourceEntry(entry))) { await EditResource(entry.Id); }
    }

    private async Task EditAssignedPlot()
    {
        if (_session.SelectedIds.Length == 1 &&
            _session.Realization.Model.Nodes.TryGetValue(_session.SelectedIds[0], out var node) && AssignedResource(node.Element) is Guid id)
        {
            await EditResource(id);
        }
    }

    private Dictionary<string, Action> PlotCommands(string prefix, Func<bool, bool> frame, Action<double> zoom,
        Func<Vector2D, bool, bool> nudge, Func<bool> delete, Func<bool> cancel, SharedRegionPlot shared)
    {
        var commands = new Dictionary<string, Action>
        {
            [prefix + ".frameAll"] = () => frame(false),
            [prefix + ".frameSelection"] = () => frame(true),
            [prefix + ".zoomIn"] = () => zoom(1.25),
            [prefix + ".zoomOut"] = () => zoom(.8),
            [prefix + ".cancelGesture"] = () => cancel(),
            [prefix + ".delete"] = () =>
            {
                if (!delete()) { Report(prefix == "graph" ? "Select a removable Catmull–Rom interpolation point." : "Select a keyframe that can be removed."); }
            },
            [prefix + ".shared.previous"] = () => shared.CycleChannel(-1),
            [prefix + ".shared.next"] = () => shared.CycleChannel(1),
            [prefix + ".shared.visibility"] = () => shared.ToggleSelectedChannel()
        };
        foreach (var (key, direction) in PlotDirections)
        {
            commands.Add(prefix + ".nudge" + key, () => nudge(direction, false));
            commands.Add(prefix + ".nudgeLarge" + key, () => nudge(direction, true));
        }
        return commands;
    }
}
