using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Layout;
using PD.Serialization;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private readonly ContextMenu _artboardContext = new();
    private readonly TextBox _outputText = new() { IsReadOnly = true, IsMultiline = true, AccessibleName = "Designer output" };
    private readonly Border _sourcePane = new();

    private static WorkspaceLayout WithAuxiliaryPanes(WorkspaceLayout layout)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        Visit(layout.Root);
        DockNode root = layout.Root;
        var hidden = layout.HiddenPaneIds;
        // Arrangements saved before the resource panes existed receive the browser beside Hierarchy
        // and a hidden editor area below the artboard.
        if (!found.Contains("resources") && FindGroup(root, "hierarchy") is { Role: DockRole.Tool } objects)
        {
            root = Replace(root, objects.Id, objects with { PaneIds = objects.PaneIds.Add("resources") });
            if (hidden.Contains("hierarchy")) { hidden = hidden.Add("resources"); }
            found.Add("resources");
        }
        if (!found.Contains("resource-editor"))
        {
            var editors = new DockGroup(Unique("resource-editors"), DockRole.Document, ["resource-editor"]);
            var area = Split(Orientation.Vertical, Star(3, 120), Star(2, 160));
            root = FindGroup(root, "design") is { Role: DockRole.Document } document
                ? Replace(root, document.Id, new DockSplit(Unique("document-area"), area, document, editors))
                : new DockSplit(Unique("document-area"), area, root, editors);
            hidden = hidden.Add("resource-editor");
        }
        layout = new(root, hidden);
        var absent = new[] { "output", "source", "resources" }.Where(pane => !found.Contains(pane)).ToImmutableArray();
        if (absent.IsEmpty) { return layout; }
        return new(new DockSplit(Unique("designer-workspace"), Split(Orientation.Vertical, Star(1, 0), Fixed(240, 100)),
            layout.Root, new DockGroup(Unique("designer-panels"), DockRole.Tool, absent)), [.. layout.HiddenPaneIds, .. absent]);

        static DockGroup? FindGroup(DockNode node, string pane) => node switch
        {
            DockGroup group when group.PaneIds.Contains(pane) => group,
            DockSplit split => FindGroup(split.First, pane) ?? FindGroup(split.Second, pane),
            _ => null
        };

        static DockNode Replace(DockNode node, string id, DockNode replacement) => node.Id == id ? replacement : node switch
        {
            DockSplit split => split with { First = Replace(split.First, id, replacement), Second = Replace(split.Second, id, replacement) },
            _ => node
        };

        string Unique(string basis)
        {
            string result = basis;
            for (int index = 2; !nodeIds.Add(result); index++) { result = basis + index; }
            return result;
        }

        void Visit(DockNode node)
        {
            nodeIds.Add(node.Id);
            if (node is DockGroup group) { found.UnionWith(group.PaneIds); }
            if (node is DockSplit split) { Visit(split.First); Visit(split.Second); }
        }
    }

    private void RevealPane(string id)
    {
        _workspace.TrySetPaneVisible(id, true);
        if (_workspace.Layout is not { } layout) { return; }
        var root = Select(layout.Root);
        if (root != layout.Root) { _workspace.SetWorkspace(_workspace.Panes, layout with { Root = root }); }
        UpdateCommandMenus();

        DockNode Select(DockNode node) => node switch
        {
            DockGroup group when group.PaneIds.Contains(id) => group with { SelectedPaneId = id },
            DockSplit split => split with { First = Select(split.First), Second = Select(split.Second) },
            _ => node
        };
    }

    private void RefreshOutput()
    {
        _outputText.TextFormat = _appearanceService.Code;
        _outputText.Text = string.Join(Environment.NewLine, _output);
    }

    private void PreferenceControlChanged()
    {
        if (_preferencesPreviewing) { return; }
        if (_surface is not null)
        {
            _preferences = _preferences with
            {
                Grid = _grid.IsChecked, Snap = _snap.IsChecked, Guides = _guides.IsChecked,
                Rulers = _surface.ShowRulers, LayoutOverlays = _surface.ShowLayoutGuides
            };
        }
        UpdateCommandMenus();
        QueuePreferenceSave();
    }

    private void RememberRecent(string path)
    {
        _preferences = _preferences with { RecentFiles = _preferences.RecentLimit == 0 ? [] :
            [.. new[] { Path.GetFullPath(path) }.Concat(_preferences.RecentFiles ?? [])
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(_preferences.RecentLimit)] };
        UpdatePreferenceMenus();
        QueuePreferenceSave();
    }

    private void UpdatePreferenceMenus()
    {
        if (_recentMenu is null || _workspaceMenu is null) { return; }
        var recent = ImmutableArray.CreateBuilder<MenuItem>();
        foreach (string path in (_preferences.RecentFiles ?? []).Take(_preferences.RecentLimit))
        {
            bool exists = File.Exists(path);
            recent.Add(Submenu(Path.GetFileName(path) + (exists ? "" : " (unavailable)"),
                new MenuItem { Header = "Open " + path, IsEnabled = exists,
                    Command = new DesignerCommand(() => FileCommand(() =>
                    {
                        if (Path.GetExtension(path).Equals(".pdproject", StringComparison.OrdinalIgnoreCase))
                        {
                            var project = ProjectFiles.Open(path);
                            ReplaceIfConfirmed(() => OpenProjectWorkspace(project));
                        }
                        else { OpenDesignPath(path); }
                    })) },
                Menu("Remove", () =>
                {
                    _preferences = _preferences with { RecentFiles = [.. (_preferences.RecentFiles ?? []).Where(item => item != path)] };
                    UpdatePreferenceMenus();
                    QueuePreferenceSave();
                })));
        }
        if (recent.Count == 0) { recent.Add(new MenuItem { Header = "No recent files", IsEnabled = false }); }
        _recentMenu.Items = recent.ToImmutable();
        var workspaces = ImmutableArray.CreateBuilder<MenuItem>();
        workspaces.Add(new MenuItem { Header = "Default", Kind = MenuItemKind.Radio, IsChecked = _preferences.ActiveWorkspace is null,
            Command = new DesignerCommand(() => SelectWorkspace(null)) });
        foreach (string name in _settings?.WorkspaceNames ?? [])
        {
            workspaces.Add(new MenuItem { Header = name, Kind = MenuItemKind.Radio, IsChecked = _preferences.ActiveWorkspace == name,
                Command = new DesignerCommand(() => SelectWorkspace(name)) });
        }
        workspaces.Add(Separator());
        workspaces.Add(Menu("Save current as…", () => NameWorkspace(rename: false)));
        if (_preferences.ActiveWorkspace is { } active)
        {
            workspaces.Add(Menu("Rename active…", () => NameWorkspace(rename: true)));
            workspaces.Add(Menu("Delete active…", () => ShowPanel("Delete workspace", new(440, 145),
                Label("Delete the saved workspace '" + active + "'?"),
                ("Delete", () => { _settings?.WriteWorkspace(active, null); SelectWorkspace(null); }), ("Cancel", null))));
        }
        workspaces.Add(Menu("Reset", () => SelectWorkspace(_preferences.ActiveWorkspace)));
        _workspaceMenu.Items = workspaces.ToImmutable();
    }

    private void NameWorkspace(bool rename)
    {
        if (_settings is null || _workspace.Layout is not { } layout) { return; }
        string? prior = _preferences.ActiveWorkspace;
        var editor = new TextBox { AccessibleName = "Workspace name", Text = rename ? prior ?? "" : "", Height = 32 };
        ShowPanel(rename ? "Rename workspace" : "Save workspace", new(430, 138), editor, ("Save", () => RunAuthoring(() =>
        {
            string name = editor.Text.Trim();
            if (name.Length is < 1 or > 80 || name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                _settings.WorkspaceNames.Any(other => other.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new FormatException("Choose a unique workspace name of 1 to 80 characters.");
            }
            var definition = rename && prior is not null ? _settings.ReadWorkspace(prior) : null;
            _settings.WriteWorkspace(name, definition ?? new(WorkspacePreferences.Pane.From(layout.Root),
                layout.HiddenPaneIds.ToArray(), _preferences.Toolbar ?? []));
            if (rename && prior is not null) { _settings.WriteWorkspace(prior, null); }
            _preferences = _preferences with { ActiveWorkspace = name };
            UpdatePreferenceMenus();
            QueuePreferenceSave();
        })), ("Cancel", null));
    }

    private void SelectWorkspace(string? name)
    {
        try
        {
            var workspace = name is null ? null : _settings?.ReadWorkspace(name) ??
                throw new FormatException("The saved workspace is unavailable.");
            WorkspaceLayout layout = workspace is null ? DefaultWorkspace() :
                WithAuxiliaryPanes((_preferences with { Layout = workspace.Layout, Hidden = workspace.Hidden }).RestoreLayout());
            _workspace.SetWorkspace(_workspace.Panes, layout);
            InstallToolbar(workspace?.Toolbar);
            _preferences = _preferences with { ActiveWorkspace = name };
            UpdatePreferenceMenus();
            UpdateCommandMenus();
            QueuePreferenceSave();
        }
        catch (Exception error) when (SettingsStore.IsReadFailure(error)) { Report(error.Message); }
    }
}
