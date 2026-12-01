using System.Globalization;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;

namespace PD.Controls;

public enum NumericInputStatus { Valid, Incomplete, Invalid, OutOfRange }

public sealed class NumericUpDown : RangeControl
{
    public static readonly Property<string?> CultureNameProperty = Property<string?>.Register<NumericUpDown>(
        nameof(CultureName), new(null, validate: IsCultureName));
    private static readonly PropertyKey<NumericInputStatus> StatusKey = Property<NumericInputStatus>
        .RegisterReadOnly<NumericUpDown>(nameof(InputStatus), new(NumericInputStatus.Valid, PropertyEffects.Render));
    public static readonly Property<NumericInputStatus> InputStatusProperty = StatusKey.Property;

    private readonly TextBox _editor;
    private readonly Button _up;
    private readonly Button _down;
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
        _editor.AddHandler(InputEvents.FocusGained, (_, _) => SetFocused(true), handledEventsToo: true);
        _editor.AddHandler(InputEvents.FocusLost, (_, _) =>
        {
            SetFocused(false);
            if (!CommitEdit()) { CancelEdit(); }
        }, handledEventsToo: true);
        _up.AddHandler(ButtonBase.ActivatedEvent, (_, _) => StepValue(Step));
        _down.AddHandler(ButtonBase.ActivatedEvent, (_, _) => StepValue(-Step));
        AddHandler(InputEvents.KeyPressed, KeyPressed);
    }

    public string? CultureName { get => GetValue(CultureNameProperty); set => SetValue(CultureNameProperty, value); }
    public NumericInputStatus InputStatus => GetValue(InputStatusProperty);
    public override bool TryFocus() => _editor.TryFocus();

    public bool CommitEdit()
    {
        if (!CanAdjust) { return false; }
        NumericInputStatus status = Parse(out double value);
        if (status != NumericInputStatus.Valid)
        {
            SetStatus(status);
            return false;
        }
        _ = SetGestureValue(value, snap: true);
        ResetEditor();
        return true;
    }

    public void CancelEdit() => ResetEditor();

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
        else if (change.Property == CultureNameProperty) { ResetEditor(); }
        else if (change.Property == MinimumProperty || change.Property == MaximumProperty) { UpdateStatus(); }
        else if (change.Property == AccessibleNameProperty) { _editor.AccessibleName = AccessibleName ?? "Numeric value"; }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (e.OriginalSource != _editor ||
            (e.Input.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) { return; }
        switch (e.Input.LogicalKey)
        {
            case Key.Enter: case Key.NumpadEnter: _ = CommitEdit(); break;
            case Key.Escape: CancelEdit(); break;
            case Key.Up: StepValue(Step); break;
            case Key.Down: StepValue(-Step); break;
            default: return;
        }
        e.Handled = true;
    }

    private void StepValue(double delta)
    {
        if (CanAdjust)
        {
            _ = Adjust(delta);
            ResetEditor();
        }
    }

    private void ResetEditor()
    {
        VerifyAccess();
        VerifyMutationAllowed();
        _synchronizing = true;
        try
        {
            string text = Value.ToString("R", Culture);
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

    private void UpdateStatus() => SetStatus(Parse(out _));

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

    private static bool IsCultureName(string? name)
    {
        if (name is null) { return true; }
        try { _ = CultureInfo.GetCultureInfo(name); return true; }
        catch (CultureNotFoundException) { return false; }
    }

    private static Button MakeStepButton(string text, string name) =>
        new() { Focusable = false, IsTabStop = false, AccessibleName = name, Content = new TextBlock { Text = text } };
}
