using Avalonia.Input.Platform;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private bool HasElementSelection() => _session.SelectedIds.Any(_session.Realization.Model.Nodes.ContainsKey);

    private async Task RenameSelection()
    {
        if (_session.SelectedIds.Length != 1) { return; }
        Guid id = _session.SelectedIds[0];
        string? name = id == _session.Document.Window.Id ? _session.Document.Window.Name :
            _session.Realization.Model.Get(id).Element.Name;
        if (await Prompt("Rename selection", "Name", name ?? "") is { } next && next.Trim() != name)
        {
            Apply(new DesignEdit.Rename(id, string.IsNullOrWhiteSpace(next) ? null : next.Trim()));
        }
    }

    private void SelectParent()
    {
        if (_session.SelectedIds.LastOrDefault() is var id && _session.Realization.Model.Nodes.TryGetValue(id, out var node))
        {
            _session.TrySelect([node.ParentId]);
        }
    }

    private void SelectSiblings()
    {
        var model = _session.Realization.Model;
        if (_session.SelectedIds.LastOrDefault() is var id && model.Nodes.TryGetValue(id, out var node) &&
            node.Edge is { } edge && model.Nodes.TryGetValue(node.ParentId, out var parent))
        {
            _session.TrySelect([.. parent.Element.Children.Where(child => child.SlotId == edge.SlotId &&
                !_session.Realization.Blocked(child.Element.Id)).Select(child => child.Element.Id)]);
        }
        else if (_session.Document.Window.Content is { } root)
        {
            _session.TrySelect(root.Children.IsEmpty ? [root.Id] : [.. root.Children.Select(child => child.Element.Id).Where(id => !_session.Realization.Blocked(id))]);
        }
    }

    private void CycleForm(int step)
    {
        if (_forms.ItemCount < 2) { return; }
        _forms.SelectedIndex = (_forms.SelectedIndex + step + _forms.ItemCount) % _forms.ItemCount;
    }

    private void ZoomArtboard(double factor) => _surface.CenterView(Math.Clamp(_surface.View.Zoom * factor, .125, 8));

    private Task CopyGeneratedSource()
    {
        RefreshSource();
        return Clipboard?.SetTextAsync(_code.Text ?? "") ?? Task.CompletedTask;
    }
}
