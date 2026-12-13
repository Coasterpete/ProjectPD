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

    private InspectorBinding? _binding;
    private IReadOnlyList<DesignPropertyRow> _previousRows = [];
    private object? _previousEvents;

    private void RefreshInspector(bool reuse)
    {
        Guid id = _session.SelectedIds.Length == 1 ? _session.SelectedIds[0] : Guid.Empty;
        if (id == Guid.Empty)
        {
            _inspector.Children.Clear();
            _binding = null;
            _inspector.Children.Add(new TextBlock { Text = "Select one control to inspect its properties." });
            return;
        }

        bool window = id == _session.Document.Window.Id;
        var inspection = _session.Inspect(id);
        var properties = inspection.GetProperties();
        var values = window ? _session.Document.Window.EventHandlers : _session.Realization.Model.Get(id).Element.EventHandlers;
        bool canReuse = reuse && _binding is not null && ReferenceEquals(values, _previousEvents) &&
            _previousRows.Count == properties.Count && _inspector.Children[0] is StackPanel &&
            (window || _session.Realization.Model.Get(id).Element.TypeId is not ("pd.graph-editor" or "pd.timeline-editor"));
        _previousEvents = values;
        var previous = _previousRows;
        _previousRows = properties;
        if (!canReuse)
        {
            _inspector.Children.Clear();
            _binding = new(inspection);
        }
        var binding = _binding!;
        binding.Current = inspection;
        var rows = canReuse ? (StackPanel)_inspector.Children[0] : new StackPanel { Spacing = 6 };
        for (int i = 0; i < properties.Count; i++)
        {
            var row = properties[i];
            if (canReuse && SameRow(row, previous[i]))
            {
                if (!row.Id.StartsWith("resource/", StringComparison.Ordinal)) { continue; }
                string target = row.Id["resource/".Length..];
                if (SameRow(properties.First(r => r.Id == target), previous.First(r => r.Id == target))) { continue; }
            }
            var label = new TextBlock { Text = row.DisplayName, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.35*,Auto") };
            if (row.Note is not null) { ToolTip.SetTip(label, row.Note); }
            Control editor = MakePropertyEditor(binding, row);
            editor.IsEnabled = !row.IsReadOnly;
            if (editor is CheckBox)
            {
                Grid.SetColumnSpan(editor, 2);
                Add(grid, editor, 0, 0);
            }
            else
            {
                Add(grid, label, 0, 0);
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
            if (canReuse) { rows.Children[i] = grid; }
            else { rows.Children.Add(grid); }
        }
        if (canReuse) { return; }
        _inspector.Children.Add(rows);
        var events = window ? _registry.WindowEvents : _registry.Get(_session.Realization.Model.Get(id).Element.TypeId).Events;
        if (!events.IsEmpty)
        {
            _inspector.Children.Add(Heading("Events"));
            foreach (var evt in events)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.35*") };
                var caption = new TextBlock { Text = evt.DisplayName };
                ToolTip.SetTip(caption, evt.ClrEvent is null ? "Preserved legacy declaration." :
                    $"void Handler(object? sender, {evt.HandlerEventArgsType?.Name ?? "EventArgs"} e)");
                Add(row, caption, 0, 0);
                Add(row, DraftText(values.GetValueOrDefault(evt.Id) ?? "", value =>
                    Apply(new DesignEdit.SetEventHandler(id, evt.Id, string.IsNullOrWhiteSpace(value) ? null : value.Trim()))), 1, 0);
                _inspector.Children.Add(row);
            }
        }
        if (window)
        {
            _inspector.Children.Add(CommandButton("application.declarations"));
        }
        else if (_session.Realization.Model.Get(id).Element is { TypeId: "pd.graph-editor" or "pd.timeline-editor" } element)
        {
            _inspector.Children.Add(PlotResourcePicker(element));
        }
        if (!window && !TransitionProperties(id).IsEmpty)
        {
            Action open = () => Run(() => EditTransitions(id));
            var command = CommandButton("animation.transitions", "Control transitions…", open);
            BindLocal(command, "animation.transitions", open);
            _inspector.Children.Add(command);
        }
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
        if (type.IsEnum && row.ValueType == type && !type.IsDefined(typeof(FlagsAttribute), false))
        {
            var choice = new ComboBox { ItemsSource = Enum.GetValues(type), SelectedItem = row.Value };
            choice.SelectionChanged += (_, _) => { if (choice.SelectedItem is { } value) { Commit(value); } };
            return choice;
        }
        if (type == typeof(string))
        {
            if (row.Id.StartsWith("resource/", StringComparison.Ordinal) &&
                binding.Current.GetProperties().FirstOrDefault(value => value.Id == row.Id["resource/".Length..]) is { } target)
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
        if (type == typeof(double) || type == typeof(int) || type == typeof(ColorRgba32))
        {
            string text = row.Value switch
            {
                ColorRgba32 color => $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}{color.Alpha:X2}",
                IFormattable value => value.ToString(type == typeof(double) ? "R" : null, CultureInfo.InvariantCulture),
                _ => ""
            };
            return DraftText(text, draft =>
            {
                if (draft.Length == 0 && Nullable.GetUnderlyingType(row.ValueType) is not null) { return Commit(null); }
                else if (type == typeof(double) && TryNumber(draft, out double number)) { return Commit(number); }
                else if (type == typeof(int) && int.TryParse(draft, CultureInfo.InvariantCulture, out int integer)) { return Commit(integer); }
                else if (type == typeof(ColorRgba32) && TryColor(draft, out var color)) { return Commit(color); }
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
        void Publish()
        {
            if (!Designing || _refreshing) { return; }
            string current = box.Text ?? "";
            if (!string.Equals(original, current, StringComparison.Ordinal) && commit(current)) { original = current; }
        }
        box.LostFocus += (_, _) => Publish();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { Publish(); e.Handled = true; }
            else if (e.Key == Avalonia.Input.Key.Escape) { box.Text = original; e.Handled = true; }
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
