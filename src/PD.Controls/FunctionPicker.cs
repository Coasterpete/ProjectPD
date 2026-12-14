using System.Collections.Immutable;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PD.Geometry;
using QuantumDynamix.Mathematics;

namespace PD.Controls;

public enum FunctionPickerCategory { All, Transitions, Envelopes, Scalar, Compound }

public sealed class FunctionSelectionEventArgs(FunctionDefinition previous, FunctionDefinition current) : EventArgs
{
    public FunctionDefinition Previous { get; } = previous;
    public FunctionDefinition Current { get; } = current;
}

/// <summary>Chooses and edits a declarative function using the same evaluator as ProjectPD's plots.</summary>
public sealed class FunctionPicker : UserControl
{
    public static readonly StyledProperty<FunctionDefinition> DefinitionProperty =
        AvaloniaProperty.Register<FunctionPicker, FunctionDefinition>(nameof(Definition), FunctionDefinition.Default(FunctionKind.Linear),
            validate: IsValid);
    public static readonly StyledProperty<FunctionPickerCategory> CategoryProperty =
        AvaloniaProperty.Register<FunctionPicker, FunctionPickerCategory>(nameof(Category), validate: Enum.IsDefined);

    private readonly ListBox _choices = new() { MinWidth = 146, MaxHeight = 420 };
    private readonly ComboBox _filter = new() { ItemsSource = Enum.GetValues<FunctionPickerCategory>(), SelectedIndex = 0 };
    private readonly TextBox _search = new() { PlaceholderText = "Search functions" };
    private readonly StackPanel _fields = new() { Spacing = 4 };
    private readonly TextBlock _error = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly TextBlock _inspection = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly FunctionPreview _preview = new() { Height = 150 };
    private readonly TextBox _coordinate = new() { Width = 112, PlaceholderText = "Argument" };
    private MathFunction _function = MathFunction.Transition();
    private bool _refreshing, _editing;

    public FunctionPicker() : this(0) { }

    private FunctionPicker(int depth)
    {
        var browser = new StackPanel { Spacing = 4, Children = { _search, _filter, _choices } };
        var detail = new StackPanel { Spacing = 6, Children = { _preview, DisplayOptions(), InspectionOptions(), _inspection, _fields, _error } };
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12 };
        grid.Children.Add(browser);
        var scroll = new ScrollViewer { Content = detail, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(scroll);
        Content = grid;
        _search.TextChanged += (_, _) => RefreshChoices();
        _filter.SelectionChanged += (_, _) => RefreshChoices();
        _choices.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && _choices.SelectedItem is ListBoxItem { Tag: FunctionKind kind } && kind != Definition.Kind)
            {
                SetCurrentValue(DefinitionProperty, FunctionDefinition.Default(kind));
            }
        };
        _preview.Inspected += point => Inspect(point);
        DefinitionChanged += (_, _) =>
        {
            if (!_editing) { RefreshFields(depth); }
            RefreshChoices();
        };
        RefreshChoices();
        RefreshFields(depth);
        RefreshPreview();
    }

    public FunctionDefinition Definition { get => GetValue(DefinitionProperty); set => SetValue(DefinitionProperty, value); }
    public FunctionPickerCategory Category { get => GetValue(CategoryProperty); set => SetValue(CategoryProperty, value); }
    public MathFunction Function => _function;
    public MathJet Evaluate(double argument, MathEvaluationSide side = MathEvaluationSide.Automatic) => _function.Evaluate(argument, side);
    public event EventHandler<FunctionSelectionEventArgs>? DefinitionChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DefinitionProperty)
        {
            RefreshPreview();
            DefinitionChanged?.Invoke(this, new((FunctionDefinition)change.OldValue!, Definition));
        }
        else if (change.Property == CategoryProperty) { RefreshChoices(); }
    }

    internal static bool IsValid(FunctionDefinition? definition)
    {
        try { return definition is not null && definition.Create() is not null; }
        catch (Exception error) when (error is ArgumentException or ArithmeticException or InvalidOperationException) { return false; }
    }

    private void RefreshChoices()
    {
        _refreshing = true;
        try
        {
            string search = _search.Text?.Trim() ?? "";
            var filter = _filter.SelectedItem is FunctionPickerCategory selected ? selected : FunctionPickerCategory.All;
            var items = Enum.GetValues<FunctionKind>()
                .Where(kind => (Category == FunctionPickerCategory.All || Category == CategoryOf(kind)) &&
                    (filter == FunctionPickerCategory.All || filter == CategoryOf(kind)) &&
                    (DisplayName(kind).Contains(search, StringComparison.OrdinalIgnoreCase) || CategoryOf(kind).ToString().Contains(search, StringComparison.OrdinalIgnoreCase)))
                .Select(kind =>
                {
                    var thumbnail = new FunctionPreview(true) { Width = 45, Height = 24 };
                    thumbnail.SetFunction(FunctionDefinition.Default(kind).Create());
                    return new ListBoxItem { Tag = kind, Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 6,
                        Children = { thumbnail, new TextBlock { Text = DisplayName(kind), VerticalAlignment = VerticalAlignment.Center } }
                    } };
                }).ToArray();
            _choices.ItemsSource = items;
            _choices.SelectedItem = items.FirstOrDefault(item => Equals(item.Tag, Definition.Kind));
        }
        finally { _refreshing = false; }
    }

    private static FunctionPickerCategory CategoryOf(FunctionKind kind) => kind switch
    {
        FunctionKind.RiseHoldFall => FunctionPickerCategory.Envelopes,
        FunctionKind.Piecewise or FunctionKind.Composition => FunctionPickerCategory.Compound,
        >= FunctionKind.Constant => FunctionPickerCategory.Scalar,
        _ => FunctionPickerCategory.Transitions
    };

    private static string DisplayName(FunctionKind kind) => kind switch
    {
        FunctionKind.RiseHoldFall => "Rise–Hold–Fall",
        FunctionKind.CubicHermite => "Cubic Hermite",
        FunctionKind.QuinticHermite => "Quintic Hermite",
        FunctionKind.CubicSmoothstep => "Cubic Smoothstep",
        FunctionKind.QuinticSmootherstep => "Quintic Smootherstep",
        FunctionKind.SmoothShoulder => "Smooth Shoulder",
        _ => kind.ToString()
    };

    private void RefreshFields(int depth)
    {
        _fields.Children.Clear();
        var definition = Definition;
        if (CategoryOf(definition.Kind) == FunctionPickerCategory.Transitions &&
            definition.Kind is not (FunctionKind.Linear or FunctionKind.CubicSmoothstep or FunctionKind.QuinticSmootherstep or FunctionKind.SmoothShoulder))
        {
            var direction = new ComboBox { ItemsSource = Enum.GetValues<EasingDirection>(), SelectedItem = definition.Direction };
            _fields.Children.Add(Row("Direction", direction));
            direction.SelectionChanged += (_, _) =>
            {
                if (direction.SelectedItem is EasingDirection value) { Commit(Definition with { Direction = value }); }
            };
        }

        WrapPanel Group(string title)
        {
            _fields.Children.Add(new TextBlock { Text = title, FontWeight = Avalonia.Media.FontWeight.SemiBold });
            var group = new WrapPanel { ItemSpacing = 8, LineSpacing = 4 };
            _fields.Children.Add(group);
            return group;
        }
        var numbers = Group("Domain and endpoints");
        var min = AddNumber("Domain minimum", definition.Domain.Minimum);
        var max = AddNumber("Domain maximum", definition.Domain.Maximum);
        bool transition = CategoryOf(definition.Kind) == FunctionPickerCategory.Transitions;
        var start = transition ? AddNumber("Start value", definition.Endpoints?.Start ?? 0) : null;
        var end = transition ? AddNumber("End value", definition.Endpoints?.End ?? 1) : null;
        numbers = Group("Output");
        var scale = AddNumber("Amplitude scale", definition.Scale);
        var offset = AddNumber("Value offset", definition.Offset);
        var reverse = new CheckBox { Content = "Reverse argument", IsChecked = definition.Reverse };
        _fields.Children.Add(reverse);
        var parameters = Parameters(definition.Kind);
        bool coefficients = definition.Kind == FunctionKind.Polynomial;
        if (!definition.Parameters.IsEmpty && !coefficients) { numbers = Group("Shape"); }
        var inputs = definition.Parameters.Select((value, index) => coefficients ? null : AddNumber(parameters[index], value)).ToArray();
        var polynomial = new TextBox { Text = string.Join(" ", definition.Parameters.Select(Format)) };
        if (coefficients) { _fields.Children.Add(Row("Coefficients, ascending powers", polynomial)); }
        TextBox? contactInput = null;
        if (definition.Kind == FunctionKind.Composition)
        {
            contactInput = new TextBox
            {
                AcceptsReturn = true,
                PlaceholderText = "Argument  Outer breakpoint  Left approach  Right approach",
                Text = string.Join("\n", definition.Contacts.Select(contact =>
                    $"{Format(contact.Coordinate)} {Format(contact.OuterBreakpoint)} {contact.Left} {contact.Right}"))
            };
            _fields.Children.Add(Row("Composition contacts", contactInput));
            _fields.Children.Add(new TextBlock { Text = "Approaches include " + string.Join(", ", Enum.GetNames<FunctionApproach>()),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        }
        _fields.Children.Add(Button("Apply parameters", () =>
        {
            try
            {
                ImmutableArray<double> values = coefficients
                    ? [.. (polynomial.Text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Number)]
                    : [.. inputs.Select(input => Number(input!.Text))];
                var endpoints = start is null ? null : new FunctionEndpoints(Number(start.Text), Number(end!.Text));
                if (Definition.Endpoints is null && endpoints is { Start: 0, End: 1 }) { endpoints = null; }
                Commit(Definition with { Domain = new(Number(min.Text), Number(max.Text)), Scale = Number(scale.Text),
                    Offset = Number(offset.Text), Reverse = reverse.IsChecked == true, Parameters = values, Endpoints = endpoints,
                    Contacts = contactInput is null ? [] : ReadContacts(contactInput.Text) });
            }
            catch (Exception error) when (error is ArgumentException or ArithmeticException or FormatException)
            {
                _error.Text = error.Message;
            }
        }));

        if (definition.Kind == FunctionKind.Piecewise)
        {
            var discontinuities = new CheckBox { Content = "Allow discontinuities", IsChecked = definition.AllowDiscontinuities };
            discontinuities.IsCheckedChanged += (_, _) => Commit(Definition with { AllowDiscontinuities = discontinuities.IsChecked == true });
            _fields.Children.Add(discontinuities);
            if (depth < 6)
            {
                _fields.Children.Add(Button("Append piece", () =>
                {
                    var current = Definition;
                    double start = current.Children[^1].Domain.Maximum;
                    var piece = FunctionDefinition.Default(FunctionKind.Constant) with
                    {
                        Domain = new(start, start + 1), Parameters = [current.Children[^1].Create().Evaluate(start, MathEvaluationSide.Left).Value]
                    };
                    Commit(current with { Children = current.Children.Add(piece),
                        Domain = new(current.Domain.Minimum, current.Domain.Maximum + 1) }, rebuild: true);
                }));
                _fields.Children.Add(Button("Remove last piece", () =>
                {
                    var current = Definition;
                    if (current.Children.Length > 1)
                    {
                        Commit(current with { Children = current.Children.RemoveAt(current.Children.Length - 1) }, rebuild: true);
                    }
                }));
            }
        }
        if (depth < 6)
        {
            for (int i = 0; i < definition.Children.Length; i++)
            {
                int index = i;
                var expander = new Expander { Header = definition.Kind == FunctionKind.Composition
                    ? (index == 0 ? "Outer function" : "Inner function") : $"Piece {index + 1}" };
                expander.Expanded += (_, _) =>
                {
                    if (expander.Content is not null) { return; }
                    var child = new FunctionPicker(depth + 1) { Definition = Definition.Children[index], Height = 360 };
                    expander.Content = new StackPanel { Children = { child,
                        Button("Apply child", () => Commit(Definition with { Children = Definition.Children.SetItem(index, child.Definition) })) } };
                };
                _fields.Children.Add(expander);
            }
        }

        TextBox AddNumber(string label, double value)
        {
            var box = new TextBox { Text = Format(value) };
            box.MinWidth = 142;
            Avalonia.Automation.AutomationProperties.SetName(box, label);
            numbers.Children.Add(new StackPanel { Children = { new TextBlock { Text = label }, box } });
            return box;
        }
    }

    private void Commit(FunctionDefinition next, bool rebuild = false)
    {
        try
        {
            _ = next.Create();
            _editing = !rebuild;
            SetCurrentValue(DefinitionProperty, next);
            _error.Text = "";
        }
        catch (Exception error) when (error is ArgumentException or ArithmeticException or InvalidOperationException)
        {
            _error.Text = error.Message;
        }
        finally { _editing = false; }
    }

    private static string[] Parameters(FunctionKind kind) => kind switch
    {
        FunctionKind.Plateau => ["Hold start (0–1)", "Hold end (0–1)", "Hold value (0–1)"],
        FunctionKind.Exponential => ["Rate [0, 64]"],
        FunctionKind.Back => ["Overshoot [0, 64]"],
        FunctionKind.Elastic => ["Damping [1/64, 64]", "Period [1/64, 64]"],
        FunctionKind.RiseHoldFall => ["Rise end (0–1)", "Fall start (0–1)"],
        FunctionKind.Constant => ["Value"],
        FunctionKind.Step => ["Jump argument", "Start value", "End value"],
        FunctionKind.CubicHermite => ["Start value", "End value", "Start slope", "End slope"],
        FunctionKind.QuinticHermite => ["Start value", "End value", "Start slope", "End slope", "Start second derivative", "End second derivative"],
        _ => []
    };

    private void RefreshPreview()
    {
        _function = Definition.Create();
        _preview.SetFunction(_function);
        _coordinate.Text = Format(_function.Minimum);
        Inspect(_function.Minimum);
    }

    private Control DisplayOptions()
    {
        var options = new WrapPanel { ItemSpacing = 8 };
        string[] names = ["Value", "First derivative", "Second derivative", "Third derivative", "Breakpoints", "Sided limits"];
        var boxes = names.Select((name, index) => new CheckBox { Content = name, IsChecked = index is 0 or 4 or 5 }).ToArray();
        foreach (var box in boxes)
        {
            options.Children.Add(box);
            box.IsCheckedChanged += (_, _) => _preview.SetDisplay(
                Enumerable.Range(0, 4).Sum(i => boxes[i].IsChecked == true ? 1 << i : 0),
                boxes[4].IsChecked == true, boxes[5].IsChecked == true);
        }
        foreach (var (label, x, y) in new[] { ("X−", .8, 1d), ("X+", 1.25, 1d), ("Y−", 1d, .8), ("Y+", 1d, 1.25) })
        {
            options.Children.Add(Button(label, () => _preview.Zoom(x, y)));
        }
        return options;
    }

    private Control InspectionOptions()
    {
        var options = new WrapPanel { ItemSpacing = 6, Children = { _coordinate } };
        options.Children.Add(Button("Inspect", () =>
        {
            try { Inspect(Number(_coordinate.Text), allSides: true); }
            catch (Exception error) when (error is ArgumentException or FormatException) { _inspection.Text = error.Message; }
        }));
        options.Children.Add(Button("Continuity and range", () =>
        {
            try
            {
                string joins = string.Join("\n", _function.DiagnoseContinuity().Select(point =>
                    $"{Format(point.Coordinate)} · C{point.ContinuousOrder} · sided orders {point.LeftAvailableOrder}/{point.RightAvailableOrder}"));
                var range = _function.Enclose(_function.Minimum, _function.Maximum);
                _inspection.Text = (joins.Length == 0 ? "No interior breakpoints." : joins) + "\n" +
                    (range is { } enclosure ? $"Conservative enclosure [{Format(enclosure.Lower)}, {Format(enclosure.Upper)}]"
                        : "Conservative enclosure unavailable.");
            }
            catch (ArithmeticException error) { _inspection.Text = error.Message; }
        }));
        return options;
    }

    private void Inspect(double point, bool allSides = false)
    {
        try
        {
            var jet = Evaluate(point);
            _inspection.Text = $"Sample at {Format(point)} · {Jet(jet)}";
            if (allSides)
            {
                if (point > _function.Minimum) { _inspection.Text += "\nLeft · " + Jet(Evaluate(point, MathEvaluationSide.Left)); }
                if (point < _function.Maximum) { _inspection.Text += "\nRight · " + Jet(Evaluate(point, MathEvaluationSide.Right)); }
            }
        }
        catch (Exception error) when (error is ArgumentException or ArithmeticException) { _inspection.Text = error.Message; }
    }

    private static string Jet(MathJet jet) => string.Join(" · ", Enumerable.Range(0, 4).Select(order =>
        order <= jet.DerivativeOrder ? Format(jet.Derivative(order)) : "unavailable"));

    private static string Format(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static ImmutableArray<CompositionContact> ReadContacts(string? text)
    {
        var contacts = ImmutableArray.CreateBuilder<CompositionContact>();
        foreach (string line in (text ?? "").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 4 || !Enum.TryParse(fields[2], true, out FunctionApproach left) || !Enum.IsDefined(left) ||
                !Enum.TryParse(fields[3], true, out FunctionApproach right) || !Enum.IsDefined(right))
            {
                throw new FormatException("Enter an argument, outer breakpoint, left approach and right approach on each contact line.");
            }
            contacts.Add(new(Number(fields[0]), Number(fields[1]), left, right));
        }
        return contacts.ToImmutable();
    }
    private static double Number(string? text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) &&
        double.IsFinite(value) ? value : throw new FormatException("Enter a finite number using a decimal point.");
    private static Button Button(string label, Action action)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => action();
        return button;
    }
    private static Control Row(string label, Control field) => new StackPanel
    {
        Children = { new TextBlock { Text = label }, field }
    };
}
