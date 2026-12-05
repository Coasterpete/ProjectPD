using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Designer.App;

// Visual brush editing shared by the Inspector, the graph and timeline editors, the vector editor, and brush resources.
// Picker, gradient-stop, geometry, and opacity drags preview live through a DesignerSession edit gesture and record
// one Undo entry when the gesture completes. Linked properties show whether an edit changes the shared resource or
// only that property.
internal sealed partial class DesignerWorkspace
{
    /// <summary>
    /// Where a brush editor reads and writes its value. <paramref name="Edit"/> receives the authored value to store,
    /// or null to clear it. A null result means the target is unavailable.
    /// </summary>
    private sealed record BrushBinding(
        string Title,
        Func<string> Context,
        Func<DesignValue?> Authored,
        Func<DrawingBrush?> Effective,
        Func<DesignValue?, DesignEdit?> Edit,
        Type? LiteralType = null,
        bool AllowNone = false,
        bool AllowLegacy = false,
        string ResetText = "Reset to default",
        DrawingBrush? ResetBrush = null,
        Guid? Resource = null,
        Func<bool>? Available = null,
        Func<double>? Opacity = null,
        Func<double, DesignEdit?>? EditOpacity = null,
        Action? Applied = null);

    private readonly DockPanel _brushPage = new() { Visibility = Visibility.Collapsed, Padding = new(0, 2, 0, 0) };
    private BrushPanel? _brushPanel;
    private (ImmutableArray<Guid> Selection, string RowId)? _brushTarget;

    private (Guid? Id, string? Legacy) BrushLink(DesignValue? authored) => authored switch
    {
        DesignResourceIdReference reference when _session.Document.ResourceLibrary.ContainsKey(reference.Id) => (reference.Id, null),
        DesignResourceReference legacy when _session.Document.Resources.ContainsKey(legacy.Key) => (null, legacy.Key),
        _ => default
    };

    private string BrushSummary(BrushBinding binding)
    {
        if (binding.Available?.Invoke() == false) { return "Nothing selected"; }
        var authored = binding.Authored();
        var (id, legacy) = BrushLink(authored);
        if (id is Guid shared) { return _session.Document.ResourceLibrary[shared].Name + " · shared brush"; }
        if (legacy is { } key) { return key + " · shared brush"; }
        string text = DescribeBrush(binding.Effective());
        return authored is null && binding.Resource is null ? "Default · " + text : text;
    }

    private static string DescribeBrush(DrawingBrush? brush) => brush switch
    {
        null => "None",
        SolidBrush solid => $"#{solid.Color.Red:X2}{solid.Color.Green:X2}{solid.Color.Blue:X2}{solid.Color.Alpha:X2}",
        LinearGradientBrush linear => $"Linear gradient · {linear.Stops.Count} stops",
        RadialGradientBrush radial => $"Radial gradient · {radial.Stops.Count} stops",
        _ => "Brush"
    };

    /// <summary>A compact swatch and summary. Activating it runs <paramref name="open"/>.</summary>
    private Button BrushChip(BrushBinding binding, Action open, string? summary = null)
    {
        var row = new DockPanel();
        var swatch = new BrushSwatch { Brush = binding.Available?.Invoke() == false ? null : binding.Effective(), Width = 34, Height = 18,
            Margin = new(0, 0, 7, 0), VerticalAlignment = LayoutAlignment.Center };
        Dock(row, DockSide.Left, swatch);
        row.AddChild(new TextBlock { Text = summary ?? BrushSummary(binding), VerticalAlignment = LayoutAlignment.Center });
        var chip = new Button { Content = row, MinHeight = 28, Command = new DesignerCommand(open), AccessibleName = "Edit brush " + binding.Title };
        ToolTipService.SetText(chip, "Edit the color, gradient, opacity, or shared brush.");
        return chip;
    }

    // Inspector rows for DrawingBrush properties open the brush page, which stays in place while the property grid refreshes.

    private LayoutElement BrushRowEditor(PropertyEditorContext context)
    {
        if (_propertySource is not { Selection.IsEmpty: false } source) { return Label(DescribeBrush(context.Row.Value.EffectiveValue as DrawingBrush)); }
        string rowId = context.Row.Descriptor.Id;
        var selection = source.Selection;
        var binding = InspectorBrushBinding(selection, rowId, context.Row.Descriptor.Name, context.Row.Descriptor.ValueType);
        string? summary = source.Describe(rowId) == "Mixed" ? "Mixed values" : null;
        return BrushChip(binding, () => _dispatcher.Post(() =>
        {
            if (!_disposed && Designing && ReferenceEquals(_propertySource, source)) { OpenBrushPage(binding, selection, rowId); }
        }), summary);
    }

    private BrushBinding InspectorBrushBinding(ImmutableArray<Guid> selection, string rowId, string name, Type type)
    {
        Guid primary = selection[^1];
        return new(name,
            () => selection.Length == 1 ? $"{ElementLabel(primary)} · {name}" : $"{selection.Length} selected controls · {name}",
            () => AuthoredProperty(primary, rowId),
            () => _session.Realization.Model.Contains(primary, _session.Document.Window.Id)
                ? _session.Inspect(primary).GetProperties().FirstOrDefault(row => row.Descriptor.Id == rowId)?.Value.EffectiveValue as DrawingBrush
                : null,
            value =>
            {
                var edits = selection.Select(id => rowId.StartsWith("slot/", StringComparison.Ordinal)
                    ? (DesignEdit)new DesignEdit.SetSlotProperty(id, rowId["slot/".Length..], value)
                    : new DesignEdit.SetProperty(id, rowId, value)).ToImmutableArray();
                return edits.Length == 1 ? edits[0] : new DesignEdit.Batch("Edit " + name, edits);
            },
            LiteralType: type, AllowNone: true, AllowLegacy: true);
    }

    private DesignValue? AuthoredProperty(Guid id, string rowId)
    {
        var document = _session.Document;
        if (id == document.Window.Id) { return document.Window.Properties.GetValueOrDefault(rowId); }
        if (!_session.Realization.Model.Nodes.TryGetValue(id, out var node)) { return null; }
        return rowId.StartsWith("slot/", StringComparison.Ordinal)
            ? node.Edge?.Properties.GetValueOrDefault(rowId["slot/".Length..])
            : node.Element.Properties.GetValueOrDefault(rowId);
    }

    private void OpenBrushPage(BrushBinding binding, ImmutableArray<Guid> selection, string rowId)
    {
        _brushPanel?.Release();
        _brushPanel = new BrushPanel(this, binding);
        _brushTarget = (selection, rowId);
        foreach (var child in _brushPage.Children.ToArray()) { _brushPage.RemoveChild(child); }
        var header = new DockPanel { Margin = new(0, 0, 0, 4) };
        var back = ActionButton("Back to properties", new(CloseBrushPage));
        ToolTipService.SetText(back, "Return to the property list. Brush edits are already applied.");
        Dock(header, DockSide.Left, back);
        Dock(_brushPage, DockSide.Top, header);
        _brushPage.AddChild(new ScrollViewer { Content = _brushPanel.Element, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        _brushPage.Visibility = Visibility.Visible;
        _inspector.Visibility = _events.Visibility = Visibility.Collapsed;
        _propertySearch.Visibility = _propertyView.Visibility = _propertyFilters.Visibility = _resourceStrip.Visibility = Visibility.Collapsed;
        Report($"Editing the {binding.Title} brush. Drag the pickers for a live preview. Each drag is one Undo step.");
    }

    private void CloseBrushPage()
    {
        if (_brushTarget is null) { return; }
        _brushPanel?.Release();
        _brushPanel = null;
        _brushTarget = null;
        foreach (var child in _brushPage.Children.ToArray()) { _brushPage.RemoveChild(child); }
        _brushPage.Visibility = Visibility.Collapsed;
        _events.Visibility = _showEvents ? Visibility.Visible : Visibility.Collapsed;
        _inspector.Visibility = _showEvents ? Visibility.Collapsed : Visibility.Visible;
        _propertySearch.Visibility = _propertyView.Visibility = _propertyFilters.Visibility = _inspector.Visibility;
        _inspectedVersion = -1;
        RefreshInspector(_session.SelectedIds.LastOrDefault());
    }

    private void SyncBrushPage()
    {
        if (_brushTarget is not { } target) { return; }
        if (!Designing || !target.Selection.AsSpan().SequenceEqual(_session.SelectedIds.AsSpan()) ||
            !target.Selection.All(id => _session.Realization.Model.Contains(id, _session.Document.Window.Id)))
        {
            CloseBrushPage();
            return;
        }
        _brushPanel?.Sync();
    }

    private BrushBinding ResourceBrushBinding(Guid id) => new("Shared brush",
        () => _session.Document.ResourceLibrary.GetValueOrDefault(id)?.Name ?? "",
        () => _session.Document.ResourceLibrary.GetValueOrDefault(id)?.Value,
        () => _session.Realization.Model.Resources.Values.GetValueOrDefault(id) as DrawingBrush,
        value => value is not null && _session.Document.ResourceLibrary.TryGetValue(id, out var entry)
            ? new DesignEdit.SetResourceEntry(entry with { Value = value }) : null,
        Resource: id);

    /// <summary>Applies previews as one gesture and completes them as one transaction.</summary>
    private sealed class LiveEdit(DesignerWorkspace owner, Func<string> description)
    {
        private DesignerSession.DesignEditGesture? _gesture;
        internal bool Active => _gesture is { IsActive: true };

        internal string? Preview(DesignEdit? edit)
        {
            if (edit is null || !owner.Designing) { return null; }
            if (_gesture is not { IsActive: true }) { _gesture = owner._session.BeginEditGesture(description()); }
            return _gesture.TryUpdate(edit, out string? error) ? null : error;
        }

        internal string? Commit(DesignEdit? edit)
        {
            var gesture = _gesture;
            _gesture = null;
            if (edit is null || !owner.Designing) { gesture?.Cancel(); return null; }
            string? error;
            if (gesture is { IsActive: true })
            {
                if (gesture.TryUpdate(edit, out error)) { gesture.Commit(); }
                else { gesture.Cancel(); }
                return error;
            }
            owner._session.TryApply(edit, out error);
            return error;
        }

        internal bool End()
        {
            var gesture = _gesture;
            _gesture = null;
            if (gesture is not { IsActive: true }) { return false; }
            gesture.Cancel();
            return true;
        }
    }

    /// <summary>Draws a brush over a transparency checkerboard. Gradients are shown across the swatch.</summary>
    private sealed class BrushSwatch : LayoutElement
    {
        private DrawingBrush? _brush;
        internal DrawingBrush? Brush { get => _brush; set { _brush = value; InvalidateRender(); } }

        protected override Size2D MeasureOverride(LayoutConstraint available) => new(22, 18);

        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            if (bounds.Width <= 2 || bounds.Height <= 2) { return; }
            ColorEditor.Checkerboard(context, bounds);
            if (_brush is { } brush)
            {
                context.FillRectangle(bounds, brush switch
                {
                    LinearGradientBrush linear => new LinearGradientBrush(new(bounds.X, bounds.Y), new(bounds.Right, bounds.Y), [.. linear.Stops]),
                    RadialGradientBrush radial => new RadialGradientBrush(new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2),
                        Math.Max(bounds.Width, bounds.Height) / 2, [.. radial.Stops]),
                    _ => brush
                });
            }
            else
            {
                context.DrawLine(new(new(bounds.X + 2, bounds.Bottom - 2), new(bounds.Right - 2, bounds.Y + 2)),
                    new SolidBrush(new(196, 52, 52)), new(1.5));
            }
            context.StrokeRectangle(bounds, new SolidBrush(new(112, 120, 131)), new(1));
        }
    }

    /// <summary>An inline brush row: a swatch chip that expands the full brush panel below it.</summary>
    private sealed class BrushField
    {
        private readonly DesignerWorkspace _owner;
        private readonly BrushBinding _binding;
        private readonly Border _chipHost = new();
        private readonly Border _panelHost = new() { Visibility = Visibility.Collapsed, Padding = new(6, 4, 0, 6) };
        private BrushPanel? _panel;

        internal BrushField(DesignerWorkspace owner, BrushBinding binding)
        {
            _owner = owner;
            _binding = binding;
            Element.AddChild(Label(binding.Title));
            Element.AddChild(_chipHost);
            Element.AddChild(_panelHost);
            Sync();
        }

        internal StackPanel Element { get; } = new() { Spacing = 2 };
        internal bool Expanded => _panelHost.Visibility == Visibility.Visible;

        internal void Sync()
        {
            bool available = _binding.Available?.Invoke() != false;
            if (!available && Expanded) { Collapse(); }
            if (_panel?.Previewing != true) { _chipHost.Child = _owner.BrushChip(_binding, Toggle); }
            _chipHost.IsEnabled = available;
            _panel?.Sync();
        }

        internal void Collapse()
        {
            _panel?.Release();
            _panel = null;
            _panelHost.Child = null;
            _panelHost.Visibility = Visibility.Collapsed;
        }

        private void Toggle()
        {
            if (Expanded) { Collapse(); return; }
            if (_binding.Available?.Invoke() == false) { return; }
            _panel = new BrushPanel(_owner, _binding);
            _panelHost.Child = _panel.Element;
            _panelHost.Visibility = Visibility.Visible;
        }
    }

    /// <summary>The full brush editor: mode banner, shared swatches, colors, gradient editor, opacity, and reset.</summary>
    private sealed class BrushPanel
    {
        private readonly DesignerWorkspace _owner;
        private readonly BrushBinding _binding;
        private readonly LiveEdit _live;
        private readonly TextBlock _title = new() { Wrap = TextWrap.WordOrGrapheme };
        private readonly TextBlock _mode = new() { Wrap = TextWrap.Word };
        private readonly StackPanel _modeActions = new() { Orientation = Orientation.Horizontal, Spacing = 5 };
        private readonly StackPanel _shared = new() { Spacing = 3 };
        private readonly StackPanel _colors = new() { Spacing = 3 };
        private readonly StackPanel _editing = new() { Spacing = 5 };
        private readonly BrushEditor _editor = new() { ShowPickers = true };
        private readonly Slider _opacity = new() { AccessibleName = "Brush opacity", MinHeight = 24 };
        private readonly TextBlock _opacityText = new();
        private readonly StackPanel _footer = new() { Orientation = Orientation.Horizontal, Spacing = 5 };
        private readonly TextBlock _status = new() { Wrap = TextWrap.WordOrGrapheme };
        private object? _swatchKey;
        private bool _syncing, _editShared, _sliding, _released;

        internal BrushPanel(DesignerWorkspace owner, BrushBinding binding)
        {
            _owner = owner;
            _binding = binding;
            _editShared = binding.Resource is not null;
            _live = new(owner, () => _editShared ? $"Edit shared brush {SharedName()}" : "Edit " + binding.Title);
            Styling.SetClasses(_title, ["heading"]);
            Element.AddChild(_title);
            Element.AddChild(_mode);
            Element.AddChild(_modeActions);
            Element.AddChild(_shared);
            _editing.AddChild(_colors);
            _editing.AddChild(Section("Color and gradient"));
            _editing.AddChild(_editor);
            _editing.AddChild(Section("Opacity"));
            var opacityRow = new DockPanel();
            _opacityText.MinWidth = 52;
            _opacityText.VerticalAlignment = LayoutAlignment.Center;
            Dock(opacityRow, DockSide.Right, _opacityText);
            opacityRow.AddChild(_opacity);
            _editing.AddChild(opacityRow);
            Element.AddChild(_editing);
            Element.AddChild(_footer);
            Element.AddChild(_status);
            _opacity.SetRange(0, 100);
            _opacity.Step = 1;
            _opacity.LargeStep = 10;

            _editor.PreviewChanged += brush => { if (!_syncing) { Preview(EditFor(brush)); } };
            _editor.PreviewEnded += EndPreview;
            _editor.EditCommitted += (_, args) => { if (!_syncing) { Commit(EditFor(args.NewValue)); } };
            _opacity.AddHandler(InputEvents.PointerPressed, (_, _) => _sliding = true, RoutingPhase.Tunnel, handledEventsToo: true);
            _opacity.AddHandler(InputEvents.PointerReleased, (_, _) => FinishSlide(), RoutingPhase.Bubble, handledEventsToo: true);
            _opacity.AddHandler(InputEvents.FocusLost, (_, _) => FinishSlide(), handledEventsToo: true);
            _opacity.ValueChanged += (_, args) =>
            {
                if (_syncing) { return; }
                ShowOpacity(args.NewValue / 100);
                var edit = OpacityEdit(args.NewValue / 100);
                if (_sliding) { Preview(edit); }
                else { Commit(edit); }
            };
            Sync();
        }

        internal StackPanel Element { get; } = new() { Spacing = 6 };
        internal bool Previewing => _live.Active;

        private (Guid? Id, string? Legacy) Link => _binding.Resource is Guid resource ? (resource, null) : _owner.BrushLink(_binding.Authored());
        private bool Linked => _binding.Resource is null && (Link.Id is not null || Link.Legacy is not null);
        private DesignerSession Session => _owner._session;

        private string SharedName() => Link switch
        {
            { Id: Guid id } => Session.Document.ResourceLibrary[id].Name,
            { Legacy: { } key } => key,
            _ => ""
        };

        private int SharedUses() => Link.Id is Guid id ? Session.GetResourceUses(id).Length : 0;

        private DrawingBrush? Current() => _editShared ? SharedBrush() : _binding.Effective();

        private DrawingBrush? SharedBrush() => Link switch
        {
            { Id: Guid id } => Session.Realization.Model.Resources.Values.GetValueOrDefault(id) as DrawingBrush,
            { Legacy: { } key } => ResolveLegacy(key),
            _ => null
        };

        private DrawingBrush? ResolveLegacy(string key)
        {
            try { return Session.Realization.Model.Resources.Resolve(new DesignResourceReference(key), typeof(DrawingBrush)) as DrawingBrush; }
            catch (Exception error) when (error is DesignRejection or InvalidCastException or ArgumentException or InvalidOperationException) { return null; }
        }

        internal void Release()
        {
            _released = true;
            if (_live.End()) { _binding.Applied?.Invoke(); }
        }

        internal void Sync()
        {
            if (_released || _live.Active) { return; }
            _syncing = true;
            try
            {
                bool available = _binding.Available?.Invoke() != false;
                if (!Linked && _binding.Resource is null) { _editShared = false; }
                _title.Text = _binding.Resource is null ? _binding.Context() : $"Shared brush · {_binding.Context()}";
                ShowMode(available);
                var current = Current();
                if (available) { _editor.Brush = current; }
                _editing.Visibility = available && (!Linked || _editShared) ? Visibility.Visible : Visibility.Collapsed;
                double opacity = OpacityValue(current);
                _opacity.Value = Math.Clamp(opacity * 100, 0, 100);
                ShowOpacity(opacity);
                ShowSwatches(available);
                ShowFooter(available);
            }
            catch (Exception error) when (error is DesignRejection or ArgumentException or InvalidOperationException)
            {
                _status.Text = error.Message;
            }
            finally { _syncing = false; }
        }

        private void ShowMode(bool available)
        {
            foreach (var child in _modeActions.Children.ToArray()) { _modeActions.RemoveChild(child); }
            Styling.SetClasses(_mode, ["secondary"]);
            if (!available)
            {
                _mode.Text = "Select an item to edit its brush.";
                return;
            }
            int uses = SharedUses();
            string useText = uses == 1 ? "1 use" : $"{uses} uses";
            if (_binding.Resource is not null)
            {
                Styling.SetClasses(_mode, ["heading"]);
                _mode.Text = $"Editing a shared brush. Changes apply everywhere it is used ({useText}).";
            }
            else if (Linked && _editShared)
            {
                Styling.SetClasses(_mode, ["heading"]);
                _mode.Text = $"Editing shared brush '{SharedName()}'. Changes apply to all {useText}, not only this item.";
                _modeActions.AddChild(Action("Done editing shared brush", "Return to the linked view.", () => { _editShared = false; Sync(); }));
                _modeActions.AddChild(Action("Unlink", "Give this item its own copy. The shared brush is unchanged.", Unlink));
            }
            else if (Linked)
            {
                _mode.Text = $"Uses shared brush '{SharedName()}' ({useText}). Edit the shared brush to change every use, or unlink to change only this item.";
                _modeActions.AddChild(Action("Edit shared brush", "Changes apply to every use of this brush.", () => { _editShared = true; Sync(); }));
                _modeActions.AddChild(Action("Unlink", "Give this item its own copy. The shared brush is unchanged.", Unlink));
            }
            else
            {
                _mode.Text = _binding.Authored() is null
                    ? "Uses the default brush. Editing gives this item its own brush."
                    : "This brush applies only to this item.";
            }
        }

        private void ShowSwatches(bool available)
        {
            var library = Session.Document.ResourceLibrary;
            var legacy = Session.Document.Resources;
            var key = (library, legacy, Link, _editShared, available, _owner._preferences.RecentColors);
            if (Equals(key, _swatchKey)) { return; }
            _swatchKey = key;
            Clear(_shared);
            Clear(_colors);
            if (!available) { return; }
            var resources = Session.Realization.Model.Resources.Values;
            if (_binding.Resource is null)
            {
                var brushes = library.Values.Where(entry => entry.Kind == DesignResourceKind.Brush && resources.GetValueOrDefault(entry.Id) is DrawingBrush)
                    .OrderBy(entry => entry.Name, StringComparer.Ordinal)
                    .Select(entry => (entry.Name, (DrawingBrush)resources[entry.Id], Link.Id == entry.Id, (Action)(() => LinkTo(new DesignResourceIdReference(entry.Id)))))
                    .ToList();
                if (_binding.AllowLegacy)
                {
                    foreach (var pair in legacy.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    {
                        if (ResolveLegacy(pair.Key) is not { } brush) { continue; }
                        string legacyKey = pair.Key;
                        brushes.Add((legacyKey + " (legacy key)", brush, Link.Legacy == legacyKey,
                            () => LinkTo(new DesignResourceReference(legacyKey))));
                    }
                }
                _shared.AddChild(Section("Shared brushes"));
                var note = new TextBlock { Wrap = TextWrap.Word, Text = brushes.Count == 0
                    ? "No shared brushes yet. Save this brush as a shared brush to reuse it."
                    : "Choose a swatch to link this item to a shared brush." };
                Styling.SetClasses(note, ["secondary"]);
                _shared.AddChild(note);
                Rows(_shared, brushes.Select(item => Swatch(item.Item1, item.Item2, item.Item3, item.Item4)));
            }
            var colors = new List<(string Name, ColorRgba32 Color, Guid? Resource)>();
            colors.AddRange(library.Values.Where(entry => entry.Kind == DesignResourceKind.Color && resources.GetValueOrDefault(entry.Id) is ColorRgba32)
                .OrderBy(entry => entry.Name, StringComparer.Ordinal).Select(entry => (entry.Name, (ColorRgba32)resources[entry.Id], (Guid?)entry.Id)));
            colors.AddRange((_owner._preferences.RecentColors ?? []).Select(rgba => ($"Recent #{rgba:X8}",
                new ColorRgba32((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba), (Guid?)null)));
            colors.AddRange([("Black", new(0, 0, 0), null), ("White", new(255, 255, 255), null), ("Red", new(255, 0, 0), null),
                ("Green", new(0, 128, 0), null), ("Blue", new(0, 0, 255), null), ("Transparent", new(0, 0, 0, 0), null)]);
            _colors.AddChild(Section("Colors"));
            var help = new TextBlock { Wrap = TextWrap.Word, Text = _binding.Resource is not null
                ? "Palette colors link the solid color or the selected gradient stop. Other colors are copied."
                : "Colors apply to the solid color or the selected gradient stop." };
            Styling.SetClasses(help, ["secondary"]);
            _colors.AddChild(help);
            Rows(_colors, colors.Select(color => Swatch(color.Resource is null ? color.Name : color.Name + " (palette)",
                new SolidBrush(color.Color), false, () => ChooseColor(color.Color, color.Resource))));
        }

        private void ShowFooter(bool available)
        {
            Clear(_footer);
            if (!available) { return; }
            if (_binding.Resource is null)
            {
                _footer.AddChild(Action("Save as shared brush", "Create a shared brush from this brush and link this item to it.", SaveShared));
                if (_binding.Authored() is not null || _binding.ResetBrush is not null)
                {
                    _footer.AddChild(Action(_binding.ResetText, "Remove this item's brush and use the default.", Reset));
                }
            }
        }

        private void ShowOpacity(double opacity)
        {
            _opacityText.Text = $"{Math.Round(opacity * 100):0} %";
            if (!(!_editShared && _binding.Opacity is not null) && Current() is LinearGradientBrush or RadialGradientBrush &&
                Stops(Current()).Select(stop => stop.Color.Alpha).Distinct().Count() > 1)
            {
                _opacityText.Text += " max";
            }
        }

        private double OpacityValue(DrawingBrush? brush)
        {
            if (!_editShared && _binding.Opacity is { } read) { return read(); }
            return brush switch
            {
                SolidBrush solid => solid.Color.Alpha / 255d,
                LinearGradientBrush or RadialGradientBrush => Stops(brush).Max(stop => stop.Color.Alpha) / 255d,
                _ => 1
            };
        }

        private DesignEdit? OpacityEdit(double fraction)
        {
            if (!_editShared && _binding.EditOpacity is { } paint) { return paint(Math.Clamp(fraction, 0, 1)); }
            if (Current() is not { } brush) { return null; }
            byte alpha = (byte)Math.Round(Math.Clamp(fraction, 0, 1) * 255, MidpointRounding.AwayFromZero);
            DrawingBrush next = brush switch
            {
                SolidBrush solid => new SolidBrush(solid.Color with { Alpha = alpha }),
                LinearGradientBrush linear => new LinearGradientBrush(linear.Start, linear.End,
                    [.. linear.Stops.Select(stop => new GradientStop(stop.Offset, stop.Color with { Alpha = alpha }))]),
                RadialGradientBrush radial => new RadialGradientBrush(radial.Center, radial.Radius,
                    [.. radial.Stops.Select(stop => new GradientStop(stop.Offset, stop.Color with { Alpha = alpha }))]),
                _ => brush
            };
            return EditFor(next);
        }

        private void FinishSlide()
        {
            if (!_sliding) { return; }
            _sliding = false;
            if (_live.Active) { Commit(OpacityEdit(_opacity.Value / 100)); }
        }

        /// <summary>The edit that stores a brush in the current target: the shared resource or this item.</summary>
        private DesignEdit? EditFor(DrawingBrush? brush)
        {
            try
            {
                if (_editShared && Link is var link && (link.Id is not null || link.Legacy is not null))
                {
                    if (brush is null) { _status.Text = "A shared brush cannot be empty."; return null; }
                    if (link.Id is Guid id && Session.Document.ResourceLibrary.TryGetValue(id, out var entry))
                    {
                        return new DesignEdit.SetResourceEntry(entry with { Value = WithEditedBrush(entry.Value, SharedBrush(), brush) });
                    }
                    return link.Legacy is { } key ? new DesignEdit.SetResource(key, new DesignLiteral<DrawingBrush>(brush)) : null;
                }
                if (brush is null && !_binding.AllowNone)
                {
                    _status.Text = "This brush cannot be empty. Choose " + _binding.ResetText + " to restore the default.";
                    return null;
                }
                if (brush is null) { return _binding.LiteralType is { } nullable ? _binding.Edit(DesignValues.Box(nullable, null)) : _binding.Edit(null); }
                var previous = _binding.Authored();
                DesignValue value = previous is not null and not DesignResourceIdReference and not DesignResourceReference
                    ? WithEditedBrush(previous, _binding.Effective(), brush)
                    : _binding.LiteralType is { } type ? DesignValues.Box(type, brush) : new DesignLiteral<DrawingBrush>(brush);
                return _binding.Edit(value);
            }
            catch (DesignRejection error)
            {
                _status.Text = error.Message;
                return null;
            }
        }

        private void Preview(DesignEdit? edit)
        {
            if (edit is null || _released) { return; }
            _status.Text = _live.Preview(edit) ?? "";
            _binding.Applied?.Invoke();
        }

        private void Commit(DesignEdit? edit)
        {
            if (_released) { return; }
            string? error = _live.Commit(edit);
            _status.Text = error ?? "";
            if (error is not null) { _owner.Report(error); }
            _binding.Applied?.Invoke();
            Sync();
        }

        private void EndPreview()
        {
            if (_live.End()) { _binding.Applied?.Invoke(); }
            Sync();
        }

        private void LinkTo(DesignValue reference)
        {
            _editShared = false;
            Commit(_binding.Edit(reference));
        }

        private void Unlink()
        {
            if ((SharedBrush() ?? _binding.Effective()) is not { } brush) { return; }
            _editShared = false;
            try
            {
                Commit(_binding.Edit(_binding.LiteralType is { } type ? DesignValues.Box(type, brush) : new DesignLiteral<DrawingBrush>(brush)));
                _owner.Report("Unlinked. This item now has its own copy of the brush.");
            }
            catch (DesignRejection error) { _status.Text = error.Message; }
        }

        private void Reset()
        {
            _editShared = false;
            if (_binding.ResetBrush is { } fallback)
            {
                Commit(_binding.Edit(_binding.LiteralType is { } type ? DesignValues.Box(type, fallback) : new DesignLiteral<DrawingBrush>(fallback)));
            }
            else { Commit(_binding.Edit(null)); }
        }

        private void SaveShared()
        {
            var brush = Current() ?? new SolidBrush(new(38, 103, 163));
            var id = Guid.NewGuid();
            string name = _owner.UniqueResourceName("Brush");
            DesignEdit create = new DesignEdit.SetResourceEntry(new(id, name, DesignResourceKind.Brush, new DesignLiteral<DrawingBrush>(brush)));
            var link = _binding.Edit(new DesignResourceIdReference(id));
            _editShared = false;
            Commit(link is null ? create : new DesignEdit.Batch("New shared brush", [create, link]));
            _owner.Report($"Created shared brush {name}. Rename it in Resources › Manage.");
        }

        private void ChooseColor(ColorRgba32 color, Guid? palette)
        {
            if (palette is Guid colorId && _binding.Resource is Guid resource && Session.Document.ResourceLibrary.TryGetValue(resource, out var entry))
            {
                // Brush resources keep their existing palette links: the solid color or the selected stop refers to the color resource.
                var reference = new DesignResourceIdReference(colorId);
                var effective = SharedBrush();
                int index = _editor.SelectedStop;
                DesignValue value = effective switch
                {
                    LinearGradientBrush linear when index >= 0 => new DesignLiteral<DesignLinearBrush>(new(linear.Start, linear.End,
                        AuthoredStops(entry.Value, linear.Stops).SetItem(index, AuthoredStops(entry.Value, linear.Stops)[index] with { Color = reference }))),
                    RadialGradientBrush radial when index >= 0 => new DesignLiteral<DesignRadialBrush>(new(radial.Center, radial.Radius,
                        AuthoredStops(entry.Value, radial.Stops).SetItem(index, AuthoredStops(entry.Value, radial.Stops)[index] with { Color = reference }))),
                    _ => new DesignLiteral<DesignSolidBrush>(new(reference))
                };
                Commit(new DesignEdit.SetResourceEntry(entry with { Value = value }));
                return;
            }
            _owner.RememberColor(color);
            _editor.ChooseColor(color);
        }

        private static ImmutableArray<DesignGradientStop> AuthoredStops(DesignValue authored, IReadOnlyList<GradientStop> stops) =>
            authored.LiteralValue switch
            {
                DesignLinearBrush linear when linear.Stops.Length == stops.Count => linear.Stops,
                DesignRadialBrush radial when radial.Stops.Length == stops.Count => radial.Stops,
                _ => [.. stops.Select(stop => new DesignGradientStop(stop.Offset, new DesignLiteral<ColorRgba32>(stop.Color)))]
            };

        private static IReadOnlyList<GradientStop> Stops(DrawingBrush? brush) => brush switch
        {
            LinearGradientBrush linear => linear.Stops,
            RadialGradientBrush radial => radial.Stops,
            _ => []
        };

        private Button Swatch(string name, DrawingBrush brush, bool selected, Action choose)
        {
            var button = new Button
            {
                Content = new BrushSwatch { Brush = brush, Width = 20, Height = 20 }, Width = 30, Height = 30, AccessibleName = name,
                Command = new DesignerCommand(() => { if (!_released && _owner.Designing) { choose(); } })
            };
            Styling.SetClasses(button, selected ? ["icon-button", "tool-selected"] : ["icon-button"]);
            ToolTipService.SetText(button, selected ? name + " (linked)" : name);
            return button;
        }

        private static void Rows(StackPanel target, IEnumerable<Button> buttons)
        {
            StackPanel? row = null;
            int count = 0;
            foreach (var button in buttons)
            {
                if (row is null || count++ % 8 == 0)
                {
                    row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
                    target.AddChild(row);
                }
                row.AddChild(button);
            }
        }

        private static Button Action(string label, string tip, Action action)
        {
            var button = ActionButton(label, new(action));
            ToolTipService.SetText(button, tip);
            return button;
        }

        private static TextBlock Section(string text)
        {
            var heading = Label(text);
            Styling.SetClasses(heading, ["heading"]);
            heading.Margin = new(0, 4, 0, 0);
            return heading;
        }

        private static void Clear(StackPanel panel)
        {
            foreach (var child in panel.Children.ToArray()) { panel.RemoveChild(child); }
        }
    }
}
