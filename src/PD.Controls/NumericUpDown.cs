using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace PD.Controls;

public enum NumericInputStatus { Valid, Incomplete, Invalid, OutOfRange }

/// <summary>
/// A numeric editor that stores an IEEE 754 binary64 value. Avalonia's own NumericUpDown stores <see cref="decimal"/>,
/// which cannot represent every authored double, so ProjectPD keeps this editor.
/// </summary>
/// <remarks>
/// The displayed text is a presentation of <see cref="Value"/>. Typing edits a draft. The draft becomes the value only
/// when it is committed with Enter or by leaving the editor, and only when it parses to a finite value in range. An
/// unchanged draft never rewrites the value, so opening, focusing or leaving the editor preserves every bit.
/// </remarks>
public sealed class NumericUpDown : UserControl
{
    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<NumericUpDown, double>(
        nameof(Minimum), 0, validate: double.IsFinite);
    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<NumericUpDown, double>(
        nameof(Maximum), 100, validate: double.IsFinite);
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<NumericUpDown, double>(
        nameof(Value), 0, defaultBindingMode: BindingMode.TwoWay, validate: double.IsFinite);
    public static readonly StyledProperty<double> StepProperty = AvaloniaProperty.Register<NumericUpDown, double>(
        nameof(Step), 1, validate: IsPositive);
    public static readonly StyledProperty<double> LargeStepProperty = AvaloniaProperty.Register<NumericUpDown, double>(
        nameof(LargeStep), 10, validate: IsPositive);
    public static readonly StyledProperty<bool> SnapToStepProperty = AvaloniaProperty.Register<NumericUpDown, bool>(nameof(SnapToStep));
    public static readonly StyledProperty<bool> IsReadOnlyProperty = AvaloniaProperty.Register<NumericUpDown, bool>(nameof(IsReadOnly));
    public static readonly StyledProperty<string?> CultureNameProperty = AvaloniaProperty.Register<NumericUpDown, string?>(
        nameof(CultureName), validate: IsCultureName);
    public static readonly StyledProperty<string?> DisplayFormatProperty = AvaloniaProperty.Register<NumericUpDown, string?>(
        nameof(DisplayFormat), validate: IsDisplayFormat);
    public static readonly StyledProperty<NumericPresentation?> PresentationProperty =
        AvaloniaProperty.Register<NumericUpDown, NumericPresentation?>(nameof(Presentation), validate: value => value is null or { IsValid: true });
    public static readonly StyledProperty<bool> IsWheelAdjustmentEnabledProperty =
        AvaloniaProperty.Register<NumericUpDown, bool>(nameof(IsWheelAdjustmentEnabled));
    public static readonly StyledProperty<double?> FineStepProperty = AvaloniaProperty.Register<NumericUpDown, double?>(
        nameof(FineStep), validate: value => value is null || value > 0 && double.IsFinite(value.Value));
    public static readonly DirectProperty<NumericUpDown, NumericInputStatus> InputStatusProperty =
        AvaloniaProperty.RegisterDirect<NumericUpDown, NumericInputStatus>(nameof(InputStatus), owner => owner.InputStatus);

    private readonly TextBox _editor;
    private readonly RepeatButton _up;
    private readonly RepeatButton _down;
    private string _displayedText = "0";
    private bool _synchronizing;
    private NumericInputStatus _status;

    public NumericUpDown()
    {
        _editor = new TextBox { Text = "0", VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 0 };
        _up = StepButton("+", "Increase");
        _down = StepButton("−", "Decrease");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _down, _up } };
        var layout = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(buttons, Dock.Right);
        layout.Children.Add(buttons);
        layout.Children.Add(_editor);
        Content = layout;
        Avalonia.Automation.AutomationProperties.SetName(_editor, "Numeric value");

        _editor.TextChanged += (_, _) => { if (!_synchronizing) { UpdateStatus(); } };
        _editor.GotFocus += (_, _) =>
        {
            if (Presentation is not null && _editor.Text == _displayedText) { ResetEditor(); }
        };
        _editor.LostFocus += (_, _) =>
        {
            if (!CommitEdit()) { CancelEdit(); }
            else if (Presentation is not null) { ResetEditor(); }
        };
        _up.Click += (_, _) => StepValue(1);
        _down.Click += (_, _) => StepValue(-1);
        _editor.AddHandler(KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, Wheel, RoutingStrategies.Tunnel);
        ResetEditor();
    }

    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public double LargeStep { get => GetValue(LargeStepProperty); set => SetValue(LargeStepProperty, value); }
    public bool SnapToStep { get => GetValue(SnapToStepProperty); set => SetValue(SnapToStepProperty, value); }
    public bool IsReadOnly { get => GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
    public string? CultureName { get => GetValue(CultureNameProperty); set => SetValue(CultureNameProperty, value); }
    public string? DisplayFormat { get => GetValue(DisplayFormatProperty); set => SetValue(DisplayFormatProperty, value); }
    public NumericPresentation? Presentation { get => GetValue(PresentationProperty); set => SetValue(PresentationProperty, value); }
    public bool IsWheelAdjustmentEnabled { get => GetValue(IsWheelAdjustmentEnabledProperty); set => SetValue(IsWheelAdjustmentEnabledProperty, value); }
    public double? FineStep { get => GetValue(FineStepProperty); set => SetValue(FineStepProperty, value); }

    public NumericInputStatus InputStatus
    {
        get => _status;
        private set => SetAndRaise(InputStatusProperty, ref _status, value);
    }

    /// <summary>The editor's current draft text. It is not the value until committed.</summary>
    public string DraftText => _editor.Text ?? "";

    /// <summary>Raised after <see cref="Value"/> changes, whether by a gesture, a committed draft, a binding or code.</summary>
    public event EventHandler<ValueChangedEventArgs<double>>? ValueChanged;

    /// <summary>Replaces the draft text, as typing would. Used by automation and tests.</summary>
    public void SetDraft(string text) => _editor.Text = text;

    public bool CommitEdit()
    {
        VerifyAccess();
        if (IsReadOnly || !IsEffectivelyEnabled) { return false; }
        if (_editor.Text == _displayedText) { return true; }
        NumericInputStatus status = Parse(out double value);
        if (status != NumericInputStatus.Valid)
        {
            InputStatus = status;
            return false;
        }
        SetGestureValue(value, snap: true);
        ResetEditor();
        return true;
    }

    public void CancelEdit() => ResetEditor();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (_editor is null) { return; }
        if (change.Property == ValueProperty)
        {
            ResetEditor();
            ValueChanged?.Invoke(this, new(change.GetOldValue<double>(), change.GetNewValue<double>()));
        }
        else if (change.Property == IsReadOnlyProperty)
        {
            _editor.IsReadOnly = IsReadOnly;
            _up.IsEnabled = _down.IsEnabled = !IsReadOnly;
            if (IsReadOnly) { ResetEditor(); }
        }
        else if (change.Property == CultureNameProperty ||
            (change.Property == DisplayFormatProperty || change.Property == PresentationProperty) && _editor.Text == _displayedText)
        {
            ResetEditor();
        }
        else if (change.Property == MinimumProperty || change.Property == MaximumProperty) { UpdateStatus(); }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (HasCommandModifier(e.KeyModifiers)) { return; }
        switch (e.Key)
        {
            case Key.Enter: _ = CommitEdit(); break;
            case Key.Escape: CancelEdit(); break;
            case Key.Up: StepValue(1, e.KeyModifiers); break;
            case Key.Down: StepValue(-1, e.KeyModifiers); break;
            case Key.PageUp: StepValue(LargeStep / Step, e.KeyModifiers); break;
            case Key.PageDown: StepValue(-LargeStep / Step, e.KeyModifiers); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Wheel(object? sender, PointerWheelEventArgs e)
    {
        if (IsWheelAdjustmentEnabled && _editor.IsFocused && e.Delta.Y != 0 && !HasCommandModifier(e.KeyModifiers) &&
            StepValue(e.Delta.Y, e.KeyModifiers, resetDraftAtLimit: false)) { e.Handled = true; }
    }

    private bool StepValue(double steps, KeyModifiers modifiers = KeyModifiers.None, bool resetDraftAtLimit = true)
    {
        if (IsReadOnly || !IsEffectivelyEnabled || !double.IsFinite(steps) || Minimum > Maximum) { return false; }
        double? fine = (modifiers & KeyModifiers.Shift) != 0 ? FineStep : null;
        double next = Math.Clamp(Value + steps * (fine ?? Step), Minimum, Maximum);
        bool changed = BitConverter.DoubleToInt64Bits(next) != BitConverter.DoubleToInt64Bits(Value) &&
            SetGestureValue(next, snap: fine is null);
        if (!changed && resetDraftAtLimit) { ResetEditor(); }
        return changed;
    }

    private bool SetGestureValue(double value, bool snap)
    {
        if (Minimum > Maximum) { return false; }
        if (snap && SnapToStep)
        {
            double snapped = Minimum + Math.Round((value - Minimum) / Step, MidpointRounding.AwayFromZero) * Step;
            if (double.IsFinite(snapped)) { value = snapped; }
        }
        value = Math.Clamp(value, Minimum, Maximum);
        double previous = Value;
        if (BitConverter.DoubleToInt64Bits(previous) == BitConverter.DoubleToInt64Bits(value)) { return false; }
        SetCurrentValue(ValueProperty, value);
        return true;
    }

    private static bool HasCommandModifier(KeyModifiers modifiers) =>
        (modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0;

    private void ResetEditor()
    {
        _synchronizing = true;
        try
        {
            CultureInfo culture = Culture;
            string text = Presentation is { } presentation
                ? _editor.IsFocused ? Value.ToString("R", culture) : DisplayFormat is { } legacy
                    ? Value.ToString(legacy, culture) : presentation.Format(Value, culture)
                : Value.ToString(DisplayFormat ?? "R", culture);
            _displayedText = text;
            if (_editor.Text != text)
            {
                _editor.Text = text;
                _editor.CaretIndex = text.Length;
            }
            InputStatus = NumericInputStatus.Valid;
        }
        finally { _synchronizing = false; }
    }

    private void UpdateStatus() => InputStatus = _editor.Text == _displayedText ? NumericInputStatus.Valid : Parse(out _);

    private NumericInputStatus Parse(out double value)
    {
        string text = (_editor.Text ?? "").Trim();
        CultureInfo culture = Culture;
        NumberFormatInfo format = culture.NumberFormat;
        bool incomplete = text.Length == 0 || text == format.PositiveSign || text == format.NegativeSign ||
            text == format.NumberDecimalSeparator || text == format.NegativeSign + format.NumberDecimalSeparator ||
            text == format.PositiveSign + format.NumberDecimalSeparator || IncompleteExponent(text);
        if (incomplete) { value = default; return NumericInputStatus.Incomplete; }
        if (!double.TryParse(text, NumberStyles.Float, culture, out value) || !double.IsFinite(value))
        {
            return NumericInputStatus.Invalid;
        }
        return value < Minimum || value > Maximum ? NumericInputStatus.OutOfRange : NumericInputStatus.Valid;

        bool IncompleteExponent(string candidate)
        {
            int exponent = candidate.LastIndexOfAny(['e', 'E']);
            if (exponent <= 0 || !double.TryParse(candidate.AsSpan(0, exponent), NumberStyles.Float, culture, out _)) { return false; }
            string ending = candidate[(exponent + 1)..];
            return ending.Length == 0 || ending == format.NegativeSign || ending == format.PositiveSign;
        }
    }

    private CultureInfo Culture => CultureName is { Length: > 0 } name ? CultureInfo.GetCultureInfo(name) : CultureInfo.InvariantCulture;

    private static bool IsPositive(double value) => value > 0 && double.IsFinite(value);

    internal static bool IsCultureName(string? name)
    {
        if (name is null) { return true; }
        try { _ = CultureInfo.GetCultureInfo(name); return true; }
        catch (CultureNotFoundException) { return false; }
    }

    internal static bool IsDisplayFormat(string? format)
    {
        if (format is null) { return true; }
        if (format.Length is < 1 or > 3) { return false; }
        char kind = char.ToUpperInvariant(format[0]);
        if (kind == 'R') { return format.Length == 1; }
        return kind is 'G' or 'F' or 'E' && (format.Length == 1 || int.TryParse(format.AsSpan(1), NumberStyles.None,
            CultureInfo.InvariantCulture, out int precision) && precision <= 17);
    }

    private static RepeatButton StepButton(string text, string name)
    {
        var button = new RepeatButton
        {
            Content = text, Focusable = false, IsTabStop = false, Width = 24, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Avalonia.Automation.AutomationProperties.SetName(button, name);
        return button;
    }
}
