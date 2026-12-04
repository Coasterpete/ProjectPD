using PD.Controls;
using PD.Core;
using PD.Input;
using PD.Layout;
using PD.Platform;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private LayoutElement KeyboardPage(DesignerKeymap draft, TextBlock status)
    {
        var panel = new StackPanel { Spacing = 5 };
        var search = new TextBox { Height = 31, AccessibleName = "Search command names and bindings" };
        var commands = new ListBox { Height = 166, AccessibleName = "Commands and shortcuts" };
        var bindings = new ListBox { Height = 77, AccessibleName = "Shortcuts for the selected command" };
        var contexts = Enum.GetValues<DesignerCommandContext>();
        var context = new ComboBox { Height = 31, AccessibleName = "Shortcut context",
            Items = [.. contexts.Select(value => new SelectionItem(value.ToString()))], SelectedIndex = 0 };
        var physical = new CheckBox { AccessibleName = "Physical key", Content = Label("Use physical key position") };
        var record = new TextBox { IsReadOnly = true, Height = 31, AccessibleName = "Press a keyboard shortcut",
            Text = "Focus here, then press a shortcut" };
        RegisteredCommand[] shown = [];
        foreach (var control in new LayoutElement[] { search, commands, bindings, context, physical, record }) { panel.AddChild(control); }
        panel.AddChild(Commands(("Remove binding", Remove), ("Default command", () => Edit(null)),
            ("Default all", () => { draft.ResetAll(); Filter(); }), ("Import keymap", Import), ("Export keymap", Export)));
        string[] inactive = [.. _keymap.Inactive];
        if (inactive.Length > 0) { panel.AddChild(Label("Inactive: " + string.Join(", ", inactive))); }
        search.TextChanged += (_, _) => Filter();
        commands.SelectionChanged += (_, _) => RefreshBindings();
        record.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            var text = DesignerBinding.Format(physical.IsChecked ? args.Input.PhysicalKey : args.Input.LogicalKey, args.Input.Modifiers);
            if (args.Input.IsRepeat || args.Input.LogicalKey is Key.Tab or Key.Escape or >= Key.Shift and <= Key.ScrollLock) { return; }
            if ((args.Input.Modifiers & (KeyModifiers.Alt | KeyModifiers.Meta)) != 0) { status.Text = "Alt and Meta gestures are reserved."; return; }
            if (Selected() is not { } item || context.SelectedIndex < 0) { return; }
            args.Handled = true;
            var binding = new DesignerBinding(text, contexts[context.SelectedIndex],
                physical.IsChecked ? ShortcutKeyKind.Physical : ShortcutKeyKind.Logical);
            Edit([.. draft.Bindings(item.Id), binding]);
        }, RoutingPhase.Tunnel);
        Filter();
        return panel;

        RegisteredCommand? Selected() => (uint)commands.SelectedIndex < (uint)shown.Length ? shown[commands.SelectedIndex] : null;
        void Filter()
        {
            string? chosen = Selected()?.Id;
            string query = search.Text.Trim();
            shown = [.. _commandRegistry.Values.Where(item =>
                ($"{item.Label} {item.Category} {item.Id} {string.Join(" ", draft.Bindings(item.Id).Select(binding => binding.Gesture))}")
                .Contains(query, StringComparison.OrdinalIgnoreCase)).OrderBy(item => item.Category).ThenBy(item => item.Label)];
            commands.Items = [.. shown.Select(item =>
            {
                string source = draft.IsOverridden(item.Id) ? "User" : "Default";
                string gestures = string.Join(", ", draft.Bindings(item.Id).Select(binding => binding.Gesture));
                return new SelectionItem($"{item.Category} · {item.Label} · {source}   {gestures}");
            })];
            int index = Array.FindIndex(shown, item => item.Id == chosen);
            commands.SelectedIndex = index >= 0 ? index : shown.Length == 0 ? -1 : 0;
            RefreshBindings();
        }
        void RefreshBindings()
        {
            var selected = Selected();
            var entries = selected is null ? [] : draft.Bindings(selected.Id);
            bindings.Items = [.. entries.Select(binding => new SelectionItem($"{binding.Gesture} · {binding.Context} · {binding.Kind}"))];
            bindings.SelectedIndex = entries.Length == 0 ? -1 : 0;
            var preferred = entries.FirstOrDefault().Context;
            context.SelectedIndex = Array.IndexOf(contexts, preferred);
        }
        void Edit(DesignerBinding[]? next)
        {
            if (Selected() is not { } item) { return; }
            Try(() => { draft.Replace(item.Id, next); Filter(); });
        }
        void Remove()
        {
            if (Selected() is not { } item || bindings.SelectedIndex < 0) { return; }
            Edit([.. draft.Bindings(item.Id).Where((_, index) => index != bindings.SelectedIndex)]);
        }
        void Import() => Try(() =>
        {
            if (_dialogWindow is not { } dialog || _dialogs is null || _keymap.Store is not { } store) { return; }
            string? path = _dialogs.ShowOpenFile(dialog, new("Import keymap", null, Filters: [new("Designer keymap", "*.json")]));
            if (path is not null) { draft.Import(store.ReadImport(path)); Filter(); }
        });
        void Export() => Try(() =>
        {
            if (_dialogWindow is not { } dialog || _dialogs is null || _keymap.Store is not { } store) { return; }
            string? path = _dialogs.ShowSaveFile(dialog, new("Export keymap", null, "keybindings", "json", [new("Designer keymap", "*.json")]));
            if (path is not null) { store.Export(path); status.Text = "Exported committed keymap."; }
        });
        void Try(Action task)
        {
            try { status.Text = ""; task(); }
            catch (Exception error) when (SettingsStore.IsReadFailure(error) || IsFileFailure(error)) { status.Text = error.Message; }
        }
    }
}
