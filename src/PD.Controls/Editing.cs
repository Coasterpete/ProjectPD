// Ported from the legacy PD.Core runtime. These types are independent of any UI framework.
using System.Runtime.ExceptionServices;

namespace PD.Controls;

public sealed record EditAction(string Description, Action Undo, Action Redo);

public interface IEditSink
{
    void Record(EditAction action);
}

/// <summary>Thread-owned runtime history for already applied edits.</summary>
/// <remarks>Replay delegates must reject obsolete edits before changing state. Publish observer
/// notifications after returning from the replay delegate. Framework controls defer those
/// notifications through the interaction dispatcher.</remarks>
public sealed class EditHistory : IEditSink
{
    private readonly Thread _thread = Thread.CurrentThread;
    private readonly List<EditAction> _actions = [];
    private int _cursor;
    private bool _replaying;

    public EditHistory(int capacity = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Capacity = capacity;
    }

    public int Capacity { get; }
    public bool CanUndo { get { VerifyAccess(); return _cursor > 0; } }
    public bool CanRedo { get { VerifyAccess(); return _cursor < _actions.Count; } }
    public event EventHandler? Changed;

    public void Record(EditAction action)
    {
        VerifyChange();
        ArgumentNullException.ThrowIfNull(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(action.Description);
        ArgumentNullException.ThrowIfNull(action.Undo);
        ArgumentNullException.ThrowIfNull(action.Redo);
        _actions.RemoveRange(_cursor, _actions.Count - _cursor);
        _actions.Add(action);
        if (_actions.Count > Capacity) { _actions.RemoveAt(0); }
        _cursor = _actions.Count;
        Publish();
    }

    public bool Undo() => Replay(undo: true);
    public bool Redo() => Replay(undo: false);

    public void Clear()
    {
        VerifyChange();
        if (_actions.Count == 0) { return; }
        _actions.Clear();
        _cursor = 0;
        Publish();
    }

    private bool Replay(bool undo)
    {
        VerifyChange();
        if (undo ? !CanUndo : !CanRedo) { return false; }
        EditAction action = _actions[undo ? _cursor - 1 : _cursor];
        InteractionDispatch.Current.Run(() =>
        {
            _replaying = true;
            try
            {
                if (undo) { action.Undo(); }
                else { action.Redo(); }
                _cursor += undo ? -1 : 1;
            }
            finally { _replaying = false; }
            Publish();
        });
        return true;
    }

    private void Publish()
    {
        if (Changed is { } handlers) { InteractionDispatch.Current.Enqueue(() => handlers(this, EventArgs.Empty)); }
    }

    private void VerifyAccess()
    {
        if (_thread != Thread.CurrentThread) { throw new InvalidOperationException("The history belongs to another thread."); }
    }

    private void VerifyChange()
    {
        VerifyAccess();
        if (_replaying) { throw new InvalidOperationException("History cannot change during replay."); }
    }
}

public sealed class EditTransaction<T> : IDisposable
{
    private readonly Thread _thread = Thread.CurrentThread;
    private readonly IEqualityComparer<T> _comparer;
    private readonly string _description;
    private readonly Action<T> _apply;
    private readonly IEditSink? _sink;
    private bool _applying;

    public EditTransaction(string description, T original, Action<T> apply,
        IEditSink? sink = null, IEqualityComparer<T>? comparer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _apply = apply ?? throw new ArgumentNullException(nameof(apply));
        _description = description;
        _sink = sink;
        _comparer = comparer ?? EqualityComparer<T>.Default;
        Original = Current = original;
        IsActive = true;
    }

    public T Original { get; }
    public T Current { get; private set; }
    public bool IsActive { get; private set; }

    public bool Update(T value)
    {
        VerifyChange();
        if (!IsActive || _comparer.Equals(Current, value)) { return false; }
        Apply(value, cancel: false);
        return true;
    }

    public bool Commit()
    {
        VerifyChange();
        if (!IsActive) { return false; }
        IsActive = false;
        T before = Original;
        T after = Current;
        if (_comparer.Equals(before, after)) { return false; }
        Action<T> apply = _apply;
        // Framework replay delegates validate their target's current generation before applying.
        _sink?.Record(new(_description, () => apply(before), () => apply(after)));
        return true;
    }

    public bool Cancel()
    {
        VerifyChange();
        if (!IsActive) { return false; }
        if (_comparer.Equals(Current, Original)) { IsActive = false; return true; }
        Apply(Original, cancel: true);
        return true;
    }

    public void Dispose() => Cancel();

    private void Apply(T value, bool cancel)
    {
        InteractionDispatch.Current.Run(() =>
        {
            _applying = true;
            try
            {
                _apply(value);
                Current = value;
                if (cancel) { IsActive = false; }
            }
            finally { _applying = false; }
        });
    }

    private void VerifyChange()
    {
        if (_thread != Thread.CurrentThread || _applying)
        {
            throw new InvalidOperationException("An edit may change only on its owner thread outside its apply callback.");
        }
    }
}


internal static class CallbackFailures
{
    internal static void Record(ref Exception? primary, Exception failure)
    {
        if (primary is null)
        {
            primary = failure;
            return;
        }

        if (ReferenceEquals(primary, failure)) { return; }

        try
        {
            const string key = "PD.Controls.SecondaryFailures";
            if (primary.Data[key] is not List<Exception> secondary)
            {
                secondary = [];
                primary.Data[key] = secondary;
            }
            secondary.Add(failure);
        }
        catch { } // A diagnostic failure must not replace the original exception.
    }

    internal static void Throw(Exception? failure)
    {
        if (failure is not null) { ExceptionDispatchInfo.Throw(failure); }
    }
}

// A thread can own multiple trees. Use one drain so a callback cannot recurse through another tree.
internal sealed class InteractionDispatch
{
    private const int Limit = 256;
    [ThreadStatic] private static InteractionDispatch? s_current;

    private readonly Queue<Action> _pending = new();
    private int _protectedDepth;
    private int _admitted;
    private bool _draining;
    private Exception? _failure;

    internal static InteractionDispatch Current => s_current ??= new();

    internal void Admit()
    {
        if (_admitted == Limit)
        {
            throw new InvalidOperationException("The interaction cascade exceeded 256 operations.");
        }
        _admitted++;
    }

    internal void Enqueue(Action work)
    {
        _pending.Enqueue(work);
        Exception? failure = null;
        Drain(ref failure);
        CallbackFailures.Throw(failure);
    }

    internal void Enter() => _protectedDepth++;

    internal void Exit(ref Exception? failure)
    {
        _protectedDepth--;
        Drain(ref failure);
    }

    internal void Run(Action action)
    {
        Enter();
        Exception? failure = null;
        try { action(); }
        catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
        finally { Exit(ref failure); }
        CallbackFailures.Throw(failure);
    }

    internal void Record(Exception exception) => CallbackFailures.Record(ref _failure, exception);

    private void Drain(ref Exception? failure)
    {
        if (_draining || _protectedDepth != 0) { return; }

        _draining = true;
        try
        {
            while (_pending.TryDequeue(out Action? work))
            {
                try { work(); }
                catch (Exception exception) { Record(exception); }
            }
        }
        finally
        {
            _draining = false;
            _admitted = 0;
            if (_failure is { } exception) { CallbackFailures.Record(ref failure, exception); }
            _failure = null;
        }
    }
}


/// <summary>Old and new values of a committed ProjectPD control change.</summary>
public sealed class ValueChangedEventArgs<T> : EventArgs
{
    public ValueChangedEventArgs(T oldValue, T newValue) => (OldValue, NewValue) = (oldValue, newValue);
    public T OldValue { get; }
    public T NewValue { get; }
}
