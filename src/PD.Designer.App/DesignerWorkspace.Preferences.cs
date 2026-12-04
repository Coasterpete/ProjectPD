using System.Collections.Immutable;
using PD.Controls;
using PD.Designer;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Serialization;
using PD.Themes;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private ControlTheme? _shellTheme;
    private static WorkspaceLayout DefaultWorkspace() =>
        new(new DockSplit("outer", Split(Orientation.Horizontal, Fixed(205, 154), Star(1, 600)),
            new DockSplit("left", Split(Orientation.Vertical, Star(3, 110), Star(2, 100)),
                Group("tools", "toolbox"), Group("objects", "hierarchy")),
            new DockSplit("right", Split(Orientation.Horizontal, Star(1, 230), Fixed(330, 250)),
                Group("document", "design", DockRole.Document), Group("properties", "inspector"))), []);

    private void TogglePane(string id)
    {
        if (_workspace.Layout is { } layout) { _workspace.TrySetPaneVisible(id, layout.HiddenPaneIds.Contains(id)); }
    }

    private void ResetWorkspace()
    {
        _workspace.SetWorkspace(_workspace.Panes, DefaultWorkspace());
        InstallToolbar(null);
        Report("Workspace arrangement restored.");
    }

    private void AddToolbarGroup(string name, params LayoutElement[] items)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new(0, 0, 6, 0) };
        foreach (var item in items) { group.AddChild(item); }
        _toolbarGroups.Add(name, group);
    }

    private void InstallToolbar(string[]? order)
    {
        if (order is null || order.Distinct(StringComparer.Ordinal).Count() != order.Length ||
            order.Any(id => id is null || !_toolbarGroups.ContainsKey(id)) || order.Length == 0)
        {
            order = _toolbarGroups.Keys.ToArray();
        }
        _toolbar.Items = [.. order.Select(id => _toolbarGroups[id])];
        _preferences = _preferences with { Toolbar = order };
    }

    private void CustomizeToolbar()
    {
        var order = (_preferences.Toolbar ?? []).Concat(_toolbarGroups.Keys.Except(_preferences.Toolbar ?? [])).ToList();
        var active = new HashSet<string>(_preferences.Toolbar ?? [], StringComparer.Ordinal);
        var body = new StackPanel { Spacing = 4 };
        var choices = new ListBox { Height = 138, AccessibleName = "Toolbar group order" };
        body.AddChild(choices);
        body.AddChild(Commands(("Move earlier", () => Move(-1)), ("Move later", () => Move(1)), ("Show or hide", Toggle)));
        RefreshToolbarChoices(0);
        ShowPanel("Customize toolbar", new(405, 246), body,
            ("Apply", () => InstallToolbar([.. order.Where(active.Contains)])), ("Cancel", null));

        void Move(int delta)
        {
            int index = choices.SelectedIndex, next = index + delta;
            if (index < 0 || (uint)next >= (uint)order.Count) { return; }
            (order[index], order[next]) = (order[next], order[index]);
            RefreshToolbarChoices(next);
        }

        void Toggle()
        {
            int index = choices.SelectedIndex;
            if (index < 0) { return; }
            string id = order[index];
            if (!active.Remove(id)) { active.Add(id); }
            RefreshToolbarChoices(index);
        }

        void RefreshToolbarChoices(int selected)
        {
            choices.Items = [.. order.Select(id => new SelectionItem(id + (active.Contains(id) ? " · shown" : " · hidden")))];
            choices.SelectedIndex = selected;
        }
    }

    private void SavePreferences()
    {
        if (_preferencesPath is null || _workspace.Layout is not { } layout) { return; }
        _preferences = _preferences with
        {
            Layout = WorkspacePreferences.Pane.From(layout.Root),
            Hidden = layout.HiddenPaneIds.ToArray(),
            Grid = _grid.IsChecked,
            Snap = _snap.IsChecked,
            Guides = _guides.IsChecked,
            Rulers = _surface.ShowRulers,
            GridSpacing = _surface.Options.GridSpacing, ArtboardGrid = _surface.ArtboardGrid
        };
        try { _preferences.Write(_preferencesPath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report("Could not save workspace preferences. " + error.Message);
        }
    }

    private void ToggleShellTheme()
    {
        _preferences = _preferences with { Dark = !_preferences.Dark, ShellThemePath = null };
        _shellTheme = null;
        ApplyShellTheme(Root);
    }

    private ControlTheme ReadShellTheme(string path)
    {
        using Stream stream = File.OpenRead(path);
        var document = new DesignDocumentCodec(_registry, _appearance.Assets).Read(stream);
        Guid? id = document.ThemeId ?? document.ResourceLibrary.Values.Where(item => item.Kind == DesignResourceKind.Theme)
            .OrderBy(item => item.Id).Select(item => (Guid?)item.Id).FirstOrDefault();
        if (document.Window.Content is not null || !document.Features.IsEmpty || id is not Guid themeId)
        {
            throw new IOException("Choose a resource-only form with a Designer theme.");
        }
        return (ControlTheme)new DesignResources(document, _registry).Get(themeId);
    }

    private void ChooseShellTheme()
    {
        if (_owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowOpenFile(_owner, new("Choose a Designer theme", InitialDirectory(),
            Filters: [new("ProjectPD resource forms", "*.pdform")]));
        if (path is null) { return; }
        _shellTheme = ReadShellTheme(path);
        _preferences = _preferences with { ShellThemePath = path };
        ApplyShellTheme(Root);
        Report("Applied Designer theme " + Path.GetFileName(path));
    }

    private void NumericDisplay()
    {
        var fields = new StackPanel { Spacing = 5 };
        var format = Editor("Display format (R, G, F, or E)", _preferences.NumberFormat ?? "R", fields);
        var culture = Editor("Input culture (blank uses invariant culture)", _preferences.NumberCulture ?? "", fields);
        ShowPanel("Numeric display", new(480, 193), fields, ("Apply", () => RunAuthoring(() =>
        {
            string? notation = format.Text.Trim().Length == 0 ? null : format.Text.Trim();
            string? language = culture.Text.Trim().Length == 0 ? null : culture.Text.Trim();
            if (!NumericUpDown.IsDisplayFormat(notation) || !NumericUpDown.IsCultureName(language))
            {
                throw new FormatException("Choose a supported numeric format and a valid culture name.");
            }
            _preferences = _preferences with { NumberFormat = notation, NumberCulture = language };
            _inspector.ResetEditors();
        })), ("Cancel", null));
    }

    private void ApplyShellTheme(ControlRoot root)
    {
        var reference = _preferences.Dark ? _appearance.DarkTheme : _appearance.LightTheme;
        Styling.SetTheme(root, _shellTheme is { } custom ? reference.WithOverlay(custom) : reference);
        _surface?.SetWorkspacePaint(_preferences.Dark ? new(18, 24, 33) : new(222, 229, 239));
    }

    private void ShowDesignerOutput()
    {
        var output = new TextBox { IsMultiline = true, IsReadOnly = true, AccessibleName = "Designer output",
            Text = string.Join(Environment.NewLine, _output) };
        ShowPanel("Designer output", new(690, 460), output, ("Close", null));
    }

    private ComboBox ColorChoices(Action<ColorRgba32> select)
    {
        var colors = new List<(string Name, ColorRgba32 Color)>
        {
            ("Black", new(0, 0, 0)), ("White", new(255, 255, 255)), ("Red", new(255, 0, 0)),
            ("Green", new(0, 128, 0)), ("Blue", new(0, 0, 255)), ("Transparent", new(0, 0, 0, 0))
        };
        colors.AddRange((_preferences.RecentColors ?? []).Select(rgba => ($"Recent #{rgba:X8}",
            new ColorRgba32((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba))));
        colors.AddRange(_session.Document.ResourceLibrary.Values.Where(entry => entry.Kind == DesignResourceKind.Color)
            .OrderBy(entry => entry.Name, StringComparer.Ordinal)
            .Select(entry => (entry.Name, (ColorRgba32)_session.Realization.Model.Resources.Get(entry.Id))));
        var field = new ComboBox { AccessibleName = "Choose named, recent, or shared color",
            Items = [new("Named, recent, and shared colors"), .. colors.Select(color => new SelectionItem(color.Name))],
            SelectedIndex = 0 };
        field.SelectionChanged += (_, args) =>
        {
            if (args.NewValue > 0) { select(colors[args.NewValue - 1].Color); }
        };
        return field;
    }

    private void RememberColor(ColorRgba32 color)
    {
        uint rgba = (uint)color.Red << 24 | (uint)color.Green << 16 | (uint)color.Blue << 8 | color.Alpha;
        _preferences = _preferences with { RecentColors = [.. new[] { rgba }.Concat(_preferences.RecentColors ?? []).Distinct().Take(12)] };
    }
}
