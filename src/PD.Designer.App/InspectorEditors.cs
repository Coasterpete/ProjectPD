using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Designer.App;

internal static class InspectorEditors
{
    internal static PropertyEditorRegistry Create(TextFormat defaultFormat, Action<string> report,
        IPlatformDispatcher dispatcher, IEnumerable<Type> enumTypes, Func<(string? Format, string? Culture)> formatNumbers)
    {
        var editors = new PropertyEditorRegistry();
        editors.Register(typeof(GridAppearance), context => AppearanceEditors.Inspector<GridAppearance>(context, AppearanceEditors.Grid, report));
        editors.Register(typeof(PlotPresentationOptions), context => AppearanceEditors.Inspector<PlotPresentationOptions>(context, AppearanceEditors.Plot, report));
        editors.Register(typeof(NumericPresentation), context => AppearanceEditors.Inspector<NumericPresentation>(context, AppearanceEditors.Number, report));
        editors.Register(typeof(ImmutableArray<GridTrack>), context => GridTracks(context, report));
        editors.Register(typeof(ImmutableArray<SelectionItem>), context => Text(context,
            value => JsonSerializer.Serialize((ImmutableArray<SelectionItem>)value!),
            input => JsonSerializer.Deserialize<ImmutableArray<SelectionItem>>(input),
            "Edit item Text and optional AccessibleName. Press Ctrl+Enter to apply.", report, multiline: true));
        Compound<WindowSize>(["Width", "Height"], value => [value.Width, value.Height], n => new(n[0], n[1]), new(1, 1));
        Compound<Size2D>(["Width", "Height"], value => [value.Width, value.Height], n => new(n[0], n[1]), default);
        Compound<Point2D>(["X", "Y"], value => [value.X, value.Y], n => new(n[0], n[1]), default);
        Compound<Vector2D>(["X", "Y"], value => [value.X, value.Y], n => new(n[0], n[1]), default);
        Compound<Rect2D>(["X", "Y", "Width", "Height"], value => [value.X, value.Y, value.Width, value.Height],
            n => new(n[0], n[1], n[2], n[3]), default);
        Compound<Thickness>(["Left", "Top", "Right", "Bottom"], value => [value.Left, value.Top, value.Right, value.Bottom],
            n => new(n[0], n[1], n[2], n[3]), default);
        Compound<Affine2D>(["M11", "M12", "M21", "M22", "X", "Y"],
            value => [value.M11, value.M12, value.M21, value.M22, value.OffsetX, value.OffsetY],
            n => new(n[0], n[1], n[2], n[3], n[4], n[5]), Affine2D.Identity);
        Compound<double>(["Value"], value => [value], n => n[0], 0);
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

        void Compound<T>(string[] names, Func<T, double[]> components, Func<double[], T> construct, T seed) where T : struct
        {
            editors.Register(typeof(T), context => CompoundEditor(context, names, components, construct, seed, report, formatNumbers()));
            editors.Register(typeof(T?), context => CompoundEditor(context, names, components, construct, seed, report, formatNumbers()));
        }

        void DispatcherCommit(PropertyEditorContext context, object value) => dispatcher.Post(() =>
        {
            if (!context.TryCommit(value, out var error) && error is not null) { report(error); }
        });
    }

    private static LayoutElement CompoundEditor<T>(PropertyEditorContext context, string[] names,
        Func<T, double[]> components, Func<double[], T> construct, T seed, Action<string> report,
        (string? Format, string? Culture) presentation) where T : struct
    {
        var body = new StackPanel { Spacing = 2 };
        var status = new TextBlock { Wrap = TextWrap.WordOrGrapheme, Visibility = Visibility.Collapsed };
        var culture = string.IsNullOrEmpty(presentation.Culture) ? CultureInfo.InvariantCulture :
            CultureInfo.GetCultureInfo(presentation.Culture);
        string[] initial = Array.ConvertAll(components(context.Row.Value.EffectiveValue is T value ? value : seed),
            number => number.ToString(presentation.Format ?? "R", culture));
        bool isNull = context.Row.Value.EffectiveValue is null;
        if (isNull && names.Length == 1) { initial[0] = "null"; }
        var inputs = new TextBox[names.Length];
        for (int index = 0; index < inputs.Length; index++)
        {
            var field = new TextBox { Text = initial[index], AccessibleName = context.Row.Descriptor.Name + " " + names[index] };
            inputs[index] = field;
            var row = new GridPanel { Columns = [new(GridUnit.Star, 2), new(GridUnit.Star, 5)] };
            row.AddChild(new TextBlock { Text = names[index], Wrap = TextWrap.WordOrGrapheme });
            GridPanel.SetColumn(field, 1);
            row.AddChild(field);
            body.AddChild(row);
            field.AddHandler(InputEvents.KeyPressed, (_, args) =>
            {
                if (args.Input.LogicalKey is not (Key.Enter or Key.NumpadEnter) || args.Input.IsRepeat) { return; }
                args.Handled = true;
                Commit();
            }, RoutingPhase.Tunnel);
        }
        bool nullable = Nullable.GetUnderlyingType(context.Row.Descriptor.ValueType) is not null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.AddChild(Button("Apply", Commit));
        if (nullable) { buttons.AddChild(Button("Set null", () => Publish(context.TryCommit(null, out var error), error))); }
        body.AddChild(buttons);
        body.AddChild(status);
        if (inputs.Length == 1) { return body; }
        var panel = new StackPanel();
        var expand = new ToggleButton { Content = new TextBlock { Text = isNull ? "Edit components (null)" : "Edit components" },
            AccessibleName = "Edit " + context.Row.Descriptor.Name };
        Styling.SetClasses(expand, ["property-category"]);
        expand.CheckedChanged += (_, args) => body.Visibility = args.NewValue ? Visibility.Visible : Visibility.Collapsed;
        body.Visibility = Visibility.Collapsed;
        panel.AddChild(expand);
        panel.AddChild(body);
        return panel;

        void Commit()
        {
            try
            {
                var edited = new double?[inputs.Length];
                for (int index = 0; index < edited.Length; index++)
                {
                    if (inputs[index].Text == initial[index]) { continue; }
                    if (!double.TryParse(inputs[index].Text, NumberStyles.Float, culture, out double component) || !double.IsFinite(component))
                    {
                        throw new FormatException($"Enter a finite number for {names[index]}.");
                    }
                    edited[index] = component;
                }
                if (edited.All(component => component is null)) { return; }
                Publish(context.TryTransform(original =>
                {
                    double[] prior = components(original is T current ? current : seed);
                    for (int index = 0; index < edited.Length; index++)
                    {
                        if (edited[index] is double next) { prior[index] = next; }
                    }
                    return construct(prior);
                }, out var error), error);
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException) { Publish(false, exception.Message); }
        }

        void Publish(bool accepted, string? error)
        {
            status.Text = error ?? "";
            status.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
            if (!accepted && error is not null) { report(error); }
        }
    }

    private static Button Button(string text, Action action)
    {
        var button = new Button { Content = new TextBlock { Text = text } };
        button.AddHandler(ButtonBase.ActivatedEvent, (_, _) => action());
        return button;
    }

    private static TextBox Text(PropertyEditorContext context, Func<object?, string> format,
        Func<string, object?> parse, string hint, Action<string> report, bool multiline = false)
    {
        var input = new TextBox
        {
            Text = format(context.Row.Value.EffectiveValue), AccessibleName = context.Row.Descriptor.Name,
            IsMultiline = multiline, Height = multiline ? 62 : null
        };
        string initial = input.Text;
        ToolTipService.SetText(input, hint);
        input.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (args.Input.LogicalKey is not (Key.Enter or Key.NumpadEnter) ||
                multiline && (args.Input.Modifiers & KeyModifiers.Control) == 0) { return; }
            args.Handled = true;
            if (input.Text == initial) { return; }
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

    private static LayoutElement GridTracks(PropertyEditorContext context, Action<string> report)
    {
        var panel = new StackPanel { Spacing = 3 };
        var tracks = ((ImmutableArray<GridTrack>)context.Row.Value.EffectiveValue!).ToList();
        var list = new ComboBox { AccessibleName = "Select grid track" };
        var kind = new ComboBox { AccessibleName = "Grid track sizing unit", Items = [new("Auto"), new("Fixed"), new("Star")] };
        var size = new TextBox { AccessibleName = "Grid track size or weight" };
        var min = new TextBox { AccessibleName = "Grid track minimum" };
        var max = new TextBox { AccessibleName = "Grid track maximum or blank" };
        var fields = new StackPanel { Spacing = 2 };
        panel.AddChild(list);
        fields.AddChild(kind);
        Field("Size or weight", size);
        Field("Minimum", min);
        Field("Maximum (blank means unlimited)", max);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        commands.AddChild(Button("Update", Update));
        commands.AddChild(Button("Remove", Remove));
        commands.AddChild(Button("Earlier", () => Move(-1)));
        commands.AddChild(Button("Later", () => Move(1)));
        fields.AddChild(commands);
        panel.AddChild(fields);
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
        footer.AddChild(Button("Add track", () => { tracks.Add(new(GridUnit.Star, 1)); Refresh(tracks.Count - 1); }));
        footer.AddChild(Button("Apply tracks", () =>
        {
            if (!context.TryCommit(tracks.ToImmutableArray(), out var error) && error is not null) { report(error); }
        }));
        panel.AddChild(footer);
        list.SelectionChanged += (_, _) => LoadTrack();
        Refresh(0);
        return panel;

        void Field(string label, TextBox editor) { fields.AddChild(new TextBlock { Text = label, Wrap = TextWrap.WordOrGrapheme }); fields.AddChild(editor); }

        void Refresh(int selected)
        {
            list.Items = [.. tracks.Select((track, index) => new SelectionItem($"{index + 1}. {FormatTrack(track)}"))];
            list.SelectedIndex = tracks.Count == 0 ? -1 : Math.Clamp(selected, 0, tracks.Count - 1);
            LoadTrack();
        }

        void LoadTrack()
        {
            int index = list.SelectedIndex;
            fields.Visibility = index < 0 ? Visibility.Collapsed : Visibility.Visible;
            if ((uint)index >= (uint)tracks.Count) { return; }
            GridTrack track = tracks[index];
            kind.SelectedIndex = (int)track.Unit;
            size.Text = Number(track.Value);
            min.Text = Number(track.Min);
            max.Text = track.Max is double limit ? Number(limit) : "";
        }

        void Update()
        {
            int index = list.SelectedIndex;
            if (index < 0) { return; }
            try
            {
                GridUnit unit = (GridUnit)kind.SelectedIndex;
                tracks[index] = new(unit, unit == GridUnit.Auto ? 0 : Read(size.Text), Read(min.Text),
                    string.IsNullOrWhiteSpace(max.Text) ? null : Read(max.Text));
                Refresh(index);
            }
            catch (Exception failure) when (failure is ArgumentException or FormatException) { report(failure.Message); }
        }

        void Remove()
        {
            int index = list.SelectedIndex;
            if (index < 0) { return; }
            tracks.RemoveAt(index);
            Refresh(index);
        }

        void Move(int delta)
        {
            int index = list.SelectedIndex, next = index + delta;
            if (index < 0 || (uint)next >= (uint)tracks.Count) { return; }
            (tracks[index], tracks[next]) = (tracks[next], tracks[index]);
            Refresh(next);
        }
    }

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
