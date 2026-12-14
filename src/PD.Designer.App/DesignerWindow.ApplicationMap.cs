using Avalonia.Controls;
using Avalonia.Media;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private bool _autoPlot;
    internal void ToggleAutomaticPlots()
    {
        _autoPlot = !_autoPlot;
        Report("Create a matching resource when placing a graph or timeline: " + (_autoPlot ? "On" : "Off"));
        SavePreference("autoPlot", System.Text.Json.Nodes.JsonValue.Create(_autoPlot));
    }
    private readonly StackPanel _applicationMap = new() { Spacing = 5, Margin = new Avalonia.Thickness(8) };
    private readonly Dictionary<Guid, Button> _viewLinks = [];

    internal static bool CanStart(DesignProjectDocument project, Guid id) =>
        project.StartupFormId != id && project.Forms.Any(f => f.FormId == id && f.ViewKind == DesignViewKind.Window &&
            f.WindowKind == DesignWindowKind.Independent && f.OwnerFormId == null);

    internal void SetStartup(Guid id)
    {
        if (!Designing || _cancelResourceDraft != null || _project is not { } project || !CanStart(project.Manifest, id)) { return; }
        ChangeStructure(project.Manifest with { StartupFormId = id });
    }

    private void MarkActive(Guid id)
    {
        foreach (var (key, button) in _viewLinks)
        { button.FontWeight = key == id ? FontWeight.Bold : FontWeight.Normal; }
    }

    private void UpdateApplicationMap()
    {
        _viewLinks.Clear();
        var items = _applicationMap.Children;
        items.Clear();
        items.Add(Heading("Application Structure"));
        if (_project is not { } project)
        {
            items.Add(CommandButton("file.newProject"));
            items.Add(CommandButton("file.open"));
            return;
        }
        var p = project.Manifest;
        var names = p.Forms.ToDictionary(f => f.FormId, f => f.DisplayName);
        var uses = p.Components.ToLookup(c => c.FormId);
        Button Link(Guid key, string title) => ActionButton(title, () =>
        {
            if (!Designing) { Report("Leave Preview to switch designs."); return; }
            try { SwitchForm(key); }
            catch (Exception e) when (Recoverable(e)) { Report(e.Message); }
        });
        items.Add(CommandButton("project.structure", "Edit relationships…"));
        foreach (var group in p.Forms.GroupBy(f => f.ViewKind switch
        {
            DesignViewKind.Page => "Pages",
            DesignViewKind.Component => "Components",
            _ when f.WindowKind == DesignWindowKind.Modal => "Dialogs",
            _ => "Windows"
        }))
        {
            items.Add(Heading(group.Key));
            foreach (var f in group)
            {
                Guid id = f.FormId;
                var link = Link(id, (id == p.StartupFormId ? "★ Startup · " : "") + f.DisplayName);
                ToolTip.SetTip(link, $"{project.Documents[id].Window.Name} · Open design or right-click for options");
                var startup = LocalMenu("Set as startup window", () => Run(() => { SetStartup(id); return Task.CompletedTask; }));
                startup.IsEnabled = CanStart(p, id) && Designing && _cancelResourceDraft == null;
                link.ContextMenu = new ContextMenu { Items = { startup, LocalMenu("Edit relationships…", () =>
                {
                    if (!Designing || _cancelResourceDraft != null) { return; }
                    Run(async () => { SwitchForm(id); await Structure(); });
                }) } };
                _viewLinks.Add(id, link);
                items.Add(link);
                if (f.OwnerFormId is Guid owner) { items.Add(Link(owner, "    Owner · " + names[owner])); }
                foreach (var definition in uses[id].GroupBy(c => c.DefinitionId))
                { items.Add(Link(definition.Key, $"    ◇ {names[definition.Key]} ×{definition.Count()}")); }
            }
        }
        items.Add(CommandButton("project.import"));
        items.Add(CommandButton("project.export"));
        items.Add(ActionButton("Shared resources…", () => Run(OpenResourceManager)));
    }
}
