using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PD.Controls;
using PD.Core;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering.Text;

namespace PD.Designer.App;

internal static class InspectorEditors
{
    internal static PropertyEditorRegistry Create(TextFormat defaultFormat, Action<string> report,
        IPlatformDispatcher dispatcher, IEnumerable<Type> enumTypes)
    {
        var editors = new PropertyEditorRegistry();
        editors.Register(typeof(ImmutableArray<GridTrack>), context => Text(context, TracksText, ParseTracks,
            "Enter comma-separated auto, fixed numbers, or star weights. Append :min:max for limits.", report));
        editors.Register(typeof(ImmutableArray<SelectionItem>), context => Text(context,
            value => JsonSerializer.Serialize((ImmutableArray<SelectionItem>)value!),
            input => JsonSerializer.Deserialize<ImmutableArray<SelectionItem>>(input),
            "Edit item Text and optional AccessibleName. Press Ctrl+Enter to apply.", report, multiline: true));
        editors.Register(typeof(WindowSize), context => WindowSizeEditor(context, report));
        editors.Register(typeof(WindowSize?), context => WindowSizeEditor(context, report));
        editors.Register(typeof(SplitDefinition), context => Text(context, FormatSplit, ParseSplit,
            "Enter orientation, first track, second track, and collapsed pane.", report));
        editors.Register(typeof(TextFormat), context => Text(context,
            value => value is TextFormat format ? Number(format.Font.Size) : "null",
            input => input.Trim() == "null" ? null : ResizeFont(context.Row.Value.EffectiveValue as TextFormat ?? defaultFormat, Read(input)),
            "Enter font size in logical units, or null.", report));
        editors.Register(typeof(bool), context =>
        {
            var check = new CheckBox
            {
                IsChecked = context.Row.Value.EffectiveValue is true, AccessibleName = context.Row.Descriptor.Name
            };
            check.CheckedChanged += (_, args) => DispatcherCommit(context, args.NewValue);
            return check;
        });
        foreach (Type type in enumTypes)
        {
            editors.Register(type, context =>
            {
                var values = Enum.GetValues(type).Cast<object>().ToArray();
                var choices = new ComboBox
                {
                    Items = values.Select(value => new SelectionItem(value.ToString()!)).ToImmutableArray(),
                    SelectedIndex = Array.IndexOf(values, context.Row.Value.EffectiveValue),
                    AccessibleName = context.Row.Descriptor.Name
                };
                choices.SelectionChanged += (_, args) =>
                {
                    if (args.NewValue >= 0) { DispatcherCommit(context, values[args.NewValue]); }
                };
                return choices;
            });
        }
        return editors;

        void DispatcherCommit(PropertyEditorContext context, object value) => dispatcher.Post(() =>
        {
            if (!context.TryCommit(value, out var error) && error is not null) { report(error); }
        });
    }

    private static LayoutElement WindowSizeEditor(PropertyEditorContext context, Action<string> report) => Text(context,
        value => value is WindowSize size ? $"{Number(size.Width)}, {Number(size.Height)}" : "null",
        input => input.Trim() == "null" ? null : input.Split(',', StringSplitOptions.TrimEntries) switch
        {
            [var width, var height] => new WindowSize(Read(width), Read(height)),
            _ => throw new FormatException("Enter width, height.")
        }, "Enter logical width, height.", report);

    private static TextBox Text(PropertyEditorContext context, Func<object?, string> format,
        Func<string, object?> parse, string hint, Action<string> report, bool multiline = false)
    {
        var input = new TextBox
        {
            Text = format(context.Row.Value.EffectiveValue), AccessibleName = context.Row.Descriptor.Name,
            IsMultiline = multiline, Height = multiline ? 62 : null
        };
        ToolTipService.SetText(input, hint);
        input.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (args.Input.LogicalKey is not (Key.Enter or Key.NumpadEnter) ||
                multiline && (args.Input.Modifiers & KeyModifiers.Control) == 0) { return; }
            args.Handled = true;
            string? error;
            try { context.TryCommit(parse(input.Text), out error); }
            catch (Exception failure) when (failure is ArgumentException or FormatException or JsonException)
            {
                error = failure.Message;
            }
            if (error is not null) { input.SelectAll(); }
            report(error ?? $"Updated {context.Row.Descriptor.Name}");
        }, RoutingPhase.Tunnel);
        return input;
    }

    private static TextFormat ResizeFont(TextFormat existing, double size)
    {
        FontDescription font = existing.Font.Face is { } face ? new(face, size)
            : new(existing.Font.Family, size, existing.Font.Style);
        return new(font, existing.FallbackFamilies.ToArray(), existing.Direction, existing.Alignment,
            existing.Language, existing.LineSpacingMultiplier, existing.Kerning, existing.StandardLigatures);
    }

    private static string TracksText(object? value) => string.Join(", ", ((ImmutableArray<GridTrack>)value!).Select(FormatTrack));

    private static string FormatSplit(object? value)
    {
        var split = (SplitDefinition)value!;
        return $"{split.Orientation}, {FormatTrack(split.FirstTrack)}, {FormatTrack(split.SecondTrack)}, {split.CollapsedPane}";
    }

    private static object ParseSplit(string input) => input.Split(',', StringSplitOptions.TrimEntries) switch
    {
        [var orientation, var first, var second, var pane] =>
            new SplitDefinition(Enum.Parse<Orientation>(orientation, true), ParseTrack(first), ParseTrack(second),
                Enum.Parse<SplitPane>(pane, true)),
        _ => throw new FormatException("Enter orientation, first track, second track, collapsed pane.")
    };

    private static object ParseTracks(string input) => input.Trim().Length == 0 ? ImmutableArray<GridTrack>.Empty
        : input.Split(',', StringSplitOptions.TrimEntries).Select(ParseTrack).ToImmutableArray();

    private static GridTrack ParseTrack(string input)
    {
        var parts = input.Split(':', StringSplitOptions.TrimEntries);
        string definition = parts[0];
        GridUnit unit = definition.Equals("auto", StringComparison.OrdinalIgnoreCase) ? GridUnit.Auto
            : definition.EndsWith('*') ? GridUnit.Star : GridUnit.Fixed;
        double value = unit switch { GridUnit.Auto => 0, GridUnit.Star => definition.Length == 1 ? 1 : Read(definition[..^1]), _ => Read(definition) };
        if (parts.Length > 3) { throw new FormatException("A track is size:min:max."); }
        double min = parts.Length >= 2 ? Read(parts[1]) : 0;
        double? max = parts.Length == 3 ? Read(parts[2]) : null;
        return new(unit, value, min, max);
    }

    private static string FormatTrack(GridTrack track)
    {
        string size = track.Unit switch
        {
            GridUnit.Auto => "auto",
            GridUnit.Star => Number(track.Value) + "*",
            _ => Number(track.Value)
        };
        if (track.Min != 0 || track.Max is not null) { size += ":" + Number(track.Min); }
        if (track.Max is { } max) { size += ":" + Number(max); }
        return size;
    }

    private static string Number(double number) => number.ToString("R", CultureInfo.InvariantCulture);

    private static double Read(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value : throw new FormatException("Enter a finite decimal number.");
}
