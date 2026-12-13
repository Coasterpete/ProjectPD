using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using System.Text.Json.Nodes;
using PD.Controls;
using PD.Geometry;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    internal async Task Preferences(string initial, GridSpace? workspace = null, Action<GridPreferences>? preview = null)
    {
        var dialog = Dialog("Designer Preferences", out var root);
        dialog.Width = 1020;
        var search = new TextBox { PlaceholderText = "Search preferences" };
        var navigation = new ListBox();
        var sidebar = new StackPanel { Spacing = 8, Children = { search, navigation } };
        var page = new StackPanel { Spacing = 8 };
        var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("210,*"), ColumnSpacing = 18 };
        Add(layout, sidebar, 0, 0);
        Add(layout, page, 1, 0);
        root.Children.Add(layout);
        var topics = new Dictionary<string, string>
        {
            ["General"] = "startup welcome workspace layout docking reset",
            ["Interface"] = "scale size font toolbar density handle selection radius splitter",
            ["Appearance"] = "theme dark light color palette low contrast " + string.Join(" ", StudioColors.Select(c => c.Label)),
            ["Keyboard shortcuts"] = "keymap commands bindings import export"
        };
        foreach (var space in Enum.GetValues<GridSpace>())
        {
            topics[GridTitle(space)] = "grid snap spacing opacity pattern color direction origin shared subdivisions attraction" +
                (space is GridSpace.Graph or GridSpace.Timeline ? " labels ticks precision unit axes" : "") +
                (space == GridSpace.Timeline ? " frames" : "");
        }
        Action? restore = null;
        string? current = null;
        navigation.SelectionChanged += (_, _) =>
        {
            if (navigation.SelectedItem is not string title || title == current) { return; }
            restore?.Invoke();
            restore = null;
            _localCommands.Remove(dialog);
            current = title;
            dialog.Title = "Designer Preferences — " + title;
            page.Children.Clear();
            page.Children.Add(Heading(title));
            switch (title)
            {
                case "General":
                    var welcome = new CheckBox { Content = "Show Welcome at startup", IsChecked = ShowWelcome };
                    page.Children.Add(welcome);
                    page.Children.Add(ActionButton("Apply", () =>
                    {
                        SavePreference("welcome", JsonValue.Create(welcome.IsChecked == true));
                        if (_welcome != null) { _welcome.IsVisible = ShowWelcome; }
                    }));
                    page.Children.Add(ActionButton("Restore defaults", () => welcome.IsChecked = true));
                    page.Children.Add(ActionButton("Restore default panel layout", ResetLayout));
                    break;
                case "Appearance":
                    restore = AppearancePage(dialog, page);
                    break;
                case "Interface":
                    InterfacePage(dialog, page, () => { search.Text = ""; Filter("Keyboard shortcuts"); });
                    break;
                case "Keyboard shortcuts": ShortcutPage(dialog, page); break;
                default:
                    var space = Enum.GetValues<GridSpace>().Single(s => GridTitle(s) == title);
                    restore = GridPage(dialog, page, space, workspace == space ? preview : null);
                    break;
            }
        };
        void Filter(string? select)
        {
            string query = search.Text?.Trim() ?? "";
            var matches = topics.Where(t => (t.Key + " " + t.Value).Contains(query, StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Key).ToArray();
            navigation.ItemsSource = matches;
            navigation.SelectedItem = matches.Contains(select) ? select : matches.FirstOrDefault();
            page.IsVisible = matches.Length > 0;
        }
        search.TextChanged += (_, _) => Filter(current);
        Filter(initial);
        try { await dialog.ShowDialog(this); }
        finally { restore?.Invoke(); if (workspace is { } active) { preview?.Invoke(GridValue(active)); } }
    }

    private Action AppearancePage(Window dialog, StackPanel page)
    {
        var original = _customAppearance;
        bool dark = _dark;
        bool saved = false, loading = true, changedPreset = false;
        var preset = new ComboBox { ItemsSource = new[] { "Dark", "Light", ShellTheme.MutedDark }, SelectedItem =
            Preset == "High contrast" ? "Dark" : Preset, MinWidth = 190 };
        Avalonia.Automation.AutomationProperties.SetName(preset, "Studio theme");
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var apply = new Button { Content = "Apply" };
        var actions = new WrapPanel { ItemSpacing = 8, Children = { preset, apply } };
        var colors = new Dictionary<string, TextBox>();
        var resetKeys = new HashSet<string>();
        var fields = new StackPanel { Spacing = 5 };
        var layout = new Grid { ColumnDefinitions = new("1.25*,*"), ColumnSpacing = 16 };
        var examples = new StackPanel { Spacing = 6 };
        var graph = new GraphEditor { Height = 120, Viewport = new(new(-2, 8), new(-1, 1)) };
        var timeline = new TimelineEditor { Height = 120, Viewport = new(new(-1, 4), new(-1, 1)) };
        var function = new FunctionPreview { Height = 85 };
        function.SetFunction(FunctionDefinition.Default(FunctionKind.Linear).Create());
        var surfaces = new Grid { ColumnDefinitions = new("*,*"), ColumnSpacing = 8, RowDefinitions = new("Auto,40") };
        var vector = new Border();
        var artboard = new Border();
        Add(surfaces, new TextBlock { Text = "Artboard", Classes = { "secondary" } }, 0, 0);
        Add(surfaces, new TextBlock { Text = "Vector Editor", Classes = { "secondary" } }, 1, 0);
        Add(surfaces, artboard, 0, 1);
        Add(surfaces, vector, 1, 1);
        var code = new TextBox { IsReadOnly = true, FontFamily = _code.FontFamily, Text = "// Generated C#" };
        examples.Children.Add(new TextBlock { Text = "Graph Editor", Classes = { "secondary" } });
        examples.Children.Add(graph);
        examples.Children.Add(new TextBlock { Text = "Timeline Editor", Classes = { "secondary" } });
        examples.Children.Add(timeline);
        examples.Children.Add(new TextBlock { Text = "Function Library", Classes = { "secondary" } });
        examples.Children.Add(function);
        examples.Children.Add(surfaces);
        examples.Children.Add(code);
        Add(layout, new ScrollViewer { Content = fields, Height = 505, AllowAutoHide = false,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }, 0, 0);
        Add(layout, examples, 1, 0);
        page.Children.Add(actions);
        page.Children.Add(new TextBlock { Text = "Choosing a preset replaces the colors below. Reset restores one color to its preset value.",
            TextWrapping = TextWrapping.Wrap, Classes = { "secondary" } });
        page.Children.Add(feedback);
        page.Children.Add(layout);

        string? examplePreset = null;
        var repaint = new List<Action>();
        foreach (var color in StudioColors)
        {
            string key = color.Key;
            var row = new Grid { ColumnDefinitions = new("*,155,Auto"), ColumnSpacing = 4 };
            var box = new TextBox { PlaceholderText = "Theme default", Tag = key,
                Text = original?.Get(key, []) is PD.Rendering.SolidBrush solid ? ShellTheme.ColorText(solid.Color) : "" };
            Avalonia.Automation.AutomationProperties.SetName(box, color.Label);
            colors.Add(key, box);
            var reset = ActionButton("Reset", () =>
            {
                resetKeys.Add(key);
                if (string.IsNullOrEmpty(box.Text)) { Preview(); }
                else { box.Text = ""; }
            });
            Avalonia.Automation.AutomationProperties.SetName(reset, "Reset " + color.Label);
            Add(row, new TextBlock { Text = color.Label, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap }, 0, 0);
            Add(row, ColorField(box, fallback: () => _palette[key], live: true, repaint: repaint), 1, 0);
            Add(row, reset, 2, 0);
            fields.Children.Add(row);
            box.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) { Preview(); } };
        }
        void SelectPreset()
        {
            loading = true;
            changedPreset = true;
            foreach (var (key, box) in colors)
            {
                resetKeys.Add(key);
                box.Text = "";
            }
            loading = false;
            Preview();
        }
        void ShowExamples()
        {
            foreach (var paint in repaint) { paint(); }
            StylePlot(graph);
            StylePlot(timeline);
            // Keep ticks visible in the palette even when disabled in a working editor.
            if (examplePreset != Preset)
            {
                ApplyPlotGrid(graph, GridPreferences.Setting(GridSpace.Graph).Default);
                ApplyPlotGrid(timeline, GridPreferences.Setting(GridSpace.Timeline).Default);
                examplePreset = Preset;
            }
            artboard.Background = _palette["Artboard"];
            vector.Background = _palette["VectorBackground"];
            code.Background = _palette["CodeBackground"];
        }
        void Preview()
        {
            if (loading || saved) { return; }
            try
            {
                string selected = (string)preset.SelectedItem!;
                var draft = changedPreset && (original != null || selected == ShellTheme.MutedDark)
                    ? (original ?? new ShellTheme("Studio colors", "Dark")).WithPreset(selected)
                    : original?.Duplicate(original.Name);
                foreach (var color in StudioColors)
                {
                    string key = color.Key;
                    var text = colors[key].Text;
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        if (draft != null && (resetKeys.Contains(key) || original?.Get(key, []) is PD.Rendering.SolidBrush))
                        { draft.Set(key, null); }
                        continue;
                    }
                    if (!TryColor(text, out var value)) { throw new FormatException($"Use #RRGGBB or #RRGGBBAA for {color.Label}."); }
                    draft ??= new ShellTheme("Studio colors", selected);
                    draft.Set(key, new PD.Rendering.SolidBrush(value));
                }
                _dark = selected != "Light";
                _customAppearance = draft;
                ApplyAppearance();
                ShowExamples();
                feedback.Text = "";
                apply.IsEnabled = true;
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error))
            {
                feedback.Text = error.Message;
                apply.IsEnabled = false;
            }
        }
        preset.SelectionChanged += (_, _) => SelectPreset();
        apply.Click += (_, _) =>
        {
            if (!apply.IsEnabled) { return; }
            _settings.TryGet("themePath", out var priorPath);
            _settings.TryGet("dark", out var priorDark);
            try
            {
                if (_settings.ReadOnly) { throw new IOException("Designer settings are read-only."); }
                string? path = _customAppearance is null ? null : ShellTheme.Install(_themeDirectory, ".pdtheme", _customAppearance.Bytes());
                _settings.Put("themePath", JsonValue.Create(path));
                _settings.Put("dark", JsonValue.Create(_dark));
                _settings.Save();
                if (_settings.ReadOnly) { throw new IOException("Designer settings are read-only."); }
                saved = true;
                dialog.Close();
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error))
            {
                _settings.Put("themePath", priorPath);
                _settings.Put("dark", priorDark);
                feedback.Text = error.Message;
            }
        };
        actions.Children.Add(DialogCommand(dialog, "dialog.cancel", "Cancel", dialog.Close));
        actions.Children.Add(ActionButton("Restore defaults", () =>
        {
            if (preset.SelectedIndex == 0) { SelectPreset(); }
            else { preset.SelectedIndex = 0; }
        }));
        ShowExamples();
        loading = false;
        return () =>
        {
            if (saved) { return; }
            saved = true;
            _dark = dark;
            _customAppearance = original;
            ApplyAppearance();
        };
    }

    private void ResetLayout()
    {
        _restoringWorkspace = true;
        try
        {
            foreach (var id in _hiddenPanelSizes.Keys.ToArray()) { TogglePanel(id); }
            foreach (var id in _panes.Keys.ToArray())
            {
                MovePane(id, id is "toolbox" or "hierarchy" or "structure" ? "left" : id is "source" or "output" ? "bottom" : "right");
            }
            foreach (var id in new[] { "toolbox", "inspector", "output" }) { _panes[id].Host.SelectedItem = _panes[id].Tab; }
            _work.ColumnDefinitions[0].Width = new(225);
            _work.ColumnDefinitions[4].Width = new(340);
            _work.RowDefinitions[2].Height = new(185);
        }
        finally { _restoringWorkspace = false; }
        UpdateLayout();
        SaveWorkspace();
    }

    private static Control ColorField(TextBox box, bool alpha = true, Func<IBrush>? fallback = null,
        bool live = false, List<Action>? repaint = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var swatch = new Border { Width = 18, Height = 18, CornerRadius = new(3) };
        var button = new Button { Content = swatch, Padding = new Avalonia.Thickness(5) };
        string? name = Avalonia.Automation.AutomationProperties.GetName(box);
        Avalonia.Automation.AutomationProperties.SetName(button, string.IsNullOrEmpty(name) ? "Choose color" : "Choose color for " + name);
        Add(grid, box, 0, 0);
        Add(grid, button, 1, 0);
        void Paint() => swatch.Background = TryColor(box.Text ?? "", out var c)
            ? new SolidColorBrush(AvaloniaRealization.ToColor(c)) : fallback?.Invoke() ?? Brushes.Transparent;
        repaint?.Add(Paint);
        Paint();
        box.TextChanged += (_, _) => Paint();
        string? original = null;
        bool accepted = false;
        var flyout = new Flyout();
        button.Flyout = flyout;
        flyout.Closed += (_, _) =>
        {
            if (live && !accepted) { box.Text = original; }
            flyout.Content = null;
        };
        flyout.Opening += (_, _) =>
        {
            original = box.Text;
            accepted = false;
            if (!TryColor(original ?? "", out var c))
            {
                c = fallback?.Invoke() is ISolidColorBrush brush ? new(brush.Color.R, brush.Color.G, brush.Color.B, brush.Color.A)
                    : new(98, 154, 229);
            }
            byte[] channels = [c.Red, c.Green, c.Blue, c.Alpha];
            var panel = new StackPanel { Width = 240, Spacing = 6 };
            var sample = new Border { Height = 30, Background = new SolidColorBrush(AvaloniaRealization.ToColor(c)) };
            panel.Children.Add(sample);
            flyout.Content = panel;
            for (int i = 0; i < (alpha ? 4 : 3); i++)
            {
                int index = i;
                var slider = new Slider { Minimum = 0, Maximum = 255, Value = channels[i], TickFrequency = 1, IsSnapToTickEnabled = true };
                var name = new[] { "Red", "Green", "Blue", "Alpha" }[i];
                Avalonia.Automation.AutomationProperties.SetName(slider, name);
                var label = new TextBlock { Text = $"{name}   {channels[i]}" };
                panel.Children.Add(label);
                panel.Children.Add(slider);
                slider.ValueChanged += (_, _) =>
                {
                    channels[index] = (byte)slider.Value;
                    if (live) { box.Text = "#" + Convert.ToHexString(channels); }
                    label.Text = $"{name}   {channels[index]}";
                    sample.Background = new SolidColorBrush(Color.FromArgb(channels[3], channels[0], channels[1], channels[2]));
                };
            }
            panel.Children.Add(ActionButton("Use color", () =>
            {
                box.Text = "#" + Convert.ToHexString(channels.AsSpan(0, alpha ? 4 : 3));
                accepted = true;
                flyout.Hide();
                box.Focus();
            }));
        };
        return grid;
    }
}
