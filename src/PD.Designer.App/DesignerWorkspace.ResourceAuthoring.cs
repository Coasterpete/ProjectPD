using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;

namespace PD.Designer.App;

// Resource discovery and authoring: artboard activation, contextual commands, the Resources browser pane,
// Inspector selectors, and the docked editor area. Every change goes through DesignerSession transactions,
// so creation plus assignment is one Undo step and editors stay consistent with Undo and Redo.
internal sealed partial class DesignerWorkspace
{
    private const string BrowserPane = "resources", EditorPane = "resource-editor";
    private readonly DockPanel _resourceBrowser = new() { Padding = new(4, 3, 4, 3) };
    private readonly TextBox _resourceSearch = new() { AccessibleName = "Search resources", MinHeight = 26, Margin = new(0, 0, 0, 3) };
    private readonly ComboBox _resourceFilter = new() { AccessibleName = "Resource category filter", MinHeight = 26, Margin = new(0, 0, 0, 3) };
    private readonly ListBox _resourceList = new() { AccessibleName = "Resources" };
    private readonly Border _resourcePreview = new() { Height = 84, ClipToBounds = true, Padding = new(4), Margin = new(0, 4, 0, 0) };
    private readonly TextBlock _resourceDetails = new() { Wrap = TextWrap.Word, AccessibleName = "Resource details" };
    private readonly ComboBox _resourceNewKind = new() { AccessibleName = "New resource type", MinHeight = 26 };
    private ImmutableArray<ResourceCatalog.Row> _resourceRows = [];
    private object? _resourceBrowserKey;
    private bool _resourceBrowserQueued;

    private readonly DockPanel _editorFrame = new();
    private readonly Border _editorHost = new();
    private readonly StackPanel _editorActions = new() { Orientation = Orientation.Horizontal, Spacing = 6, MinHeight = 32, Margin = new(4, 3, 4, 3) };
    private TabItem _editorTab = null!;
    private Guid? _editorResource;
    private string _editorTitle = "";
    private Action? _editorSync;
    private bool _editorWindowOnce;

    // Presses on the artboard pass through this menu, so the second click of a double-click reaches the control.
    private readonly ContextMenu _resourceMenu = new() { PassOwnerPresses = true };
    private readonly Border _resourceStrip = new() { Visibility = Visibility.Collapsed, Margin = new(0, 2, 0, 4) };
    private MenuItem? _resourceEditMenu;
    private object? _resourceEditMenuKey;

    /// <summary>The resource a control displays: a graph or timeline (PlotResourceId), or a property such as a view's source.</summary>
    private sealed record ResourceSlot(Guid ElementId, string Noun, DesignResourceKind Kind, string? PropertyId, Type? ValueType);

    private bool DockedEditors => _preferences.ResourceEditorPlacement != "Window";

    private void RegisterResourceCommands()
    {
        const CommandUse shell = CommandUse.Preview;
        Register("resources.browser", "Resource browser", "Resources", ShowResourceBrowser, use: shell);
        foreach (var kind in ResourceCatalog.Creatable)
        {
            Register("resources.new." + ResourceCatalog.CommandName(kind), "New " + ResourceCatalog.DisplayName(kind).ToLowerInvariant(),
                "Resources", () => CreateResource(kind), can: () => Designing);
        }
        Register("resources.editSelection", "Edit selected control's resource", "Resources", EditSelectedResource,
            can: () => SelectedResourceSlot() is { } slot && AssignedResource(slot).Id is Guid id && _session.Document.ResourceLibrary.ContainsKey(id));
        Register("resources.newForSelection", "New resource for selected control", "Resources",
            () => { if (SelectedResourceSlot() is { } slot) { CreateResource(slot.Kind, slot); } }, can: () => SelectedResourceSlot() is not null);
        Register("resources.editor.docked", "Dock resource editors below the artboard", "Resources", () => SetEditorPlacement("Docked"),
            use: shell, check: () => DockedEditors, radio: true);
        Register("resources.editor.window", "Open resource editors in a window", "Resources", () => SetEditorPlacement("Window"),
            use: shell, check: () => !DockedEditors, radio: true);
        Register("resources.editor.close", "Close resource editor", "Resources", CloseResourceEditor,
            can: () => _editorResource is not null, use: shell);
    }

    private MenuItem ResourcesMenu()
    {
        _resourceEditMenu = Submenu("Edit");
        var create = ResourceCatalog.Creatable.Select(kind =>
        {
            var item = CommandMenu("resources.new." + ResourceCatalog.CommandName(kind));
            item.Header = ResourceCatalog.DisplayName(kind);
            return item;
        });
        return new MenuItem
        {
            Header = "Resources", Items =
            [
                CommandMenu("resources.browser"), CommandMenu("resources.manage"), Separator(),
                Submenu("New", [.. create]),
                Submenu("Import", CommandMenu("file.import.image"), CommandMenu("file.import.svg"), CommandMenu("file.import.font"),
                    CommandMenu("file.import.library")),
                _resourceEditMenu, Separator(),
                CommandMenu("resources.editSelection"), CommandMenu("resources.newForSelection"), Separator(),
                CommandMenu("resources.licenses"), Separator(),
                Submenu("Editor placement", CommandMenu("resources.editor.docked"), CommandMenu("resources.editor.window")),
                CommandMenu("resources.editor.close")
            ]
        };
    }

    private void UpdateResourceEditMenu()
    {
        if (_resourceEditMenu is null) { return; }
        var library = _documentOpen ? _session.Document.ResourceLibrary : null;
        var key = (library, Designing);
        if (Equals(key, _resourceEditMenuKey)) { return; }
        _resourceEditMenuKey = key;
        var items = ImmutableArray.CreateBuilder<MenuItem>();
        foreach (var group in (library?.Values ?? []).GroupBy(entry => ResourceCatalog.Category(entry.Kind))
                     .OrderBy(group => ResourceCatalog.Categories.Contains(group.Key) ? ResourceCatalog.Categories.IndexOf(group.Key) : int.MaxValue))
        {
            items.Add(Submenu(group.Key, [.. group.OrderBy(entry => entry.Name, StringComparer.Ordinal)
                .Select(entry => Menu($"{entry.Name} ({ResourceCatalog.DisplayName(entry.Kind)})…", () => OpenResource(entry.Id)))]));
        }
        if (items.Count == 0) { items.Add(new MenuItem { Header = "No resources yet. Use New to create one.", IsEnabled = false }); }
        _resourceEditMenu.Items = items.ToImmutable();
        _resourceEditMenu.IsEnabled = Designing;
    }

    // Slots, assignment, and creation.

    private ResourceSlot? ResourceSlotFor(Guid elementId)
    {
        if (!_session.Realization.Model.Nodes.TryGetValue(elementId, out var node)) { return null; }
        return node.Element.TypeId switch
        {
            "pd.graph-editor" => new(elementId, "graph", DesignResourceKind.Graph, null, null),
            "pd.timeline-editor" => new(elementId, "timeline", DesignResourceKind.Timeline, null, null),
            "pd.vector-view" => PropertySlot(elementId, node.Element.TypeId, "source", "vector artwork", DesignResourceKind.VectorArtwork),
            "pd.image-view" => PropertySlot(elementId, node.Element.TypeId, "source", "image", DesignResourceKind.RasterImage),
            _ => null
        };
    }

    private ResourceSlot? PropertySlot(Guid elementId, string typeId, string propertyId, string noun, DesignResourceKind kind) =>
        _registry.Get(typeId).Properties.Concat(BuiltInDesignControls.Attached).FirstOrDefault(item => item.Id == propertyId)
            ?.Property.ValueType is { } type ? new(elementId, noun, kind, propertyId, type) : null;

    private ResourceSlot? SelectedResourceSlot() => Designing && _session.SelectedIds.Length == 1 ? ResourceSlotFor(_session.SelectedIds[0]) : null;

    private ResourceSlot? EmptySelectedSlot(DesignResourceKind kind) =>
        SelectedResourceSlot() is { } slot && slot.Kind == kind && AssignedResource(slot) is (null, null) ? slot : null;

    private (Guid? Id, string? Legacy) AssignedResource(ResourceSlot slot)
    {
        if (!_session.Realization.Model.Nodes.TryGetValue(slot.ElementId, out var node)) { return default; }
        if (slot.PropertyId is null) { return (node.Element.PlotResourceId, null); }
        return node.Element.Properties.GetValueOrDefault(slot.PropertyId) switch
        {
            DesignResourceIdReference reference => (reference.Id, null),
            DesignResourceReference legacy => (null, legacy.Key),
            _ => default
        };
    }

    private ImmutableArray<(Guid? Id, string? Legacy, string Name)> ResourceCandidates(ResourceSlot slot)
    {
        var resources = _session.Realization.Model.Resources;
        var library = _session.Document.ResourceLibrary.Values
            .Where(entry => slot.ValueType is null ? entry.Kind == slot.Kind :
                resources.Values.TryGetValue(entry.Id, out var runtime) && DesignValues.Accepts(slot.ValueType, runtime))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(entry => ((Guid?)entry.Id, (string?)null, entry.Name));
        var legacy = slot.ValueType is not { } type ? [] : _session.Document.Resources
            .Where(pair => DesignValues.Accepts(type, pair.Value.LiteralValue)).OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => ((Guid?)null, (string?)pair.Key, pair.Key + " (legacy)"));
        return [.. library, .. legacy];
    }

    private static DesignEdit AssignResourceEdit(ResourceSlot slot, Guid? id, string? legacy) => slot.PropertyId is null
        ? new DesignEdit.SetPlotResource(slot.ElementId, id)
        : new DesignEdit.SetProperty(slot.ElementId, slot.PropertyId,
            id is Guid resource ? new DesignResourceIdReference(resource) : legacy is { } key ? new DesignResourceReference(key) : null);

    private void AssignResource(ResourceSlot slot, Guid? id, string? legacy)
    {
        if (!Designing || !Apply(AssignResourceEdit(slot, id, legacy))) { return; }
        string? name = id is Guid resource ? _session.Document.ResourceLibrary.GetValueOrDefault(resource)?.Name : legacy;
        Report(name is null ? $"Disconnected the {slot.Noun} from {ElementLabel(slot.ElementId)}."
            : $"Connected {name} to {ElementLabel(slot.ElementId)}.");
    }

    /// <summary>Creates a resource from defaults and opens its editor. A slot, or an empty matching selection, is connected in the same transaction.</summary>
    private void CreateResource(DesignResourceKind kind, ResourceSlot? slot = null)
    {
        if (!Designing) { Report("Open a design in Design mode."); return; }
        if (kind == DesignResourceKind.RasterImage) { FileCommand(() => ImportRaster(slot ?? EmptySelectedSlot(kind))); return; }
        if (kind == DesignResourceKind.Font) { FileCommand(ImportFont); return; }
        slot ??= EmptySelectedSlot(kind);
        var id = Guid.NewGuid();
        var entry = new DesignResource(id, UniqueResourceName(kind.ToString()), kind, DefaultResourceValue(kind));
        DesignEdit edit = new DesignEdit.SetResourceEntry(entry);
        if (slot is not null)
        {
            edit = new DesignEdit.Batch($"New {ResourceCatalog.DisplayName(kind).ToLowerInvariant()} resource",
                [edit, AssignResourceEdit(slot, id, null)]);
        }
        if (!Apply(edit)) { return; }
        Report(slot is null ? $"Created {entry.Name}." : $"Created {entry.Name} and connected it to {ElementLabel(slot.ElementId)}.");
        EditResource(id);
    }

    private DesignValue DefaultResourceValue(DesignResourceKind kind) => kind switch
    {
        DesignResourceKind.Color => new DesignLiteral<ColorRgba32>(new(38, 103, 163)),
        DesignResourceKind.Brush => new DesignLiteral<DesignSolidBrush>(new(new DesignLiteral<ColorRgba32>(new(38, 103, 163)))),
        DesignResourceKind.Typography => new DesignLiteral<TextFormat>(_appearance.Text.DefaultFormat),
        DesignResourceKind.VectorArtwork or DesignResourceKind.Icon => new DesignLiteral<DesignVectorArtwork>(
            new(new(0, 0, 480, 340), new(Guid.NewGuid(), Affine2D.Identity, 1, null, []))),
        DesignResourceKind.Appearance => new DesignLiteral<DesignAppearance>(new(new Thickness(3), [], true, false)),
        DesignResourceKind.Style => new DesignLiteral<DesignStyle>(new("pd.button", null, StyleStates.None, StyleStates.None, [])),
        DesignResourceKind.Theme => new DesignLiteral<DesignTheme>(new([], [])),
        DesignResourceKind.Graph => new DesignLiteral<DesignGraph>(new(DefaultPlot(), [])),
        DesignResourceKind.Timeline => new DesignLiteral<DesignTimeline>(new(DefaultPlot(), [])),
        DesignResourceKind.GridAppearance => new DesignLiteral<GridAppearance>(new()),
        _ => throw new InvalidOperationException("Use a local file to import this resource.")
    };

    private static DesignResourceKind? ResourceKindFor(Type type) => (Nullable.GetUnderlyingType(type) ?? type) switch
    {
        var raw when raw == typeof(DrawingBrush) => DesignResourceKind.Brush,
        var raw when raw == typeof(ColorRgba32) => DesignResourceKind.Color,
        var raw when raw == typeof(TextFormat) => DesignResourceKind.Typography,
        var raw when raw == typeof(VectorAsset) => DesignResourceKind.VectorArtwork,
        var raw when raw == typeof(ControlIcon) => DesignResourceKind.Icon,
        var raw when raw == typeof(ControlTemplate) => DesignResourceKind.Appearance,
        var raw when raw == typeof(RasterImage) => DesignResourceKind.RasterImage,
        var raw when raw == typeof(GridAppearance) => DesignResourceKind.GridAppearance,
        _ => null
    };

    private void OpenResource(Guid id)
    {
        if (!Designing) { Report("Switch to Design mode to edit resources."); return; }
        if (!_session.Document.ResourceLibrary.ContainsKey(id)) { Report("The resource is no longer in this design."); return; }
        RunAuthoring(() => EditResource(id));
    }

    private void EditNamedResource(string key)
    {
        if (!Designing) { return; }
        if (_session.Realization.Model.Resources.FindResourceId(key) is Guid id) { OpenResource(id); }
        else if (_session.Document.Resources.ContainsKey(key)) { RunAuthoring(() => PromoteResource(key)); }
    }

    private void EditSelectedResource()
    {
        if (SelectedResourceSlot() is { } slot && AssignedResource(slot).Id is Guid id) { OpenResource(id); }
    }

    private string ElementLabel(Guid id) =>
        id == _session.Document.Window.Id ? _session.Document.Window.Name :
        _session.Realization.Model.Nodes.TryGetValue(id, out var node)
            ? node.Element.Name ?? _registry.Get(node.Element.TypeId).DisplayName : "the selected control";

    private string OwnerLabel(DesignResourceUse use) => use.OwnerKind switch
    {
        DesignResourceOwnerKind.Window => _session.Document.Window.Name,
        DesignResourceOwnerKind.Resource => _session.Document.ResourceLibrary.GetValueOrDefault(use.OwnerId)?.Name ?? "a resource",
        _ => ElementLabel(use.OwnerId)
    };

    // Artboard activation and contextual menus.

    private void SurfaceActivated(object? sender, DesignerActivation args)
    {
        if (!Designing || !ReferenceEquals(sender, _surface) || ResourceSlotFor(args.ElementId) is null) { return; }
        args.Handled = true;
        var surface = _surface;
        Guid element = args.ElementId;
        Point2D anchor = args.SurfacePoint;
        // The pointer handler finishes first. The menu or editor opens on the next dispatcher turn.
        // A placeholder click and a double-click take the same action. An open menu consumes the next press to dismiss
        // itself, so a menu opens only when there is a choice to make.
        _dispatcher.Post(() =>
        {
            if (!_disposed && Designing && ReferenceEquals(surface, _surface) && ResourceSlotFor(element) is { } slot)
            {
                ActivateResourceSlot(slot, anchor);
            }
        });
    }

    private void ActivateResourceSlot(ResourceSlot slot, Point2D anchor)
    {
        var (assigned, legacy) = AssignedResource(slot);
        if (assigned is Guid id && _session.Document.ResourceLibrary.ContainsKey(id)) { OpenResource(id); return; }
        if (legacy is null && slot.Kind != DesignResourceKind.RasterImage && ResourceCandidates(slot).IsEmpty)
        {
            CreateResource(slot.Kind, slot);
            return;
        }
        _resourceMenu.Items = [.. ResourceSlotMenu(slot), Separator(), CommandMenu("resources.browser")];
        Report(_resourceMenu.TryOpen(_surface, anchor)
            ? $"Choose a {slot.Noun} for {ElementLabel(slot.ElementId)}."
            : $"Use Resources › New or the Resources browser to provide a {slot.Noun}.");
    }

    private IEnumerable<MenuItem> ResourceSlotMenu(ResourceSlot slot)
    {
        var (assigned, legacy) = AssignedResource(slot);
        if (assigned is Guid id && _session.Document.ResourceLibrary.TryGetValue(id, out var entry))
        {
            yield return Menu($"Edit {slot.Noun} '{entry.Name}'…", () => OpenResource(id));
        }
        else if (legacy is { } key && _session.Document.Resources.ContainsKey(key) && slot.Kind != DesignResourceKind.RasterImage)
        {
            yield return Menu($"Edit {slot.Noun} '{key}'…", () => EditNamedResource(key));
        }
        if (slot.Kind == DesignResourceKind.RasterImage) { yield return Menu("Import image…", () => FileCommand(() => ImportRaster(slot))); }
        else { yield return Menu($"New {slot.Noun}", () => CreateResource(slot.Kind, slot)); }
        if (slot.Kind == DesignResourceKind.VectorArtwork) { yield return Menu("Import SVG…", () => FileCommand(() => ImportSvg(slot))); }
        var candidates = ResourceCandidates(slot);
        yield return candidates.IsEmpty
            ? new MenuItem { Header = $"No {slot.Noun} resources to assign yet", IsEnabled = false }
            : Submenu($"Assign {slot.Noun}", [.. candidates.Select(candidate => new MenuItem
            {
                Header = candidate.Name, Kind = MenuItemKind.Radio,
                IsChecked = candidate.Id == assigned && candidate.Legacy == legacy,
                Command = new DesignerCommand(() => AssignResource(slot, candidate.Id, candidate.Legacy))
            })]);
        if (assigned is not null || legacy is not null)
        {
            yield return Menu($"Disconnect {slot.Noun}", () => AssignResource(slot, null, null));
        }
    }

    /// <summary>The Resources submenu for the artboard and hierarchy context menus.</summary>
    private MenuItem? ResourceContextMenu()
    {
        if (!Designing || _session.SelectedIds.Length != 1) { return null; }
        Guid id = _session.SelectedIds[0];
        if (id == _session.Document.Window.Id) { return null; }
        var items = new List<MenuItem>();
        if (ResourceSlotFor(id) is { } slot) { items.AddRange(ResourceSlotMenu(slot)); }
        var used = _session.Document.ResourceLibrary.Values
            .Where(entry => _session.GetResourceUses(entry.Id).Any(use => use.OwnerId == id))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray();
        if (used.Length > 0)
        {
            if (items.Count > 0) { items.Add(Separator()); }
            items.Add(Submenu("Edit resources used here", [.. used.Select(entry =>
                Menu($"{ResourceCatalog.DisplayName(entry.Kind)} · {entry.Name}…", () => OpenResource(entry.Id)))]));
        }
        if (items.Count > 0) { items.Add(Separator()); }
        items.Add(CommandMenu("resources.browser"));
        items.Add(CommandMenu("resources.manage"));
        return Submenu("Resources", [.. items]);
    }

    // Inspector selectors.

    private LayoutElement ResourceRowEditor(ComboBox choices, PropertyEditorContext context, FilteredInspection source, Type type)
    {
        if (source.Selection.Length != 1) { return choices; }
        var row = new DockPanel();
        string propertyId = context.Row.Descriptor.Id["resource/".Length..];
        if (ResourceKindFor(type) is { } kind && (ResourceCatalog.Creatable.Contains(kind) || kind == DesignResourceKind.RasterImage))
        {
            var slot = new ResourceSlot(source.Selection[0], ResourceCatalog.DisplayName(kind).ToLowerInvariant(), kind, propertyId, type);
            Dock(row, DockSide.Right, InspectorButton("New", $"Create a {slot.Noun} resource and use it here.", () => CreateResource(kind, slot)));
        }
        if (context.Row.Value.EffectiveValue is string { Length: > 0 } key)
        {
            Dock(row, DockSide.Right, InspectorButton("Edit", $"Edit the resource {key}.", () => EditNamedResource(key)));
        }
        row.AddChild(choices);
        return row;
    }

    private Button InspectorButton(string label, string tip, Action action)
    {
        var button = ActionButton(label, new(() => _dispatcher.Post(() => { if (!_disposed && Designing) { action(); } })));
        button.MinHeight = 26;
        button.Margin = new(4, 0, 0, 0);
        button.AccessibleName = tip;
        ToolTipService.SetText(button, tip);
        return button;
    }

    private void RefreshResourceStrip(Guid id)
    {
        _resourceStrip.Child = null;
        _resourceStrip.Visibility = Visibility.Collapsed;
        if (_showEvents || _brushTarget is not null || id == Guid.Empty || _session.SelectedIds.Length != 1 ||
            ResourceSlotFor(id) is not { PropertyId: null } slot) { return; }
        var panel = new StackPanel { Spacing = 3 };
        var heading = Label(char.ToUpperInvariant(slot.Noun[0]) + slot.Noun[1..] + " resource");
        Styling.SetClasses(heading, ["heading"]);
        panel.AddChild(heading);
        var candidates = ResourceCandidates(slot);
        Guid? assigned = AssignedResource(slot).Id;
        int selected = 0;
        for (int index = 0; index < candidates.Length; index++) { if (candidates[index].Id == assigned) { selected = index + 1; } }
        var choices = new ComboBox
        {
            AccessibleName = heading.Text, MinHeight = 26,
            Items = [new("Not connected"), .. candidates.Select(candidate => new SelectionItem(candidate.Name))], SelectedIndex = selected
        };
        choices.SelectionChanged += (_, args) =>
        {
            if (args.NewValue < 0 || args.NewValue == selected) { return; }
            var pick = args.NewValue == 0 ? default : candidates[args.NewValue - 1];
            _dispatcher.Post(() => { if (!_disposed && Designing) { AssignResource(slot, pick.Id, pick.Legacy); } });
        };
        var row = new DockPanel();
        Dock(row, DockSide.Right, InspectorButton("New", $"Create a {slot.Noun} resource and connect it to this control.",
            () => CreateResource(slot.Kind, slot)));
        if (assigned is Guid current)
        {
            Dock(row, DockSide.Right, InspectorButton("Edit", $"Open the {slot.Noun} editor.", () => OpenResource(current)));
        }
        row.AddChild(choices);
        panel.AddChild(row);
        var hint = new TextBlock
        {
            Wrap = TextWrap.Word,
            Text = assigned is null ? $"Double-click the control on the artboard to create or assign a {slot.Noun}."
                : $"Double-click the control on the artboard to edit its {slot.Noun}."
        };
        Styling.SetClasses(hint, ["secondary"]);
        panel.AddChild(hint);
        _resourceStrip.Child = panel;
        _resourceStrip.Visibility = Visibility.Visible;
    }

    // Resources browser pane.

    private LayoutElement CreateResourceBrowser()
    {
        _resourceFilter.Items = [.. ResourceCatalog.Filters.Select(filter => new SelectionItem(filter))];
        _resourceFilter.SelectedIndex = 0;
        _resourceNewKind.Items = [.. ResourceCatalog.Creatable.Select(kind => new SelectionItem(ResourceCatalog.DisplayName(kind))),
            new("Image from file…"), new("Vector artwork from SVG…"), new("Font from file…")];
        _resourceNewKind.SelectedIndex = 0;
        ToolTipService.SetText(_resourceSearch, "Search by name, type, or category.");
        ToolTipService.SetText(_resourceFilter, "Show one category, unused resources, or resources used by the selection.");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new(0, 4, 0, 0) };
        actions.AddChild(BrowserButton("resource-edit", "Edit", "Open the selected resource in its editor. Double-click a resource to edit it.",
            EditBrowserResource));
        actions.AddChild(BrowserButton("resource-assign", "Assign", "Use the selected resource on the selected artboard controls.",
            AssignBrowserResource));
        actions.AddChild(BrowserButton("resource-manage", "Manage", "Rename, duplicate, replace, delete, or export the selected resource.",
            ManageBrowserResource));
        var create = new DockPanel { Margin = new(0, 4, 0, 0) };
        Dock(create, DockSide.Right, BrowserButton("resource-new", "New",
            "Create a resource of the chosen type. An empty matching control in the selection is connected to it.", CreateBrowserResource));
        create.AddChild(_resourceNewKind);
        Dock(_resourceBrowser, DockSide.Top, _resourceSearch);
        Dock(_resourceBrowser, DockSide.Top, _resourceFilter);
        Dock(_resourceBrowser, DockSide.Bottom, create);
        Dock(_resourceBrowser, DockSide.Bottom, actions);
        Dock(_resourceBrowser, DockSide.Bottom, _resourceDetails);
        Dock(_resourceBrowser, DockSide.Bottom, _resourcePreview);
        _resourceBrowser.AddChild(_resourceList);
        _resourceSearch.TextChanged += (_, _) => QueueResourceBrowserRefresh();
        _resourceFilter.SelectionChanged += (_, _) => QueueResourceBrowserRefresh();
        _resourceList.SelectionChanged += (_, _) => ShowBrowserResourceDetails();
        _resourceList.AddHandler(InputEvents.PointerPressed, (_, args) =>
        {
            if (args.ChangedButton == PointerButton.Primary && args.ClickCount == 2) { _dispatcher.Post(EditBrowserResource); }
        }, RoutingPhase.Bubble, handledEventsToo: true);
        _resourceList.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (!args.Handled && args.Input.LogicalKey == Key.Enter) { args.Handled = true; EditBrowserResource(); }
        });
        return _resourceBrowser;

        Button BrowserButton(string id, string label, string tip, Action action)
        {
            var button = ActionButton(label, new(action));
            button.AccessibleName = label + " resource";
            ToolTipService.SetText(button, tip);
            AddCommand(id, button);
            return button;
        }
    }

    private void ShowResourceBrowser()
    {
        RevealPane(BrowserPane);
        RefreshResourceBrowser(force: true);
        _dispatcher.Post(() => { if (!_disposed) { _resourceSearch.TryFocus(); } });
    }

    private void QueueResourceBrowserRefresh()
    {
        if (_resourceBrowserQueued || _disposed) { return; }
        _resourceBrowserQueued = true;
        _dispatcher.Post(() =>
        {
            _resourceBrowserQueued = false;
            if (!_disposed) { RefreshResourceBrowser(); }
        });
    }

    private void RefreshResourceBrowser(bool force = false)
    {
        // A collapsed or background tab refreshes when the workspace shows it.
        if (!force && !IsShown(_resourceBrowser)) { return; }
        var document = _session.Document;
        string filter = ResourceCatalog.Filters[Math.Clamp(_resourceFilter.SelectedIndex, 0, ResourceCatalog.Filters.Length - 1)];
        string selection = filter == ResourceCatalog.SelectionFilter ? string.Join(",", _session.SelectedIds) : "";
        var key = (document.ResourceLibrary, document.Resources, _session.Realization.Model.Resources, _resourceSearch.Text, filter,
            selection, _documentOpen, Designing);
        if (!force && Equals(key, _resourceBrowserKey)) { return; }
        _resourceBrowserKey = key;
        var previous = BrowserRow;
        _resourceRows = _documentOpen
            ? ResourceCatalog.Query(document, _session.GetResourceUses, _resourceSearch.Text, filter, _session.SelectedIds) : [];
        int index = -1;
        for (int at = 0; at < _resourceRows.Length && previous is not null; at++)
        {
            var row = _resourceRows[at];
            if (row.Resource?.Id == previous.Resource?.Id && row.LegacyKey == previous.LegacyKey) { index = at; break; }
        }
        _resourceList.Items = [.. _resourceRows.Select(row => new SelectionItem(row.Text))];
        _resourceList.SelectedIndex = index >= 0 ? index : _resourceRows.IsEmpty ? -1 : 0;
        foreach (string id in new[] { "resource-edit", "resource-assign", "resource-manage", "resource-new" })
        {
            _commands[id].IsEnabled = Designing;
        }
        ShowBrowserResourceDetails();
    }

    private ResourceCatalog.Row? BrowserRow =>
        (uint)_resourceList.SelectedIndex < (uint)_resourceRows.Length ? _resourceRows[_resourceList.SelectedIndex] : null;

    private void ShowBrowserResourceDetails()
    {
        _resourcePreview.Child = null;
        switch (BrowserRow)
        {
            case { Resource: { } entry } when _session.Document.ResourceLibrary.ContainsKey(entry.Id):
                var uses = _session.GetResourceUses(entry.Id);
                var owners = uses.Select(OwnerLabel).Distinct(StringComparer.Ordinal).ToArray();
                _resourceDetails.Text = string.Join(Environment.NewLine,
                    $"{ResourceCatalog.DisplayName(entry.Kind)} · {ResourceCatalog.Category(entry.Kind)}",
                    ResourceCatalog.Describe(entry.Kind),
                    owners.Length == 0 ? "Not used yet. Select a control, then choose Assign."
                        : "Used by " + string.Join(", ", owners.Take(3)) + (owners.Length > 3 ? $" and {owners.Length - 3} more" : ""));
                RunAuthoring(() => _resourcePreview.Child = ResourcePreview(entry));
                break;
            case { LegacyKey: { } key }:
                _resourceDetails.Text = $"Legacy resource key '{key}'. Edit gives it a stable identity in the resource library.";
                break;
            default:
                _resourceDetails.Text = !_documentOpen ? "" : _resourceRows.IsEmpty
                    ? "No matching resources. Choose a type below and select New."
                    : "Select a resource to see where it is used.";
                break;
        }
    }

    private void EditBrowserResource()
    {
        if (!Designing) { Report("Switch to Design mode to edit resources."); return; }
        switch (BrowserRow)
        {
            case { Resource: { } entry }: OpenResource(entry.Id); break;
            case { LegacyKey: { } key }: EditNamedResource(key); break;
            default: Report("Select a resource in the Resources browser."); break;
        }
    }

    private void AssignBrowserResource()
    {
        if (!Designing) { return; }
        if (BrowserRow is { Resource: { } entry } && _session.Document.ResourceLibrary.ContainsKey(entry.Id)) { ApplyResource(entry.Id); }
        else if (BrowserRow is { LegacyKey: not null }) { Report("Choose Edit to give this legacy resource a stable identity, then assign it."); }
    }

    private void ManageBrowserResource()
    {
        if (Designing && BrowserRow is { Resource: { } entry } && _session.Document.ResourceLibrary.ContainsKey(entry.Id))
        {
            ManageResource(entry.Id);
        }
    }

    private void CreateBrowserResource()
    {
        int index = _resourceNewKind.SelectedIndex;
        var creatable = ResourceCatalog.Creatable;
        if ((uint)index < (uint)creatable.Length) { CreateResource(creatable[index]); return; }
        switch (index - creatable.Length)
        {
            case 0: CreateResource(DesignResourceKind.RasterImage); break;
            case 1: FileCommand(() => ImportSvg(EmptySelectedSlot(DesignResourceKind.VectorArtwork))); break;
            case 2: CreateResource(DesignResourceKind.Font); break;
        }
    }

    private static bool IsShown(Visual visual)
    {
        if (visual.Tree is null) { return false; }
        for (Visual? current = visual; current is not null; current = current.Parent)
        {
            if (current is LayoutElement { Visibility: not Visibility.Visible }) { return false; }
        }
        return true;
    }

    // Docked graph, timeline, and vector editors.

    private DockPane CreateResourceEditorPane()
    {
        _editorTab = new(EditorPane, "Resource Editor", _editorFrame) { IsClosable = true };
        Dock(_editorFrame, DockSide.Top, _editorActions);
        _editorFrame.AddChild(_editorHost);
        ShowEditorPlaceholder();
        _workspace.TabClosing += (_, args) =>
        {
            if (args.Item.Id != EditorPane) { return; }
            _dispatcher.Post(() =>
            {
                if (!_disposed && _workspace.Layout?.HiddenPaneIds.Contains(EditorPane) == true) { CloseResourceEditor(); }
            });
        };
        return new(DockRole.Document, _editorTab);
    }

    private void ShowEditorPlaceholder()
    {
        _editorActions.Visibility = Visibility.Collapsed;
        var panel = new StackPanel { Spacing = 8, Padding = new(16) };
        var heading = Label("Graph, timeline, and vector editors open here");
        Styling.SetClasses(heading, ["heading"]);
        panel.AddChild(heading);
        var guide = new TextBlock
        {
            Wrap = TextWrap.Word,
            Text = "Double-click a Graph editor, Timeline editor, or Vector view on the artboard, or select a resource in " +
                "the Resources browser and choose Edit. Undo and Redo include resource edits. Drag this tab to dock the editor elsewhere."
        };
        Styling.SetClasses(guide, ["secondary"]);
        panel.AddChild(guide);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        buttons.AddChild(ActionButton("New graph", _commandRegistry["resources.new.graph"].Command));
        buttons.AddChild(ActionButton("New timeline", _commandRegistry["resources.new.timeline"].Command));
        buttons.AddChild(ActionButton("New vector artwork", _commandRegistry["resources.new.vectorArtwork"].Command));
        buttons.AddChild(ActionButton("Resource browser", _commandRegistry["resources.browser"].Command));
        panel.AddChild(buttons);
        _editorHost.Child = panel;
    }

    /// <summary>
    /// Shows an editor page built by an existing resource workspace, docked below the artboard or in its owned window.
    /// Docked pages call <paramref name="sync"/> after document changes such as Undo, Redo, or a rename.
    /// </summary>
    private void PresentResourceEditor(Guid resourceId, string kind, WindowSize size, LayoutElement page, Action sync,
        params (string Label, Action? Action)[] choices)
    {
        string name = _session.Document.ResourceLibrary.GetValueOrDefault(resourceId)?.Name ?? "";
        if (_editorWindowOnce || !DockedEditors)
        {
            var windowChoices = choices;
            if (!_editorWindowOnce)
            {
                // Window placement offers a one-click switch back to the docked editor area.
                Action dock = () =>
                {
                    SetEditorPlacement("Docked");
                    _dispatcher.Post(() => { if (!_disposed) { OpenResource(resourceId); } });
                };
                windowChoices = [.. choices, ("Dock below artboard", dock)];
            }
            ShowPanel(kind + " — " + name, size, page, windowChoices);
            return;
        }
        ReleaseResourceEditor();
        _editorResource = resourceId;
        _editorTitle = kind;
        _editorSync = sync;
        foreach (var (label, action) in choices)
        {
            if (action is null) { continue; }
            _editorActions.AddChild(ActionButton(label, new(() => { if (Designing) { RunAuthoring(action); } })));
        }
        var window = ActionButton("Open in window", new(() => OpenResourceInWindow(resourceId)));
        ToolTipService.SetText(window, "Edit this resource in a separate window.");
        _editorActions.AddChild(window);
        _editorActions.AddChild(ActionButton("Close", new(CloseResourceEditor)));
        _editorActions.Visibility = Visibility.Visible;
        _editorHost.Child = page;
        foreach (var plot in Descendants(page).Prepend(page).OfType<Control>().Where(control => control is GraphEditor or TimelineEditor))
        {
            ConfigurePlot(plot);
        }
        _editorTab.Header = kind + " — " + name;
        RevealPane(EditorPane);
        Report($"Editing {name} below the artboard. Drag the editor tab to dock it elsewhere.");
    }

    private void OpenResourceInWindow(Guid id)
    {
        if (_owner is null || _modalOpen) { Report("Close the open dialog, then try again."); return; }
        if (_editorResource == id) { CloseResourceEditor(); }
        _editorWindowOnce = true;
        try { EditResource(id); }
        finally { _editorWindowOnce = false; }
    }

    private void ReleaseResourceEditor()
    {
        _editorResource = null;
        _editorSync = null;
        _editorTitle = "";
        foreach (var child in _editorActions.Children.ToArray()) { _editorActions.RemoveChild(child); }
        _editorHost.Child = null;
    }

    private void CloseResourceEditor()
    {
        bool open = _editorResource is not null;
        ReleaseResourceEditor();
        ShowEditorPlaceholder();
        _editorTab.Header = "Resource Editor";
        if (open) { _workspace.TrySetPaneVisible(EditorPane, false); }
        UpdateCommandMenus();
    }

    private void SyncResourceEditor()
    {
        _editorFrame.IsEnabled = Designing;
        if (_editorResource is not Guid id) { return; }
        if (!_documentOpen || !_session.Document.ResourceLibrary.TryGetValue(id, out var entry))
        {
            CloseResourceEditor();
            Report("Closed the resource editor because its resource was removed.");
            return;
        }
        _editorTab.Header = _editorTitle + " — " + entry.Name;
        _editorSync?.Invoke();
    }

    private bool InResourceEditor(Visual? visual)
    {
        for (; visual is not null; visual = visual.Parent) { if (visual == _editorFrame) { return true; } }
        return false;
    }

    private void SetEditorPlacement(string placement)
    {
        _preferences = _preferences with { ResourceEditorPlacement = placement };
        QueuePreferenceSave();
        UpdateCommandMenus();
        Report(placement == "Docked" ? "Graph, timeline, and vector editors open below the artboard."
            : "Graph, timeline, and vector editors open in a separate window.");
    }
}
