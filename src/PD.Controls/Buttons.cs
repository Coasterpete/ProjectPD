using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Themes;

namespace PD.Controls;

public enum ActivationOrigin { Pointer, Keyboard, Programmatic }

public class ActivationEventArgs : RoutedEventArgs
{
    internal ActivationEventArgs(ActivationOrigin origin) => Origin = origin;
    public ActivationOrigin Origin { get; }
}

public sealed class ActivatingEventArgs : ActivationEventArgs
{
    internal ActivatingEventArgs(ActivationOrigin origin) : base(origin) { }
    public bool Cancel { get; set; }
}

public sealed class ValueChangedEventArgs<T> : EventArgs
{
    internal ValueChangedEventArgs(T oldValue, T newValue) => (OldValue, NewValue) = (oldValue, newValue);
    public T OldValue { get; }
    public T NewValue { get; }
}

internal static class ControlEvents
{
    internal static void Notify<T>(EventHandler<ValueChangedEventArgs<T>>? handlers, object owner,
        T previous, T current)
    {
        if (handlers is null || EqualityComparer<T>.Default.Equals(previous, current)) { return; }
        var args = new ValueChangedEventArgs<T>(previous, current);
        Exception? failure = null;
        foreach (EventHandler<ValueChangedEventArgs<T>> handler in handlers.GetInvocationList())
        {
            try { handler(owner, args); }
            catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        }
        CallbackFailures.Throw(failure);
    }
}

public interface IControlCommand
{
    event EventHandler? CanExecuteChanged;
    bool CanExecute(object? parameter);
    void Execute(object? parameter);
}

public abstract class ButtonBase : ContentControl
{
    private static readonly PropertyKey<bool> CommandUnavailable =
        Property<bool>.RegisterReadOnly<ButtonBase>("CommandUnavailable", new(false, PropertyEffects.Render));
    public static readonly RoutedEvent<ActivatingEventArgs> ActivatingEvent = new("Activating", RoutingStrategy.TunnelAndBubble);
    public static readonly RoutedEvent<ActivationEventArgs> ActivatedEvent = new("Activated", RoutingStrategy.Bubble);

    private IControlCommand? _command;
    private object? _parameter;
    private PointerId? _pointer;
    private bool _keyboardArmed;
    private IPlatformDispatcher? _commandDispatcher;
    private int _commandRefreshPosted;

    protected ButtonBase()
    {
        Focusable = true;
        AddHandler(InputEvents.PointerPressed, Press);
        AddHandler(InputEvents.PointerMoved, Move);
        AddHandler(InputEvents.PointerReleased, Release);
        AddHandler(InputEvents.PointerCanceled, (_, e) =>
        {
            if (_pointer == e.Sample.Id) { CancelGesture(); }
        }, handledEventsToo: true);
        AddHandler(InputEvents.PointerCaptureChanged, (_, e) =>
        {
            if (_pointer == e.PointerId && ReferenceEquals(e.Previous, this) && !ReferenceEquals(e.Current, this))
            {
                CancelGesture();
            }
        }, handledEventsToo: true);
        AddHandler(InputEvents.KeyPressed, KeyDown);
        AddHandler(InputEvents.KeyReleased, KeyUp);
        AddHandler(InputEvents.FocusLost, (_, _) => CancelGesture(), handledEventsToo: true);
    }

    public IControlCommand? Command
    {
        get { VerifyAccess(); return _command; }
        set
        {
            VerifyAccess();
            VerifyMutationAllowed();
            if (ReferenceEquals(_command, value)) { return; }
            if (Tree is not null && _command is { } previous) { previous.CanExecuteChanged -= CommandChanged; }
            _command = value;
            if (Tree is not null && value is not null) { value.CanExecuteChanged += CommandChanged; }
            RefreshCommand();
        }
    }

    public object? CommandParameter
    {
        get { VerifyAccess(); return _parameter; }
        set { VerifyAccess(); VerifyMutationAllowed(); _parameter = value; RefreshCommand(); }
    }

    public bool CanActivate() => IsEffectivelyEnabled &&
        (_command is null || ControlRoot.CanExecute(Root, _command, _parameter));

    public void RequestActivation() => RequestActivation(ActivationOrigin.Programmatic);
    protected virtual void OnActivate(ActivationOrigin origin) { }
    internal virtual bool TryHandleActivation(ActivationOrigin origin) => false;

    internal override StyleStates ControlStates =>
        base.ControlStates | (GetValue(CommandUnavailable.Property) ? StyleStates.CommandUnavailable : StyleStates.None);

    internal override bool AffectsValueCascade(PropertyDefinition property) =>
        property == CommandUnavailable.Property || base.AffectsValueCascade(property);

    protected override void OnAttachedToTree(VisualTree tree)
    {
        base.OnAttachedToTree(tree);
        Volatile.Write(ref _commandDispatcher, tree.Dispatcher);
        if (_command is { } command) { command.CanExecuteChanged += CommandChanged; }
        RefreshCommand();
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        try { if (_command is { } command) { command.CanExecuteChanged -= CommandChanged; } }
        finally
        {
            Volatile.Write(ref _commandDispatcher, null);
            _pointer = null;
            _keyboardArmed = false;
            base.OnDetachedFromTree(tree);
        }
    }

    private void Press(object? sender, PointerEventArgs e)
    {
        if (_pointer is not null || _keyboardArmed || e.ChangedButton != PointerButton.Primary ||
            !IsOwnedInput(e.OriginalSource) || !CanActivate() || Input is not { } input)
        {
            return;
        }
        _ = TryFocus();
        if (!input.TryCapturePointer(e.Sample.Id, this)) { return; }
        _pointer = e.Sample.Id;
        e.Handled = true;
        SetPressed(true);
    }

    private void Move(object? sender, PointerEventArgs e)
    {
        if (_pointer != e.Sample.Id || Input?.GetPointerState(e.Sample.Id) is not { } state) { return; }
        SetPressed(ReferenceEquals(state.Captured, this) && IsOwnedInput(state.Over) && CanActivate());
    }

    private void Release(object? sender, PointerEventArgs e)
    {
        if (_pointer != e.Sample.Id || e.ChangedButton != PointerButton.Primary) { return; }
        InputManager? input = Input;
        PointerState? state = input?.GetPointerState(e.Sample.Id);
        _pointer = null;
        e.Handled = true;
        try { SetPressed(false); }
        finally
        {
            if (state is { Captured: var capture } && ReferenceEquals(capture, this) &&
                e.Sample.Buttons != PointerButtons.None)
            {
                _ = input!.ReleasePointerCapture(e.Sample.Id, this);
            }
        }
        if (state is { Captured: var captured, Over: var over } && ReferenceEquals(captured, this) &&
            IsOwnedInput(over))
        {
            RequestActivation(ActivationOrigin.Pointer);
        }
    }

    private void KeyDown(object? sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this)) { return; }
        if (e.Input.LogicalKey == Key.Escape && (_pointer is not null || _keyboardArmed))
        {
            e.Handled = true;
            CancelGesture();
            return;
        }
        if (_pointer is not null || !CanActivate() ||
            (e.Input.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) { return; }
        if (e.Input.LogicalKey is Key.Enter or Key.NumpadEnter)
        {
            e.Handled = true;
            if (!e.Input.IsRepeat && !_keyboardArmed) { RequestActivation(ActivationOrigin.Keyboard); }
        }
        else if (e.Input.LogicalKey == Key.Space)
        {
            e.Handled = true;
            if (e.Input.IsRepeat) { return; }
            _keyboardArmed = true;
            SetPressed(true);
        }
    }

    private void KeyUp(object? sender, KeyEventArgs e)
    {
        if (!_keyboardArmed || e.Input.LogicalKey != Key.Space || !ReferenceEquals(e.OriginalSource, this)) { return; }
        _keyboardArmed = false;
        e.Handled = true;
        SetPressed(false);
        RequestActivation(ActivationOrigin.Keyboard);
    }

    private void CancelGesture()
    {
        PointerId? pointer = _pointer;
        _pointer = null;
        _keyboardArmed = false;
        try { SetPressed(false); }
        finally
        {
            if (pointer is PointerId id && Input?.GetPointerState(id)?.Captured == this)
            {
                _ = Input.ReleasePointerCapture(id, this);
            }
        }
    }

    private void RequestActivation(ActivationOrigin origin)
    {
        VerifyAccess();
        VerifyMutationAllowed();
        if (ControlRoot.IsExecuting(_command)) { return; }
        AttachmentStamp stamp = new(this);
        InteractionDispatch dispatch = InteractionDispatch.Current;
        dispatch.Admit();
        dispatch.Enqueue(() =>
        {
            if (!Eligible()) { return; }
            var args = new ActivatingEventArgs(origin);
            if (!DeliverInput(ActivatingEvent, args, requireVisible: origin != ActivationOrigin.Programmatic,
                stillEligible: () => stamp.IsCurrent && IsEffectivelyEnabled) || args.Cancel || !Eligible()) { return; }
            if (TryHandleActivation(origin)) { return; }
            OnActivate(origin);
            if (!Eligible()) { return; }
            if (_command is { } command) { ControlRoot.Execute(Root, command, _parameter); }
            if (stamp.IsCurrent) { RaiseEvent(ActivatedEvent, new ActivationEventArgs(origin)); }
        });

        bool Eligible() => stamp.IsCurrent && CanActivate() &&
            (origin == ActivationOrigin.Programmatic || (Tree is { } tree && IsInputEligible(tree)));
    }

    private void CommandChanged(object? sender, EventArgs e)
    {
        if (CheckAccess()) { RefreshCommand(); return; }
        var dispatcher = Volatile.Read(ref _commandDispatcher);
        if (dispatcher is null || Interlocked.Exchange(ref _commandRefreshPosted, 1) != 0) { return; }
        try
        {
            dispatcher.Post(() =>
            {
                Volatile.Write(ref _commandRefreshPosted, 0);
                if (ReferenceEquals(_commandDispatcher, dispatcher)) { RefreshCommand(); }
            });
        }
        catch (InvalidOperationException) { Volatile.Write(ref _commandRefreshPosted, 0); }
    }

    private void RefreshCommand()
    {
        VerifyAccess();
        bool unavailable = _command is { } command && !ControlRoot.CanExecute(Root, command, _parameter);
        if (unavailable != GetValue(CommandUnavailable.Property)) { SetValue(CommandUnavailable, unavailable); }
        if (unavailable) { CancelGesture(); }
    }
}

public sealed class Button : ButtonBase
{
    public Button() { }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Button;
}

internal enum ToggleMark { Check, Disclosure, None }

public class ToggleButton : ButtonBase
{
    internal static readonly Property<ToggleMark> MarkProperty = Appearance<ToggleButton, ToggleMark>(
        "Mark", ToggleMark.Check, PropertyEffects.Measure | PropertyEffects.Render, Enum.IsDefined);
    private const double IndicatorSlot = 20;
    public static readonly Property<bool> IsCheckedProperty =
        Property<bool>.Register<ToggleButton>(nameof(IsChecked), new(false, PropertyEffects.Render));

    public ToggleButton() { }
    public bool IsChecked { get => GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }
    public event EventHandler<ValueChangedEventArgs<bool>>? CheckedChanged;

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.ToggleButton;
    internal override StyleStates ControlStates => base.ControlStates | (IsChecked ? StyleStates.Checked : StyleStates.None);
    internal override bool AffectsValueCascade(PropertyDefinition property) =>
        property == IsCheckedProperty || base.AffectsValueCascade(property);

    protected override void OnActivate(ActivationOrigin origin) =>
        _ = EditValue(IsCheckedProperty, !IsChecked, BindingEditStage.Commit, out _);

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCheckedProperty)
        {
            ControlEvents.Notify(CheckedChanged, this, (bool)change.OldValue!, (bool)change.NewValue!);
        }
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        switch (GetValue(MarkProperty))
        {
            case ToggleMark.Check:
                DrawIndicator(context, bounds, BorderBrush ?? IndicatorBrush, IndicatorBrush, IsChecked, ellipse: false);
                break;
            case ToggleMark.Disclosure when IndicatorBrush is { } ink:
                (IsChecked ? StrokeGlyph.ChevronDown : StrokeGlyph.ChevronRight).Draw(context,
                    new(bounds.X, bounds.Y, Math.Min(14, bounds.Width), bounds.Height), ink, 8);
                break;
        }
    }

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        double indicator = MarkWidth();
        Size2D size = base.MeasureContent(new(Remaining(available.Width, indicator), available.Height));
        return new(size.Width + indicator, indicator == 0 ? size.Height : Math.Max(14, size.Height));
    }

    protected override void ArrangeContent(Rect2D bounds) => base.ArrangeContent(Inset(bounds, new(MarkWidth(), 0, 0, 0)));

    private double MarkWidth() => GetValue(MarkProperty) switch
    {
        ToggleMark.None => 0,
        ToggleMark.Disclosure => 17,
        _ => IndicatorSlot
    };

    internal static void DrawIndicator(DrawingContext context, Rect2D bounds, DrawingBrush? outline, DrawingBrush? indicator,
        bool check, bool ellipse)
    {
        DrawingBrush? brush = check ? indicator ?? outline : outline;
        if (brush is null) { return; }
        double size = Math.Min(14, Math.Min(bounds.Width, bounds.Height));
        if (size < 4) { return; }
        var box = new Rect2D(bounds.X, bounds.Y + (bounds.Height - size) / 2, size, size);
        var inset = Inset(box, new(.6));
        if (ellipse)
        {
            context.StrokeEllipse(new(inset), brush, new(1.2));
            if (check) { context.FillEllipse(new(Inset(box, new(size * .25))), brush); }
        }
        else
        {
            double radius = Math.Min(2.5, inset.Width / 2);
            context.StrokeRoundedRectangle(new(inset, new(radius, radius)), brush, new(1.2));
            if (check) { StrokeGlyph.Check.Draw(context, Inset(box, new(2.5)), brush, 9); }
        }
    }
}

public sealed class CheckBox : ToggleButton
{
    public CheckBox() { }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.CheckBox;
}
