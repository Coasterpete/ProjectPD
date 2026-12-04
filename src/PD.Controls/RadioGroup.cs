using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Themes;

namespace PD.Controls;

public sealed class RadioGroup
{
    private readonly Thread _thread = Thread.CurrentThread;
    private RadioButton? _selected;

    public RadioGroup() { }
    public RadioButton? SelectedButton { get { VerifyAccess(); return _selected; } }
    public event EventHandler<ValueChangedEventArgs<RadioButton?>>? SelectionChanged;

    public void ClearSelection() => Select(null);

    internal bool Select(RadioButton? button)
    {
        VerifyAccess();
        if (ReferenceEquals(_selected, button)) { return false; }
        if (button is not null && !ReferenceEquals(button.Group, this))
        {
            throw new ArgumentException("The button does not belong to this group.", nameof(button));
        }
        RadioButton? previous = _selected;
        var edits = new List<PropertyEdit>(2);
        if (previous is not null) { edits.Add(previous.CheckedEdit(false)); }
        if (button is not null) { edits.Add(button.CheckedEdit(true)); }
        InteractionDispatch dispatch = InteractionDispatch.Current;
        dispatch.Run(() => PropertyObject.ApplyEdits(edits, () =>
        {
            _selected = button;
            dispatch.Enqueue(() => Notify(previous, button));
        }));
        return true;
    }

    internal void SetSelection(RadioButton? button) => _selected = button;
    internal void Notify(RadioButton? previous, RadioButton? current) =>
        ControlEvents.Notify(SelectionChanged, this, previous, current);

    internal RadioButton[] EligibleMembers(VisualTree tree) =>
        (Visual.GetSubtree(tree.Root) ?? []).OfType<RadioButton>()
            .Where(button => ReferenceEquals(button.Group, this) && button.Focusable && button.IsInputEligible(tree))
            .OrderBy(button => button.TabIndex).ToArray();

    internal void VerifyAccess()
    {
        if (Thread.CurrentThread != _thread) { throw new InvalidOperationException("The group belongs to another thread."); }
    }
}

public sealed class RadioButton : ButtonBase
{
    private static readonly PropertyKey<bool> CheckedKey =
        Property<bool>.RegisterReadOnly<RadioButton>(nameof(IsChecked), new(false, PropertyEffects.Render));
    public static readonly Property<bool> IsCheckedProperty = CheckedKey.Property;
    private RadioGroup? _group;

    public RadioButton() => AddHandler(InputEvents.KeyPressed, TraverseGroup);

    public RadioGroup? Group
    {
        get { VerifyAccess(); return _group; }
        set
        {
            VerifyAccess();
            VerifyMutationAllowed();
            value?.VerifyAccess();
            RadioGroup? previous = _group;
            if (ReferenceEquals(previous, value)) { return; }
            bool selected = IsChecked;
            bool adopt = selected && value?.SelectedButton is null;
            var dispatch = InteractionDispatch.Current;
            dispatch.Run(() => ApplyEdits(selected == adopt ? [] : [CheckedEdit(adopt)], () =>
            {
                _group = value;
                if (previous?.SelectedButton == this)
                {
                    previous.SetSelection(null);
                    dispatch.Enqueue(() => previous.Notify(this, null));
                }
                if (adopt && value is not null)
                {
                    value.SetSelection(this);
                    dispatch.Enqueue(() => value.Notify(null, this));
                }
            }));
        }
    }

    public bool IsChecked => GetValue(IsCheckedProperty);
    public event EventHandler<ValueChangedEventArgs<bool>>? CheckedChanged;

    public bool TrySetChecked(bool value)
    {
        if (value == IsChecked) { return false; }
        if (_group is { } group) { return group.Select(value ? this : null); }
        SetValue(CheckedKey, value);
        return true;
    }

    internal PropertyEdit CheckedEdit(bool value) => PropertyEdit.Write(this, CheckedKey, value);

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.RadioButton;
    internal override StyleStates ControlStates => base.ControlStates | (IsChecked ? StyleStates.Checked : StyleStates.None);
    internal override bool AffectsValueCascade(PropertyDefinition property) =>
        property == IsCheckedProperty || base.AffectsValueCascade(property);

    internal override bool IsEligibleTabStop
    {
        get
        {
            if (!IsTabStop || _group is not { } group || Tree is not { } tree) { return IsTabStop; }
            RadioButton[] candidates = group.EligibleMembers(tree);
            RadioButton? selected = group.SelectedButton;
            return selected is { IsTabStop: true } && candidates.Contains(selected)
                ? ReferenceEquals(selected, this) : ReferenceEquals(candidates.FirstOrDefault(button => button.IsTabStop), this);
        }
    }

    protected override void OnActivate(ActivationOrigin origin) => _ = TrySetChecked(true);

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCheckedProperty)
        {
            ControlEvents.Notify(CheckedChanged, this, (bool)change.OldValue!, (bool)change.NewValue!);
        }
    }

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        Size2D size = base.MeasureContent(new(Remaining(available.Width, 20), available.Height));
        return new(size.Width + 20, Math.Max(14, size.Height));
    }

    protected override void ArrangeContent(Rect2D bounds) => base.ArrangeContent(Inset(bounds, new(20, 0, 0, 0)));

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds) =>
        ToggleButton.DrawIndicator(context, bounds, BorderBrush ?? IndicatorBrush, IndicatorBrush, IsChecked, ellipse: true);

    private void TraverseGroup(object? sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this) || _group is not { } group || Tree is not { } tree ||
            (e.Input.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) { return; }
        int direction = e.Input.LogicalKey switch { Key.Left or Key.Up => -1, Key.Right or Key.Down => 1, _ => 0 };
        if (direction == 0) { return; }
        RadioButton[] members = group.EligibleMembers(tree);
        int index = Array.IndexOf(members, this);
        if (index < 0) { return; }
        RadioButton next = members[SingleSelection.Offset(index, members.Length, direction, wrap: true)];
        e.Handled = true;
        if (next.TryFocus()) { _ = next.TrySetChecked(true); }
    }
}
