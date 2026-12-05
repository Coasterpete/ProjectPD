using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    [Flags]
    private enum CommandUse { None = 0, Text = 1, Repeat = 2, Preview = 4, Modal = 8 }
    private sealed record RegisteredCommand(string Id, string Label, string Category, DesignerCommand Command,
        CommandUse Use, Func<bool>? Checked, bool Radio);

    private readonly Dictionary<string, RegisteredCommand> _commandRegistry = new(StringComparer.Ordinal);
    private readonly List<(string Id, WeakReference<MenuItem> Menu)> _registeredMenus = [];
    private DesignerKeymap _keymap = null!;
    private MenuItem _recentMenu = null!, _workspaceMenu = null!;

    private void RegisterCommands(string? directory)
    {
        _keymap = new(directory is null || _settings is null ? null :
            new SettingsStore(Path.Combine(directory, "keybindings.json"), "ProjectPD.DesignerKeymap", 256 * 1024));
        const CommandUse shell = CommandUse.Preview;
        const CommandUse files = CommandUse.Preview | CommandUse.Text;
        Register("file.new", "New design", "File", NewDesign, "Ctrl+N", use: shell);
        Register("file.open", "Open…", "File", () => FileCommand(OpenDesign), "Ctrl+O", use: shell);
        Register("file.save", "Save", "File", () => FileCommand(() => SaveDesign(false)), "Ctrl+S", () => _documentOpen, files);
        Register("file.saveAs", "Save As…", "File", () => FileCommand(() => SaveDesign(true)), "Ctrl+Shift+S", () => _documentOpen, files);
        Register("file.close", "Close design", "File", () => FileCommand(() => ReplaceIfConfirmed(() => InstallNewDesign(false))),
            can: () => _documentOpen, use: shell);
        Register("file.exit", "Exit", "File", () => _owner?.Close(), use: shell);
        Register("edit.undo", "Undo", "Edit", _undo, [new("Ctrl+Z", DesignerCommandContext.Global)]);
        Register("edit.redo", "Redo", "Edit", _redo, [new("Ctrl+Y", DesignerCommandContext.Global)]);
        Register("edit.duplicate", "Duplicate", "Edit", _duplicate, [new("Ctrl+D", DesignerCommandContext.Global)]);
        Register("edit.cut", "Cut", "Edit", () => CopyElements(true), "Ctrl+X", CanCopyElements);
        Register("edit.copy", "Copy", "Edit", () => CopyElements(false), "Ctrl+C", CanCopyElements);
        Register("edit.paste", "Paste", "Edit", () => PasteElements(false), "Ctrl+V", () => Designing && Root.Clipboard is not null);
        Register("edit.pasteInPlace", "Paste in Place", "Edit", () => PasteElements(true), "Ctrl+Shift+V",
            () => Designing && Root.Clipboard is not null);
        Register("edit.delete", "Delete", "Edit", _delete, InDesign("Delete"));
        Register("edit.rename", "Rename", "Edit", new(BeginRename, () => Designing && !_session.SelectedIds.IsEmpty), InDesign("F2"));
        Register("edit.selectAll", "Select all in container", "Edit", new(SelectContainerChildren, () => Designing), InDesign("Ctrl+A"));
        Register("edit.parent", "Select parent", "Edit", SelectParent, can: CanEditSelection);
        Register("edit.preferences", "Preferences…", "Edit", () => ShowPreferences(), "Ctrl+,", use: files);
        Register("view.zoomIn", "Zoom in", "View", () => Zoom(1.25), "Ctrl+=", use: shell);
        Register("view.zoomOut", "Zoom out", "View", () => Zoom(.8), "Ctrl+-", use: shell);
        Register("view.zoomFit", "Fit to view", "View", Fit, "Ctrl+0", use: shell);
        Register("view.zoom100", "100%", "View", () => _surface.CenterView(1), "Ctrl+1", use: shell);
        Register("view.zoomSelection", "Zoom to selection", "View", () => _surface.FitSelection(), "Ctrl+2", CanEditSelection);
        Register("view.preview", "Design / Preview", "View", SwitchMode, "F5", () => _documentOpen, shell);
        Register("view.grid", "Grid", "View", () => _grid.IsChecked = !_grid.IsChecked, use: shell, check: () => _grid.IsChecked);
        Register("view.snap", "Snap", "View", () => _snap.IsChecked = !_snap.IsChecked, check: () => _snap.IsChecked);
        Register("view.guides", "Alignment guides", "View", () => _guides.IsChecked = !_guides.IsChecked, check: () => _guides.IsChecked);
        Register("view.rulers", "Rulers", "View", () => { _surface.ShowRulers = !_surface.ShowRulers; PreferenceControlChanged(); },
            check: () => _surface?.ShowRulers == true);
        Register("view.overlays", "Layout overlays", "View", () => { _surface.ShowLayoutGuides = !_surface.ShowLayoutGuides; PreferenceControlChanged(); },
            check: () => _surface?.ShowLayoutGuides == true);
        Register("view.output", "Designer Output", "View", ShowDesignerOutput, use: shell);
        Register("view.source", "Generated Source", "View", () => FileCommand(() => ShowGeneratedSource(CSharpFormSourceStyle.Readable)),
            can: () => _documentOpen, use: shell);
        Register("view.palette", "Command palette…", "View", ShowCommandPalette, "Ctrl+Shift+P", use: files);
        Register("appearance.toggle", "Switch light or dark appearance", "Appearance", ToggleShellTheme, use: shell);
        foreach (var (pane, label) in new[] { ("toolbox", "Toolbox"), ("hierarchy", "Hierarchy"), ("inspector", "Inspector"),
                     ("output", "Output"), ("source", "Generated Source"), ("resources", "Resources"), ("resource-editor", "Resource Editor") })
        {
            Register("pane." + pane, label, "Panes", () => TogglePane(pane), use: shell,
                check: () => _workspace.Layout?.HiddenPaneIds.Contains(pane) == false);
        }
        foreach (string mode in new[] { "System", "Light", "Dark", "High contrast" })
        {
            Register("appearance." + mode.Replace(" ", "").ToLowerInvariant(), mode, "Appearance", () => SetAppearanceMode(mode),
                use: shell, check: () => (_preferences.AppearanceMode ?? (_preferences.Dark ? "Dark" : "Light")) == mode, radio: true);
        }
        foreach (var (id, label, direction) in new (string, string, Vector2D)[]
                 { ("Left", "left", new(-1, 0)), ("Right", "right", new(1, 0)), ("Up", "up", new(0, -1)), ("Down", "down", new(0, 1)) })
        {
            Register("artboard.nudge" + id, "Nudge " + label, "Arrange", new(() => _surface.Nudge(direction, false), CanEditSelection),
                [new(id, DesignerCommandContext.Artboard)], CommandUse.Repeat);
            Register("artboard.nudgeLarge" + id, "Nudge " + label + " by large step", "Arrange",
                new(() => _surface.Nudge(direction, true), CanEditSelection),
                [new("Shift+" + id, DesignerCommandContext.Artboard)], CommandUse.Repeat);
        }
        Register("arrange.earlier", "Move earlier", "Arrange", () => Reorder(-1), can: CanEditSelection);
        Register("arrange.later", "Move later", "Arrange", () => Reorder(1), can: CanEditSelection);
        foreach (var (label, alignment) in Alignments)
        {
            Register("arrange.align." + alignment, label, "Arrange", () => AlignSelection(alignment),
                can: () => CanEditSelection() && _session.SelectedIds.Length >= 2);
        }
        Register("resources.manage", "Resource manager…", "Resources", ShowResourceLibrary, can: () => Designing);
        Register("resources.licenses", "Asset licenses…", "Resources", () => FileCommand(EditAssetLicenses), can: () => Designing);
        RegisterResourceCommands();
        Register("application.build", "Build…", "Application", () => FileCommand(ChooseBuild), "Ctrl+Shift+B", use: shell);
        Register("application.run", "Run", "Application", () => FileCommand(RunApplication), "Ctrl+F5", use: shell);
        Register("plot.frameAll", "Frame all", "Plot", new(() => FramePlot(_activePlot, false), () => _activePlot is not null),
            [new("Home", DesignerCommandContext.Plot)], CommandUse.Modal);
        Register("plot.frameSelection", "Frame selection", "Plot", new(() => FramePlot(_activePlot, true), () => _activePlot is not null),
            [new("F", DesignerCommandContext.Plot)], CommandUse.Modal);
        Register("help.shortcuts", "Keyboard shortcuts…", "Help", () => ShowPreferences("Keyboard"), use: shell);
        Register("help.about", "About PD Designer", "Help", () => ShowPanel("About PD Designer", new(440, 148),
            Label("PD Designer · ProjectPD visual C# development"), ("Close", null)), use: shell);
        Root.AddHandler(InputEvents.KeyPressed, DispatchDesignerCommand, RoutingPhase.Bubble);

        static DesignerBinding[] InDesign(string gesture) =>
            [new(gesture, DesignerCommandContext.Artboard), new(gesture, DesignerCommandContext.Hierarchy)];
    }

    private void Register(string id, string label, string category, Action action, string? binding = null,
        Func<bool>? can = null, CommandUse use = CommandUse.None, Func<bool>? check = null, bool radio = false) =>
        Register(id, label, category, new DesignerCommand(action, can),
            binding is null ? [] : [new(binding, DesignerCommandContext.Global)], use, check, radio);

    private void Register(string id, string label, string category, DesignerCommand command, DesignerBinding[] bindings,
        CommandUse use = CommandUse.None, Func<bool>? check = null, bool radio = false)
    {
        _commandRegistry.Add(id, new(id, label, category, command, use, check, radio));
        _keymap.Register(id, bindings);
    }

    private void DispatchDesignerCommand(object? sender, KeyEventArgs args)
    {
        if (args.Handled) { return; }
        DesignerCommandContext context = DesignerCommandContext.Global;
        bool text = false, inPreview = false;
        for (Visual? visual = args.OriginalSource; visual is not null; visual = visual.Parent)
        {
            text |= visual is TextBox or NumericUpDown;
            if (visual == _surface) { context = DesignerCommandContext.Artboard; inPreview = !Designing; }
            if (visual == _hierarchy) { context = DesignerCommandContext.Hierarchy; }
        }
        // A docked resource editor receives shell commands and document Undo and Redo, but not artboard
        // clipboard, duplicate, or delete commands, which would act on the artboard selection.
        bool editor = InResourceEditor(args.OriginalSource);
        foreach (var scope in context == DesignerCommandContext.Global ? [context] :
                     new[] { context, DesignerCommandContext.Global })
        {
            foreach (var command in _commandRegistry.Values)
            {
                if (!_keymap.Matches(command.Id, scope, args.Input) ||
                    _modalOpen && !command.Use.HasFlag(CommandUse.Modal) ||
                    args.Input.IsRepeat && !command.Use.HasFlag(CommandUse.Repeat) ||
                    text && (!command.Use.HasFlag(CommandUse.Text) || !args.Input.Modifiers.HasFlag(KeyModifiers.Control)) ||
                    inPreview && !command.Use.HasFlag(CommandUse.Preview) ||
                    editor && !command.Use.HasFlag(CommandUse.Preview) && command.Id is not ("edit.undo" or "edit.redo") ||
                    !command.Command.CanExecute(null)) { continue; }
                args.Handled = true;
                command.Command.Execute(null);
                UpdateCommandMenus();
                return;
            }
        }
    }

    private MenuItem CommandMenu(string id)
    {
        var entry = _commandRegistry[id];
        var item = new MenuItem { Header = entry.Label, Command = entry.Command,
            Kind = entry.Radio ? MenuItemKind.Radio : entry.Checked is not null ? MenuItemKind.Check : MenuItemKind.Command };
        UpdateMenu(item, entry);
        _registeredMenus.Add((id, new(item)));
        return item;
    }

    private MenuItem ToolMenu(string id, string label, string category, Action action)
    {
        Register(id, label, category, action, use: CommandUse.Preview);
        return CommandMenu(id);
    }

    private void UpdateCommandMenus()
    {
        _registeredMenus.RemoveAll(item => !item.Menu.TryGetTarget(out _));
        foreach (var (id, weak) in _registeredMenus)
        {
            if (weak.TryGetTarget(out var item)) { UpdateMenu(item, _commandRegistry[id]); }
        }
    }

    private void UpdateMenu(MenuItem item, RegisteredCommand command)
    {
        string text = string.Join(" / ", _keymap.Bindings(command.Id).Select(value => value.Gesture).Distinct());
        item.ShortcutDisplayText = text.Length > 0 ? text : null;
        if (command.Checked is { } check) { item.IsChecked = check(); }
    }

    private static readonly (string Label, CanvasAlignment Alignment)[] Alignments =
    [
        ("Left edges", CanvasAlignment.Left), ("Horizontal centers", CanvasAlignment.HorizontalCenter),
        ("Right edges", CanvasAlignment.Right), ("Top edges", CanvasAlignment.Top),
        ("Vertical centers", CanvasAlignment.VerticalCenter), ("Bottom edges", CanvasAlignment.Bottom)
    ];

    private MenuItem AlignCommands() => Submenu("Align", [.. Alignments.Select(pair => CommandMenu("arrange.align." + pair.Alignment))]);
    private MenuItem OrderCommands() => Submenu("Order", CommandMenu("arrange.earlier"), CommandMenu("arrange.later"));

    private ImmutableArray<MenuItem> ShellMenus()
    {
        _recentMenu = Submenu("Open Recent");
        _workspaceMenu = Submenu("Workspaces");
        var oldApplication = ApplicationMenu();
        var project = oldApplication.Take(6).ToArray();
        var application = oldApplication.Skip(6).Select(item => item.Header switch
        {
            "Build…" => CommandMenu("application.build"),
            "Run" => CommandMenu("application.run"),
            _ => item
        }).ToImmutableArray();
        return
        [
            new MenuItem { Header = "File", AccessKey = Key.F, Items =
                [CommandMenu("file.new"), CommandMenu("file.open"), _recentMenu, Separator(), CommandMenu("file.save"),
                 CommandMenu("file.saveAs"), CommandMenu("file.close"), Separator(), Submenu("Project", project),
                 Submenu("Import", ToolMenu("file.import.image", "Image…", "Import", () => FileCommand(ImportRaster)),
                     ToolMenu("file.import.svg", "Editable SVG…", "Import", () => FileCommand(ImportSvg)),
                     ToolMenu("file.import.font", "Font face…", "Import", () => FileCommand(ImportFont)),
                     ToolMenu("file.import.library", "Library or theme…", "Import", () => FileCommand(ImportResourceLibrary))),
                 Submenu("Export", ToolMenu("file.export.csharp", "C#…", "Export", () => FileCommand(() => ExportApplication(false))),
                     ToolMenu("file.export.library", "Library…", "Export", ShowResourceLibrary)), Separator(), CommandMenu("file.exit")] },
            new MenuItem { Header = "Edit", AccessKey = Key.E, Items =
                [CommandMenu("edit.undo"), CommandMenu("edit.redo"), Separator(), .. ClipboardMenus(),
                 Separator(), CommandMenu("edit.selectAll"), CommandMenu("edit.rename"), Separator(), CommandMenu("edit.preferences")] },
            new MenuItem { Header = "View", AccessKey = Key.V, Items =
                [Submenu("Zoom", CommandMenu("view.zoomIn"), CommandMenu("view.zoomOut"), CommandMenu("view.zoomFit"),
                    CommandMenu("view.zoom100"), CommandMenu("view.zoomSelection")), Separator(), CommandMenu("view.grid"),
                 CommandMenu("view.snap"), CommandMenu("view.guides"), CommandMenu("view.rulers"), CommandMenu("view.overlays"), Separator(),
                 Submenu("Panes", CommandMenu("pane.toolbox"), CommandMenu("pane.hierarchy"), CommandMenu("pane.inspector"),
                     CommandMenu("pane.resources"), CommandMenu("pane.resource-editor"), CommandMenu("pane.output"),
                     CommandMenu("pane.source")), _workspaceMenu,
                 Submenu("Appearance", CommandMenu("appearance.system"), CommandMenu("appearance.light"), CommandMenu("appearance.dark"),
                     CommandMenu("appearance.highcontrast"), Menu("Customize…", () => ShowPreferences("Appearance"))),
                 CommandMenu("appearance.toggle"), Menu("Grid options…", () => ShowPreferences("Artboard and Snapping")),
                 Separator(), CommandMenu("view.preview"),
                 CommandMenu("view.output"), CommandMenu("view.source"), CommandMenu("view.palette")] },
            new MenuItem { Header = "Arrange", AccessKey = Key.A, Items = [AlignCommands(), OrderCommands()] },
            ResourcesMenu(),
            new MenuItem { Header = "Application", Items = application },
            new MenuItem { Header = "Help", Items = [CommandMenu("help.shortcuts"), CommandMenu("help.about")] }
        ];
    }

    private MenuItem[] ClipboardMenus() =>
    [
        CommandMenu("edit.cut"), CommandMenu("edit.copy"), CommandMenu("edit.paste"), CommandMenu("edit.pasteInPlace"),
        CommandMenu("edit.duplicate"), CommandMenu("edit.delete")
    ];
    private static MenuItem Submenu(string title, params MenuItem[] items) => new() { Header = title, Items = [.. items] };
    private static MenuItem Separator() => new() { Kind = MenuItemKind.Separator };

    private void ShowCommandPalette()
    {
        var search = new TextBox { AccessibleName = "Search commands", Height = 30 };
        var list = new ListBox { AccessibleName = "Commands" };
        var body = new DockPanel();
        Dock(body, DockSide.Top, search);
        body.AddChild(list);
        RegisteredCommand[] shown = [];
        void Filter()
        {
            string query = search.Text.Trim();
            shown = [.. _commandRegistry.Values.Where(item => item.Id != "view.palette" && item.Command.CanExecute(null) &&
                (item.Label.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                 item.Id.Contains(query, StringComparison.OrdinalIgnoreCase))).OrderBy(item => item.Category).ThenBy(item => item.Label)];
            list.Items = [.. shown.Select(item => new SelectionItem(item.Category + " · " + item.Label))];
            list.SelectedIndex = shown.Length == 0 ? -1 : 0;
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        bool entered = false;
        body.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (args.Input.LogicalKey == Key.Enter)
            {
                args.Handled = true;
                if (list.SelectedIndex >= 0) { entered = true; _dialogWindow?.Close(); }
            }
            if (ReferenceEquals(args.OriginalSource, search) && args.Input.LogicalKey is Key.Up or Key.Down && shown.Length > 0)
            {
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (args.Input.LogicalKey == Key.Up ? -1 : 1), 0, shown.Length - 1);
                args.Handled = true;
            }
        }, RoutingPhase.Tunnel);
        ShowOwnedPanel("Command palette", new(630, 440), body, () => { if (entered) { InvokeSelection(); } }, search,
            ("Run", InvokeSelection, true), ("Cancel", null, true));

        void InvokeSelection()
        {
            if ((uint)list.SelectedIndex < (uint)shown.Length) { shown[list.SelectedIndex].Command.Execute(null); }
        }
    }

    private void SelectContainerChildren()
    {
        var selected = Find(_session.SelectedIds.LastOrDefault());
        var container = selected is { } node && _registry.Get(node.Element.TypeId).Slots.Length > 0 ? node.Element :
            selected?.Parent ?? _session.Document.Window.Content;
        if (container is not null) { _session.TrySelect([.. container.Children.Select(child => child.Element.Id)]); }
    }

    private void SelectParent()
    {
        if (Find(_session.SelectedIds.LastOrDefault()) is { } node)
        {
            _session.TrySelect([node.Parent?.Id ?? _session.Document.Window.Id]);
        }
    }

    private void AlignSelection(CanvasAlignment alignment)
    {
        if (_surface.CreateAlignmentEdit(alignment) is { } edit) { Apply(edit); }
        else { Report("Select controls in the same Canvas to align to the last selected control."); }
    }

    private void SetAppearanceMode(string mode)
    {
        _preferences = _preferences with { AppearanceMode = mode, Dark = mode != "Light" };
        RefreshAppearance(_preferences);
        QueuePreferenceSave();
        UpdateCommandMenus();
    }
}
