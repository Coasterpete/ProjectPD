using System.Collections.Immutable;
using PD.Controls;
using PD.Designer;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Serialization;
using PD.Serialization.CSharp;
using PD.Themes;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private ControlTheme? _shellTheme;
    private readonly DesignerSettings? _settings;
    private readonly DesignerAppearanceService _appearanceService;
    private IPlatformAppearanceService? _systemAppearance;
    private ControlRoot? _dialogRoot;
    private IPlatformWindow? _dialogWindow;
    private Timer? _savePreferencesTimer;
    private bool _preferencesPreviewing;

    private void QueuePreferenceSave()
    {
        if (_settings is null || _disposed || _preferencesPreviewing) { return; }
        _savePreferencesTimer ??= new Timer(_ =>
        {
            try { _dispatcher.Post(() => { if (!_disposed && !_preferencesPreviewing) { SavePreferences(); } }); }
            catch (InvalidOperationException) { }
        });
        _savePreferencesTimer.Change(250, Timeout.Infinite);
    }
    private static WorkspaceLayout DefaultWorkspace() =>
        WithAuxiliaryPanes(new(new DockSplit("outer", Split(Orientation.Horizontal, Fixed(240, 135), Star(1, 330)),
            new DockSplit("left", Split(Orientation.Vertical, Star(3, 110), Star(2, 100)),
                Group("tools", "toolbox"), new DockGroup("objects", DockRole.Tool, ["hierarchy", "resources"], "hierarchy")),
            new DockSplit("right", Split(Orientation.Horizontal, Star(1, 150), Fixed(330, 175)),
                new DockSplit("document-area", Split(Orientation.Vertical, Star(3, 120), Star(2, 160)),
                    Group("document", "design", DockRole.Document), new DockGroup("resource-editors", DockRole.Document, ["resource-editor"])),
                Group("properties", "inspector"))), ["resource-editor"]));

    private void TogglePane(string id)
    {
        if (_workspace.Layout is not { } layout) { return; }
        if (id == "source" && layout.HiddenPaneIds.Contains(id) && _sourcePane.Child is null && _documentOpen)
        {
            FileCommand(() => ShowGeneratedSource(CSharpFormSourceStyle.Readable));
            return;
        }
        if (layout.HiddenPaneIds.Contains(id)) { RevealPane(id); }
        else { _workspace.TrySetPaneVisible(id, false); }
        if (id == "output") { RefreshOutput(); }
        UpdateCommandMenus();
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

    private void SavePreferences()
    {
        if ((_preferencesPath is null && _settings is null) || _workspace.Layout is not { } layout) { return; }
        _preferences = _preferences with
        {
            Layout = WorkspacePreferences.Pane.From(layout.Root),
            Hidden = layout.HiddenPaneIds.ToArray(),
            Grid = _grid.IsChecked,
            Snap = _snap.IsChecked,
            Guides = _guides.IsChecked,
            Rulers = _surface.ShowRulers,
            GridSpacing = _surface.Options.GridSpacing, ArtboardGrid = _surface.ArtboardGrid,
            LayoutOverlays = _surface.ShowLayoutGuides
        };
        try
        {
            bool readOnly = _settings?.Store.ReadOnly == true;
            _settings?.Save(_preferences);
            if (!readOnly && _settings?.Store.ReadOnly == true) { Report(_settings.Store.Diagnostics[^1]); }
            if (_preferencesPath is not null) { _preferences.Write(_preferencesPath); }
        }
        catch (Exception error) when (SettingsStore.IsReadFailure(error))
        {
            Report("Could not save workspace preferences. " + error.Message);
        }
    }

    private void ToggleShellTheme()
    {
        _preferences = _preferences with
        {
            Dark = !_preferences.Dark, AppearanceMode = _preferences.Dark ? "Light" : "Dark", ShellThemePath = null
        };
        _shellTheme = null;
        ApplyShellTheme(Root);
        QueuePreferenceSave();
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

    private void ApplyShellTheme(ControlRoot root)
    {
        if (root != Root) { _appearanceService.Apply(root, _dialogWindow); return; }
        RefreshAppearance(_preferences);
    }

    private void RefreshAppearance(WorkspacePreferences preferences, ShellTheme? live = null)
    {
        int notices = _appearanceService.Notices.Count;
        _appearanceService.Prepare(preferences, _shellTheme, live);
        _appearanceService.Apply(Root, _owner);
        _outputText.TextFormat = _appearanceService.Code;
        if (_refreshSourceAppearance is not null)
        {
            _dispatcher.Post(() => { if (!_disposed) { _refreshSourceAppearance?.Invoke(); } });
        }
        foreach (var (glyph, button) in _toolbarIcons)
        {
            if (_appearanceService.Artwork("Toolbar." + glyph) is { } art)
            {
                if (button.Content is VectorView view) { view.Source = art; }
                else { button.Content = ToolbarIcon(glyph); }
            }
            else if (button.Content is not GlyphIcon) { button.Content = ToolbarIcon(glyph); }
        }
        if (_surface is not null)
        {
            _appearanceService.Apply(_surface);
            _icons.Clear();
            foreach (var descriptor in _registry.Search())
            {
                if (descriptor.Icon is null && _tools.TryGetValue(descriptor.TypeId, out var button) &&
                    Descendants(button).OfType<VectorView>().FirstOrDefault() is { } view &&
                    Icon(descriptor.Category) is VectorControlIcon icon)
                {
                    view.Source = icon.Source;
                }
            }
        }
        if (_dialogRoot is not null) { _appearanceService.Apply(_dialogRoot, _dialogWindow); }
        foreach (string warning in _appearanceService.Notices.Skip(notices)) { Report(warning); }
    }

    private void SystemAppearanceChanged(object? sender, EventArgs args)
    {
        _appearanceService.System = _systemAppearance!.Current;
        if (!_preferencesPreviewing) { RefreshAppearance(_preferences); }
    }

    private void ShowDesignerOutput()
    {
        RefreshOutput();
        RevealPane("output");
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
