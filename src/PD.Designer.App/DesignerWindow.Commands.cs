using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PD.Geometry;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

using Key = Avalonia.Input.Key;
using KeyModifiers = Avalonia.Input.KeyModifiers;

internal sealed partial class DesignerWindow
{
    private sealed record ShellCommand(string Id, string Label, string Category, Action? Action,
        Func<bool>? CanRun, bool ProtectDocument, bool InText, bool InPreview, bool Repeat);

    private readonly Dictionary<string, ShellCommand> _commands = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<Control, Dictionary<string, Action>> _localCommands = new();
    private readonly Dictionary<string, Action<TextBox>> _textCommands = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<Window, HashSet<Key>> _executedKeys = new();
    private readonly List<(string Id, WeakReference<Control> Control, string? Help)> _commandControls = [];
    private AvaloniaDesignerKeymap _keymap = null!;

    internal AvaloniaDesignerKeymap Keymap => _keymap;

    private void RegisterCommands(string settingsDirectory)
    {
        var store = new SettingsStore(Path.Combine(settingsDirectory, "avalonia-keymap.json"), "ProjectPD.AvaloniaDesignerKeymap");
        _keymap = new(store);
        const KeyModifiers ctrl = KeyModifiers.Control;
        const KeyModifiers shift = KeyModifiers.Shift;
        const ShortcutScope artboard = ShortcutScope.Artboard;
        const ShortcutScope hierarchy = ShortcutScope.Hierarchy;
        const ShortcutScope global = ShortcutScope.Global;
        const ShortcutScope preview = ShortcutScope.Preview;
        ShortcutScope[] design = [global, artboard, hierarchy];
        ShortcutScope[] shell = [global, artboard, hierarchy, ShortcutScope.Inspector, ShortcutScope.Resources,
            ShortcutScope.GeneratedSource, ShortcutScope.TextEditing, preview];

        Register("workspace.show.structure", "Show Application Structure", "Workspace", () => ShowPane("structure"),
            [new(global, Key.A, ctrl | shift)], design);
        Register("project.startup", "Set as startup window", "File", () => SetStartup(_session.Document.Id),
            scopes: design, protect: true, can: () => _project != null && CanStart(_project.Manifest, _session.Document.Id));
        Register("project.import", "Import component library…", "File", () => Run(ImportComponents),
            scopes: design, protect: true, can: () => _project != null);
        Register("project.export", "Export component library…", "File", () => Run(ExportComponents),
            scopes: design, protect: true, can: () => _project?.Manifest.Forms.Any(f => f.ViewKind == DesignViewKind.Component) == true);
        Register("resource.autoPlot", "Toggle automatic graph and timeline creation", "Resources", ToggleAutomaticPlots, scopes: design);
        Register("project.structure", "Application structure…", "File", () => Run(Structure), scopes: design, protect: true, can: () => _project != null);
        Register("view.sizes", "Preview at size and scale…", "Workspace", () => Run(SizePreview), scopes: design, protect: true);
        Register("file.new", "New form", "File", () => Run(NewForm), [new(global, Key.N, ctrl)], shell, protect: true);
        Register("file.open", "Open…", "File", () => Run(OpenFile), [new(global, Key.O, ctrl)], shell, protect: true);
        Register("file.save", "Save", "File", () => Run(() => Save()), [new(global, Key.S, ctrl)], shell, inText: true, inPreview: true);
        Register("file.saveAs", "Save As…", "File", () => Run(() => Save(asNew: true)),
            [new(global, Key.S, ctrl | shift)], shell, inText: true, inPreview: true);
        Register("file.newProject", "New application project…", "File", () => Run(NewProject), scopes: shell, protect: true);
        Register("file.addForm", "Add project form…", "File", () => Run(AddProjectForm), scopes: shell, protect: true, can: () => _project is not null);
        Register("file.nextForm", "Next project form", "File", () => CycleForm(1), scopes: design, protect: true, can: () => _forms.ItemCount > 1);
        Register("file.previousForm", "Previous project form", "File", () => CycleForm(-1), scopes: design, protect: true, can: () => _forms.ItemCount > 1);
        Register("help.about", "About PDV Studio", "Help", () => Run(ShowAbout), scopes: shell, inText: true, inPreview: true);
        Register("file.exit", "Exit", "File", Close, scopes: shell);
        Register("edit.undo", "Undo", "Edit", Undo, [new(global, Key.Z, ctrl)], design, protect: true, can: () => _project is null ? _session.CanUndo : _projectHistory.CanUndo);
        Register("edit.redo", "Redo", "Edit", Redo, [new(global, Key.Y, ctrl), new(global, Key.Z, ctrl | shift)],
            design, protect: true, can: () => _project is null ? _session.CanRedo : _projectHistory.CanRedo);
        Register("edit.cut", "Cut controls", "Edit", () => Run(() => CopyElements(cut: true)), [new(global, Key.X, ctrl)],
            design, protect: true, can: HasElementSelection);
        Register("edit.copy", "Copy controls", "Edit", () => Run(() => CopyElements(cut: false)), [new(global, Key.C, ctrl)],
            design, protect: true, can: HasElementSelection);
        Register("edit.paste", "Paste controls", "Edit", () => Run(() => PasteElements(inPlace: false)), [new(global, Key.V, ctrl)], design, protect: true);
        Register("edit.pasteInPlace", "Paste in place", "Edit", () => Run(() => PasteElements(inPlace: true)),
            [new(global, Key.V, ctrl | shift)], design, protect: true);
        Register("edit.duplicate", "Duplicate", "Edit", () => Apply(_surface.CreateDuplicateEdit()), [new(global, Key.D, ctrl)],
            design, protect: true, can: HasElementSelection);
        Register("edit.delete", "Delete controls", "Edit", DeleteSelection, [new(artboard, Key.Delete), new(hierarchy, Key.Delete)],
            design, protect: true, can: HasElementSelection);
        Register("edit.selectAll", "Select sibling controls", "Selection", SelectSiblings,
            [new(artboard, Key.A, ctrl), new(hierarchy, Key.A, ctrl)], design, protect: true);
        Register("edit.selectParent", "Select parent", "Selection", SelectParent, scopes: design, protect: true);
        Register("edit.clearSelection", "Clear selection", "Selection", () => _session.TrySelect([]), scopes: design, protect: true);
        Register("toolbox.insert", "Insert focused Toolbox control", "Toolbox",
            defaults: [new(ShortcutScope.Toolbox, Key.Enter)], scopes: [ShortcutScope.Toolbox], protect: true);
        Register("edit.rename", "Rename selected control…", "Selection", () => Run(RenameSelection),
            [new(artboard, Key.F2), new(hierarchy, Key.F2)], design, protect: true,
            can: () => _session.SelectedIds.Length == 1);
        foreach (var (name, direction, key) in new (string, Vector2D, Key)[]
        {
            ("Left", new(-1, 0), Key.Left), ("Right", new(1, 0), Key.Right), ("Up", new(0, -1), Key.Up), ("Down", new(0, 1), Key.Down)
        })
        {
            Register("artboard.nudge" + name, $"Nudge {name.ToLowerInvariant()}", "Arrange",
                () => _surface.Nudge(direction, false), [new(artboard, key)], [artboard], protect: true, can: HasElementSelection, repeat: true);
            Register("artboard.nudgeLarge" + name, $"Nudge {name.ToLowerInvariant()} by large step", "Arrange",
                () => _surface.Nudge(direction, true), [new(artboard, key, shift)], [artboard], protect: true, can: HasElementSelection, repeat: true);
            Register("artboard.pan" + name, $"Pan {name.ToLowerInvariant()}", "Artboard",
                () => _surface.View = _surface.View with { Pan = _surface.View.Pan + direction * 32 }, scopes: [artboard]);
        }
        Register("artboard.cancelGesture", "Cancel artboard gesture", "Artboard",
            () => _surface.CancelGesture(), [new(artboard, Key.Escape)], [artboard], can: () => _surface.HasActiveGesture);
        foreach (var (id, label, alignment) in new (string, string, CanvasAlignment)[]
        {
            ("left", "Align left", CanvasAlignment.Left), ("top", "Align top", CanvasAlignment.Top),
            ("right", "Align right", CanvasAlignment.Right), ("bottom", "Align bottom", CanvasAlignment.Bottom),
            ("horizontalCenter", "Align horizontal centers", CanvasAlignment.HorizontalCenter),
            ("verticalCenter", "Align vertical centers", CanvasAlignment.VerticalCenter)
        })
        {
            Register("arrange.align." + id, label, "Arrange", () => Align(alignment), scopes: design,
                protect: true, can: () => _session.SelectedIds.Length >= 2);
        }
        Register("arrange.distributeHorizontal", "Distribute horizontally", "Arrange", () => Apply(_surface.CreateDistributionEdit(true)),
            scopes: design, protect: true, can: () => _session.SelectedIds.Length >= 3);
        Register("arrange.distributeVertical", "Distribute vertically", "Arrange", () => Apply(_surface.CreateDistributionEdit(false)),
            scopes: design, protect: true, can: () => _session.SelectedIds.Length >= 3);
        foreach (var (id, label, horizontal, delta) in new[]
        {
            ("wider", "Increase width", true, 1d), ("narrower", "Decrease width", true, -1d),
            ("taller", "Increase height", false, 1d), ("shorter", "Decrease height", false, -1d)
        })
        {
            Register("arrange.resize." + id, label, "Arrange", () => Apply(_surface.CreateResizeEdit(horizontal, delta)),
                scopes: design, protect: true, can: HasElementSelection);
        }
        Register("arrange.front", "Bring to front", "Arrange", () => Reorder(front: true), scopes: design, protect: true, can: HasElementSelection);
        Register("arrange.back", "Send to back", "Arrange", () => Reorder(front: false), scopes: design, protect: true, can: HasElementSelection);
        Register("view.palette", "Command palette…", "Workspace", () => OpenCommandPalette(this),
            [new(global, Key.K, ctrl), new(global, Key.P, ctrl | shift)], shell, inText: true, inPreview: true);
        Register("view.preview", "Design / Preview", "Workspace", TogglePreview, [new(global, Key.F5), new(preview, Key.F5)],
            shell, inPreview: true);
        Register("view.fit", "Fit artboard", "Artboard", () => _surface.FitToView(), [new(global, Key.D0, ctrl)], scopeViews());
        Register("view.frameSelection", "Frame selection", "Artboard", () => _surface.FitSelection(), scopes: design, protect: true, can: HasElementSelection);
        Register("view.zoomIn", "Zoom artboard in", "Artboard", () => ZoomArtboard(1.25), [new(global, Key.OemPlus, ctrl)], scopeViews());
        Register("view.zoomOut", "Zoom artboard out", "Artboard", () => ZoomArtboard(.8), [new(global, Key.OemMinus, ctrl)], scopeViews());
        Register("view.zoomActual", "Zoom artboard to 100%", "Artboard", () => _surface.CenterView(1),
            [new(global, Key.D1, ctrl)], scopeViews());
        Register("view.grid", "Toggle grid", "Artboard", () => ToggleGrid(GridSpace.Artboard, false), scopes: design);
        Register("view.snap", "Toggle snapping", "Artboard", () => ToggleGrid(GridSpace.Artboard, true), scopes: design);
        Register("view.rulers", "Toggle rulers", "Artboard", () => _surface.ShowRulers = !_surface.ShowRulers, scopes: design);
        Register("view.guides", "Toggle layout guides", "Artboard", () => _surface.ShowLayoutGuides = !_surface.ShowLayoutGuides, scopes: design);
        foreach (string target in new[] { "left", "right", "bottom" })
        {
            Register("workspace.move." + target, $"Move pane to {target}", "Workspace", scopes: [global]);
        }
        foreach (var (id, label) in new[]
        {
            ("toolbox", "Toolbox"), ("hierarchy", "Hierarchy"), ("inspector", "Inspector"),
            ("resources", "Resources"), ("source", "Generated C#"), ("output", "Output")
        })
        {
            Register("workspace.show." + id, $"Show {label}", "Workspace", () => ShowPane(id), scopes: shell);
        }
        foreach (var (id, label) in new[] { ("left", "left"), ("right", "right"), ("bottom", "bottom") })
        {
            Register("workspace.toggle." + id, $"Toggle {label} panel", "Workspace", () => TogglePanel(id), scopes: shell);
        }
        Register("workspace.artboard", "Focus artboard", "Workspace", () => _surface.Focus(), scopes: shell);
        Register("appearance.toggle", "Light / dark", "Appearance", ToggleTheme, scopes: shell);
        Register("appearance.openTheme", "Open Designer theme…", "Appearance", () => Run(OpenDesignerTheme), scopes: shell);
        Register("appearance.editTheme", "Edit Designer theme…", "Appearance", () => Run(EditDesignerTheme), scopes: shell);
        foreach (var space in Enum.GetValues<GridSpace>())
        {
            Register("preferences.grid." + space, GridTitle(space) + "…", "Preferences",
                () => Run(() => GridDialog(space)), scopes: shell);
        }
        Register("preferences.all", "All preferences…", "Preferences", () => Run(() => Preferences("General")), scopes: shell);
        Register("preferences.appearance", "Appearance…", "Preferences", () => Run(() => Preferences("Appearance")), scopes: shell);
        Register("preferences.interface", "Interface…", "Preferences", () => Run(ShowInterfacePreferences),
            [new(global, Key.OemComma, ctrl)], shell, inText: true, inPreview: true);
        Register("preferences.shortcuts", "Keyboard shortcuts…", "Preferences", () => Run(() => ShowShortcutPreferences()),
            scopes: shell, inText: true, inPreview: true);
        foreach (var (id, label) in new[]
        {
            ("interface.apply", "Apply interface preferences"), ("interface.defaults", "Restore interface defaults"),
            ("interface.shortcuts", "Open shortcut preferences"),
            ("keymap.assign", "Assign captured shortcut"), ("keymap.reassign", "Reassign conflicting shortcut"),
            ("keymap.remove", "Remove selected shortcut"), ("keymap.commandDefaults", "Restore command defaults"),
            ("keymap.allDefaults", "Restore all shortcut defaults"), ("keymap.import", "Import keymap…"), ("keymap.export", "Export keymap…")
        })
        {
            Register("preferences." + id, label, "Preferences", scopes: [ShortcutScope.Dialog]);
        }
        Register("code.readable", "Readable style", "Code", () => SetCodeStyle(CSharpFormSourceStyle.Readable), scopes: shell, protect: true);
        Register("code.qualified", "Fully qualified style", "Code", () => SetCodeStyle(CSharpFormSourceStyle.FullyQualified), scopes: shell, protect: true);
        Register("code.namespace", "Namespace…", "Code", () => Run(ChangeNamespace), scopes: shell, protect: true);
        Register("code.refresh", "Refresh generated C#", "Code", RefreshSource, scopes: shell);
        Register("code.copy", "Copy all generated C#", "Code", () => Run(CopyGeneratedSource), scopes: [ShortcutScope.GeneratedSource]);
        Register("code.export", "Export generated C#…", "Code", () => Run(Export), scopes: shell);
        Register("application.export", "Create runnable application…", "Application", () => Run(CreateApplication), scopes: shell);
        Register("application.build", "Build Windows x64…", "Application", () => Run(BuildApplication), [new(global, Key.B, ctrl | shift)], shell);
        Register("application.run", "Run last build", "Application", RunApplication, [new(global, Key.F5, ctrl)], shell);
        Register("application.declarations", "Edit application declarations…", "Application", () => Run(EditApplicationDeclarations),
            scopes: [global, ShortcutScope.Inspector], protect: true);
        RegisterResourceCommands();
        Register("inspector.reset", "Reset focused property", "Inspector", scopes: [ShortcutScope.Inspector], protect: true);
        Register("inspector.edit", "Edit focused property…", "Inspector", scopes: [ShortcutScope.Inspector], protect: true);
        Register("dialog.accept", "Apply or accept active dialog", "Dialog", scopes: [ShortcutScope.Dialog]);
        Register("dialog.cancel", "Cancel active dialog", "Dialog", scopes: [ShortcutScope.Dialog]);
        RegisterTextCommand("text.cut", "Cut text", box => { if (!box.IsReadOnly) { box.Cut(); } });
        RegisterTextCommand("text.copy", "Copy selected text", box => box.Copy());
        RegisterTextCommand("text.paste", "Paste text", box => { if (!box.IsReadOnly) { box.Paste(); } });
        RegisterTextCommand("text.selectAll", "Select all text", box => box.SelectAll());
        RegisterTextCommand("text.undo", "Undo text edit", box => { if (!box.IsReadOnly) { box.Undo(); } });
        RegisterTextCommand("text.redo", "Redo text edit", box => { if (!box.IsReadOnly) { box.Redo(); } });
        _keymap.Load();
        RegisterKeyRouting(this);
        if (store.Diagnostics.Count != 0) { _output.Text = string.Join(Environment.NewLine, store.Diagnostics); }

        static ShortcutScope[] scopeViews() => [global, artboard, hierarchy];
    }

    private void RegisterTextCommand(string id, string label, Action<TextBox> action)
    {
        Register(id, label, "Text editing", scopes: [ShortcutScope.TextEditing, ShortcutScope.GeneratedSource], inText: true);
        _textCommands.Add(id, action);
    }

    private void Register(string id, string label, string category, Action? action = null, DesignerShortcut[]? defaults = null,
        ShortcutScope[]? scopes = null, bool protect = false, bool inText = false, bool inPreview = false, Func<bool>? can = null,
        bool repeat = false)
    {
        _commands.Add(id, new(id, label, category, action, can, protect, inText, inPreview, repeat));
        _keymap.Register(id, (scopes ?? [ShortcutScope.Global])
            .Where(scope => (inText || scope != ShortcutScope.TextEditing) && (inPreview || scope != ShortcutScope.Preview)).ToArray(), defaults ?? []);
    }

    private void RegisterKeyRouting(Window window)
    {
        var keys = _executedKeys.GetOrCreateValue(window);
        window.AddHandler(KeyDownEvent, DispatchShortcut, RoutingStrategies.Tunnel);
        window.AddHandler(KeyUpEvent, (_, e) =>
        {
            if (keys.Remove(e.Key)) { e.Handled = true; }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.Deactivated += (_, _) => keys.Clear();
    }

    private void DispatchShortcut(object? sender, KeyEventArgs e)
    {
        if (e.Handled || sender is not Window window || e.Source is not Control source) { return; }
        var keys = _executedKeys.GetOrCreateValue(window);
        if (keys.Contains(e.Key)) { e.Handled = true; return; }
        if (source.GetSelfAndVisualAncestors().OfType<ShortcutCaptureBox>().FirstOrDefault() is { } capture &&
            capture.ReadKey(e))
        {
            e.Handled = true;
            return;
        }
        ShortcutScope context = Context(source, window);
        if ((context is ShortcutScope.TextEditing or ShortcutScope.GeneratedSource ||
            context == ShortcutScope.Preview && IsTextInput(source)) &&
            DesignerShortcut.Capture(context, e).IsReservedForText) { return; }
        ShortcutScope fallback = context is ShortcutScope.TextEditing or ShortcutScope.Preview ? context :
            window == this ? ShortcutScope.Global : ShortcutScope.Dialog;
        foreach (var scope in new[] { context, fallback }.Distinct())
        {
            if (_keymap.Resolve(DesignerShortcut.Capture(scope, e)) is not { } id) { continue; }
            var command = _commands[id];
            if (context == ShortcutScope.TextEditing && !command.InText ||
                context == ShortcutScope.Preview && !command.InPreview) { continue; }
            var local = FindLocal(source, window, id);
            if (local is null && (window != this || command.Action is null)) { continue; }
            if (CanInvoke(command, local))
            {
                if (!command.Repeat) { keys.Add(e.Key); }
                e.Handled = Invoke(id, local);
            }
            return;
        }
    }

    private ShortcutScope Context(Control source, Window window)
    {
        var route = source.GetSelfAndVisualAncestors().ToArray();
        if (window == this && !Designing && route.Contains(_surface)) { return ShortcutScope.Preview; }
        if (route.Contains(_code)) { return ShortcutScope.GeneratedSource; }
        if (IsTextInput(source)) { return ShortcutScope.TextEditing; }
        foreach (var visual in route)
        {
            if (visual == _surface) { return ShortcutScope.Artboard; }
            if (visual == _hierarchy) { return ShortcutScope.Hierarchy; }
            if (visual == _resources) { return ShortcutScope.Resources; }
            if (visual == _inspector) { return ShortcutScope.Inspector; }
            if (visual is Control { Classes: var classes } && classes.Contains("toolbox-row")) { return ShortcutScope.Toolbox; }
            if (visual is PD.Controls.GraphEditor) { return ShortcutScope.Graph; }
            if (visual is PD.Controls.TimelineEditor) { return ShortcutScope.Timeline; }
            if (visual is PD.Controls.VectorView) { return ShortcutScope.Vector; }
        }
        return window == this ? ShortcutScope.Global : ShortcutScope.Dialog;
    }

    private static bool IsTextInput(Control source) => source.GetSelfAndVisualAncestors().Any(visual =>
        visual is TextBox or Avalonia.Controls.NumericUpDown or PD.Controls.NumericUpDown);

    private Action? FindLocal(Control source, Window window, string id)
    {
        foreach (var visual in source.GetSelfAndVisualAncestors().OfType<Control>().Append(window))
        {
            if (visual is TextBox box && _textCommands.TryGetValue(id, out var textAction) &&
                (window != this || Designing || !box.GetVisualAncestors().Contains(_surface)))
            {
                return () => textAction(box);
            }
            if (_localCommands.TryGetValue(visual, out var commands) && commands.TryGetValue(id, out var action)) { return action; }
        }
        return null;
    }

    private void BindLocal(Control scope, string id, Action action) => _localCommands.GetOrCreateValue(scope).Add(id, action);

    private bool CanInvoke(ShellCommand command, Action? local) =>
        (local is not null || command.Action is not null && !_busy && _cancelResourceDraft is null) && (!command.ProtectDocument || Designing) &&
        (command.CanRun?.Invoke() ?? true);

    private bool Invoke(string id, Action? local = null)
    {
        var command = _commands[id];
        if (!CanInvoke(command, local)) { return false; }
        try { (local ?? command.Action!)(); }
        catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
        return true;
    }

    private MenuItem Command(string id, Action? target = null, ShortcutScope? preferredScope = null)
    {
        var item = new MenuItem { Header = _commands[id].Label, Tag = id };
        item.Click += (_, _) => Invoke(id, target);
        TrackCommandControl(id, item, null, preferredScope);
        return item;
    }

    private Button CommandButton(string id, string? label = null, Action? target = null, string? help = null, Button? existing = null)
    {
        var button = existing ?? new Button { Content = label ?? _commands[id].Label };
        button.Tag = id;
        button.Click += (_, _) => Invoke(id, target);
        TrackCommandControl(id, button, help);
        return button;
    }

    private Button DialogCommand(Window dialog, string id, string label, Action action, Button? existing = null)
    {
        BindLocal(dialog, id, action);
        return CommandButton(id, label, action, existing: existing);
    }

    private void TrackCommandControl(string id, Control control, string? help, ShortcutScope? preferredScope = null)
    {
        if (preferredScope is { } scope) { control.SetValue(CommandMenuScopeProperty, scope); }
        _commandControls.Add((id, new(control), help));
        if (_commandControls.Count % 128 == 0) { _commandControls.RemoveAll(entry => !entry.Control.TryGetTarget(out _)); }
        DescribeCommandControl(id, control, help);
    }

    private static readonly Avalonia.AttachedProperty<ShortcutScope?> CommandMenuScopeProperty =
        Avalonia.AvaloniaProperty.RegisterAttached<DesignerWindow, Control, ShortcutScope?>("CommandMenuScope");

    internal void RefreshCommandDisplay()
    {
        _commandControls.RemoveAll(entry => !entry.Control.TryGetTarget(out _));
        foreach (var (id, reference, help) in _commandControls)
        {
            if (reference.TryGetTarget(out var control)) { DescribeCommandControl(id, control, help); }
        }
    }

    private void DescribeCommandControl(string id, Control control, string? help)
    {
        var bindings = _keymap.Bindings(id);
        if (control is MenuItem menu)
        {
            var scope = menu.GetValue(CommandMenuScopeProperty);
            menu.InputGesture = bindings.OrderBy(binding => scope is not null && binding.Scope == scope ? 0 :
                binding.Scope == ShortcutScope.Global ? 1 : 2).Select(binding => binding.Gesture).FirstOrDefault();
        }
        var text = string.Join(Environment.NewLine, bindings.Select(ShortcutDescription).Distinct());
        ToolTip.SetTip(control, text.Length == 0 && help is null ? null :
            string.Join(Environment.NewLine, new[] { _commands[id].Label, help, text }.Where(value => !string.IsNullOrEmpty(value))));
    }

    private static string ShortcutDescription(DesignerShortcut binding) =>
        binding.Scope == ShortcutScope.Global ? binding.Gesture.ToString() : $"{binding.Gesture} ({ScopeName(binding.Scope)})";

    private static string ScopeName(ShortcutScope scope) => scope switch
    {
        ShortcutScope.Global => "Global Designer",
        ShortcutScope.Graph => "Graph editor",
        ShortcutScope.Timeline => "Timeline editor",
        ShortcutScope.Vector => "Vector editor",
        ShortcutScope.Resources => "Resource editor",
        ShortcutScope.GeneratedSource => "Generated source",
        ShortcutScope.TextEditing => "Text editing",
        _ => scope.ToString()
    };
}
