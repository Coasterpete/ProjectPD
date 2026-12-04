using System.Globalization;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Themes;

namespace PD.Controls;

public enum NumericInputStatus { Valid, Incomplete, Invalid, OutOfRange }

public sealed class NumericUpDown : RangeControl
{
    public static readonly Property<string?> CultureNameProperty = Property<string?>.Register<NumericUpDown>(
        nameof(CultureName), new(null, validate: IsCultureName));
    public static readonly Property<string?> DisplayFormatProperty = Property<string?>.Register<NumericUpDown>(
        nameof(DisplayFormat), new(null, validate: IsDisplayFormat));
    public static readonly Property<NumericPresentation?> PresentationProperty = Appearance<NumericUpDown, NumericPresentation?>(
        nameof(Presentation), null, validate: value => value is null or { IsValid: true });
    public static readonly Property<bool> IsWheelAdjustmentEnabledProperty = Property<bool>.Register<NumericUpDown>(
        nameof(IsWheelAdjustmentEnabled), new(false));
    public static readonly Property<double?> FineStepProperty = Property<double?>.Register<NumericUpDown>(
        nameof(FineStep), new(null, validate: value => value is null || value > 0 && double.IsFinite(value.Value)));
    private static readonly PropertyKey<NumericInputStatus> StatusKey = Property<NumericInputStatus>
        .RegisterReadOnly<NumericUpDown>(nameof(InputStatus), new(NumericInputStatus.Valid, PropertyEffects.Render));
    public static readonly Property<NumericInputStatus> InputStatusProperty = StatusKey.Property;

    private readonly TextBox _editor;
    private readonly Button _up;
    private readonly Button _down;
    private string _displayedText = "0";
    private bool _synchronizing;

    public NumericUpDown()
    {
        _editor = new TextBox { Text = "0", AccessibleName = "Numeric value" };
        _up = MakeStepButton("+", "Increase");
        _down = MakeStepButton("-", "Decrease");
        AddFrameworkChild(_editor);
        AddFrameworkChild(_up);
        AddFrameworkChild(_down);
        ProtectChildren = true;
        _editor.TextChanged += (_, _) => { if (!_synchronizing) { UpdateStatus(); } };
        _editor.AddHandler(InputEvents.FocusGained, (_, _) =>
        {
            SetFocused(true);
            if (Presentation is not null && _editor.Text == _displayedText) { ResetEditor(); }
        }, handledEventsToo: true);
        _editor.AddHandler(InputEvents.FocusLost, (_, _) =>
        {
            SetFocused(false);
            if (!CommitEdit(BindingEditStage.FocusLost)) { CancelEdit(); }
            else if (Presentation is not null && _editor.Text == _displayedText) { ResetEditor(); }
        }, handledEventsToo: true);
        _up.AddHandler(ButtonBase.ActivatedEvent, (_, _) => StepValue(1));
        _down.AddHandler(ButtonBase.ActivatedEvent, (_, _) => StepValue(-1));
        AddHandler(InputEvents.KeyPressed, KeyPressed);
        AddHandler(InputEvents.PointerWheel, Wheel);
    }

    public string? CultureName { get => GetValue(CultureNameProperty); set => SetValue(CultureNameProperty, value); }
    public string? DisplayFormat { get => GetValue(DisplayFormatProperty); set => SetValue(DisplayFormatProperty, value); }
    public NumericPresentation? Presentation { get => GetValue(PresentationProperty); set => SetValue(PresentationProperty, value); }
    public bool IsWheelAdjustmentEnabled
    {
        get => GetValue(IsWheelAdjustmentEnabledProperty);
        set => SetValue(IsWheelAdjustmentEnabledProperty, value);
    }
    public double? FineStep { get => GetValue(FineStepProperty); set => SetValue(FineStepProperty, value); }
    public NumericInputStatus InputStatus => GetValue(InputStatusProperty);
    public override bool TryFocus() => _editor.TryFocus();

    public bool CommitEdit() => CommitEdit(BindingEditStage.Commit);

    private bool CommitEdit(BindingEditStage stage)
    {
        VerifyAccess();
        if (!CanAdjust) { return false; }
        if (_editor.Text == _displayedText) { return true; }
        NumericInputStatus status = Parse(out double value);
        if (status != NumericInputStatus.Valid)
        {
            SetStatus(status);
            return false;
        }
        if (GetBinding(ValueProperty) is { } binding)
        {
            if (!SetGestureValue(value, snap: true, stage) && binding.Diagnostic is not null) { return false; }
            if (binding.HasPending) { return true; }
        }
        else { _ = SetGestureValue(value, snap: true, stage); }
        ResetEditor();
        return true;
    }

    public void CancelEdit()
    {
        GetBinding(ValueProperty)?.CancelPendingEdit();
        SetBoundPreview(null);
        ResetEditor();
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.SpinButton;
    internal override bool IsAccessibilityFocusable => _editor.Focusable;
    internal override void ValueCommitted() => ResetEditor();

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        const double buttons = 38;
        Size2D edit = MeasureChild(_editor, new(Remaining(available.Width, buttons), available.Height));
        Size2D up = MeasureChild(_up, available);
        Size2D down = MeasureChild(_down, available);
        return new(edit.Width + buttons, Math.Max(edit.Height, Math.Max(up.Height, down.Height)));
    }

    protected override void ArrangeContent(Rect2D bounds)
    {
        double stepWidth = Math.Min(19, bounds.Width / 3);
        double editorWidth = bounds.Width - 2 * stepWidth;
        ArrangeChild(_editor, new(bounds.X, bounds.Y, editorWidth, bounds.Height));
        ArrangeChild(_down, new(bounds.X + editorWidth, bounds.Y, stepWidth, bounds.Height));
        ArrangeChild(_up, new(bounds.X + editorWidth + stepWidth, bounds.Y, stepWidth, bounds.Height));
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (_editor is null) { return; }
        if (change.Property == IsReadOnlyProperty)
        {
            _editor.IsReadOnly = IsReadOnly;
            _up.IsEnabled = _down.IsEnabled = !IsReadOnly;
            if (IsReadOnly) { ResetEditor(); }
        }
        else if (change.Property == CultureNameProperty ||
            (change.Property == DisplayFormatProperty || change.Property == PresentationProperty) &&
            _editor.Text == _displayedText) { ResetEditor(); }
        else if (change.Property == MinimumProperty || change.Property == MaximumProperty) { UpdateStatus(); }
        else if (change.Property == AccessibleNameProperty) { _editor.AccessibleName = AccessibleName ?? "Numeric value"; }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (e.OriginalSource != _editor || HasCommandModifier(e.Input.Modifiers)) { return; }
        switch (e.Input.LogicalKey)
        {
            case Key.Enter: case Key.NumpadEnter: _ = CommitEdit(); break;
            case Key.Escape: CancelEdit(); break;
            case Key.Up: StepValue(1, e.Input.Modifiers); break;
            case Key.Down: StepValue(-1, e.Input.Modifiers); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Wheel(object? sender, PointerEventArgs e)
    {
        if (IsWheelAdjustmentEnabled && Input?.FocusedVisual == _editor && e.WheelDeltaY != 0 &&
            !HasCommandModifier(e.Sample.Modifiers) &&
            StepValue(e.WheelDeltaY, e.Sample.Modifiers, resetDraftAtLimit: false)) { e.Handled = true; }
    }

    private bool StepValue(double steps, KeyModifiers modifiers = KeyModifiers.None, bool resetDraftAtLimit = true)
    {
        if (!CanAdjust || !double.IsFinite(steps)) { return false; }
        double? fine = (modifiers & KeyModifiers.Shift) != 0 ? FineStep : null;
        double next = Math.Clamp(Value + steps * (fine ?? Step), Minimum, Maximum);
        bool changed = next != Value && SetGestureValue(next, snap: fine is null);
        if (!changed && resetDraftAtLimit) { ResetEditor(); }
        return changed;
    }

    private static bool HasCommandModifier(KeyModifiers modifiers) =>
        (modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0;

    private void ResetEditor()
    {
        VerifyAccess();
        VerifyMutationAllowed();
        _synchronizing = true;
        try
        {
            string text = Presentation is { } presentation
                ? IsFocused ? Value.ToString("R", Culture) : DisplayFormat is { } legacy
                    ? Value.ToString(legacy, Culture) : presentation.Format(Value, Culture)
                : Value.ToString(DisplayFormat ?? "R", Culture);
            _displayedText = text;
            if (_editor.Text != text)
            {
                _editor.Text = text;
                _editor.Select(text.Length, text.Length);
            }
            SetStatus(NumericInputStatus.Valid);
        }
        finally { _synchronizing = false; }
    }

    private void SetStatus(NumericInputStatus status)
    {
        if (InputStatus != status) { SetValue(StatusKey, status); }
    }

    private void UpdateStatus() => SetStatus(_editor.Text == _displayedText
        ? NumericInputStatus.Valid : Parse(out _));

    private NumericInputStatus Parse(out double value)
    {
        string text = _editor.Text.Trim();
        NumberFormatInfo format = Culture.NumberFormat;
        bool incomplete = text.Length == 0 || text == format.PositiveSign || text == format.NegativeSign ||
            text == format.NumberDecimalSeparator || text == format.NegativeSign + format.NumberDecimalSeparator ||
            text == format.PositiveSign + format.NumberDecimalSeparator || IncompleteExponent(text);
        if (incomplete) { value = default; return NumericInputStatus.Incomplete; }
        if (!double.TryParse(text, NumberStyles.Float, Culture, out value) || !double.IsFinite(value))
        {
            return NumericInputStatus.Invalid;
        }
        return value < Minimum || value > Maximum ? NumericInputStatus.OutOfRange : NumericInputStatus.Valid;

        bool IncompleteExponent(string candidate)
        {
            int exponent = candidate.LastIndexOfAny(['e', 'E']);
            if (exponent <= 0 || !double.TryParse(candidate.AsSpan(0, exponent), NumberStyles.Float, Culture, out _))
            {
                return false;
            }
            string ending = candidate[(exponent + 1)..];
            return ending.Length == 0 || ending == format.NegativeSign || ending == format.PositiveSign;
        }
    }

    private CultureInfo Culture => CultureName is { Length: > 0 } name
        ? CultureInfo.GetCultureInfo(name) : CultureInfo.InvariantCulture;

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
        return kind is 'G' or 'F' or 'E' &&
            (format.Length == 1 || int.TryParse(format.AsSpan(1), NumberStyles.None,
                CultureInfo.InvariantCulture, out int precision) && precision <= 17);
    }

    private static Button MakeStepButton(string text, string name)
    {
        var button = new Button { Focusable = false, IsTabStop = false, AccessibleName = name, Content = new TextBlock { Text = text } };
        Styling.SetClasses(button, ["compact"]);
        return button;
    }
}
