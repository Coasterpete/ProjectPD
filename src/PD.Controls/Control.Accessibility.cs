using System.Collections.Immutable;
using System.Globalization;
using PD.Core;
using PD.Geometry;
using PD.Themes;

namespace PD.Controls;

public abstract partial class Control
{
    SemanticControl IAccessibleVisual.ReadAccessibility()
    {
        var semantic = GetAccessibility();
        string? name = semantic.Name ?? this switch
        {
            TextBlock text => text.Text,
            ContentControl { Content: TextBlock label } => label.Text,
            _ => null
        };
        var state = new SemanticControl(Role(semantic.Role), name, Focusable: semantic.IsFocusable,
            Enabled: (semantic.States & (StyleStates.Disabled | StyleStates.CommandUnavailable)) == 0);
        return this switch
        {
            ToggleButton toggle => state with { Patterns = SemanticPatterns.Toggle, Checked = toggle.IsChecked },
            ButtonBase => state with { Patterns = SemanticPatterns.Invoke },
            TextBox editor => state with { Patterns = SemanticPatterns.Text, Text = editor.Text, ReadOnly = editor.IsReadOnly },
            RangeControl range => state with
            {
                Patterns = SemanticPatterns.Range, ReadOnly = range.IsReadOnly || this is ProgressBar,
                Range = new(range.Value, range.Minimum, range.Maximum, range.Step, range.LargeStep)
            },
            ItemsControl items => state with { Patterns = SemanticPatterns.Selection, Items = ListItems(items) },
            TreeView => state with { Patterns = SemanticPatterns.Selection, Items = Items() },
            TabControl tabs => state with
            {
                Patterns = SemanticPatterns.Selection, Items = Items(), RequiresSelection = !tabs.Items.IsEmpty
            },
            _ => state
        };
    }

    bool IAccessibleVisual.PerformAccessibilityAction(SemanticAction action, string? item, object? value)
    {
        if (!IsEffectivelyEnabled || Visibility != Visibility.Visible || Tree is null) { return false; }
        if (action == SemanticAction.Focus && item is null) { return TryFocus(); }
        switch (this)
        {
            case ToggleButton toggle when action == SemanticAction.Toggle && toggle.CanActivate():
                toggle.RequestActivation();
                return true;
            case ButtonBase button when action == SemanticAction.Invoke && button.CanActivate():
                button.RequestActivation();
                return true;
            case RangeControl range when action == SemanticAction.SetNumber && range.CanAdjust && this is not ProgressBar &&
                value is double number && double.IsFinite(number) && number >= range.Minimum && number <= range.Maximum:
                range.Value = number;
                return true;
            case TextBox text when action == SemanticAction.SetText && !text.IsReadOnly && value is string replacement:
                return text.ReplaceFromAccessibility(replacement);
            case ItemsControl items when IsSelectionAction(action) && int.TryParse(item, NumberStyles.None,
                CultureInfo.InvariantCulture, out int index) && (uint)index < (uint)items.Items.Length:
                if (action == SemanticAction.RemoveSelection && items.SelectedIndex != index) { return true; }
                items.SelectedIndex = action == SemanticAction.RemoveSelection ? -1 : index;
                if (items is ListBox list && items.SelectedIndex >= 0) { list.ScrollIntoView(index); }
                return action != SemanticAction.Focus || items.TryFocus();
            case TreeView tree when IsSelectionAction(action) && item is not null:
                if (action == SemanticAction.RemoveSelection)
                {
                    if (tree.SelectedId == item) { tree.SelectedId = null; }
                }
                else { tree.SelectedId = item; }
                return action != SemanticAction.Focus || tree.TryFocus();
            case TabControl tabs when IsSelectionAction(action) && item is not null && tabs.Items.Any(tab => tab.Id == item):
                if (action == SemanticAction.RemoveSelection) { return tabs.SelectedId != item; }
                tabs.SelectedId = item;
                return action != SemanticAction.Focus || tabs.FocusHeader(item);
            default: return false;
        }
    }

    private ImmutableArray<SemanticItem> Items() => [.. GetAccessibilityItems().Select(item => new SemanticItem(
        item.Id, item.ParentId, Role(item.Accessibility.Role), item.Accessibility.Name, item.Bounds,
        (item.Accessibility.States & StyleStates.Selected) != 0))];

    private static ImmutableArray<SemanticItem> ListItems(ItemsControl items) =>
        [.. items.Items.Select((item, index) => new SemanticItem(index.ToString(CultureInfo.InvariantCulture), null,
            SemanticRole.ListItem, item.AccessibleName ?? item.Text,
            items is ListBox list ? list.AccessibilityItemBounds(index) : null, items.SelectedIndex == index))];

    private static bool IsSelectionAction(SemanticAction action) =>
        action is SemanticAction.Select or SemanticAction.AddSelection or SemanticAction.RemoveSelection or SemanticAction.Focus;

    private static SemanticRole Role(AccessibleRole role) => role switch
    {
        AccessibleRole.Text => SemanticRole.Text,
        AccessibleRole.Button or AccessibleRole.ToggleButton => SemanticRole.Button,
        AccessibleRole.CheckBox => SemanticRole.Check,
        AccessibleRole.RadioButton => SemanticRole.Radio,
        AccessibleRole.TextBox => SemanticRole.Edit,
        AccessibleRole.SpinButton => SemanticRole.Spinner,
        AccessibleRole.Slider => SemanticRole.Slider,
        AccessibleRole.ProgressBar => SemanticRole.Progress,
        AccessibleRole.ScrollBar => SemanticRole.ScrollBar,
        AccessibleRole.ListBox => SemanticRole.List,
        AccessibleRole.ComboBox => SemanticRole.Combo,
        AccessibleRole.Tree => SemanticRole.Tree,
        AccessibleRole.TreeItem => SemanticRole.TreeItem,
        AccessibleRole.TabList => SemanticRole.Tabs,
        AccessibleRole.TabItem => SemanticRole.TabItem,
        AccessibleRole.Menu => SemanticRole.Menu,
        AccessibleRole.MenuBar => SemanticRole.MenuBar,
        AccessibleRole.MenuItem => SemanticRole.MenuItem,
        AccessibleRole.ToolBar => SemanticRole.ToolBar,
        AccessibleRole.StatusBar => SemanticRole.StatusBar,
        AccessibleRole.Image => SemanticRole.Image,
        AccessibleRole.Separator => SemanticRole.Separator,
        AccessibleRole.TitleBar => SemanticRole.TitleBar,
        AccessibleRole.PropertyGrid => SemanticRole.Grid,
        _ => SemanticRole.Group
    };
}
