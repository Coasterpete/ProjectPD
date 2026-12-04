using System.Windows.Input;
using PD.Core;
using PD.Input;
using PD.Platform;

namespace PD.Controls;

public sealed class DelegateCommand : IControlCommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    public DelegateCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public static class ControlCommands
{
    public static IControlCommand FromCommand(ICommand command) =>
        new CommandAdapter(command ?? throw new ArgumentNullException(nameof(command)));

    private sealed class CommandAdapter(ICommand command) : IControlCommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add => command.CanExecuteChanged += value;
            remove => command.CanExecuteChanged -= value;
        }
        public bool CanExecute(object? parameter) => command.CanExecute(parameter);
        public void Execute(object? parameter) => command.Execute(parameter);
    }
}

public sealed class CommandRegistry
{
    private readonly DispatcherRegistry<string, IControlCommand> _commands;
    public CommandRegistry(IPlatformDispatcher dispatcher) => _commands = new(dispatcher, StringComparer.Ordinal);

    public IDisposable Register(string id, IControlCommand command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(command);
        return _commands.Add(id, command);
    }

    public IControlCommand GetRequired(string id) => TryGet(id, out var command) ? command! :
        throw new KeyNotFoundException($"No command is registered for '{id}'.");
    public bool TryGet(string id, out IControlCommand? command) => _commands.TryGet(id, out command);
    internal void Dispose() => _commands.Dispose();
}

public enum ShortcutKeyKind { Logical, Physical }
public readonly record struct ShortcutGesture(Key Key, KeyModifiers Modifiers, ShortcutKeyKind KeyKind = ShortcutKeyKind.Logical);
public sealed record ShortcutBinding(ShortcutGesture Gesture, IControlCommand Command, object? Parameter = null)
{
    public bool AllowRepeat { get; init; }
    public bool AllowInTextEditor { get; init; }
    public bool AllowInModal { get; init; }
}

public sealed class ShortcutActivatingEventArgs : EventArgs
{
    internal ShortcutActivatingEventArgs(ShortcutBinding binding) => Binding = binding;
    public ShortcutBinding Binding { get; }
    public bool Cancel { get; set; }
}

public enum CommandFailureStage { CanExecute, Execute }
public sealed class CommandFailedEventArgs : EventArgs
{
    internal CommandFailedEventArgs(IControlCommand command, object? parameter, CommandFailureStage stage, Exception exception) =>
        (Command, Parameter, Stage, Exception) = (command, parameter, stage, exception);
    public IControlCommand Command { get; }
    public object? Parameter { get; }
    public CommandFailureStage Stage { get; }
    public Exception Exception { get; }
}

internal sealed class Registration(Action dispose) : IDisposable
{
    private Action? _dispose = dispose;

    public void Dispose()
    {
        _dispose?.Invoke();
        _dispose = null;
    }
}

internal sealed class DispatcherRegistry<TKey, TValue>(IPlatformDispatcher dispatcher, IEqualityComparer<TKey>? comparer = null)
    : IDisposable where TKey : notnull where TValue : class
{
    private readonly Dictionary<TKey, TValue> _items = new(comparer);
    private bool _disposed;

    internal IDisposable Add(TKey key, TValue value)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_items.TryAdd(key, value)) { throw new ArgumentException($"'{key}' is already registered.", nameof(key)); }
        return new Registration(() =>
        {
            VerifyAccess();
            _items.Remove(key);
        });
    }

    internal bool TryGet(TKey key, out TValue? value)
    {
        VerifyAccess();
        return _items.TryGetValue(key, out value);
    }

    public void Dispose() { VerifyAccess(); _disposed = true; _items.Clear(); }
    private void VerifyAccess()
    {
        if (!dispatcher.CheckAccess()) { throw new InvalidOperationException("Use the owning dispatcher."); }
    }
}

public sealed partial class ControlRoot
{
    private readonly Dictionary<(Visual? Scope, ShortcutGesture Gesture), ShortcutBinding> _shortcuts = [];
    private const KeyModifiers ModifierMask = KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta;
    [ThreadStatic] private static HashSet<IControlCommand>? s_executing;

    internal Func<ShortcutGesture, ShortcutBinding?>? ApplicationShortcut { get; set; }
    internal bool IsModalShortcutScope { get; set; }
    public event EventHandler<ShortcutActivatingEventArgs>? ShortcutActivating;
    public event EventHandler<CommandFailedEventArgs>? CommandFailed;

    public IDisposable RegisterShortcut(ShortcutBinding binding, Visual? scope = null)
    {
        VerifyAccess();
        VerifyMutationAllowed();
        ShortcutGesture gesture = ValidateShortcut(binding);
        scope?.VerifyAccess();
        if (scope?.Tree is { } scoped && scoped.Root != this)
        {
            throw new ArgumentException("The scope belongs to a different root.", nameof(scope));
        }
        var key = (scope, gesture);
        if (!_shortcuts.TryAdd(key, binding)) { throw new ArgumentException("The scope already contains this shortcut.", nameof(binding)); }
        return new Registration(() =>
        {
            VerifyAccess();
            _shortcuts.Remove(key);
        });
    }

    internal static ShortcutGesture ValidateShortcut(ShortcutBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(binding.Command);
        var gesture = binding.Gesture;
        bool command = gesture.Modifiers is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift);
        bool function = gesture.Key is >= Key.F1 and <= Key.F12;
        bool allowed = command && (function || gesture.Key is >= Key.A and <= Key.Z or >= Key.Digit0 and <= Key.Digit9) ||
            gesture.Modifiers == KeyModifiers.None && function && gesture.Key != Key.F10;
        if (!allowed || !Enum.IsDefined(gesture.KeyKind))
        {
            throw new ArgumentException("The shortcut is outside the supported window shortcut set.", nameof(binding));
        }
        return gesture;
    }

    private bool RouteShortcut(KeyEventArgs args, bool application)
    {
        KeyInput input = args.Input;
        KeyModifiers modifiers = input.Modifiers & ModifierMask;
        var logical = new ShortcutGesture(input.LogicalKey, modifiers);
        var physical = new ShortcutGesture(input.PhysicalKey, modifiers, ShortcutKeyKind.Physical);
        bool editing = false;
        for (Visual? visual = args.OriginalSource; visual is not null; visual = visual.Parent)
        {
            editing |= visual is TextBox or NumericUpDown;
        }
        if (application)
        {
            var binding = ApplicationShortcut?.Invoke(logical) ?? ApplicationShortcut?.Invoke(physical);
            return binding is not null && (!IsModalShortcutScope || binding.AllowInModal) && Invoke(binding);
        }
        for (Visual? scope = args.OriginalSource; scope is not null; scope = scope.Parent)
        {
            if (scope.Tree == Tree && scope.IsEffectivelyEnabled && scope.Visibility == Visibility.Visible &&
                Find(scope) is { } scoped) { return Invoke(scoped); }
        }
        return Find(null) is { } window && Invoke(window);

        ShortcutBinding? Find(Visual? owner) => _shortcuts.GetValueOrDefault((owner, logical)) ??
            _shortcuts.GetValueOrDefault((owner, physical));

        bool Invoke(ShortcutBinding binding)
        {
            if (input.IsRepeat && !binding.AllowRepeat || editing && !binding.AllowInTextEditor) { return true; }
            if (!CanExecute(this, binding.Command, binding.Parameter)) { return true; }
            var activating = new ShortcutActivatingEventArgs(binding);
            ShortcutActivating?.Invoke(this, activating);
            if (!activating.Cancel && Tree is not null && Input?.IsKeyboardActive == true &&
                CanExecute(this, binding.Command, binding.Parameter))
            {
                args.Handled = true;
                Execute(this, binding.Command, binding.Parameter);
            }
            return true;
        }
    }

    internal static bool IsExecuting(IControlCommand? command) =>
        command is not null && s_executing?.Contains(command) == true;

    internal static bool CanExecute(ControlRoot? root, IControlCommand command, object? parameter)
    {
        try { return !IsExecuting(command) && command.CanExecute(parameter); }
        catch (Exception error)
        {
            Report(root, command, parameter, CommandFailureStage.CanExecute, error);
            throw;
        }
    }

    internal static void Execute(ControlRoot? root, IControlCommand command, object? parameter)
    {
        var executing = s_executing ??= new(ReferenceEqualityComparer.Instance);
        if (!executing.Add(command)) { return; }
        try { command.Execute(parameter); }
        catch (Exception error)
        {
            Report(root, command, parameter, CommandFailureStage.Execute, error);
            throw;
        }
        finally { executing.Remove(command); }
    }

    private static void Report(ControlRoot? root, IControlCommand command, object? parameter,
        CommandFailureStage stage, Exception error)
    {
        try { root?.CommandFailed?.Invoke(root, new(command, parameter, stage, error)); }
        catch (Exception diagnostic) { InteractionDispatch.Current.Record(diagnostic); }
    }
}
