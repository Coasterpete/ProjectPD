using System.Globalization;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using PD.Rendering;
using PD.Geometry;
using PD.Serialization;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private sealed class InspectorBinding(IDesignInspection current)
    {
        internal IDesignInspection Current { get; set; } = current;
    }

    private readonly TextBox _propertySearch = new() { PlaceholderText = "Find properties or events", Margin = new Avalonia.Thickness(8, 6) };
    private readonly Dictionary<string, (Expander Header, StackPanel Rows)> _groups = [];
    private readonly List<(StackPanel Group, int Index)> _rowPositions = [];
    private readonly HashSet<string> _collapsed = [];
    private static readonly string[] Categories = ["Identity", "Layout", "Behavior", "Appearance", "Typography", "Resources", "Accessibility", "Events"];

    private Control InspectorPanel()
    {
        var dock = new DockPanel();
        DockPanel.SetDock(_propertySearch, Dock.Top);
        dock.Children.Add(_propertySearch);
        dock.Children.Add(Scroll(_inspector));
        _propertySearch.TextChanged += (_, _) => FilterProperties();
        return dock;
    }

    private void FilterProperties()
    {
        string query = _propertySearch.Text?.Trim() ?? "";
        foreach (var (name, (header, rows)) in _groups)
        {
            foreach (var child in rows.Children)
            {
                child.IsVisible = name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    child.Tag is string text && text.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            header.IsVisible = rows.Children.Any(c => c.IsVisible);
            header.IsExpanded = query.Length > 0 || !_collapsed.Contains(name);
        }
    }

    private StackPanel GroupRows(string name)
    {
        if (_groups.TryGetValue(name, out var group)) { return group.Rows; }
        var rows = new StackPanel { Spacing = 5 };
        var header = new Expander { Header = name, Content = rows, IsExpanded = true,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Avalonia.Thickness(4) };
        header.Collapsed += (_, _) => { if (string.IsNullOrWhiteSpace(_propertySearch.Text)) { _collapsed.Add(name); } };
        header.Expanded += (_, _) => { if (string.IsNullOrWhiteSpace(_propertySearch.Text)) { _collapsed.Remove(name); } };
        _groups.Add(name, (header, rows));
        return rows;
    }

    internal static string Category(string id) => id switch
    {
        "designer/name" or "title" or "text" or "content" => "Identity",
        "accessible-name" or "tab-index" or "is-tab-stop" or "focusable" => "Accessibility",
        "text-format" or "font-size" or "font-family" => "Typography",
        "background" or "foreground" or "template" or "corner-radius" or "shadow-depth" or "grid-appearance" or
            "plot-appearance" or "show-grid" or "visibility" or "opacity" or "source" or "focus-brush" or "focus-thickness" => "Appearance",
        "designer/client-size" or "padding" or "margin" or "local-transform" or "clip-to-bounds" or "z-index" or
            "rows" or "columns" or "scale" or "translation" or "rotation" or "orientation" or "definition" or
            "minimum-client-size" or "maximum-client-size" or "splitter-thickness" => "Layout",
        _ when id.StartsWith("layout.") => "Layout",
        _ when id.StartsWith("resource/") => "Resources",
        _ when id.StartsWith("border-") => "Appearance",
        _ when id.StartsWith("slot/") || id.EndsWith("width") || id.EndsWith("height") || id.EndsWith("alignment") => "Layout",
        _ => "Behavior"
    };

    private InspectorBinding? _binding;
    private IReadOnlyList<DesignPropertyRow> _previousRows = [];
    private object? _previousEvents;

    private void RefreshInspector(bool reuse)
    {
        Guid id = _session.SelectedIds.Length == 1 ? _session.SelectedIds[0] : Guid.Empty;
        if (id == Guid.Empty)
        {
            _inspector.Children.Clear();
            _groups.Clear();
            _rowPositions.Clear();
            _binding = null;
            _inspector.Children.Add(new TextBlock { Text = "Select one control to inspect its properties." });
            return;
        }

        bool window = id == _session.Document.Window.Id;
        var inspection = _session.Inspect(id);
        var properties = inspection.GetProperties();
        var values = window ? _session.Document.Window.EventHandlers : _session.Realization.Model.Get(id).Element.EventHandlers;
        bool canReuse = reuse && _binding is not null && ReferenceEquals(values, _previousEvents) &&
            _previousRows.Count == properties.Count && _rowPositions.Count == properties.Count &&
            (window || _session.Realization.Model.Get(id).Element.TypeId is not ("pd.graph-editor" or "pd.timeline-editor" or "pd.vector-view"));
        for (int i = 0; canReuse && i < properties.Count; i++)
        {
            canReuse = _previousRows[i].Id == properties[i].Id;
        }
        _previousEvents = values;
        var previous = _previousRows;
        _previousRows = properties;
        if (!canReuse)
        {
            _inspector.Children.Clear();
            _groups.Clear();
            _rowPositions.Clear();
            _binding = new(inspection);
        }
        var binding = _binding!;
        binding.Current = inspection;
        for (int i = 0; i < properties.Count; i++)
        {
            var row = properties[i];
            if (canReuse && SameRow(row, previous[i]))
            {
                if (!row.Id.StartsWith("resource/", StringComparison.Ordinal)) { continue; }
                string target = row.Id["resource/".Length..];
                if (SameRow(properties.First(r => r.Id == target), previous.First(r => r.Id == target))) { continue; }
            }
            // A text edit need not recreate the caption, reset command or editor.
            // The binding above already points at the new inspection version.
            if (canReuse && row.Value is string text && previous[i].Value is string &&
                !row.Id.StartsWith("resource/", StringComparison.Ordinal) && row.IsLocal == previous[i].IsLocal &&
                row.IsReadOnly == previous[i].IsReadOnly)
            {
                var position = _rowPositions[i];
                if (position.Group.Children[position.Index] is Grid existing &&
                    existing.Children[1] is TextBox { Tag: Action<string> synchronize })
                {
                    synchronize(text);
                    continue;
                }
            }
            var label = new TextBlock { Text = row.DisplayName, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            var grid = new Grid { Tag = row.DisplayName + " " + row.Id, ColumnDefinitions = new ColumnDefinitions("*,1.35*,Auto") };
            string state = row.IsLocal ? row.Value is null ? "Explicit null" : "Assigned" :
                row.Id is "width" or "height" ? "Auto" : row.Id is "foreground" or "text-format" ? "Inherited / theme" :
                row.Value is null ? "Unset" : "Default";
            var provenance = new TextBlock { Text = state, Classes = { "secondary" }, FontSize = Math.Max(10, _interaction.FontSize - 2) };
            var caption = new StackPanel { Children = { label, provenance } };
            if (row.Note is not null) { ToolTip.SetTip(label, row.Note); }
            Control editor = MakePropertyEditor(binding, row);
            editor.IsEnabled = !row.IsReadOnly;
            if (editor is CheckBox)
            {
                caption.Children.Remove(provenance);
                Add(grid, provenance, 1, 0);
                Add(grid, editor, 0, 0);
            }
            else
            {
                Add(grid, caption, 0, 0);
                Add(grid, editor, 1, 0);
            }
            if (row.IsLocal && !row.IsReadOnly && row.Id != "designer/client-size")
            {
                void Reset()
                {
                    if (!binding.Current.TryClearLocalValue(row.Id, out string? error) && error is not null) { Report(error); }
                }
                BindLocal(grid, "inspector.reset", Reset);
                var clear = CommandButton("inspector.reset", "Reset", Reset);
                Add(grid, clear, 2, 0);
            }
            if (editor is Button && (row.Value is not null || !row.ValueType.IsValueType))
            {
                editor.ContextMenu = new ContextMenu { Items = { LocalMenu("Advanced · Edit JSON…", () =>
                    Run(() => EditJson(row.DisplayName, row.ValueType, row.Value, v =>
                    {
                        if (!binding.Current.TrySetLocalValue(row.Id, v, out var error)) { Report(error ?? "Invalid value."); }
                    }))) } };
            }
            if (canReuse)
            {
                var (group, index) = _rowPositions[i];
                group.Children[index] = grid;
            }
            else
            {
                var group = GroupRows(Category(row.Id));
                _rowPositions.Add((group, group.Children.Count));
                group.Children.Add(grid);
            }
        }
        if (canReuse) { if (!string.IsNullOrWhiteSpace(_propertySearch.Text)) { FilterProperties(); } return; }
        var events = window ? _registry.WindowEvents : _registry.Get(_session.Realization.Model.Get(id).Element.TypeId).Events;
        if (!events.IsEmpty)
        {
            var eventRows = GroupRows("Events");
            foreach (var evt in events)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.35*") };
                var caption = new TextBlock { Text = evt.DisplayName };
                ToolTip.SetTip(caption, evt.ClrEvent is null ? "Preserved legacy declaration." :
                    $"void Handler(object? sender, {evt.HandlerEventArgsType?.Name ?? "EventArgs"} e)");
                Add(row, caption, 0, 0);
                Add(row, DraftText(values.GetValueOrDefault(evt.Id) ?? "", value =>
                    Apply(new DesignEdit.SetEventHandler(id, evt.Id, string.IsNullOrWhiteSpace(value) ? null : value.Trim()))), 1, 0);
                row.Tag = evt.DisplayName + " " + evt.Id;
                eventRows.Children.Add(row);
            }
        }
        if (window)
        {
            var placement = new ComboBox { ItemsSource = Enum.GetValues<WindowStartupPlacement>(), SelectedItem = _session.Document.Features.StartupPlacement };
            placement.SelectionChanged += (_, _) =>
            {
                if (!_refreshing && placement.SelectedItem is WindowStartupPlacement next && next != _session.Document.Features.StartupPlacement)
                { Apply(new DesignEdit.SetFormFeatures(_session.Document.Features with { StartupPlacement = next })); }
            };
            if (_project?.Manifest.Forms.First(f => f.FormId == _session.Document.Id).ViewKind is null or DesignViewKind.Window)
            {
                GroupRows("Behavior").Children.Add(new WrapPanel { Tag = "Startup position", ItemSpacing = 5,
                    Children = { Heading("Startup position"), placement } });
            }
            GroupRows("Events").Children.Add(CommandButton("application.declarations"));
        }
        else if (_session.Realization.Model.Get(id).Element is { TypeId: "pd.graph-editor" or "pd.timeline-editor" or "pd.vector-view" } element)
        {
            _inspector.Children.Add(PlotResourcePicker(element));
        }
        if (!window && !TransitionProperties(id).IsEmpty)
        {
            Action open = () => Run(() => EditTransitions(id));
            var command = CommandButton("animation.transitions", "Control transitions…", open);
            BindLocal(command, "animation.transitions", open);
            command.Tag = "Control transitions";
            GroupRows("Behavior").Children.Add(command);
        }
        foreach (var category in Categories)
        {
            if (_groups.TryGetValue(category, out var group)) { _inspector.Children.Add(group.Header); }
        }
        FilterProperties();
    }

    private static bool SameRow(DesignPropertyRow a, DesignPropertyRow b) =>
        a == b && (a.Value is not double x || b.Value is not double y ||
            BitConverter.DoubleToInt64Bits(x) == BitConverter.DoubleToInt64Bits(y));

    private Control MakePropertyEditor(InspectorBinding binding, DesignPropertyRow row)
    {
        var type = Nullable.GetUnderlyingType(row.ValueType) ?? row.ValueType;
        bool Commit(object? value)
        {
            if (binding.Current.TrySetLocalValue(row.Id, value, out string? error)) { return true; }
            if (error is not null) { Report(error); }
            return false;
        }
        if (type == typeof(bool) && row.ValueType == type)
        {
            var toggle = new CheckBox { IsChecked = row.Value as bool?, HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = new TextBlock { Text = row.DisplayName, TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsHitTestVisible = false } };
            if (row.Note is not null) { ToolTip.SetTip(toggle, row.Note); }
            toggle.IsCheckedChanged += (_, _) => Commit(toggle.IsChecked == true);
            return toggle;
        }
        if (type.IsEnum && !type.IsDefined(typeof(FlagsAttribute), false))
        {
            var choice = new ComboBox { ItemsSource = Enum.GetValues(type), SelectedItem = row.Value, PlaceholderText = "Unset" };
            choice.SelectionChanged += (_, _) => { if (choice.SelectedItem is { } value) { Commit(value); } };
            return choice;
        }
        if (type == typeof(string))
        {
            if (row.Id.StartsWith("resource/", StringComparison.Ordinal) &&
                _previousRows.FirstOrDefault(value => value.Id == row.Id["resource/".Length..]) is { } target)
            {
                var resources = _session.Realization.Model.Resources;
                string[] choices = [.. resources.Entries.Values.Where(entry =>
                {
                    try { return resources.Resolve(new DesignResourceIdReference(entry.Id), target.ValueType) is not null; }
                    catch (DesignRejection) { return false; }
                }).Select(entry => entry.Name)
                    .Concat(_session.Document.Resources.Where(entry => entry.Value.LiteralType is { } stored &&
                        target.ValueType.IsAssignableFrom(stored)).Select(entry => entry.Key)).Order(StringComparer.Ordinal)];
                if (choices.Length > 0)
                {
                    var combo = new ComboBox { ItemsSource = new[] { "Use local value" }.Concat(choices).ToArray(),
                        SelectedIndex = Array.IndexOf(choices, row.Value as string) + 1 };
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedIndex > 0) { Commit(choices[combo.SelectedIndex - 1]); }
                        else if (combo.SelectedIndex == 0 && row.IsLocal &&
                            !binding.Current.TrySetLocalValue(target.Id, target.Value, out var error) && error is not null) { Report(error); }
                    };
                    return combo;
                }
            }
            return DraftText((string?)row.Value ?? "", value => Commit(value));
        }
        if (type == typeof(FunctionDefinition))
        {
            async Task EditFunction()
            {
                var initial = row.Value as FunctionDefinition ?? FunctionDefinition.Default(FunctionKind.Linear);
                if (await ChooseFunction(this, initial, allowLinks: true) is not { } selected || _session.SelectedIds.Length != 1) { return; }
                DesignValue value = selected.Id is Guid id
                    ? new DesignResourceIdReference(id) : new DesignLiteral<FunctionDefinition>(selected.Definition);
                Apply(new DesignEdit.SetProperty(_session.SelectedIds[0], row.Id, value));
            }
            Action edit = () => Run(EditFunction);
            var chooser = CommandButton("resource.functionEdit", "Function Library…", edit);
            BindLocal(chooser, "resource.functionEdit", edit);
            return chooser;
        }
        if (SpecialEditor(type, row, Commit) is { } special) { return special; }
        if (type == typeof(double) || type == typeof(int))
        {
            string text = row.Value switch
            {
                IFormattable value => value.ToString(type == typeof(double) ? "R" : null, CultureInfo.InvariantCulture),
                _ => ""
            };
            return DraftText(text, draft =>
            {
                if (draft.Length == 0 && Nullable.GetUnderlyingType(row.ValueType) is not null) { return Commit(null); }
                else if (type == typeof(double) && TryNumber(draft, out double number)) { return Commit(number); }
                else if (type == typeof(int) && int.TryParse(draft, CultureInfo.InvariantCulture, out int integer)) { return Commit(integer); }
                else { Report($"Enter a valid {row.DisplayName} value."); return false; }
            });
        }
        void Edit() => Run(() => EditJson(row.DisplayName, row.ValueType, row.Value, value => Commit(value)));
        var button = CommandButton("inspector.edit", row.Value is null ? "Set…" : "Edit…", Edit);
        BindLocal(button, "inspector.edit", Edit);
        return button;
    }

    private Task EditApplicationDeclarations() =>
        EditJson("Application declarations", typeof(DesignFormFeatures), _session.Document.Features,
            value => Apply(new DesignEdit.SetFormFeatures((DesignFormFeatures)value!)));

    internal static bool TryNumber(string? text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private TextBox DraftText(string original, Func<string, bool> commit)
    {
        var box = new TextBox { Text = original, MinWidth = 55 };
        box.Tag = (Action<string>)(accepted =>
        {
            original = accepted;
            if (box.Text != accepted) { box.Text = accepted; }
            DataValidationErrors.ClearErrors(box);
        });
        string? failure = null;
        void ClearError()
        {
            if (failure != null && _status.Text == failure) { Report(""); }
            failure = null;
            DataValidationErrors.ClearErrors(box);
        }
        void Publish()
        {
            if (!Designing || _refreshing) { return; }
            string current = box.Text ?? "";
            if (string.Equals(original, current, StringComparison.Ordinal)) { ClearError(); return; }
            if (commit(current)) { original = current; ClearError(); }
            else
            {
                failure = _status.Text ?? "Invalid value";
                DataValidationErrors.SetErrors(box, new[] { failure });
            }
        }
        box.LostFocus += (_, _) => Publish();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { Publish(); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Escape) { box.Text = original; ClearError(); e.Handled = true; }
        };
        return box;
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 8, 0, 2)
    };

    private static bool TryColor(string draft, out ColorRgba32 color)
    {
        color = default;
        string text = draft.Trim().TrimStart('#');
        if (text.Length is not (6 or 8) || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint bits))
        {
            return false;
        }
        if (text.Length == 6) { bits = (bits << 8) | 255; }
        color = new((byte)(bits >> 24), (byte)(bits >> 16), (byte)(bits >> 8), (byte)bits);
        return true;
    }

    private async Task EditJson(string title, Type type, object? value, Action<object?> commit)
    {
        var assets = new BinaryAssets(_assets);
        var codec = new ValueCodec(assets, advanced: true, phaseB: true, phaseC: true, phaseD: true, phaseE: true, phaseF: true);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, MaxDepth = FormatRules.MaximumJsonDepth }))
        {
            if (type == typeof(DesignValue)) { codec.WriteEnvelope(writer, (DesignValue)value!, "$"); }
            else { codec.Write(writer, type, value, "$"); }
        }
        string initial = Encoding.UTF8.GetString(buffer.ToArray());
        var dialog = Dialog(title, out var panel);
        dialog.Width = 660;
        var input = new TextBox { Text = initial, AcceptsReturn = true, Height = 390, TextWrapping = Avalonia.Media.TextWrapping.NoWrap };
        var feedback = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        panel.Children.Add(input);
        panel.Children.Add(feedback);
        panel.Children.Add(DialogButtons(dialog, "Apply", () =>
        {
            try
            {
                string draft = input.Text ?? "";
                if (draft != initial)
                {
                    if (Encoding.UTF8.GetByteCount(draft) > FormatRules.MaximumBytes) { throw new IOException("The value is too large."); }
                    using var json = JsonDocument.Parse(draft, new JsonDocumentOptions { MaxDepth = FormatRules.MaximumJsonDepth });
                    var reader = new ValueCodec(assets, advanced: true, phaseB: true, phaseC: true, phaseD: true, phaseE: true);
                    commit(type == typeof(DesignValue) ? reader.ReadEnvelope(json.RootElement, "$") : reader.Read(type, json.RootElement, "$"));
                }
                dialog.Close();
            }
            catch (Exception error) when (Recoverable(error) || error is JsonException) { feedback.Text = error.Message; }
        }));
        await dialog.ShowDialog(this);
    }
}
