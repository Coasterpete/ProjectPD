using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PD.Designer;
using System.Text.Json.Nodes;

namespace PD.Designer.App;

internal enum DesignerDensity { Compact, Standard, Comfortable }

internal sealed record DesignerInteractionPreferences(double Scale, double FontSize, DesignerDensity Density,
    double ToolbarSize, double ResizeRadius, double PlotRadius, double SplitterWidth)
{
    internal static readonly DesignerInteractionPreferences Defaults = new(1, 14, DesignerDensity.Standard, 32, 9, 12, 10);
    internal static readonly SettingDefinition<double> ScaleSetting = Number("scale", "Interface scale", Defaults.Scale, .75, 2);
    internal static readonly SettingDefinition<double> FontSetting = Number("fontSize", "Interface font size", Defaults.FontSize, 10, 26);
    internal static readonly SettingDefinition<double> ToolbarSetting = Number("toolbarSize", "Toolbar button size", Defaults.ToolbarSize, 22, 60);
    internal static readonly SettingDefinition<double> ResizeSetting = Number("resizeRadius", "Resize-handle selection radius", Defaults.ResizeRadius, 4, 24);
    internal static readonly SettingDefinition<double> PlotSetting = Number("plotRadius", "Graph, timeline and vector selection radius", Defaults.PlotRadius, 4, 28);
    internal static readonly SettingDefinition<double> SplitterSetting = Number("splitterWidth", "Panel splitter hit width", Defaults.SplitterWidth, 4, 24);
    internal static readonly SettingDefinition<DesignerDensity> DensitySetting =
        new("density", "Interface", "Control density", "", Defaults.Density, value => Enum.IsDefined(value));

    internal static DesignerInteractionPreferences Load(SettingsStore store) => new(store.Get(ScaleSetting),
        store.Get(FontSetting), store.Get(DensitySetting), store.Get(ToolbarSetting), store.Get(ResizeSetting),
        store.Get(PlotSetting), store.Get(SplitterSetting));

    internal void Save(SettingsStore store)
    {
        if (store.ReadOnly) { throw new IOException("Designer preferences are read-only for this session."); }
        store.Set(ScaleSetting, Scale);
        store.Set(FontSetting, FontSize);
        store.Set(DensitySetting, Density);
        store.Set(ToolbarSetting, ToolbarSize);
        store.Set(ResizeSetting, ResizeRadius);
        store.Set(PlotSetting, PlotRadius);
        store.Set(SplitterSetting, SplitterWidth);
        store.Save();
        if (store.ReadOnly) { throw new IOException("Designer preferences are read-only for this session."); }
    }

    private static SettingDefinition<double> Number(string id, string label, double value, double min, double max) =>
        new(id, "Interface", label, $"Enter {min:G} to {max:G} for {label.ToLowerInvariant()}.",
            value, candidate => candidate >= min && candidate <= max, SettingApplyMode.Live);
}

internal sealed partial class DesignerWindow
{
    private sealed record Pane(TabControl Host, TabItem Tab, Control? Focus, string Panel);
    private readonly Dictionary<string, Pane> _panes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TabControl> _paneHosts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GridSplitter> _splitters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, GridLength> _hiddenPanelSizes = new(StringComparer.Ordinal);
    private readonly List<Control> _shellFontRoots = [];
    private readonly List<(Window Window, LayoutTransformControl Layout, Style Style)> _shellDialogs = [];
    private Grid _work = null!;
    private DesignerInteractionPreferences _interaction = DesignerInteractionPreferences.Defaults;
    private readonly Dictionary<Control, Style> _interactionStyles = [];
    private readonly LayoutTransformControl _artboardScale = new();
    private bool _restoringWorkspace;

    private TabControl PaneTabs(string panel, params (string Id, string Label, Control Content, Control? Focus)[] tabs)
    {
        var host = new TabControl();
        _paneHosts.Add(panel, host);
        foreach (var (id, label, content, focus) in tabs)
        {
            var tab = new TabItem { Header = label, Content = content };
            tab.ContextMenu = new ContextMenu
            {
                ItemsSource = new[] { "left", "right", "bottom" }.Select(target =>
                    Command("workspace.move." + target, () => MovePane(id, target))).ToArray()
            };
            host.Items.Add(tab);
            _panes.Add(id, new(host, tab, focus, panel));
        }
        _shellFontRoots.Add(host);
        host.AddHandler(TabControl.PointerReleasedEvent, (_, e) =>
        {
            if (e.Source is Control selected && (selected is TabItem || selected.FindAncestorOfType<TabItem>() is not null)) { SaveWorkspace(); }
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        return host;
    }

    private GridSplitter PanelSplitter(string panel, GridResizeDirection direction)
    {
        bool vertical = direction == GridResizeDirection.Columns;
        var splitter = Split(direction);
        splitter.Background = Brushes.Transparent;
        splitter.Template = new FuncControlTemplate<GridSplitter>((_, _) => new Border
        {
            Background = Brushes.Transparent,
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(100, 127, 127, 127)), IsHitTestVisible = false,
                Width = vertical ? 1 : double.NaN, Height = vertical ? double.NaN : 1,
                HorizontalAlignment = vertical ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
                VerticalAlignment = vertical ? VerticalAlignment.Stretch : VerticalAlignment.Center
            }
        });
        _splitters.Add(panel, splitter);
        splitter.DragCompleted += (_, _) => SaveWorkspace();
        return splitter;
    }

    private void ShowPane(string id)
    {
        var pane = _panes[id];
        if (_hiddenPanelSizes.ContainsKey(pane.Panel)) { TogglePanel(pane.Panel); }
        pane.Host.SelectedItem = pane.Tab;
        SaveWorkspace();
        Dispatcher.UIThread.Post(() =>
        {
            if (pane.Focus?.Focus() != true) { pane.Tab.Focus(); }
        }, DispatcherPriority.Loaded);
    }

    private void TogglePanel(string id)
    {
        var host = _paneHosts[id];
        int column = id == "left" ? 0 : 4;
        if (_hiddenPanelSizes.Remove(id, out var original))
        {
            if (id == "bottom") { _work.RowDefinitions[2].Height = original; }
            else { _work.ColumnDefinitions[column].Width = original; }
            host.IsVisible = true;
            if (host.SelectedItem is TabItem tab && ReferenceEquals(tab.Content, _code)) { EnsureSource(); }
        }
        else
        {
            _hiddenPanelSizes.Add(id, id == "bottom" ? _work.RowDefinitions[2].Height : _work.ColumnDefinitions[column].Width);
            if (id == "bottom") { _work.RowDefinitions[2].Height = new(0); }
            else { _work.ColumnDefinitions[column].Width = new(0); }
            host.IsVisible = false;
            _surface?.Focus();
        }
        ApplySplitterWidths();
        SaveWorkspace();
    }

    private void MovePane(string id, string target)
    {
        var pane = _panes[id];
        if (pane.Panel == target) { return; }
        pane.Host.Items.Remove(pane.Tab);
        var destination = _paneHosts[target];
        destination.Items.Add(pane.Tab);
        _panes[id] = pane with { Host = destination, Panel = target };
        if (!_restoringWorkspace) { ShowPane(id); }
    }

    private void RestoreWorkspace()
    {
        if (!_settings.TryGet("workspaceLayout", out var setting) || setting is not JsonObject layout) { return; }
        _restoringWorkspace = true;
        try
        {
            if (layout["panes"] is JsonObject panes)
            {
                foreach (var (id, item) in panes)
                {
                    if (_panes.ContainsKey(id) && item is JsonValue value && value.TryGetValue<string>(out var target) && _paneHosts.ContainsKey(target))
                    {
                        MovePane(id, target);
                    }
                }
            }
            foreach (var (id, host) in _paneHosts)
            {
                if (layout[id] is not JsonObject panel) { continue; }
                if (panel["size"] is JsonValue size && size.TryGetValue<double>(out double pixels) && pixels is >= 50 and <= 1000)
                {
                    if (id == "bottom") { _work.RowDefinitions[2].Height = new(pixels); }
                    else { _work.ColumnDefinitions[id == "left" ? 0 : 4].Width = new(pixels); }
                }
                if (panel["active"] is JsonValue active && active.TryGetValue<string>(out var paneId) &&
                    _panes.TryGetValue(paneId, out var pane) && pane.Panel == id) { host.SelectedItem = pane.Tab; }
                if (panel["hidden"] is JsonValue hidden && hidden.TryGetValue<bool>(out bool isHidden) && isHidden) { TogglePanel(id); }
            }
        }
        finally { _restoringWorkspace = false; }
    }

    private void SaveWorkspace()
    {
        if (_restoringWorkspace || _work is null || _splitters.Count != 3) { return; }
        var panes = new JsonObject();
        var layout = new JsonObject { ["panes"] = panes };
        foreach (var (id, pane) in _panes) { panes[id] = pane.Panel; }
        foreach (var (id, host) in _paneHosts)
        {
            bool hidden = _hiddenPanelSizes.TryGetValue(id, out var hiddenSize);
            double pixels = hidden ? hiddenSize.Value : id == "bottom" ? _work.RowDefinitions[2].ActualHeight :
                _work.ColumnDefinitions[id == "left" ? 0 : 4].ActualWidth;
            string? active = _panes.FirstOrDefault(entry => ReferenceEquals(entry.Value.Tab, host.SelectedItem)).Key;
            layout[id] = new JsonObject { ["hidden"] = hidden, ["active"] = active, ["size"] = double.IsFinite(pixels) ? pixels : 0 };
        }
        SavePreference("workspaceLayout", layout);
    }

    private void ApplySplitterWidths()
    {
        foreach (var (panel, splitter) in _splitters)
        {
            bool visible = !_hiddenPanelSizes.ContainsKey(panel);
            splitter.IsVisible = visible;
            var width = new GridLength(visible ? _interaction.SplitterWidth : 0);
            if (panel == "bottom") { _work.RowDefinitions[1].Height = width; }
            else { _work.ColumnDefinitions[panel == "left" ? 1 : 3].Width = width; }
        }
    }

    private void ApplyInteractionPreferences()
    {
        _interface.LayoutTransform = new ScaleTransform(_interaction.Scale, _interaction.Scale);
        _artboardScale.LayoutTransform = new ScaleTransform(1 / _interaction.Scale, 1 / _interaction.Scale);
        foreach (Control root in _shellFontRoots)
        {
            if (!_interactionStyles.TryGetValue(root, out var style))
            {
                _interactionStyles.Add(root, style = InstallInteractionStyles(root));
            }
            UpdateInteractionResources(style);
            TextElement.SetFontSize(root, _interaction.FontSize);
        }
        foreach (var (_, layout, style) in _shellDialogs)
        {
            layout.LayoutTransform = new ScaleTransform(_interaction.Scale, _interaction.Scale);
            TextElement.SetFontSize(layout, _interaction.FontSize);
            UpdateInteractionResources(style);
        }
        ApplySplitterWidths();
        if (_surface is not null) { _surface.ResizeHandleHitRadius = _interaction.ResizeRadius; }
    }

    private static Style InstallInteractionStyles(Control host)
    {
        var root = new Style();
        row<Button>();
        row<CheckBox>();
        row<ComboBox>();
        row<TabItem>();
        row<MenuItem>();
        row<TreeViewItem>();
        row<TextBox>();
        var toolbar = new Style(x => x.OfType<Button>().Class("designer-toolbar"));
        toolbar.Setters.Add(new Setter(MinHeightProperty, new DynamicResourceExtension("DesignerToolbarSize")));
        toolbar.Setters.Add(new Setter(MinWidthProperty, new DynamicResourceExtension("DesignerToolbarSize")));
        root.Children.Add(toolbar);
        var toolbox = new Style(x => x.OfType<Border>().Class("toolbox-row"));
        toolbox.Setters.Add(new Setter(MinHeightProperty, new DynamicResourceExtension("DesignerRowHeight")));
        toolbox.Setters.Add(new Setter(Border.PaddingProperty, new DynamicResourceExtension("DesignerPadding")));
        root.Children.Add(toolbox);
        host.Styles.Add(root);
        return root;

        void row<T>() where T : TemplatedControl
        {
            var style = new Style(x => x.OfType<T>());
            style.Setters.Add(new Setter(MinHeightProperty, new DynamicResourceExtension("DesignerRowHeight")));
            style.Setters.Add(new Setter(TemplatedControl.PaddingProperty, new DynamicResourceExtension("DesignerPadding")));
            root.Children.Add(style);
        }
    }

    private void UpdateInteractionResources(Style style)
    {
        var (height, padding) = _interaction.Density switch
        {
            DesignerDensity.Compact => (24d, new Avalonia.Thickness(7, 3)),
            DesignerDensity.Comfortable => (36d, new Avalonia.Thickness(12, 7)),
            _ => (29d, new Avalonia.Thickness(9, 4))
        };
        style.Resources["DesignerRowHeight"] = height;
        style.Resources["DesignerPadding"] = padding;
        style.Resources["DesignerToolbarSize"] = _interaction.ToolbarSize;
    }

    private async Task ShowInterfacePreferences()
    {
        var dialog = Dialog("Designer Preferences", out var panel);
        dialog.Width = 540;
        var fields = new[] { DesignerInteractionPreferences.ScaleSetting, DesignerInteractionPreferences.FontSetting,
            DesignerInteractionPreferences.ToolbarSetting, DesignerInteractionPreferences.ResizeSetting,
            DesignerInteractionPreferences.PlotSetting, DesignerInteractionPreferences.SplitterSetting };
        var editors = new TextBox[fields.Length];
        for (int i = 0; i < fields.Length; i++)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,100") };
            Add(row, new TextBlock { Text = fields[i].Label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, 0, 0);
            editors[i] = new TextBox { PlaceholderText = fields[i].Label };
            Avalonia.Automation.AutomationProperties.SetName(editors[i], fields[i].Label);
            Add(row, editors[i], 1, 0);
            panel.Children.Add(row);
        }
        var density = new ComboBox { ItemsSource = Enum.GetValues<DesignerDensity>() };
        panel.Children.Add(new TextBlock { Text = "Control density" });
        Avalonia.Automation.AutomationProperties.SetName(density, "Control density");
        panel.Children.Add(density);
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(feedback);
        var controls = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        controls.Children.Add(DialogCommand(dialog, "preferences.interface.defaults", "Restore defaults",
            () => Read(DesignerInteractionPreferences.Defaults)));
        controls.Children.Add(DialogCommand(dialog, "preferences.interface.apply", "Apply", ApplyPreferences));
        controls.Children.Add(DialogCommand(dialog, "preferences.interface.shortcuts", "Keyboard shortcuts…",
            async () => await ShowShortcutPreferences(dialog)));
        controls.Children.Add(DialogCommand(dialog, "dialog.cancel", "Close", dialog.Close));
        panel.Children.Add(controls);
        Read(_interaction);
        await dialog.ShowDialog(this);

        void Read(DesignerInteractionPreferences preferences)
        {
            double[] values = [preferences.Scale, preferences.FontSize, preferences.ToolbarSize, preferences.ResizeRadius,
                preferences.PlotRadius, preferences.SplitterWidth];
            for (int i = 0; i < values.Length; i++) { editors[i].Text = values[i].ToString("G", System.Globalization.CultureInfo.CurrentCulture); }
            density.SelectedItem = preferences.Density;
        }

        void ApplyPreferences()
        {
            var values = new double[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                if (!double.TryParse(editors[i].Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out values[i]) || !fields[i].IsValid(values[i]))
                {
                    feedback.Text = fields[i].Description;
                    editors[i].Focus();
                    return;
                }
            }
            var next = new DesignerInteractionPreferences(values[0], values[1], (DesignerDensity)density.SelectedItem!,
                values[2], values[3], values[4], values[5]);
            try
            {
                next.Save(_settings);
                _interaction = next;
                ApplyInteractionPreferences();
                feedback.Text = "Preferences applied.";
            }
            catch (Exception error) when (Recoverable(error)) { feedback.Text = error.Message; }
        }
    }
}
