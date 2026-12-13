using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private readonly TextBox _treeSearch = new() { PlaceholderText = "Find name, type or layer" };
    private readonly WrapPanel _crumbs = new() { ItemSpacing = 3, LineSpacing = 3 };
    private readonly HashSet<Guid> _collapsedBranches = [];

    private Control HierarchyPanel()
    {
        var panel = new DockPanel { Margin = new Avalonia.Thickness(5) };
        DockPanel.SetDock(_treeSearch, Dock.Top);
        DockPanel.SetDock(_crumbs, Dock.Top);
        panel.Children.Add(_treeSearch);
        panel.Children.Add(_crumbs);
        panel.Children.Add(_hierarchy);
        _treeSearch.TextChanged += (_, _) =>
        {
            if (_session == null) { return; }
            _refreshing = true;
            try { RebuildHierarchy(); SelectTree(); }
            finally { _refreshing = false; }
        };
        Guid? moving = null;
        Point start = default;
        _hierarchy.AddHandler(PointerPressedEvent, (_, e) =>
        {
            moving = null;
            if (!Designing || !e.GetCurrentPoint(_hierarchy).Properties.IsLeftButtonPressed ||
                e.Source is not Visual source || source.GetSelfAndVisualAncestors().OfType<TreeViewItem>().FirstOrDefault()?.Tag is not Guid id ||
                !_session.Realization.Model.Nodes.ContainsKey(id) || _session.Realization.Blocked(id)) { return; }
            if (e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control))
            {
                var selected = _session.SelectedIds;
                _session.TrySelect(selected.Contains(id) ? selected.Remove(id) :
                    [.. selected.Where(x => x != _session.Document.Window.Id), id]);
                e.Handled = true;
                return;
            }
            moving = id;
            start = e.GetPosition(_hierarchy);
        }, RoutingStrategies.Tunnel);
        _hierarchy.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            var source = moving;
            moving = null;
            Point end = e.GetPosition(_hierarchy);
            if (source is not Guid id || !Designing || double.Hypot(end.X - start.X, end.Y - start.Y) < 5 ||
                _hierarchy.GetVisualAt(end)?.GetSelfAndVisualAncestors().OfType<TreeViewItem>().FirstOrDefault()?.Tag is not Guid target ||
                id == target || !_session.Realization.Model.Nodes.TryGetValue(id, out var node)) { return; }
            var sites = PlacementChoices(node.Element.TypeId, id).Select(t => t.Edit).OfType<DesignEdit.MoveTo>()
                .Where(m => m.Site.ParentId == target).ToArray();
            if (sites.Length == 1) { Apply(PositionMove(sites[0])); }
            else if (sites.Length > 1) { _session.TrySelect([id]); ChooseSite(null); }
            else { Report("Drop onto a compatible unlocked container with a free slot."); }
            e.Handled = true;
        }, RoutingStrategies.Tunnel, true);
        return panel;
    }

    internal DesignEdit PositionMove(DesignEdit.MoveTo move)
    {
        var design = _session.Realization;
        var source = design.Model.Get(move.Id);
        if (source.ParentId == move.Site.ParentId || design.Visuals.GetValueOrDefault(move.Site.ParentId) is not Canvas canvas)
        { return move; }
        design.EnsureLayout();
        var visual = design.Visuals[move.Id];
        if (visual.GetVisualParent() is not Visual parent ||
            !design.TryConvertPoint(parent, canvas, new(visual.Bounds.X - visual.Margin.Left, visual.Bounds.Y - visual.Margin.Top), out var position))
        { return move; }
        return new DesignEdit.Batch("Move into canvas", [move,
            new DesignEdit.SetProperty(move.Id, BuiltInDesignControls.Left, new DesignLiteral<double>(position.X)),
            new DesignEdit.SetProperty(move.Id, BuiltInDesignControls.Top, new DesignLiteral<double>(position.Y))]);
    }

    private void RebuildHierarchy()
    {
        var window = _session.Document.Window;
        _hierarchy.ItemsSource = new[] { Node(window.Id, window.Name, window.Content) };
    }

    private TreeViewItem NodeForElement(DesignElement element, string? slot = null)
    {
        string query = _treeSearch.Text?.Trim() ?? "";
        var children = element.Children.Select(c => NodeForElement(c.Element, c.SlotId)).ToArray();
        var type = _registry.Get(element.TypeId).DisplayName;
        string title = (slot is null or "children" or "content" ? "" : DesignPlacement.SlotName(slot) + " · ") + (element.Name ?? type);
        bool Has(string key) => element.Metadata.GetValueOrDefault(key) == "true";
        string? layer = element.Metadata.GetValueOrDefault("studio.layer");
        if (layer != null) { title = layer + " · " + title; }
        if (Has("studio.lock")) { title += " [locked]"; }
        if (Has("studio.hide")) { title += " [hidden]"; }
        var row = new TreeViewItem
        {
            Tag = element.Id, Header = title, IsExpanded = query.Length > 0 || !_collapsedBranches.Contains(element.Id),
            IsVisible = (title + " " + type + " " + element.TypeId).Contains(query, StringComparison.OrdinalIgnoreCase) || children.Any(c => c.IsVisible),
            ItemsSource = children
        };
        row.PropertyChanged += (_, e) =>
        {
            if (e.Property != TreeViewItem.IsExpandedProperty || query.Length != 0) { return; }
            if (row.IsExpanded) { _collapsedBranches.Remove(element.Id); } else { _collapsedBranches.Add(element.Id); }
        };
        void Toggle(string key) => Apply(new DesignEdit.SetMetadata(element.Id, key, Has(key) ? null : "true"));
        row.ContextRequested += (_, e) =>
        {
            if (e.Handled || !Designing) { return; }
            e.Handled = true;
            bool selectable = _session.TrySelect([element.Id]);
            var menu = new ContextMenu { ItemsSource = (MenuItem[])
        [
            LocalMenu(Has("studio.lock") ? "Unlock selection" : "Lock selection", () => Toggle("studio.lock")),
            LocalMenu(Has("studio.hide") ? "Show in Design" : "Hide in Design", () => Toggle("studio.hide")),
            LocalMenu("Name layer or group…", () => Run(async () =>
            {
                if (await Prompt("Editor organization", "Layer name (empty clears)", layer ?? "") is string value)
                { Apply(new DesignEdit.SetMetadata(element.Id, "studio.layer", string.IsNullOrWhiteSpace(value) ? null : value.Trim())); }
            })),
            LocalMenu("Select layer", () => _session.TrySelect([.. _session.Realization.Model.Nodes.Values.Where(n =>
                layer != null && n.Element.Metadata.GetValueOrDefault("studio.layer") == layer && !_session.Realization.Blocked(n.Element.Id)).Select(n => n.Element.Id)])),
            LocalMenu("Move to parent or slot…", () => { if (_session.TrySelect([element.Id])) { ChooseSite(null); } }),
            .. new[] { "edit.cut", "edit.copy", "edit.paste", "edit.duplicate", "edit.delete", "edit.rename", "edit.selectParent" }.Where(_ => selectable)
                .Select(id => Command(id, preferredScope: ShortcutScope.Hierarchy))
            ] };
            menu.Open(row);
        };
        return row;
    }

    private void Breadcrumbs()
    {
        if (_session.SelectedIds.IsEmpty) { _crumbs.Children.Clear(); return; }
        Guid id = _session.SelectedIds[0];
        var path = new Stack<(Guid, string)>();
        while (_session.Realization.Model.Nodes.TryGetValue(id, out var node))
        {
            path.Push((id, node.Element.Name ?? _registry.Get(node.Element.TypeId).DisplayName));
            id = node.ParentId;
        }
        path.Push((id, _session.Document.Window.Name));
        if (_crumbs.Children.Count == path.Count && path.Zip(_crumbs.Children).All(pair =>
            pair.Second is Button b && Equals(b.Tag, pair.First.Item1) && Equals(b.Content, pair.First.Item2))) { return; }
        _crumbs.Children.Clear();
        foreach (var (key, label) in path)
        {
            var crumb = ActionButton(label, () => { if (Designing) { _session.TrySelect([key]); } });
            crumb.Tag = key;
            _crumbs.Children.Add(crumb);
        }
    }
}
