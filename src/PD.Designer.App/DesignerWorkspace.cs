using System.Collections.Immutable;
using System.Globalization;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Themes;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace : IDisposable
{
    private readonly IPlatformDispatcher _dispatcher;
    private readonly DesignerAppearance _appearance;
    private readonly string? _preferencesPath;
    private WorkspacePreferences _preferences;
    private readonly WorkspaceHost _workspace = new();
    private readonly ToolBar _toolbar = new() { Height = 38 };
    private readonly Dictionary<string, LayoutElement> _toolbarGroups = new(StringComparer.Ordinal);
    private readonly Queue<string> _output = new();
    private readonly DesignControlRegistry _registry = DesignControlRegistry.CreateApplicationCatalog();
    private readonly StackPanel _toolbox = new() { Spacing = 2, Padding = new(5, 0, 5, 5) };
    private readonly ScrollViewer _toolScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBox _search = new() { Height = 28, AccessibleName = "Search toolbox", Margin = new(4) };
    private readonly TextBox _rename = new() { Height = 26, AccessibleName = "Rename selected element", Visibility = Visibility.Collapsed };
    private readonly TreeView _hierarchy = new() { AccessibleName = "Document hierarchy", ItemHeight = 23 };
    private readonly PropertyGrid _inspector = new() { AccessibleName = "Property inspector" };
    private readonly TextBlock _status = Label("Ready");
    private readonly Border _surfaceHost = new();
    private readonly ContextMenu _hierarchyMenu = new();
    private readonly Dictionary<string, Visual> _commands = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _tools = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextBlock> _toolHeadings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VectorControlIcon> _icons = new(StringComparer.Ordinal);
    private readonly DesignerCommand _undo, _redo, _delete, _duplicate;
    private readonly Button _modeButton;
    private readonly ToggleButton _grid, _snap, _guides;
    private DesignerSession _session = null!;
    private DesignerSurface _surface = null!;
    private bool _synchronizing, _queued, _filterQueued, _disposed;
    private long _treeRevision = -1;
    private DesignDocument? _treeDocument;
    private int _previewActivations;
    private Guid? _renameId, _moveId;
    private DesignControlDescriptor? _tool;
    private double _scale = 1;

    internal DesignerWorkspace(IPlatformDispatcher dispatcher, DesignerAppearance appearance, string? preferencesPath = null)
    {
        _dispatcher = dispatcher;
        _appearance = appearance;
        _preferencesPath = preferencesPath;
        _preferences = WorkspacePreferences.Read(preferencesPath, out var preferenceError);
        _files = new(new(_registry, appearance.Assets));
        _exporter = new(_registry, _files);
        Root = new() { TextServices = appearance.Text, AccessibleName = "PD Designer" };
        if (_preferences.ShellThemePath is string themePath)
        {
            try { _shellTheme = ReadShellTheme(themePath); }
            catch (Exception error) when (IsFileFailure(error)) { preferenceError = "Could not load the Designer theme. " + error.Message; }
        }
        ApplyShellTheme(Root);
        var enumTypes = _registry.Search().SelectMany(item => item.Properties)
            .Select(item => item.Property.ValueType).Where(type => type.IsEnum)
            .Append(typeof(WindowChromeMode)).Append(typeof(DockSide)).Distinct();
        _inspector.Editors = InspectorEditors.Create(appearance.Text.DefaultFormat, Report, dispatcher, enumTypes,
            () => (_preferences.NumberFormat, _preferences.NumberCulture));
        _inspector.SpecializedEditor = ResourcePropertyEditor;
        _inspector.Editors.Register(typeof(DrawingBrush), context => ActionButton("Edit brush", new(() =>
        {
            var editor = new BrushEditor { Brush = context.Row.Value.EffectiveValue as DrawingBrush, ShowPickers = true };
            var panel = new StackPanel();
            panel.AddChild(ColorChoices(editor.ChooseColor));
            panel.AddChild(editor);
            ShowPanel(context.Row.Descriptor.Name, new(540, 650), new ScrollViewer
                { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                ("Apply", () => { _ = context.TryCommit(editor.Brush, out var error); if (error is not null) { Report(error); } }),
                ("Cancel", null));
        })));
        _inspector.Editors.Register(typeof(ColorRgba32), context => ActionButton("Edit color", new(() =>
        {
            var editor = new ColorEditor { Color = (ColorRgba32)context.Row.Value.EffectiveValue!, ShowPicker = true };
            var panel = new StackPanel();
            panel.AddChild(ColorChoices(editor.ChooseColor));
            panel.AddChild(editor);
            ShowPanel(context.Row.Descriptor.Name, new(440, 456), panel,
                ("Apply", () =>
                {
                    if (context.TryCommit(editor.Color, out var error)) { RememberColor(editor.Color); }
                    else if (error is not null) { Report(error); }
                }),
                ("Cancel", null));
        })));
        _inspector.PropertyEdited += (_, args) => Report("Updated " + args.NewValue.Descriptor.Name);

        _undo = new(() => Replay(undo: true), () => Designing && _session.CanUndo);
        _redo = new(() => Replay(undo: false), () => Designing && _session.CanRedo);
        _delete = new(() => Apply(new DesignEdit.Delete(_session.SelectedIds)), CanEditSelection);
        _duplicate = new(() => Apply(_surface.CreateDuplicateEdit()),
            () => CanEditSelection() && !_session.SelectedIds.Contains(_session.Document.Window.Content?.Id ?? Guid.Empty));

        var layout = new DockPanel();
        Root.Content = layout;
        Dock(layout, DockSide.Top, new MenuBar
        {
            Height = 30,
            Items =
            [
                new() { Header = "File", AccessKey = Key.F, Items = FileMenu() },
                new() { Header = "Edit", AccessKey = Key.E, Items =
                    [Menu("Undo", _undo, new(Key.Z, KeyModifiers.Control)), Menu("Redo", _redo, new(Key.Y, KeyModifiers.Control)),
                     Menu("Delete", _delete), Menu("Duplicate", _duplicate, new(Key.D, KeyModifiers.Control)),
                     new MenuItem { Header = "Align selection", Items =
                     [AlignMenu("Left edges", CanvasAlignment.Left), AlignMenu("Horizontal centers", CanvasAlignment.HorizontalCenter),
                      AlignMenu("Right edges", CanvasAlignment.Right), AlignMenu("Top edges", CanvasAlignment.Top),
                      AlignMenu("Vertical centers", CanvasAlignment.VerticalCenter), AlignMenu("Bottom edges", CanvasAlignment.Bottom)] }] },
                new() { Header = "View", AccessKey = Key.V, Items =
                    [Menu("Zoom in", () => Zoom(1.25)), Menu("Zoom out", () => Zoom(0.8)),
                     Menu("Fit to view", Fit), Menu("Grid options", GridOptions),
                     Menu("Toggle rulers", () => _surface.ShowRulers = !_surface.ShowRulers),
                     Menu("Toggle layout overlays", () => _surface.ShowLayoutGuides = !_surface.ShowLayoutGuides),
                     Menu("Numeric display…", NumericDisplay),
                     Menu("Artboard background…", ChooseArtboardBackground),
                     Menu("Toolbox", () => TogglePane("toolbox")), Menu("Hierarchy", () => TogglePane("hierarchy")),
                     Menu("Inspector", () => TogglePane("inspector")), Menu("Customize toolbar…", CustomizeToolbar),
                     Menu("Switch light or dark appearance", ToggleShellTheme),
                     Menu("Load Designer theme…", () => FileCommand(ChooseShellTheme)), Menu("Reset workspace", ResetWorkspace),
                     Menu("Designer output…", ShowDesignerOutput)] },
                new() { Header = "Design", AccessKey = Key.D, Items = [Menu("Switch design or preview", SwitchMode)] },
                new() { Header = "Resources", Items =
                    [Menu("Resource manager…", ShowResourceLibrary), Menu("Import editable SVG…", () => FileCommand(ImportSvg)),
                     Menu("Import font face…", () => FileCommand(ImportFont)), Menu("Import library or theme…", () => FileCommand(ImportResourceLibrary)),
                     Menu("Asset licenses…", () => FileCommand(EditAssetLicenses))] },
                new() { Header = "Application", Items = ApplicationMenu() }
            ]
        });

        _modeButton = ActionButton("Preview", new(SwitchMode));
        _grid = Toggle("Grid", _preferences.Grid, state => _surface.Options = _surface.Options with { ShowGrid = state });
        _snap = Toggle("Snap", _preferences.Snap, state => _surface.Options = _surface.Options with { SnapToGrid = state });
        _guides = Toggle("Align", _preferences.Guides, state => _surface.Options = _surface.Options with { SnapToAlignment = state });
        foreach (var toggle in new[] { _grid, _snap, _guides }) { Styling.SetClasses(toggle, ["toolbar-toggle"]); }
        Styling.SetClasses(_modeButton, ["icon-button"]);
        ToolTipService.SetText(_guides, "Snap to nearby edges and centers while dragging.");
        AddToolbarGroup("Edit", AddCommand("new", ToolbarButton("New design", ToolbarGlyph.New, new(NewDesign))),
            AddCommand("undo", ToolbarButton("Undo", ToolbarGlyph.Undo, _undo)),
            AddCommand("redo", ToolbarButton("Redo", ToolbarGlyph.Redo, _redo)),
            AddCommand("delete", ToolbarButton("Delete selection", ToolbarGlyph.Delete, _delete)),
            AddCommand("duplicate", ToolbarButton("Duplicate selection", ToolbarGlyph.Duplicate, _duplicate)));
        AddToolbarGroup("Zoom", AddCommand("zoom-out", ToolbarButton("Zoom out", ToolbarGlyph.ZoomOut, new(() => Zoom(0.8)))),
            AddCommand("zoom-in", ToolbarButton("Zoom in", ToolbarGlyph.ZoomIn, new(() => Zoom(1.25)))),
            AddCommand("fit", ToolbarButton("Fit to view", ToolbarGlyph.Fit, new(Fit))));
        AddToolbarGroup("Guides", AddCommand("grid", _grid), AddCommand("snap", _snap), AddCommand("align", _guides));
        AddToolbarGroup("Preview", AddCommand("mode", _modeButton));
        InstallToolbar(_preferences.Toolbar);
        Dock(layout, DockSide.Top, _toolbar);
        Dock(layout, DockSide.Bottom, new StatusBar { Height = 27, Items = [_status] });

        var palette = new DockPanel();
        var searchRow = new DockPanel();
        Dock(searchRow, DockSide.Left, Label("Search"));
        searchRow.AddChild(_search);
        Dock(palette, DockSide.Top, searchRow);
        _toolScroll.Content = _toolbox;
        palette.AddChild(_toolScroll);
        _search.TextChanged += (_, _) => QueueToolboxFilter();

        var documentTree = new DockPanel();
        Dock(documentTree, DockSide.Bottom, _rename);
        documentTree.AddChild(_hierarchy);
        ContextMenu.SetMenu(_hierarchy, _hierarchyMenu);
        _hierarchy.SelectionChanged += (_, args) =>
        {
            if (_synchronizing || !Designing || !Guid.TryParse(args.NewValue, out Guid id) ||
                _hierarchy.SelectedId != args.NewValue) { return; }
            _session.TrySelect([id]);
            UpdateHierarchyMenu();
        };
        _hierarchy.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (!Designing) { return; }
            if (args.Input.LogicalKey == Key.F2) { BeginRename(); args.Handled = true; }
            else if (args.Input.LogicalKey == Key.Delete && CanEditSelection())
            {
                _delete.Execute(null);
                args.Handled = true;
            }
        }, RoutingPhase.Tunnel);
        _rename.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (args.Input.LogicalKey == Key.Escape) { FinishRename(); args.Handled = true; }
            if (args.Input.LogicalKey == Key.Enter && _renameId is { } target)
            {
                string? next = string.IsNullOrWhiteSpace(_rename.Text) ? null : _rename.Text;
                if (Apply(new DesignEdit.Rename(target, next))) { FinishRename(); }
                args.Handled = true;
            }
        }, RoutingPhase.Tunnel);

        _workspace.SetWorkspace(
            [Pane("toolbox", "Toolbox", palette), Pane("hierarchy", "Hierarchy", documentTree),
             Pane("inspector", "Inspector", CreateInspector()), Pane("design", "Artboard", _surfaceHost, DockRole.Document)],
            DefaultWorkspace());
        if (_preferences.Layout is not null)
        {
            try { _workspace.SetWorkspace(_workspace.Panes, _preferences.RestoreLayout()); }
            catch (Exception error) when (error is FormatException or ArgumentException)
            {
                preferenceError = "Workspace arrangement was reset. " + error.Message;
            }
        }
        layout.AddChild(_workspace);

        Root.CommandBindings =
        [
            new(new(Key.Z, KeyModifiers.Control), _undo),
            new(new(Key.Y, KeyModifiers.Control), _redo),
            new(new(Key.D, KeyModifiers.Control), _duplicate),
            new(new(Key.N, KeyModifiers.Control), new DesignerCommand(NewDesign)),
            new(new(Key.O, KeyModifiers.Control), new DesignerCommand(() => FileCommand(OpenDesign))),
            new(new(Key.S, KeyModifiers.Control), new DesignerCommand(() => FileCommand(() => SaveDesign(false)))),
            new(new(Key.S, KeyModifiers.Control | KeyModifiers.Shift), new DesignerCommand(() => FileCommand(() => SaveDesign(true))))
        ];
        BuildToolbox();
        InstallNewDesign(open: true);
        if (preferenceError is not null) { Report(preferenceError); }
    }

    internal ControlRoot Root { get; }
    internal DesignerSession Session => _session;
    internal DesignerSurface Surface => _surface;

    internal void SetScale(double scale)
    {
        _scale = scale;
        _surface.DisplayScale = scale;
    }

    private bool Designing => _documentOpen && _surface is not null && _surface.Mode == DesignerMode.Design;

    private void NewDesign()
    {
        FileCommand(() => ReplaceIfConfirmed(() => InstallNewDesign(open: true)));
    }

    private void InstallNewDesign(bool open)
    {
        LeaveAuthoredProject();
        InstallDocument(CreateNewForm("MainWindow"), open, null, null);
        Report(open ? "Drag controls onto the Canvas. Drag empty space to select several controls." : "Design closed. Choose New or Open.");
    }

    internal DesignDocument CreateNewForm(string name) => new(Guid.NewGuid(),
        new(Guid.NewGuid(), name, new(740, 550), BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid() },
            BuiltInDesignControls.EmptyValues), _appearance.CreateResources());

    private void InstallDocument(DesignDocument document, bool open, string? path, string? fileHash,
        ProjectTab? retained = null, bool inProject = false)
    {
        string? contentHash = fileHash is null || inProject ? null : _files.ContentIdentity(document);
        var preview = new DesignerPreviewServices(_appearance.Text, _appearance.Theme);
        var candidate = retained?.Session ?? (inProject && _applicationProject?.Library is { } library
            ? new DesignerSession(_dispatcher, _registry, document, preview, library)
            : new DesignerSession(_dispatcher, _registry, document, preview));
        var surface = retained?.Surface ?? new DesignerSurface(candidate) { DisplayScale = _scale };
        surface.Options = surface.Options with
        {
            ShowGrid = _grid.IsChecked, SnapToGrid = _snap.IsChecked, SnapToAlignment = _guides.IsChecked,
            GridSpacing = _surface?.Options.GridSpacing ?? _preferences.GridSpacing
        };
        surface.ShowRulers = _surface?.ShowRulers ?? _preferences.Rulers;
        surface.ShowLayoutGuides = _surface?.ShowLayoutGuides ?? true;
        surface.ArtboardGrid = _surface?.ArtboardGrid ?? _preferences.ArtboardGrid ?? GridAppearance.Artboard;
        var previous = _session;
        if (_surface is not null)
        {
            if (!inProject) { _surface.TrySetMode(DesignerMode.Design, out _); }
            _surface.RemoveHandler(InputEvents.KeyPressed, SurfaceKey);
        }
        if (previous is not null) { previous.Changed -= SessionChanged; }
        _renameId = null;
        _rename.Visibility = Visibility.Collapsed;
        _moveId = null;
        _session = candidate;
        ObserveSource(candidate);
        _surface = surface;
        surface.SetWorkspacePaint(_preferences.Dark ? new(51, 57, 67) : new(218, 221, 225));
        InitializeFileState(open, path, fileHash, contentHash);
        if (retained is not null) { _savedContent = retained.Saved; }
        _surface.AddHandler(InputEvents.KeyPressed, SurfaceKey);
        if (retained is null) { _surface.InteractionFinished += (_, _) =>
        {
            if (_surface.LastInteractionError is { } error) { Report(error); }
            else { Report("Design interaction complete"); }
        }; }
        _session.Changed += SessionChanged;
        _inspector.Source = null;
        if (inProject)
        {
            _projectArtboard.Child = _surface;
            _surfaceHost.Child = _projectDocumentShell;
        }
        else { _surfaceHost.Child = open ? _surface : null; }
        if (previous is not null && (!_projectOpenTabs.Values.Any(tab => tab.Session == previous)) && previous != candidate)
        {
            previous.Dispose();
        }
        _treeRevision = -1;
        if (open && retained is null) { _session.TrySelect([document.Window.Id]); }
        Refresh();
        _dispatcher.Post(() =>
        {
            if (open && retained is null && !_disposed && _session.Document.Id == document.Id) { _surface.FitToView(); }
        });
    }

    private void BuildToolbox()
    {
        foreach (var category in _registry.Search().GroupBy(item => item.Category))
        {
            var heading = Label(category.Key);
            heading.TextFormat = _appearance.Heading;
            heading.Height = 23;
            _toolHeadings.Add(category.Key, heading);
            _toolbox.AddChild(heading);
            foreach (var descriptor in category)
            {
                var row = new DockPanel();
                var icon = descriptor.Icon ?? Icon(descriptor.Category);
                if (icon is VectorControlIcon vector)
                {
                    Dock(row, DockSide.Left, new VectorView
                    {
                        Source = vector.Source, Width = 14, Height = 14, Margin = new(1, 0, 5, 0),
                        VerticalAlignment = LayoutAlignment.Center
                    });
                }
                row.AddChild(new TextBlock { Text = descriptor.DisplayName, VerticalAlignment = LayoutAlignment.Center });
                var button = new Button
                {
                    Height = 27, Content = row, AccessibleName = descriptor.DisplayName
                };
                Styling.SetClasses(button, _tool?.TypeId == descriptor.TypeId ? ["toolbox-item", "tool-selected"] : ["toolbox-item"]);
                if (DesignPlacement.PlacementHint(descriptor) is { } hint) { ToolTipService.SetText(button, hint); }
                button.AddHandler(InputEvents.PointerPressed, (_, args) =>
                {
                    if (!Designing || args.ChangedButton != PointerButton.Primary) { return; }
                    ChooseTool(descriptor);
                    _surface.TryBeginToolboxDrag(descriptor.TypeId, args);
                    args.Handled = true;
                }, RoutingPhase.Tunnel);
                button.AddHandler(ButtonBase.ActivatedEvent, (_, _) => ChooseTool(descriptor));
                _tools.Add(descriptor.TypeId, button);
                _toolbox.AddChild(button);
            }
        }
    }

    private void QueueToolboxFilter()
    {
        if (_filterQueued || _disposed) { return; }
        _filterQueued = true;
        _dispatcher.Post(() =>
        {
            _filterQueued = false;
            if (_disposed) { return; }
            var matches = _registry.Search(_search.Text);
            var ids = matches.Select(item => item.TypeId).ToHashSet(StringComparer.Ordinal);
            var categories = matches.Select(item => item.Category).ToHashSet(StringComparer.Ordinal);
            foreach ((string id, var button) in _tools)
            {
                button.Visibility = ids.Contains(id) ? Visibility.Visible : Visibility.Collapsed;
            }
            foreach ((string category, var heading) in _toolHeadings)
            {
                heading.Visibility = categories.Contains(category) ? Visibility.Visible : Visibility.Collapsed;
            }
        });
    }

    private void ChooseTool(DesignControlDescriptor descriptor)
    {
        if (!Designing) { return; }
        if (_tool is { } current && _tools.TryGetValue(current.TypeId, out var previous)) { Styling.SetClasses(previous, ["toolbox-item"]); }
        _tool = descriptor;
        if (_tools.TryGetValue(descriptor.TypeId, out var button)) { Styling.SetClasses(button, ["toolbox-item", "tool-selected"]); }
        Report(DesignPlacement.PlacementHint(descriptor) ?? $"Drag {descriptor.DisplayName} onto the artboard, or place it from Hierarchy.");
        UpdateHierarchyMenu();
    }

    private void SessionChanged(object? sender, EventArgs args)
    {
        ObserveSource(_session);
        if (_queued || _disposed) { return; }
        _queued = true;
        _dispatcher.Post(() =>
        {
            _queued = false;
            if (!_disposed) { Refresh(); }
        });
    }

    private void Refresh()
    {
        _synchronizing = true;
        try
        {
            var document = _session.Document;
            if (_treeRevision != _session.DocumentRevision)
            {
                if (_treeDocument is not { } previous || previous.Window.Id != document.Window.Id ||
                    previous.Window.Name != document.Window.Name ||
                    !SameHierarchy(previous.Window.Content, document.Window.Content) ||
                    !ReferenceEquals(previous.Resources, document.Resources) ||
                    !ReferenceEquals(previous.ResourceLibrary, document.ResourceLibrary))
                {
                    _hierarchy.Items = !_documentOpen ? [] :
                    [
                        new(document.Window.Id.ToString("N"), document.Window.Name,
                            document.Window.Content is { } item ? [Tree(item)] : [], Icon("Layout"))
                    ];
                    if (_documentOpen) { _hierarchy.TrySetExpanded(document.Window.Id.ToString("N"), true); }
                }
                _treeDocument = document;
                _treeRevision = _session.DocumentRevision;
            }
            var selection = _session.SelectedIds;
            _hierarchy.SelectedId = Designing && !selection.IsEmpty ? selection[^1].ToString("N") : null;
            RefreshInspector(selection.LastOrDefault());
            RefreshDocumentTitle();
            _hierarchy.IsEnabled = Designing;
            _search.IsEnabled = Designing;
            _toolbox.IsEnabled = Designing;
            _modeButton.IsEnabled = _documentOpen;
            ((TextBlock)_modeButton.Content!).Text = Designing ? "Preview" : "Design";
            _modeButton.AccessibleName = Designing ? "Preview" : "Design";
            _undo.Refresh();
            _redo.Refresh();
            _delete.Refresh();
            _duplicate.Refresh();
            UpdateHierarchyMenu();
        }
        finally { _synchronizing = false; }
    }

    private static bool SameHierarchy(DesignElement? a, DesignElement? b)
    {
        if (ReferenceEquals(a, b)) { return true; }
        if (a is null || b is null || a.Id != b.Id || a.Name != b.Name || a.TypeId != b.TypeId ||
            a.Children.Length != b.Children.Length ||
            !DesignValues.Equal(a.Properties.GetValueOrDefault("visibility"), b.Properties.GetValueOrDefault("visibility")))
        {
            return false;
        }
        for (int index = 0; index < a.Children.Length; index++)
        {
            var old = a.Children[index];
            var current = b.Children[index];
            if (old.SlotId != current.SlotId || !SameHierarchy(old.Element, current.Element)) { return false; }
        }
        return true;
    }

    private TreeItem Tree(DesignElement element)
    {
        _registry.TryGet(element.TypeId, out var descriptor);
        string text = element.Name is { } name ? $"{name} ({descriptor!.DisplayName})" : descriptor!.DisplayName;
        if (element.Properties.TryGetValue("visibility", out var value))
        {
            if (value is DesignResourceReference reference)
            {
                value = _session.Document.Resources.GetValueOrDefault(reference.Key);
            }
            else if (value is DesignResourceIdReference resource)
            {
                value = _session.Document.ResourceLibrary.GetValueOrDefault(resource.Id)?.Value;
            }
            if (value is DesignLiteral<Visibility> { Value: not Visibility.Visible } visibility) { text += $" [{visibility.Value}]"; }
        }
        return new(element.Id.ToString("N"), text, [.. element.Children.Select(child => Tree(child.Element))],
            descriptor.Icon ?? Icon(descriptor.Category));
    }

    private VectorControlIcon Icon(string kind)
    {
        if (!_icons.TryGetValue(kind, out var icon)) { _icons[kind] = icon = DesignerAppearance.RectangleIcon(kind); }
        return icon;
    }

    private void UpdateHierarchyMenu()
    {
        var menu = ImmutableArray.CreateBuilder<MenuItem>();
        if (Designing && _session.SelectedIds.LastOrDefault() is var target && target != Guid.Empty)
        {
            menu.Add(Menu("Rename", BeginRename));
            if (target != _session.Document.Window.Id)
            {
                menu.Add(Menu("Reorder up", () => Reorder(-1)));
                menu.Add(Menu("Reorder down", () => Reorder(1)));
                menu.Add(Menu("Choose for move", () =>
                {
                    _moveId = target;
                    Report("Select the destination in the hierarchy, then choose Move here.");
                    UpdateHierarchyMenu();
                }));
                menu.Add(Menu("Duplicate", _duplicate));
                menu.Add(Menu("Delete", _delete));
            }
            if (_moveId is { } moving && moving != target &&
                _session.Realization.Model.Nodes.TryGetValue(moving, out var moveNode) &&
                !DesignPlacement.IsDescendant(_session.Realization.Model, target, moving))
            {
                foreach (var slot in DestinationSlots(target, _registry.Get(moveNode.Element.TypeId), moveNode.Element, moving))
                {
                    string name = DesignPlacement.SlotName(slot.Site.SlotId);
                    menu.Add(Menu(slot.Occupied ? $"Move here and replace {name}" : $"Move here ({name})",
                        () =>
                        {
                            if (Apply(new DesignEdit.MoveTo(moving, slot.Site, slot.Occupied))) { _moveId = null; }
                        }));
                }
            }
            if (_tool is { } tool)
            {
                var slots = DestinationSlots(target, tool, BuiltInDesignControls.Empty(tool.TypeId)).ToArray();
                if (slots.Length == 0)
                {
                    menu.Add(new MenuItem { Header = $"No compatible slot for {tool.DisplayName}", IsEnabled = false });
                }
                foreach (var slot in slots)
                {
                    string name = DesignPlacement.SlotName(slot.Site.SlotId);
                    menu.Add(Menu(slot.Occupied ? $"Replace {name} with {tool.DisplayName}" : $"Place {tool.DisplayName} in {name}",
                        () => Apply(new DesignEdit.Place(tool.TypeId, slot.Site,
                            DesignPlacement.StarterProperties(tool, slot.Descriptor, slot.Owner, BuiltInDesignControls.EmptyValues),
                            slot.Occupied))));
                }
            }
        }
        _hierarchyMenu.Items = menu.ToImmutable();
    }

    private IEnumerable<(DesignChildSite Site, bool Occupied, DesignSlotDescriptor Descriptor, LayoutElement? Owner)>
        DestinationSlots(Guid target, DesignControlDescriptor tool, DesignElement child, Guid? moving = null)
    {
        var window = _session.Document.Window;
        if (target == window.Id)
        {
            var slot = DesignValues.WindowSlot;
            if (DesignPlacement.Accepts(slot, null, tool, child))
            {
                yield return (new(target, slot.Id, 0), window.Content is not null && window.Content.Id != moving, slot, null);
            }
            yield break;
        }
        var design = _session.Realization;
        if (!design.Model.Nodes.TryGetValue(target, out var node) || !design.Visuals.TryGetValue(target, out var owner)) { yield break; }
        foreach (var slot in _registry.Get(node.Element.TypeId).Slots)
        {
            if (!DesignPlacement.Accepts(slot, owner, tool, child)) { continue; }
            int children = node.Element.Children.Count(item => item.SlotId == slot.Id && item.Element.Id != moving);
            bool occupied = children == slot.Capacity;
            if (!occupied || slot.Capacity == 1)
            {
                yield return (new(target, slot.Id, occupied ? 0 : children), occupied, slot, owner);
            }
        }
    }

    private void Reorder(int step)
    {
        if (Find(_session.SelectedIds.LastOrDefault()) is not { Parent: { } parent, Edge: { } edge } node) { return; }
        int count = parent.Children.Count(child => child.SlotId == edge.SlotId);
        int index = node.Index + step;
        if (index >= 0 && index < count) { Apply(new DesignEdit.MoveTo(node.Element.Id, new(parent.Id, edge.SlotId, index))); }
    }

    private (DesignElement Element, DesignElement? Parent, DesignChild? Edge, int Index)? Find(Guid id)
    {
        return _session.Document.Window.Content is { } root ? Visit(root, null, null, 0) : null;

        (DesignElement, DesignElement?, DesignChild?, int)? Visit(
            DesignElement node, DesignElement? parent, DesignChild? edge, int index)
        {
            if (node.Id == id) { return (node, parent, edge, index); }
            var counters = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var child in node.Children)
            {
                int next = counters.GetValueOrDefault(child.SlotId);
                if (Visit(child.Element, node, child, next) is { } found) { return found; }
                counters[child.SlotId] = next + 1;
            }
            return null;
        }
    }

    private void BeginRename()
    {
        if (!Designing || _session.SelectedIds.IsEmpty) { return; }
        _renameId = _session.SelectedIds[^1];
        _rename.Text = _renameId == _session.Document.Window.Id ? _session.Document.Window.Name : Find(_renameId.Value)?.Element.Name ?? "";
        _rename.Visibility = Visibility.Visible;
        _rename.TryFocus();
        _rename.SelectAll();
    }

    private void FinishRename()
    {
        _renameId = null;
        _rename.Visibility = Visibility.Collapsed;
        _hierarchy.TryFocus();
    }

    private void SurfaceKey(object? sender, KeyEventArgs args)
    {
        if (Designing && args.Input.LogicalKey == Key.Delete && CanEditSelection())
        {
            _delete.Execute(null);
            args.Handled = true;
        }
    }

    private void ChooseArtboardBackground()
    {
        var editor = new ColorEditor { Color = _surface.Options.Background, ShowPicker = true };
        var panel = new StackPanel();
        panel.AddChild(ColorChoices(editor.ChooseColor));
        panel.AddChild(editor);
        ShowPanel("Artboard background", new(420, 446), panel,
            ("Apply", () => { _surface.Options = _surface.Options with { Background = editor.Color }; RememberColor(editor.Color); }),
            ("Cancel", null));
    }

    private void GridOptions()
    {
        var settings = new StackPanel { Spacing = 5 };
        var snapping = Editor("Snap spacing in logical units", Number(_surface.Options.GridSpacing), settings);
        var (panel, read) = AppearanceEditors.Grid(_surface.ArtboardGrid);
        settings.AddChild(panel);
        ShowPanel("Artboard grid and snapping", new(460, 590), new ScrollViewer
        {
            Content = settings, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        }, ("Apply", () => RunAuthoring(() =>
        {
            double distance = ReadNumber(snapping.Text);
            if (distance is < 1 or > 256) { throw new FormatException("Use snap spacing from 1 to 256 logical units."); }
            var grid = read();
            if (distance != _surface.Options.GridSpacing) { _surface.Options = _surface.Options with { GridSpacing = distance }; }
            _surface.ArtboardGrid = grid;
            Report("Updated artboard grid and snapping.");
        })), ("Cancel", null));
    }

    private void SwitchMode()
    {
        if (!_documentOpen) { return; }
        DesignerMode next = Designing ? DesignerMode.Preview : DesignerMode.Design;
        if (!_surface.TrySetMode(next, out var error)) { Report(error ?? "Preview failed."); return; }
        if (next == DesignerMode.Preview) { _rename.Visibility = Visibility.Collapsed; }
        Refresh();
        Report(next == DesignerMode.Preview ? "Interactive preview" : "Design mode");
    }

    private void Replay(bool undo)
    {
        string? error;
        bool changed = undo ? _session.TryUndo(out error) : _session.TryRedo(out error);
        if (changed || error is not null) { Report(error ?? (undo ? "Undid the last edit" : "Redid the last edit")); }
    }

    private bool Apply(DesignEdit edit)
    {
        bool accepted = _session.TryApply(edit, out var error);
        Report(error ?? "Updated design");
        return accepted;
    }

    private bool CanEditSelection() => Designing && !_session.SelectedIds.IsEmpty &&
        !_session.SelectedIds.Contains(_session.Document.Window.Id);

    private MenuItem AlignMenu(string text, CanvasAlignment alignment) => Menu(text, () =>
    {
        if (_surface.CreateAlignmentEdit(alignment) is { } edit) { Apply(edit); }
        else { Report("Select two or more controls in the same Canvas to align to the last selected control."); }
    });

    private void Zoom(double factor)
    {
        var view = _surface.View;
        _surface.View = view with { Zoom = Math.Clamp(view.Zoom * factor, 0.125, 8) };
        Report(FormattableString.Invariant($"Zoom {_surface.View.Zoom:P0}"));
    }

    private void Fit()
    {
        if (_surface.FitToView()) { Report(FormattableString.Invariant($"Fit to view · {_surface.View.Zoom:P0}")); }
    }

    private void Report(string text)
    {
        _status.Text = text;
        if (_output.Count == 120) { _output.Dequeue(); }
        _output.Enqueue(text.Length <= 4096 ? text : text[..4096]);
    }

    internal void EnableDesktopProbe()
    {
        Root.AddHandler(ButtonBase.ActivatedEvent, (_, args) =>
        {
            if (_surface.Mode != DesignerMode.Preview) { return; }
            for (Visual? owner = args.OriginalSource; owner is not null; owner = owner.Parent)
            {
                if (owner == _surface) { _previewActivations++; return; }
            }
        }, handledEventsToo: true);
    }

    internal object Probe(VisualSnapshot snapshot)
    {
        var points = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var point in _commands) { Track(point.Key, point.Value); }
        foreach (var point in _tools) { Track(point.Key, point.Value); }
        Track("search", _search);
        Track("hierarchy", _hierarchy);
        Track("inspector", _inspector);
        Track("events", _events);
        foreach (var text in Descendants(_events).OfType<TextBox>())
        {
            if (text.AccessibleName is { } name) { Track("event:" + name, text); }
        }
        Track("surface", _surface);
        foreach (var row in _hierarchy.GetAccessibilityItems())
        {
            if (row.Bounds is { } bounds && snapshot.TryConvertPoint(_hierarchy, null,
                new(bounds.X + bounds.Width * 0.65, bounds.Y + bounds.Height / 2), out var point))
            {
                points["tree:" + row.Id] = [point.X, point.Y];
            }
        }
        foreach (var item in Descendants(Root).OfType<MenuItem>()) { Track("menu:" + item.Header, item); }
        foreach (var entry in _session.Realization.Visuals)
        {
            var design = _session.Realization.Snapshot;
            if (!design.TryGetPlacement(entry.Value, out var placement) || !placement.IsVisible) { continue; }
            var bounds = placement.LocalBounds;
            TrackAuthored("authored:" + entry.Key.ToString("N"), new(bounds.Width / 2, bounds.Height / 2));
            TrackAuthored("corner:" + entry.Key.ToString("N"), new(bounds.Right, bounds.Bottom));

            void TrackAuthored(string key, Point2D local)
            {
                if (design.TryConvertPoint(entry.Value, null, local, out var documentPoint) &&
                    _surface.TryDocumentToViewport(documentPoint, out var viewportPoint))
                {
                    points[key] = [viewportPoint.X, viewportPoint.Y];
                }
            }
        }
        foreach (var text in Descendants(_inspector).OfType<TextBox>())
        {
            if (text.AccessibleName is { } name) { Track("property:" + name, text); }
        }
        foreach (var group in Descendants(_surface).OfType<Control>()
                     .Where(item => item is TextBox or Button or CheckBox or Slider or ComboBox).GroupBy(item => item.GetType().Name))
        {
            int index = 0;
            foreach (var control in group) { Track("runtime:" + group.Key + ":" + index++, control); }
        }

        var document = _session.Document;
        var runtime = _surface.Mode == DesignerMode.Preview
            ? Descendants(_surface).OfType<Control>().Select(control => control switch
            {
                TextBox box => "TextBox=" + box.Text,
                CheckBox box => "CheckBox=" + box.IsChecked,
                Slider slider => "Slider=" + slider.Value.ToString("R", CultureInfo.InvariantCulture),
                ComboBox combo => "ComboBox=" + combo.SelectedIndex + ";open=" + combo.IsDropDownOpen,
                _ => null
            }).Where(value => value is not null).ToArray() : [];
        return new
        {
            points,
            document = document.Id,
            documentPath = _documentPath,
            dirty = IsDirty,
            handlers = document.Window.EventHandlers,
            revision = _session.DocumentRevision,
            selected = _session.SelectedIds,
            mode = _surface.Mode.ToString(),
            root = document.Window.Content is { } root ? Describe(root) : null,
            runtime,
            previewActivations = _previewActivations,
            focus = Root.Tree is { } tree ? InputManager.GetForTree(tree)?.FocusedVisual?.GetType().Name : null,
            origin = DocumentPoint(default),
            edge = DocumentPoint(new(document.Window.ClientSize.Width, document.Window.ClientSize.Height)),
            canUndo = _session.CanUndo,
            canRedo = _session.CanRedo,
            status = _status.Text,
            presented = snapshot.Version
        };

        void Track(string key, Visual visual)
        {
            if (snapshot.TryGetPlacement(visual, out var placement) && placement.IsVisible &&
                snapshot.TryConvertPoint(visual, null, new(placement.LocalBounds.Width / 2, placement.LocalBounds.Height / 2), out var point))
            {
                points[key] = [point.X, point.Y];
            }
        }

        double[]? DocumentPoint(Point2D value) =>
            _surface.TryDocumentToViewport(value, out var point) ? [point.X, point.Y] : null;

        static object Describe(DesignElement element) => new
        {
            id = element.Id,
            type = element.TypeId,
            name = element.Name,
            handlers = element.EventHandlers,
            properties = element.Properties.ToDictionary(pair => pair.Key, pair => pair.Value switch
            {
                DesignLiteral<double> value => (object?)value.Value,
                DesignLiteral<double?> value => value.Value,
                DesignLiteral<string> value => value.Value,
                DesignLiteral<int> value => value.Value,
                DesignLiteral<bool> value => value.Value,
                _ => pair.Value.ToString()
            }),
            children = element.Children.Select(child => new { slot = child.SlotId, element = Describe(child.Element) })
        };
    }

    private static IEnumerable<Visual> Descendants(Visual visual)
    {
        foreach (Visual child in visual.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) { yield return descendant; }
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        SavePreferences();
        _surface.TrySetMode(DesignerMode.Design, out _);
        _disposed = true;
        _buildCancellation?.Cancel();
        _session.Changed -= SessionChanged;
        _inspector.Source = null;
        _surfaceHost.Child = null;
        _session.Dispose();
        foreach (var tab in _projectOpenTabs.Values.Where(tab => tab.Session != _session)) { tab.Session.Dispose(); }
    }

    private LayoutElement AddCommand(string id, LayoutElement visual) { _commands.Add(id, visual); return visual; }

    private static DockPane Pane(string id, string title, LayoutElement element, DockRole role = DockRole.Tool) =>
        new(role, new(id, title, element));

    private static DockGroup Group(string id, string pane, DockRole role = DockRole.Tool) => new(id, role, [pane], pane);
    private static GridTrack Fixed(double size, double min) => new(GridUnit.Fixed, size, min);
    private static GridTrack Star(double weight, double min) => new(GridUnit.Star, weight, min);
    private static SplitDefinition Split(Orientation orientation, GridTrack first, GridTrack second) => new(orientation, first, second);

    private static void Dock(DockPanel panel, DockSide side, LayoutElement child)
    {
        DockPanel.SetDock(child, side);
        panel.AddChild(child);
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text, Padding = new(5, 0, 5, 0), VerticalAlignment = LayoutAlignment.Center
    };

    private static MenuItem Menu(string text, Action run, KeyGesture? shortcut = null) => Menu(text, new DesignerCommand(run), shortcut);

    private static MenuItem Menu(string text, DesignerCommand command, KeyGesture? shortcut = null) =>
        new() { Header = text, Command = command, Shortcut = shortcut };

    private static Button ActionButton(string title, DesignerCommand command, double? width = null) =>
        new() { Content = Label(title), Command = command, Height = 28, Width = width };

    private static Button ToolbarButton(string title, ToolbarGlyph glyph, DesignerCommand command)
    {
        var button = new Button { Content = new GlyphIcon(ToolbarMarks[glyph]), AccessibleName = title,
            Command = command, Height = 30, Width = 34 };
        Styling.SetClasses(button, ["icon-button"]);
        ToolTipService.SetText(button, title);
        return button;
    }

    private enum ToolbarGlyph { New, Undo, Redo, Delete, Duplicate, ZoomIn, ZoomOut, Fit }

    private static readonly IReadOnlyDictionary<ToolbarGlyph, StrokeGlyph> ToolbarMarks = new Dictionary<ToolbarGlyph, StrokeGlyph>
    {
        [ToolbarGlyph.New] = new(StrokeGlyph.Closed(new(4, 2), new(11, 2), new(14, 5), new(14, 16), new(4, 16)),
            StrokeGlyph.Open(new(7, 9), new(11, 9)), StrokeGlyph.Open(new(9, 7), new(9, 11))),
        [ToolbarGlyph.Undo] = StrokeGlyph.Undo,
        [ToolbarGlyph.Redo] = StrokeGlyph.Redo,
        [ToolbarGlyph.Delete] = new(StrokeGlyph.Open(new(5, 6), new(6, 16), new(12, 16), new(13, 6)),
            StrokeGlyph.Open(new(3, 5), new(15, 5)), StrokeGlyph.Open(new(7, 5), new(7, 3), new(11, 3), new(11, 5))),
        [ToolbarGlyph.Duplicate] = new(StrokeGlyph.Closed(new(6, 6), new(16, 6), new(16, 16), new(6, 16)),
            StrokeGlyph.Open(new(3, 13), new(3, 3), new(13, 3))),
        [ToolbarGlyph.ZoomIn] = new(StrokeGlyph.Circle(7, 7, 5), StrokeGlyph.Open(new(11, 11), new(16, 16)),
            StrokeGlyph.Open(new(5, 7), new(9, 7)), StrokeGlyph.Open(new(7, 5), new(7, 9))),
        [ToolbarGlyph.ZoomOut] = new(StrokeGlyph.Circle(7, 7, 5), StrokeGlyph.Open(new(11, 11), new(16, 16)),
            StrokeGlyph.Open(new(5, 7), new(9, 7))),
        [ToolbarGlyph.Fit] = new(StrokeGlyph.Open(new(3, 7), new(3, 3), new(7, 3)),
            StrokeGlyph.Open(new(11, 3), new(15, 3), new(15, 7)), StrokeGlyph.Open(new(15, 11), new(15, 15), new(11, 15)),
            StrokeGlyph.Open(new(7, 15), new(3, 15), new(3, 11)))
    };

    private static ToggleButton Toggle(string text, bool initial, Action<bool> change)
    {
        var toggle = new ToggleButton { Content = Label(text), Height = 28, IsChecked = initial };
        toggle.CheckedChanged += (_, args) => change(args.NewValue);
        return toggle;
    }

    private sealed class DesignerCommand(Action run, Func<bool>? canExecute = null) : IControlCommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
        public void Execute(object? parameter) { if (CanExecute(parameter)) { run(); } }
        internal void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
