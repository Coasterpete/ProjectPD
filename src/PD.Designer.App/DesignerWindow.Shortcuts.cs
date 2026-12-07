using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace PD.Designer.App;

using Key = Avalonia.Input.Key;
using KeyModifiers = Avalonia.Input.KeyModifiers;

internal sealed class ShortcutCaptureBox : TextBox
{
    protected override Type StyleKeyOverride => typeof(TextBox);

    internal ShortcutCaptureBox()
    {
        IsReadOnly = true;
        PlaceholderText = "Focus here and press a shortcut";
        Avalonia.Automation.AutomationProperties.SetName(this, "Capture shortcut");
    }

    internal Func<ShortcutScope?>? Scope { get; set; }
    internal DesignerShortcut? Captured { get; private set; }
    internal event Action? Changed;

    internal bool ReadKey(KeyEventArgs e)
    {
        if (e.Key == Key.Tab) { return false; }
        if (Scope?.Invoke() is not { } scope) { return true; }
        var next = DesignerShortcut.Capture(scope, e);
        if (next.IsValid)
        {
            Captured = next;
            Text = next.Gesture.ToString();
            Changed?.Invoke();
        }
        else if (e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
        {
            ClearCapture();
        }
        return true;
    }

    internal void ClearCapture()
    {
        Captured = null;
        Text = "";
        Changed?.Invoke();
    }
}

internal sealed partial class DesignerWindow
{
    private static readonly FilePickerFileType KeymapFiles = new("PD Designer keymaps") { Patterns = ["*.json"] };

    private async Task ShowShortcutPreferences(Window? owner = null)
    {
        var dialog = Dialog("Designer Preferences — Keyboard shortcuts", out var panel);
        dialog.Width = 740;
        var search = new TextBox { PlaceholderText = "Search by name, category, command ID or shortcut" };
        var commands = new ListBox { Height = 200 };
        var details = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var assigned = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var scope = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var capture = new ShortcutCaptureBox { Scope = () => (scope.SelectedItem as ScopeChoice)?.Value };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var reset = new Button { Content = "Restore command defaults" };
        var assign = DialogCommand(dialog, "preferences.keymap.assign", "Assign shortcut", () => ChangeAssignment(false));
        var move = DialogCommand(dialog, "preferences.keymap.reassign", "Reassign from other command", () => ChangeAssignment(true));
        var remove = DialogCommand(dialog, "preferences.keymap.remove", "Remove selected shortcut", () => Attempt(() =>
        {
            if (SelectedCommand() is { } command && assigned.SelectedItem is BindingChoice choice) { _keymap.Remove(command.Id, choice.Value); }
        }));
        DialogCommand(dialog, "preferences.keymap.commandDefaults", "Restore command defaults", ResetCommand, reset);
        async void ResetCommand()
        {
            if (SelectedCommand() is not { } command) { return; }
            var conflicts = _keymap.RestoreConflicts(command.Id).Select(id => _commands[id].Label).ToArray();
            if (conflicts.Length != 0 && !await ConfirmIn(dialog, "Restore command defaults",
                $"Restoring defaults will remove conflicting shortcuts from {string.Join(", ", conflicts)}.", "Restore and remove conflicts")) { return; }
            Attempt(() => _keymap.Restore(command.Id, conflicts.Length != 0));
        }
        var rows = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { remove, reset } };
        var captureButtons = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { assign, move } };
        var tools = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        tools.Children.Add(DialogCommand(dialog, "preferences.keymap.allDefaults", "Restore all defaults", async () =>
        {
            if (await ConfirmIn(dialog, "Restore all defaults", "Replace all custom shortcuts with the Designer defaults?", "Restore all"))
            {
                Attempt(_keymap.RestoreAll);
            }
        }));
        tools.Children.Add(DialogCommand(dialog, "preferences.keymap.import", "Import…", async () =>
        {
            try
            {
                var files = await dialog.StorageProvider.OpenFilePickerAsync(new() { Title = "Import Designer keymap", FileTypeFilter = [KeymapFiles] });
                if (files.FirstOrDefault()?.TryGetLocalPath() is { } path &&
                    await ConfirmIn(dialog, "Import keymap", "Replace the current Designer keymap with the imported keymap?", "Import"))
                {
                    Attempt(() => _keymap.Import(path));
                }
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error)) { feedback.Text = error.Message; }
        }));
        tools.Children.Add(DialogCommand(dialog, "preferences.keymap.export", "Export…", async () =>
        {
            try
            {
                var file = await dialog.StorageProvider.SaveFilePickerAsync(new() { Title = "Export Designer keymap",
                    FileTypeChoices = [KeymapFiles], SuggestedFileName = "PD Designer keymap", DefaultExtension = "json", ShowOverwritePrompt = true });
                if (file?.TryGetLocalPath() is { } path) { _keymap.Export(path); feedback.Text = "Keymap exported."; }
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error)) { feedback.Text = error.Message; }
        }));
        tools.Children.Add(DialogCommand(dialog, "dialog.cancel", "Close", dialog.Close));

        panel.Children.Add(search);
        panel.Children.Add(commands);
        panel.Children.Add(details);
        panel.Children.Add(assigned);
        panel.Children.Add(rows);
        panel.Children.Add(scope);
        panel.Children.Add(capture);
        panel.Children.Add(captureButtons);
        panel.Children.Add(feedback);
        panel.Children.Add(tools);
        Avalonia.Automation.AutomationProperties.SetName(assigned, "Assigned shortcuts");
        Avalonia.Automation.AutomationProperties.SetName(scope, "Shortcut scope");
        Avalonia.Automation.AutomationProperties.SetName(commands, "Designer commands");
        search.TextChanged += (_, _) => Filter(SelectedCommand()?.Id);
        commands.SelectionChanged += (_, _) => ShowSelection();
        assigned.SelectionChanged += (_, _) => remove.IsEnabled = assigned.SelectedItem is not null;
        scope.SelectionChanged += (_, _) => capture.ClearCapture();
        capture.Changed += UpdateConflict;
        Filter();
        dialog.Opened += (_, _) => search.Focus();
        await dialog.ShowDialog(owner ?? this);

        ShellCommand? SelectedCommand() => (commands.SelectedItem as CommandChoice)?.Value;
        void Filter(string? current = null)
        {
            string query = search.Text?.Trim() ?? "";
            var choices = _commands.Values.OrderBy(command => command.Category).ThenBy(command => command.Label)
                .Select(command => new CommandChoice(command, $"{command.Category}  ›  {command.Label}"))
                .Where(choice => Contains(choice.Caption, query) || Contains(choice.Value.Id, query) ||
                    _keymap.Bindings(choice.Value.Id).Any(binding => Contains(ShortcutDescription(binding), query)) ||
                    _keymap.Bindings(choice.Value.Id).Count == 0 && Contains("unassigned", query)).ToArray();
            commands.ItemsSource = choices;
            commands.SelectedItem = choices.FirstOrDefault(choice => choice.Value.Id == current) ?? choices.FirstOrDefault();
            ShowSelection();
        }
        void ShowSelection()
        {
            var selected = SelectedCommand();
            details.Text = selected?.Id ?? "No matching commands";
            var bindings = selected is null ? [] : _keymap.Bindings(selected.Id).Select(binding => new BindingChoice(binding)).ToArray();
            assigned.ItemsSource = bindings;
            assigned.PlaceholderText = selected is null ? "" : "Unassigned";
            assigned.SelectedIndex = bindings.Length == 0 ? -1 : 0;
            var scopes = selected is null ? [] : _keymap.Scopes(selected.Id).Select(value => new ScopeChoice(value)).ToArray();
            scope.ItemsSource = scopes;
            scope.SelectedItem = scopes.FirstOrDefault(choice => choice.Value == bindings.FirstOrDefault()?.Value.Scope) ?? scopes.FirstOrDefault();
            reset.IsEnabled = selected is not null && _keymap.Customized(selected.Id);
            capture.IsEnabled = scopes.Length != 0;
            capture.ClearCapture();
        }
        void UpdateConflict()
        {
            string? ownerId = SelectedCommand() is { } selected && capture.Captured is { } binding ? _keymap.Conflict(selected.Id, binding) : null;
            assign.IsEnabled = capture.Captured.HasValue && ownerId is null;
            move.IsVisible = ownerId is not null;
            feedback.Text = ownerId is null ? "" : $"Assigned to {_commands[ownerId].Label} in {ScopeName(capture.Captured!.Value.Scope)}.";
        }
        void ChangeAssignment(bool reassign) => Attempt(() =>
        {
            if (SelectedCommand() is { } selected && capture.Captured is { } binding &&
                (_keymap.Conflict(selected.Id, binding) is not null) == reassign)
            {
                _keymap.Assign(selected.Id, binding, reassign);
            }
        });
        void Attempt(Action action)
        {
            try
            {
                string? current = SelectedCommand()?.Id;
                action();
                RefreshCommandDisplay();
                Filter(current);
                feedback.Text = "Keymap applied.";
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error)) { feedback.Text = error.Message; }
        }
    }

    private async void OpenCommandPalette(Window owner, Control? context = null)
    {
        var current = context ?? owner.FocusManager?.GetFocusedElement() as Control ?? owner;
        var available = _commands.Values.Where(command => command.Id != "view.palette")
            .Select(command => (Command: command, Local: FindLocal(current, owner, command.Id)))
            .Where(item => (owner == this || item.Local is not null) && CanInvoke(item.Command, item.Local)).ToArray();
        var dialog = Dialog("Command palette", out var panel);
        var search = new TextBox { PlaceholderText = "Find a command" };
        var list = new ListBox { Height = 270 };
        void Filter()
        {
            string query = search.Text?.Trim() ?? "";
            list.ItemsSource = available.Where(item => Contains(item.Command.Label, query) || Contains(item.Command.Id, query) ||
                Contains(item.Command.Category, query)).OrderBy(item => item.Command.Label)
                .Select(item => new CommandChoice(item.Command, item.Command.Label)).ToArray();
            list.SelectedIndex = 0;
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        panel.Children.Add(search);
        panel.Children.Add(list);
        panel.Children.Add(DialogButtons(dialog, "Run", () => dialog.Close(list.SelectedItem)));
        dialog.Opened += (_, _) => search.Focus();
        if (await dialog.ShowDialog<CommandChoice?>(owner) is { } chosen)
        {
            Invoke(chosen.Value.Id, available.First(item => item.Command == chosen.Value).Local);
        }
    }

    private static bool Contains(string text, string query) => text.Contains(query, StringComparison.OrdinalIgnoreCase);

    private sealed record CommandChoice(ShellCommand Value, string Caption) { public override string ToString() => Caption; }
    private sealed record BindingChoice(DesignerShortcut Value) { public override string ToString() => ShortcutDescription(Value); }
    private sealed record ScopeChoice(ShortcutScope Value) { public override string ToString() => ScopeName(Value); }
}
