using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using System.Globalization;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private readonly Button _zoomButton = new(), _gridButton = new(), _snapButton = new();
    private readonly TextBlock _scaleLabel = new() { Margin = new Avalonia.Thickness(14, 0, 0, 0) };
    private readonly WrapPanel _dimensions = new() { ItemSpacing = 4 };
    private readonly TextBox _width = new() { Width = 74 }, _height = new() { Width = 74 };
    private WindowSize? _displaySize;
    private Guid _displayForm;
    private Control? _welcome;
    private bool ShowWelcome => !_settings.TryGet("welcome", out var v) || v?.ToString() != "false";

    private void UpdateScaleLabel() => _scaleLabel.Text = $"Interface {_interaction.Scale:P0}    Windows {96 * RenderScaling:0.#} DPI";
    private void UpdateZoom() => _zoomButton.Content = $"Zoom {_surface.View.Zoom * 100:0.##}%";
    private static Border Divider() => new() { Width = 1, Height = 22, Background = Brushes.Gray, Opacity = .55, Margin = new Avalonia.Thickness(3, 0) };

    private Control WindowDimensions()
    {
        foreach (var box in new[] { _width, _height })
        {
            string name = box == _width ? "Window W" : "H";
            _dimensions.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            _dimensions.Children.Add(box);
            Avalonia.Automation.AutomationProperties.SetName(box, box == _width ? "Window width" : "Window height");
            ToolTip.SetTip(box, "Authored client size in device-independent pixels. Enter to apply, Escape to revert.");
            box.LostFocus += (_, _) => Commit();
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Enter) { Commit(); e.Handled = true; }
                if (e.Key == Avalonia.Input.Key.Escape) { ReadDimensions(true); e.Handled = true; }
            };
        }
        return _dimensions;

        void Commit()
        {
            if (_refreshing || !Designing || !_dimensions.IsEnabled || _session.Document.Id != _displayForm) { return; }
            if (!TryNumber(_width.Text, out var w) || !TryNumber(_height.Text, out var h) || w <= 0 || h <= 0)
            {
                Report("Enter positive window dimensions or press Escape to restore the saved size.");
                return;
            }
            var size = new WindowSize(w, h);
            if (_session.Document.Window.ClientSize != size) { Apply(new DesignEdit.SetWindowSize(size)); }
        }
    }

    private void ReadDimensions(bool force = false)
    {
        var size = _session.Document.Window.ClientSize;
        if (!force && _displayForm == _session.Document.Id && size == _displaySize) { return; }
        _displayForm = _session.Document.Id;
        _displaySize = size;
        _width.Text = size.Width.ToString("R", CultureInfo.InvariantCulture);
        _height.Text = size.Height.ToString("R", CultureInfo.InvariantCulture);
    }

    private static Control ToolboxIcon(string type, string category)
    {
        string path = type switch
        {
            "pd.graph-editor" => "M1 1V15H16 M3 11L7 5L10 8L15 2",
            "pd.timeline-editor" => "M1 8H15 M3 5L6 8L3 11L0 8Z M12 5L15 8L12 11L9 8Z",
            "pd.vector-view" => "M1 14C3 1 12 15 15 2 M1 14L4 2H7 M12 14H15V11",
            "pd.button" => "M1 4H15V12H1Z M5 8H11",
            "pd.check-box" => "M2 2H14V14H2Z M4 8L7 11L12 5",
            "pd.text-box" or "pd.text-block" => "M2 5V2H14V5 M8 2V14 M5 14H11",
            "pd.menu-bar" or "pd.menu-item" or "pd.context-menu" => "M1 3H15 M1 8H15 M1 13H15",
            _ when category == "Layout" => "M1 1H15V15H1Z M1 6H15 M6 6V15",
            _ when category == "Input" => "M2 1L14 9L9 10L7 15Z",
            _ => "M1 2H15V14H1Z M1 12L6 7L9 10L12 6L15 9"
        };
        return new Avalonia.Controls.Shapes.Path
        {
            Data = StreamGeometry.Parse(path), StrokeThickness = 1.45, Stroke = new SolidColorBrush(Color.Parse("#548FD5")),
            Width = 16, Height = 16, Margin = new Avalonia.Thickness(5, 0), VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static MenuItem LocalMenu(string label, Action action)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => action();
        return item;
    }

    internal IEnumerable<(string Label, DesignEdit Edit)> PlacementChoices(string type, Guid? moving)
    {
        var design = _session.Realization;
        var descriptor = _registry.Get(type);
        var probe = moving is Guid id ? design.Model.Get(id).Element : BuiltInDesignControls.Empty(type);
        if (_session.Document.Window.Content is null && DesignPlacement.Accepts(DesignValues.WindowSlot, null, descriptor, probe))
        {
            yield return ("Window · Content", new DesignEdit.Place(type, new(_session.Document.Window.Id,
                DesignValues.WindowSlot.Id, 0), BuiltInDesignControls.EmptyValues));
        }
        foreach (var node in design.Model.Nodes.Values.OrderByDescending(n => _session.SelectedIds.Contains(n.Element.Id)))
        {
            var parent = node.Element;
            if (design.Blocked(parent.Id) || parent.Id == moving || DesignPlacement.IsDescendant(design.Model, parent.Id, moving)) { continue; }
            var owner = design.Visuals.GetValueOrDefault(parent.Id);
            var control = _registry.Get(parent.TypeId);
            foreach (var slot in control.Slots)
            {
                int count = parent.Children.Count(c => c.SlotId == slot.Id && c.Element.Id != moving);
                if (count >= slot.Capacity || !DesignPlacement.Accepts(slot, owner, descriptor, probe)) { continue; }
                var site = new DesignChildSite(parent.Id, slot.Id, count);
                var values = slot.Layout == DesignLayoutKind.Canvas
                    ? BuiltInDesignControls.Values((BuiltInDesignControls.Left, new DesignLiteral<double>(16 + count % 10 * 16)),
                        (BuiltInDesignControls.Top, new DesignLiteral<double>(16 + count % 10 * 16)))
                    : BuiltInDesignControls.EmptyValues;
                DesignEdit edit = moving is Guid source ? new DesignEdit.MoveTo(source, site)
                    : new DesignEdit.Place(type, site, values.SetItems(DesignPlacement.StarterProperties(descriptor, slot, owner, values)));
                yield return ($"{parent.Name ?? control.DisplayName} · {DesignPlacement.SlotName(slot.Id)} · {parent.Id.ToString("N")[..6]}", edit);
            }
        }
    }

    private void ChooseSite(string? type) => Run(async () =>
    {
        if (!Designing) { return; }
        Guid? moving = null;
        if (type is null)
        {
            if (_session.SelectedIds.Length != 1 || !_session.Realization.Model.Nodes.TryGetValue(_session.SelectedIds[0], out var node))
            { Report("Select one child in Hierarchy to move it."); return; }
            type = node.Element.TypeId;
            moving = node.Element.Id;
        }
        var targets = PlacementChoices(type, moving).ToArray();
        var descriptor = _registry.Get(type);
        if (targets.Length == 0)
        {
            Report(DesignPlacement.PlacementHint(descriptor) ?? "Add a Canvas or StackPanel with free space first. A child cannot contain its own parent.");
            return;
        }
        var dialog = Dialog((moving.HasValue ? "Move " : "Insert ") + descriptor.DisplayName, out var panel);
        var list = new ListBox { ItemsSource = targets.Select(t => t.Label).ToArray(), SelectedIndex = 0, Height = 290 };
        panel.Children.Add(Heading("Compatible parents and available slots"));
        panel.Children.Add(list);
        panel.Children.Add(DialogButtons(dialog, moving.HasValue ? "Move" : "Insert", () =>
        {
            if (list.SelectedIndex >= 0 && Apply(targets[list.SelectedIndex].Edit is DesignEdit.MoveTo m ? PositionMove(m) : targets[list.SelectedIndex].Edit)) { dialog.Close(); }
        }));
        await dialog.ShowDialog(this);
    });
}
