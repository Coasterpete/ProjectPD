using System.Globalization;
using System.Text.Json.Nodes;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private string? _pendingPreferencesPlacement;
    private static readonly string[] PreferencePages =
    [
        "Appearance", "Fonts and Scaling", "Workspace", "Keyboard", "Artboard and Snapping",
        "Graph and Timeline Editors", "Numeric Display", "Files"
    ];

    private void ApplyInteractionPreferences(WorkspacePreferences values)
    {
        _surface.Options = _surface.Options with
        {
            ShowGrid = values.Grid, SnapToGrid = values.Snap, SnapToAlignment = values.Guides,
            GridSpacing = values.GridSpacing, AlignmentThresholdPixels = values.AlignThreshold
        };
        _surface.ShowRulers = values.Rulers;
        _surface.ShowLayoutGuides = values.LayoutOverlays;
        _surface.ArtboardGrid = values.ArtboardGrid ?? GridAppearance.Artboard;
        _surface.InteractionOptions = new(values.SnapY, new(values.SnapOriginX, values.SnapOriginY),
            values.MatchVisibleGrid, values.SnapEdges, values.SnapSiblings, values.SnapCenters, values.SnapEqualSpacing,
            values.NudgeSmall, values.NudgeLarge, values.NudgeByGrid, values.WheelScrolls, values.WheelStep);
    }

    private void ShowPreferences(string initial = "Appearance")
    {
        if (_owner is null || _modalOpen) { return; }
        var committed = _preferences with
        {
            Grid = _grid.IsChecked, Snap = _snap.IsChecked, Guides = _guides.IsChecked,
            LayoutOverlays = _surface.ShowLayoutGuides, Rulers = _surface.ShowRulers,
            ArtboardGrid = _surface.ArtboardGrid, GridSpacing = _surface.Options.GridSpacing
        };
        var draft = new SettingsDraft(committed);
        var invalid = new HashSet<string>(StringComparer.Ordinal);
        var touched = new HashSet<string>(StringComparer.Ordinal);
        var body = new DockPanel();
        var search = new TextBox { AccessibleName = "Search settings", MinHeight = 33 };
        var categories = new ListBox { Width = 235, AccessibleName = "Preferences categories",
            Items = [.. PreferencePages.Select(page => new SelectionItem(page))], SelectedIndex = Array.IndexOf(PreferencePages, initial) };
        var status = new TextBlock { Wrap = TextWrap.Word, AccessibleName = "Preferences status" };
        var rows = new StackPanel { Spacing = 8, Padding = new(9, 0, 4, 0) };
        var scroll = new ScrollViewer { Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Dock(body, DockSide.Top, search);
        Dock(body, DockSide.Bottom, status);
        Dock(body, DockSide.Left, categories);
        body.AddChild(scroll);
        ShellTheme? liveTheme = null;
        bool applicationEdited = false;
        var shortcutDraft = _keymap.Draft();
        var resetters = new Dictionary<string, List<Action>>(StringComparer.Ordinal);
        _pendingPreferencesPlacement = null;

        search.TextChanged += (_, _) => Filter();
        categories.SelectionChanged += (_, _) => Filter();
        BuildRows();
        Filter();

        ShowOwnedPanel("Preferences", new(930, 660), body, Closed, search,
            ("Reset page", ResetPage, false), ("Import", ImportSettings, false), ("Export", ExportSettings, false),
            ("OK", () => { if (Commit()) { _dialogWindow?.Close(); } }, false),
            ("Cancel", null, true), ("Apply", () => Commit(), false));

        void BuildRows()
        {
            foreach (var existing in rows.Children.ToArray()) { rows.RemoveChild(existing); }
            resetters.Clear();
            string page = "Appearance";
            Choice("AppearanceMode", "Color scheme", "Follow Windows app appearance or select a reference mode.",
                ["System", "Light", "Dark", "High contrast"], draft.Value.AppearanceMode ?? (draft.Value.Dark ? "Dark" : "Light"),
                value => draft.Value with { AppearanceMode = value, Dark = value != "Light" }, "Dark", live: true);
            Choice("AccentSource", "Accent source", "Use the theme accent, Windows accent, or a custom accent.",
                ["Theme", "System", "Custom"], draft.Value.AccentSource, value => draft.Value with { AccentSource = value }, "Theme", live: true);
            Color("AccentColor", "Custom accent", "Enter a color as #RRGGBBAA.", draft.Value.AccentColor,
                value => draft.Value with { AccentColor = value }, true);
            Row("theme", "Designer theme", "Import, edit, or export a shell theme for the current appearance mode.",
                Commands(("Choose installed", ChooseTheme), ("Import theme", ImportTheme), ("Edit tokens", EditThemeTokens), ("Export theme", ExportTheme),
                    ("Use reference", ResetTheme)), null, liveTheme is not null || ThemePath(draft.Value) is not null);

            page = "Fonts and Scaling";
            Number("InterfaceScale", "Interface scale", "Scale menus, panels, dialogs, and popups. The artboard keeps its own zoom.",
                draft.Value.InterfaceScale, .75, 2, .05, 1, value => draft.Value with { InterfaceScale = value }, live: true);
            Font("InterfaceFont", "Interface font", "Leave blank to use the bundled Overpass Mono.",
                draft.Value.InterfaceFont, value => draft.Value with { InterfaceFont = value });
            Font("HeadingFont", "Heading font", "The default uses the interface family in bold, two units larger.",
                draft.Value.HeadingFont, value => draft.Value with { HeadingFont = value });
            Font("CodeFont", "Code font", "Generated Source and Designer Output use Overpass Mono by default.",
                draft.Value.CodeFont, value => draft.Value with { CodeFont = value });
            Row("fonts.import", "Import Designer font", "Validate and copy a local font into the Designer font folder.",
                Commands(("Import font", ImportShellFont)), null, false);

            page = "Workspace";
            var toolbarOrder = (_preferences.Toolbar ?? []).Concat(_toolbarGroups.Keys.Except(_preferences.Toolbar ?? [])).ToList();
            var toolbarActive = (draft.Value.Toolbar ?? _toolbarGroups.Keys.ToArray()).ToHashSet(StringComparer.Ordinal);
            var toolbarList = new ListBox { Height = 124, AccessibleName = "Toolbar groups" };
            var toolbarBody = new StackPanel { Spacing = 4 };
            toolbarBody.AddChild(toolbarList);
            toolbarBody.AddChild(Commands(("Earlier", () => MoveToolbar(-1)), ("Later", () => MoveToolbar(1)),
                ("Show / hide", () => MoveToolbar(0))));
            ToolbarItems(0);
            Row("Toolbar", "Toolbar groups", "Choose visibility and order. Keep at least one group visible.", toolbarBody,
                () => Change("Toolbar", draft.Value with { Toolbar = _toolbarGroups.Keys.ToArray() }, false), false);
            Row("workspace.names", "Named workspaces", "Save, rename and restore arrangements from View › Workspaces.",
                Label(_preferences.ActiveWorkspace ?? "Default"), null, false);
            Choice("ResourceEditorPlacement", "Resource editors",
                "Open graph, timeline, and vector editors docked below the artboard or in a separate window.",
                ["Docked", "Window"], draft.Value.ResourceEditorPlacement == "Window" ? "Window" : "Docked",
                value => draft.Value with { ResourceEditorPlacement = value }, "Docked");

            page = "Keyboard";
            Row("keymap", "Command bindings", "Search commands, choose a context and record a new keyboard gesture.",
                KeyboardPage(shortcutDraft, status), null, false);

            page = "Artboard and Snapping";
            Check("Grid", "Show grid", "Display the configured grid on the artboard.", draft.Value.Grid, true, value => draft.Value with { Grid = value }, true);
            Check("Rulers", "Show rulers", "Show the artboard’s coordinate rulers.", draft.Value.Rulers, false, value => draft.Value with { Rulers = value }, true);
            Check("LayoutOverlays", "Show layout overlays", "Show the selected control’s size and parent layout.", draft.Value.LayoutOverlays, true,
                value => draft.Value with { LayoutOverlays = value }, true);
            Color("ArtboardColor", "Artboard background", "Leave blank to inherit the Designer theme.", draft.Value.ArtboardColor,
                value => draft.Value with { ArtboardColor = value }, true);
            var gridBody = new StackPanel { Spacing = 5 };
            var (gridPanel, readGrid) = AppearanceEditors.Grid(draft.Value.ArtboardGrid ?? GridAppearance.Artboard);
            gridBody.AddChild(gridPanel);
            gridBody.AddChild(ActionButton("Preview grid changes", new(() => Attempt(() =>
                Change("ArtboardGrid", draft.Value with { ArtboardGrid = readGrid() }, true)))));
            Row("ArtboardGrid", "Visible grid", "Set geometry, marks, colors, and density. Preview applies this grid to the artboard.",
                gridBody, () => Change("ArtboardGrid", draft.Value with { ArtboardGrid = GridAppearance.Artboard }, true),
                draft.Value.ArtboardGrid is { } artGrid && artGrid != GridAppearance.Artboard);
            Check("Snap", "Snap to grid", "Snap during placement and move. Shift bypasses snapping.", draft.Value.Snap, true, value => draft.Value with { Snap = value });
            Check("MatchVisibleGrid", "Match visible grid", "Match the finest authored grid divisions for translated Canvas parents.",
                draft.Value.MatchVisibleGrid, false, value => draft.Value with { MatchVisibleGrid = value });
            Number("GridSpacing", "Horizontal spacing", "Independent snap lattice step in authored units.",
                draft.Value.GridSpacing, 1, 256, 1, 8, value => draft.Value with { GridSpacing = value });
            Number("SnapY", "Vertical spacing", "Independent snap lattice step in authored units.",
                draft.Value.SnapY ?? draft.Value.GridSpacing, 1, 256, 1, 8, value => draft.Value with { SnapY = value });
            FiniteNumber("SnapOriginX", "Snap origin X", "Horizontal lattice origin relative to parent content.",
                draft.Value.SnapOriginX, value => draft.Value with { SnapOriginX = value });
            FiniteNumber("SnapOriginY", "Snap origin Y", "Vertical lattice origin relative to parent content.",
                draft.Value.SnapOriginY, value => draft.Value with { SnapOriginY = value });
            Check("Guides", "Alignment snapping", "Use nearby alignment guides.", draft.Value.Guides, true, value => draft.Value with { Guides = value });
            Check("SnapEdges", "Container edges", "Align against the parent.", draft.Value.SnapEdges, true, value => draft.Value with { SnapEdges = value });
            Check("SnapSiblings", "Sibling edges", "Align against other children of the same Canvas.", draft.Value.SnapSiblings, true,
                value => draft.Value with { SnapSiblings = value });
            Check("SnapCenters", "Centers", "Include centers among alignment candidates.", draft.Value.SnapCenters, true, value => draft.Value with { SnapCenters = value });
            Check("SnapEqualSpacing", "Equal spacing", "Match the gap between neighboring controls.", draft.Value.SnapEqualSpacing, false,
                value => draft.Value with { SnapEqualSpacing = value });
            Number("AlignThreshold", "Alignment threshold", "Distance in physical pixels.", draft.Value.AlignThreshold, 1, 24, 1, 6,
                value => draft.Value with { AlignThreshold = value });
            Number("NudgeSmall", "Small nudge", "Distance moved by an arrow key.", draft.Value.NudgeSmall, .000001, 10000, 1, 1,
                value => draft.Value with { NudgeSmall = value });
            Number("NudgeLarge", "Large nudge", "Distance moved by Shift+arrow.", draft.Value.NudgeLarge, .000001, 10000, 1, 10,
                value => draft.Value with { NudgeLarge = value });
            Check("NudgeByGrid", "Nudge by grid step", "Use the active lattice steps when moving with the keyboard.",
                draft.Value.NudgeByGrid, false, value => draft.Value with { NudgeByGrid = value });
            Check("WheelScrolls", "Wheel scrolls", "When enabled, hold Ctrl to zoom.", draft.Value.WheelScrolls, false, value => draft.Value with { WheelScrolls = value });
            Number("WheelStep", "Artboard zoom step", "Multiplier per wheel unit.", draft.Value.WheelStep, 1.01, 4, .01, 1.18,
                value => draft.Value with { WheelStep = value });

            page = "Graph and Timeline Editors";
            Check("InvertPlotWheel", "Invert wheel direction", "Reverse zoom and horizontal pan on Designer plots.",
                draft.Value.InvertPlotWheel, false, value => draft.Value with { InvertPlotWheel = value });
            Number("PlotWheelStep", "Graph and timeline zoom step", "Multiplier per wheel unit.", draft.Value.PlotWheelStep, 1.01, 4, .01, 1.2,
                value => draft.Value with { PlotWheelStep = value });
            Number("FramePadding", "Frame padding", "Fraction of the framed span to leave on each side.", draft.Value.FramePadding, 0, .5, .01, .05,
                value => draft.Value with { FramePadding = value });
            Choice("GraphSnap", "Graph point snapping", "Choose the displayed grid lattice or enter explicit snap intervals.",
                ["Off", "Grid", "Interval"], draft.Value.GraphSnap, value => draft.Value with { GraphSnap = value }, "Off");
            Number("GraphSnapX", "Horizontal graph interval", "Step used in Interval mode.", draft.Value.GraphSnapX, .000001, 10000, .1, 1,
                value => draft.Value with { GraphSnapX = value });
            Number("GraphSnapY", "Vertical graph interval", "Step used in Interval mode.", draft.Value.GraphSnapY, .000001, 10000, .1, 1,
                value => draft.Value with { GraphSnapY = value });

            page = "Numeric Display";
            Text("NumberFormat", "Display format", "Use R, G, F, or E and an optional precision.", draft.Value.NumberFormat, Normalize,
                NumericUpDown.IsDisplayFormat, value => draft.Value with { NumberFormat = value });
            Text("NumberCulture", "Input culture", "Leave blank for invariant culture, or enter a culture such as en-US.", draft.Value.NumberCulture,
                Normalize, NumericUpDown.IsCultureName, value => draft.Value with { NumberCulture = value });

            page = "Files";
            Number("RecentLimit", "Recent file limit", "Maximum entries in File › Open Recent. Zero hides the history.",
                draft.Value.RecentLimit, 0, 30, 1, 10, value => draft.Value with { RecentLimit = (int)Math.Round(value) });
            if (_settings?.Store.ReadOnly == true)
            {
                Row("readonly", "Settings are read-only", "Changes apply to this session. The existing settings file is retained.", Label(""), null, false);
            }

            void ToolbarItems(int index)
            {
                toolbarList.Items = [.. toolbarOrder.Select(name => new SelectionItem(name + (toolbarActive.Contains(name) ? " · shown" : " · hidden")))];
                toolbarList.SelectedIndex = index;
            }
            void MoveToolbar(int delta)
            {
                int index = toolbarList.SelectedIndex, next = index + delta;
                if (index < 0 || (uint)next >= (uint)toolbarOrder.Count) { return; }
                if (delta == 0)
                {
                    string name = toolbarOrder[index];
                    if (!toolbarActive.Remove(name)) { toolbarActive.Add(name); }
                    if (toolbarActive.Count == 0) { toolbarActive.Add(name); return; }
                }
                else { (toolbarOrder[index], toolbarOrder[next]) = (toolbarOrder[next], toolbarOrder[index]); }
                ToolbarItems(next);
                Change("Toolbar", draft.Value with { Toolbar = [.. toolbarOrder.Where(toolbarActive.Contains)] }, false);
            }

            void Row(string id, string label, string description, LayoutElement editor, Action? reset, bool modified)
            {
                var panel = new StackPanel { Spacing = 3, Margin = new(0, 0, 0, 5) };
                var heading = Label(label + (modified ? "  •" : ""));
                Styling.SetClasses(heading, ["heading"]);
                var title = new DockPanel();
                if (reset is not null)
                {
                    var button = ActionButton("Reset", new(() => { reset(); BuildRows(); Filter(); }));
                    button.AccessibleName = "Reset " + label;
                    Dock(title, DockSide.Right, button);
                    if (!resetters.TryGetValue(page, out var group)) { resetters[page] = group = []; }
                    group.Add(reset);
                }
                title.AddChild(heading);
                panel.AddChild(title);
                var descriptionText = new TextBlock { Text = description, Wrap = TextWrap.Word };
                Styling.SetClasses(descriptionText, ["secondary"]);
                panel.AddChild(descriptionText);
                if (_settings?.Store.Diagnostics.Contains($"Invalid Designer setting: {id}.") == true)
                {
                    panel.AddChild(Label("Stored value is invalid. Reset or edit this setting."));
                }
                panel.AddChild(editor);
                PreferenceRowTags.Add(panel, new(page, id + " " + label + " " + description));
                rows.AddChild(panel);
            }
            void Check(string id, string label, string description, bool value, bool fallback,
                Func<bool, WorkspacePreferences> update, bool live = false)
            {
                var editor = new CheckBox { Content = Label(label), IsChecked = value, AccessibleName = label };
                editor.CheckedChanged += (_, change) => Change(id, update(change.NewValue), live);
                Row(id, label, description, editor, () => Change(id, update(fallback), live), value != fallback);
            }
            void Choice(string id, string label, string description, string[] choices, string value,
                Func<string, WorkspacePreferences> update, string fallback, bool live = false)
            {
                var editor = new ComboBox { AccessibleName = label, Items = [.. choices.Select(choice => new SelectionItem(choice))],
                    SelectedIndex = Array.IndexOf(choices, value), MinHeight = 31 };
                editor.SelectionChanged += (_, change) => { if (change.NewValue >= 0) { Change(id, update(choices[change.NewValue]), live); } };
                Row(id, label, description, editor, () => Change(id, update(fallback), live), value != fallback);
            }
            void Number(string id, string label, string description, double value, double min, double max, double step,
                double fallback, Func<double, WorkspacePreferences> update, bool live = false)
            {
                var editor = new NumericUpDown { AccessibleName = label, MinHeight = 31 };
                editor.SetRange(min, max);
                editor.Step = step;
                editor.Value = value;
                editor.ValueChanged += (_, change) => Change(id, update(change.NewValue), live);
                Row(id, label, description, editor, () => Change(id, update(fallback), live), value != fallback);
            }
            void Color(string id, string label, string description, string? value, Func<string?, WorkspacePreferences> update, bool live) =>
                Text(id, label, description, value, Normalize, text => text is null || ShellTheme.TryColor(text, out _), update, live);
            void FiniteNumber(string id, string label, string description, double value, Func<double, WorkspacePreferences> update)
            {
                var editor = new TextBox { AccessibleName = label, MinHeight = 31, Text = value.ToString("R", CultureInfo.InvariantCulture) };
                editor.TextChanged += (_, _) =>
                {
                    if (double.TryParse(editor.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double next) && double.IsFinite(next))
                    {
                        Change(id, update(next), false);
                    }
                    else { Invalid(id, label); }
                };
                Row(id, label, description, editor, () => Change(id, update(0), false), value != 0);
            }
            void Text(string id, string label, string description, string? value, Func<string, string?> normalize,
                Func<string?, bool> valid, Func<string?, WorkspacePreferences> update, bool live = false)
            {
                var editor = new TextBox { AccessibleName = label, Text = value ?? "", MinHeight = 31 };
                editor.TextChanged += (_, _) =>
                {
                    string? next = normalize(editor.Text);
                    if (valid(next)) { Change(id, update(next), live); }
                    else { Invalid(id, label); }
                };
                Row(id, label, description, editor, () => Change(id, update(null), live), value is not null);
            }
            void Font(string id, string label, string description, ShellFont? value, Func<ShellFont?, WorkspacePreferences> update)
            {
                var editor = new TextBox { AccessibleName = label, MinHeight = 31,
                    Text = value is null ? "" : FontToken(value) };
                editor.TextChanged += (_, _) =>
                {
                    var parts = editor.Text.Split('|', StringSplitOptions.TrimEntries);
                    if (parts[0].Length == 0) { Change(id, update(null), true); }
                    else if (TryFont(parts, out var font)) { Change(id, update(font), true); }
                    else { Invalid(id, label); }
                };
                Row(id, label, description + " Format: Family|Size|Weight|Slant|Stretch.", editor, () => Change(id, update(null), true), value is not null);
            }
        }

        void Filter()
        {
            string query = search.Text.Trim();
            string? page = categories.SelectedIndex >= 0 ? PreferencePages[categories.SelectedIndex] : null;
            foreach (var row in rows.Children.OfType<LayoutElement>())
            {
                var tag = PreferenceRowTags.GetValue(row, _ => new("", ""));
                row.Visibility = (query.Length == 0 ? tag.Page == page : tag.Search.Contains(query, StringComparison.OrdinalIgnoreCase))
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            scroll.ScrollTo(0, 0);
        }
        void Invalid(string id, string label)
        {
            invalid.Add(id);
            status.Text = "Check " + label + " before applying.";
        }
        void Change(string id, WorkspacePreferences value, bool live)
        {
            invalid.Remove(id);
            if (live)
            {
                try
                {
                    _preferencesPreviewing = true;
                    ApplyInteractionPreferences(value);
                    RefreshAppearance(value, liveTheme);
                }
                catch (Exception error) when (SettingsStore.IsReadFailure(error))
                {
                    ApplyInteractionPreferences(draft.Value);
                    RefreshAppearance(draft.Value, liveTheme);
                    Invalid(id, id);
                    status.Text = error.Message;
                    return;
                }
            }
            draft.Value = value;
            touched.Add(id);
            if (invalid.Count == 0) { status.Text = ""; }
        }
        bool Commit()
        {
            if (invalid.Count > 0) { status.Text = "Correct or reset the invalid settings before applying."; return false; }
            bool ok = false;
            Attempt(() =>
            {
                var value = draft.Value;
                WorkspaceLayout? importedLayout = null;
                if (draft.Imported is not null && value.Layout is not null)
                {
                    importedLayout = WithAuxiliaryPanes(value.RestoreLayout());
                }
                if (liveTheme is { } theme)
                {
                    string installed = ShellTheme.Install(ThemeDirectory(), ".pdtheme", theme.Bytes());
                    value = WithThemePath(value, installed);
                    liveTheme = null;
                }
                bool keymapChanged = _keymap.Commit(shortcutDraft);
                bool repaired = false;
                if (_settings is not null)
                {
                    foreach (string id in touched) { repaired |= _settings.Repair(id, value); }
                }
                if (value != draft.Committed || keymapChanged || repaired || draft.Imported is not null)
                {
                    if (draft.Imported is { } imported && _settings is not null)
                    {
                        foreach (var (key, entry) in imported) { _settings.Store.Put(key, entry); }
                        draft.Imported = null;
                    }
                    if (value.ShellThemePath != _preferences.ShellThemePath)
                    {
                        _shellTheme = value.ShellThemePath is { } overlayPath ? ReadShellTheme(overlayPath) : null;
                    }
                    _preferences = value;
                    if (importedLayout is not null) { _workspace.SetWorkspace(_workspace.Panes, importedLayout); }
                    ApplyValues(value);
                    SavePreferences();
                    _keymap.Store?.Save();
                    draft.Commit(value);
                    touched.Clear();
                    applicationEdited = true;
                }
                else { ApplyValues(_preferences); }
                _preferencesPreviewing = false;
                status.Text = "Preferences applied.";
                ok = true;
            });
            return ok;
        }
        void Closed()
        {
            if (_preferencesPreviewing) { ApplyValues(draft.Committed); }
            _preferencesPreviewing = false;
            if (applicationEdited && _pendingPreferencesPlacement is { } state)
            {
                _preferences = _preferences with { PreferencesPlacement = state };
                QueuePreferenceSave();
            }
            _pendingPreferencesPlacement = null;
        }
        void ApplyValues(WorkspacePreferences value)
        {
            bool preview = _preferencesPreviewing;
            _preferencesPreviewing = true;
            try
            {
                _grid.IsChecked = value.Grid;
                _snap.IsChecked = value.Snap;
                _guides.IsChecked = value.Guides;
                if (!(value.Toolbar ?? []).SequenceEqual(_preferences.Toolbar ?? [])) { InstallToolbar(value.Toolbar); }
                else if (value.Toolbar is not null) { InstallToolbar(value.Toolbar); }
                ApplyInteractionPreferences(value);
                RefreshAppearance(value);
                RefreshOutput();
                _inspector.ResetEditors();
                UpdatePreferenceMenus();
                UpdateCommandMenus();
            }
            finally { _preferencesPreviewing = preview; }
        }
        void ResetPage()
        {
            if (categories.SelectedIndex < 0) { return; }
            if (resetters.TryGetValue(PreferencePages[categories.SelectedIndex], out var actions))
            {
                foreach (var reset in actions) { reset(); }
            }
            BuildRows();
            Filter();
        }
        void Attempt(Action action)
        {
            try { action(); }
            catch (Exception error) when (SettingsStore.IsReadFailure(error) || IsFileFailure(error)) { status.Text = error.Message; }
        }
        string? FilePicker(bool save, string title, string pattern, string extension)
        {
            if (_dialogWindow is not { } window || _dialogs is null) { return null; }
            var options = new FileDialogOptions(title, _appearanceService.DirectoryPath, null, extension, [new(title, pattern)]);
            return save ? _dialogs.ShowSaveFile(window, options) : _dialogs.ShowOpenFile(window, options);
        }
        void ImportSettings() => Attempt(() =>
        {
            if (_settings is null || FilePicker(false, "Import Designer settings", "*.json", "json") is not { } path) { return; }
            var imported = _settings.Store.ReadImport(path);
            var diagnostics = new List<string>();
            draft.Imported = imported;
            Change("import", DesignerSettings.Decode(imported, diagnostics), true);
            BuildRows();
            Filter();
            status.Text = diagnostics.Count == 0 ? "Imported into the draft. Apply to save." : string.Join(" ", diagnostics);
        });
        void ExportSettings() => Attempt(() =>
        {
            if (_settings is not null && FilePicker(true, "Export Designer settings", "*.json", "json") is { } path)
            {
                _settings.Store.Export(path);
                status.Text = "Exported committed settings.";
            }
        });
        string ThemeDirectory() => Path.Combine(_appearanceService.DirectoryPath ?? throw new IOException("Settings are disabled."), "Themes");
        void ChooseTheme() => Attempt(() =>
        {
            string directory = ThemeDirectory();
            if (!Directory.Exists(directory)) { status.Text = "Import or create a theme first."; return; }
            var choices = new List<(string Path, string Name)>();
            foreach (string path in Directory.EnumerateFiles(directory, "*.pdtheme").Order(StringComparer.Ordinal))
            {
                try { choices.Add((path, ShellTheme.Read(path).Name)); }
                catch (Exception error) when (SettingsStore.IsReadFailure(error)) { Report(error.Message); }
            }
            if (choices.Count == 0) { status.Text = "Import or create a theme first."; return; }
            var panel = new StackPanel { Spacing = 6 };
            var list = new ListBox { Height = 190, AccessibleName = "Installed Designer themes",
                Items = [.. choices.Select(item => new SelectionItem(item.Name))], SelectedIndex = 0 };
            panel.AddChild(list);
            panel.AddChild(Commands(("Use selected", () =>
                {
                    if (list.SelectedIndex < 0) { return; }
                    liveTheme = null;
                    Change("theme", WithThemePath(draft.Value, choices[list.SelectedIndex].Path), true);
                    scroll.Content = rows;
                    Filter();
                }),
                ("Return to settings", () => { scroll.Content = rows; Filter(); })));
            scroll.Content = panel;
        });
        void ImportTheme() => Attempt(() =>
        {
            if (FilePicker(false, "Import Designer theme", "*.pdtheme;*.pdform", "pdtheme") is not { } path) { return; }
            byte[] bytes = ShellTheme.ReadBounded(path);
            if (Path.GetExtension(path).Equals(".pdform", StringComparison.OrdinalIgnoreCase))
            {
                _ = ReadShellTheme(path);
                string installed = ShellTheme.Install(ThemeDirectory(), ".pdform", bytes);
                Change("theme", draft.Value with { ShellThemePath = installed }, false);
                status.Text = "Legacy style overlay will apply after saving.";
                return;
            }
            var theme = ShellTheme.Parse(bytes);
            string stored = ShellTheme.Install(ThemeDirectory(), ".pdtheme", bytes);
            Change("theme", WithThemePath(draft.Value, stored), true);
            status.Text = "Theme imported into the draft.";
        });
        void ExportTheme() => Attempt(() =>
        {
            if (FilePicker(true, "Export Designer theme", "*.pdtheme", "pdtheme") is not { } path) { return; }
            var theme = liveTheme ?? _appearanceService.Custom ?? new ShellTheme(_appearanceService.Mode, _appearanceService.Mode);
            string full = Path.GetFullPath(path);
            if (Path.GetDirectoryName(full)!.Equals(ThemeDirectory(), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Choose an export location outside the managed theme folder.");
            }
            File.WriteAllBytes(full, theme.Bytes());
        });
        void ResetTheme()
        {
            liveTheme = null;
            Change("theme", WithThemePath(draft.Value, null) with { ShellThemePath = null }, true);
            BuildRows();
            Filter();
        }
        void ImportShellFont() => Attempt(() =>
        {
            if (FilePicker(false, "Import font for Designer", "*.ttf;*.otf;*.ttc;*.otc", "ttf") is not { } path) { return; }
            string family = _appearanceService.InstallFont(path);
            Change("InterfaceFont", draft.Value with { InterfaceFont = new(family, draft.Value.InterfaceFont?.Size ?? 13) }, true);
            BuildRows();
            Filter();
            status.Text = $"Imported '{family}'. Apply to select it.";
        });
        void EditThemeTokens() => Attempt(() =>
        {
            liveTheme ??= _appearanceService.Custom?.Duplicate(_appearanceService.Custom.Name) ??
                new ShellTheme("Custom " + _appearanceService.Mode, _appearanceService.Mode);
            if (liveTheme.Version > 1) { throw new IOException("This theme uses a newer theme format."); }
            var theme = liveTheme;
            var tokenNames = theme.TokenNames.ToArray();
            var panel = new StackPanel { Spacing = 6 };
            var name = new TextBox { AccessibleName = "Theme name", Text = theme.Name, Height = 30 };
            var choices = new ComboBox { AccessibleName = "Theme token", Items = [.. tokenNames.Select(token => new SelectionItem(token))],
                Height = 32, SelectedIndex = 0 };
            var editor = new Border();
            panel.AddChild(name);
            panel.AddChild(choices);
            panel.AddChild(editor);
            panel.AddChild(ActionButton("Clear token override", new(() =>
            {
                if (choices.SelectedIndex < 0) { return; }
                UpdateToken(null);
                ShowToken();
            })));
            panel.AddChild(ActionButton("Return to settings", new(() =>
            {
                if (name.Text.Trim().Length is < 1 or > 128) { status.Text = "Enter a theme name of 1 to 128 characters."; return; }
                liveTheme = theme.Duplicate(name.Text.Trim());
                scroll.Content = rows;
                Filter();
            })));
            choices.SelectionChanged += (_, _) => _dispatcher.Post(() =>
            {
                if (scroll.Content == panel && choices.SelectedIndex >= 0) { ShowToken(); }
            });
            scroll.Content = panel;
            ShowToken();

            void UpdateToken(object? value)
            {
                theme.Set(tokenNames[choices.SelectedIndex], value);
                Change("theme", draft.Value, true);
            }
            void ShowToken()
            {
                string current = tokenNames[choices.SelectedIndex];
                var value = theme.Get(current, _appearanceService.Notices);
                if (current.StartsWith("Artwork.", StringComparison.Ordinal))
                {
                    var entry = new StackPanel { Spacing = 6 };
                    if (value is VectorAsset art)
                    {
                        entry.AddChild(new VectorView { Source = art, Width = 48, Height = 48, AccessibleName = "Icon preview" });
                    }
                    entry.AddChild(ActionButton("Import SVG icon", new(() => Attempt(() =>
                    {
                        if (FilePicker(false, "Import icon artwork", "*.svg", "svg") is not { } path) { return; }
                        using var source = File.OpenRead(path);
                        UpdateToken(SvgAssetCodec.Import(source));
                        ShowToken();
                    }))));
                    editor.Child = entry;
                }
                else if (ShellTheme.ReferenceKeys.GetValueOrDefault(current) is ResourceKey<double> metric)
                {
                    _appearanceService.Theme.Resources.TryGet(metric, out double fallback);
                    var number = new NumericUpDown { AccessibleName = current, Height = 32 };
                    number.SetRange(current == "RowHeight" ? 12 : 0, 100);
                    number.Value = value is double scalar ? scalar : fallback;
                    number.ValueChanged += (_, change) => UpdateToken(change.NewValue);
                    editor.Child = number;
                }
                else if (current == "Heading" || ShellTheme.ReferenceKeys.GetValueOrDefault(current) is ResourceKey<Thickness>)
                {
                    var heading = _appearance.Heading.Font;
                    var field = new TextBox { AccessibleName = current, MinHeight = 32,
                        Text = value switch
                        {
                            ShellFont font => FontToken(font),
                            Thickness pad => FormattableString.Invariant($"{pad.Left:R}|{pad.Top:R}|{pad.Right:R}|{pad.Bottom:R}"),
                            _ => current == "Heading" ? FontToken(new(heading.Family, heading.Size, heading.Style.Weight,
                                heading.Style.Slant, heading.Style.Stretch)) : "8|4|8|4"
                        } };
                    var entry = new StackPanel { Spacing = 6 };
                    entry.AddChild(Label(current == "Heading" ? "Family|Size|Weight|Slant|Stretch" : "Left|Top|Right|Bottom"));
                    entry.AddChild(field);
                    entry.AddChild(ActionButton("Preview token", new(() => Attempt(() =>
                    {
                        var parts = field.Text.Split('|', StringSplitOptions.TrimEntries);
                        if (current == "Heading")
                        {
                            if (!TryFont(parts, out var font)) { throw new FormatException("Enter a valid font description."); }
                            UpdateToken(font);
                        }
                        else
                        {
                            if (parts.Length != 4) { throw new FormatException("Enter four padding values."); }
                            double[] padding = [.. parts.Select(part => double.Parse(part, CultureInfo.InvariantCulture))];
                            if (padding.Any(number => !DesignerSettings.InRange(number, 0, 100))) { throw new FormatException("Use padding from 0 to 100."); }
                            UpdateToken(new Thickness(padding[0], padding[1], padding[2], padding[3]));
                        }
                    }))));
                    editor.Child = entry;
                }
                else
                {
                    var brush = value as DrawingBrush;
                    if (brush is null && ShellTheme.ReferenceKeys.GetValueOrDefault(current) is ResourceKey<DrawingBrush?> key)
                    {
                        _appearanceService.Theme.Resources.TryGet(key, out brush);
                    }
                    var brushEditor = new BrushEditor { Brush = brush ?? DesignerAppearance.Ink(0x46546A), ShowPickers = true };
                    brushEditor.EditCommitted += (_, change) => UpdateToken(change.NewValue);
                    editor.Child = brushEditor;
                }
            }
        });
    }

    private static string? Normalize(string value) => value.Trim() is { Length: > 0 } text ? text : null;

    private static string FontToken(ShellFont font) =>
        FormattableString.Invariant($"{font.Family}|{font.Size:R}|{font.Weight}|{font.Slant}|{font.Stretch}");

    private static bool TryFont(string[] parts, out ShellFont? font)
    {
        font = null;
        if (parts.Length == 1) { font = new(parts[0], 13); return font.IsValid; }
        if (parts.Length != 5 || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double size) ||
            !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int weight) ||
            !Enum.TryParse<FontSlant>(parts[3], true, out var slant) || !Enum.TryParse<FontStretch>(parts[4], true, out var stretch)) { return false; }
        font = new(parts[0], size, weight, slant, stretch);
        return font.IsValid;
    }

    private string? ThemePath(WorkspacePreferences preferences) => _appearanceService.Mode switch
    {
        "Light" => preferences.LightThemePath, "High contrast" => preferences.ContrastThemePath, _ => preferences.DarkThemePath
    };
    private WorkspacePreferences WithThemePath(WorkspacePreferences preferences, string? path) => _appearanceService.Mode switch
    {
        "Light" => preferences with { LightThemePath = path }, "High contrast" => preferences with { ContrastThemePath = path },
        _ => preferences with { DarkThemePath = path }
    };

    private sealed class SettingsDraft(WorkspacePreferences committed)
    {
        internal WorkspacePreferences Committed { get; private set; } = committed;
        internal WorkspacePreferences Value { get; set; } = committed;
        internal JsonObject? Imported { get; set; }
        internal void Commit(WorkspacePreferences value) { Value = Committed = value; }
    }

    private sealed record PreferenceRowTag(string Page, string Search);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayoutElement, PreferenceRowTag> PreferenceRowTags = new();
}
