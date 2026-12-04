using System.ComponentModel;
using System.Runtime.CompilerServices;
using PD.Platform;

namespace PD.Core;

public enum BindingMode { OneTime, OneWay, TwoWay, OneWayToSource }
public enum BindingUpdateTrigger { PropertyChanged, EditCommit, FocusLost, Explicit }
public enum BindingEditStage { Change, Commit, FocusLost }
public enum BindingUpdateResult { Applied, Unchanged, Pending, Unavailable, Rejected }
public enum BindingFailureKind { Unavailable, SourceRead, SourceWrite, Conversion, TargetValidation, Feedback }

public sealed record BindingDiagnostic(BindingFailureKind Kind, PropertyDefinition Property,
    string Message, Exception? Exception = null);

public interface IBindingConverter<TSource, TTarget>
{
    bool TryConvert(TSource value, out TTarget result);
    bool TryConvertBack(TTarget value, out TSource result);
}

public sealed record BindingOptions<T>(BindingMode Mode = BindingMode.OneWay,
    BindingUpdateTrigger UpdateTrigger = BindingUpdateTrigger.PropertyChanged)
{
    public bool HasFallbackValue { get; init; }
    public T? FallbackValue { get; init; }
    public bool HasNullValue { get; init; }
    public T? NullValue { get; init; }
}

public sealed class BindingSource<T>
{
    internal readonly record struct Reading(bool Available, T Value, Func<T, bool>? Write);
    private readonly Func<BindingObservation, Reading> _read;
    internal bool CanWrite { get; }

    private BindingSource(Func<BindingObservation, Reading> read, bool canWrite)
    {
        _read = read;
        CanWrite = canWrite;
    }

    internal Reading Read(BindingObservation observation) => _read(observation);

    public static BindingSource<T> From<TModel>(TModel model, string propertyName,
        Func<TModel, T> read, Func<TModel, T, bool>? tryWrite = null) where TModel : class
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentNullException.ThrowIfNull(read);
        return new(observation =>
        {
            observation.Observe(model, propertyName);
            return new(true, read(model), tryWrite is null ? null : value => tryWrite(model, value));
        }, tryWrite is not null);
    }

    public static BindingSource<T> FromProperty(PropertyObject owner, Property<T> property)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(property);
        if (!property.TargetType.IsInstanceOfType(owner))
        {
            throw new ArgumentException("The source property does not apply to its owner.", nameof(property));
        }
        return new(observation =>
        {
            observation.Observe(owner, property);
            return new(true, (T)owner.ReadUnanimated(property).Value!, property.IsReadOnly ? null : value =>
            {
                owner.SetValue(property, value);
                return true;
            });
        }, !property.IsReadOnly);
    }

    public BindingSource<TNext> Select<TNext>(string propertyName, Func<T, TNext> read,
        Func<T, TNext, bool>? tryWrite = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        ArgumentNullException.ThrowIfNull(read);
        return new(observation =>
        {
            Reading parent = _read(observation);
            if (!parent.Available || parent.Value is not { } instance) { return default; }
            observation.Observe(instance, propertyName);
            return new(true, read(instance), tryWrite is null ? null : value => tryWrite(instance, value));
        }, tryWrite is not null);
    }
}

internal sealed class BindingObservation(Action changed) : IDisposable
{
    private static readonly ConditionalWeakTable<INotifyPropertyChanged, ModelNotifications> Models = new();
    private readonly List<Subscription> _subscriptions = [];
    private int _revision;

    internal void Begin() => _revision++;

    internal void Observe(object model, string name)
    {
        if (model is not INotifyPropertyChanged source || Reuse(model, name)) { return; }
        Action unsubscribe = Models.GetValue(source, static value => new(value)).Add(name, changed);
        _subscriptions.Add(new(model, name, unsubscribe, _revision));
    }

    internal void Observe(PropertyObject source, PropertyDefinition property)
    {
        if (Reuse(source, property)) { return; }
        void Handler(PropertyObject _, PropertyChange args) { if (args.Property == property) { changed(); } }
        source.PropertyChanged += Handler;
        _subscriptions.Add(new(source, property, () => source.PropertyChanged -= Handler, _revision));
    }

    internal void Trim() => RemoveUnused(all: false);
    public void Dispose() => RemoveUnused(all: true);

    private bool Reuse(object owner, object member)
    {
        foreach (var entry in _subscriptions)
        {
            if (ReferenceEquals(entry.Owner, owner) && Equals(entry.Member, member))
            {
                entry.Revision = _revision;
                return true;
            }
        }
        return false;
    }

    private void RemoveUnused(bool all)
    {
        Exception? failure = null;
        for (int index = _subscriptions.Count - 1; index >= 0; index--)
        {
            var entry = _subscriptions[index];
            if (!all && entry.Revision == _revision) { continue; }
            _subscriptions.RemoveAt(index);
            try { entry.Unsubscribe(); }
            catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
        }
        CallbackFailures.Throw(failure);
    }

    private sealed class Subscription(object owner, object member, Action unsubscribe, int revision)
    {
        internal object Owner { get; } = owner;
        internal object Member { get; } = member;
        internal Action Unsubscribe { get; } = unsubscribe;
        internal int Revision { get; set; } = revision;
    }

    private sealed class ModelNotifications(INotifyPropertyChanged source)
    {
        private readonly Dictionary<string, LinkedList<Action>> _listeners = new(StringComparer.Ordinal);

        internal Action Add(string name, Action callback)
        {
            lock (_listeners)
            {
                if (_listeners.Count == 0) { source.PropertyChanged += Changed; }
                if (!_listeners.TryGetValue(name, out var group)) { _listeners.Add(name, group = new()); }
                LinkedListNode<Action> node = group.AddLast(callback);
                return () => Remove(name, node);
            }
        }

        private void Remove(string name, LinkedListNode<Action> node)
        {
            lock (_listeners)
            {
                if (!_listeners.TryGetValue(name, out var group) || node.List != group) { return; }
                group.Remove(node);
                if (group.Count == 0) { _listeners.Remove(name); }
                if (_listeners.Count == 0) { source.PropertyChanged -= Changed; }
            }
        }

        private void Changed(object? sender, PropertyChangedEventArgs args)
        {
            Action[] callbacks;
            lock (_listeners)
            {
                callbacks = string.IsNullOrEmpty(args.PropertyName)
                    ? [.. _listeners.Values.SelectMany(group => group)]
                    : _listeners.TryGetValue(args.PropertyName, out var group) ? [.. group] : [];
            }
            foreach (Action callback in callbacks) { callback(); }
        }
    }
}

public abstract class BindingHandle : IDisposable
{
    private static readonly ConditionalWeakTable<IPlatformDispatcher, PendingUpdates> Queues = new();
    private BindingObservation? _observation;
    private bool _active;
    private bool _disposed;
    private bool _latched;
    private bool _updating;
    private bool _afterUpdate;
    internal bool OwnsValue { get; private set; }
    private int _generation;
    private PropertyValueLayer _pending;
    private BindingDiagnostic? _diagnostic;
    private EventHandler? _diagnosticChanged;

    internal BindingHandle(PropertyObject owner, PropertyDefinition property, IPlatformDispatcher dispatcher,
        BindingMode mode, BindingUpdateTrigger trigger)
    {
        Owner = owner;
        Property = property;
        Dispatcher = dispatcher;
        Mode = mode;
        Trigger = trigger;
    }

    internal PropertyObject Owner { get; }
    internal PropertyDefinition Property { get; }
    internal IPlatformDispatcher Dispatcher { get; }
    internal BindingMode Mode { get; }
    internal BindingUpdateTrigger Trigger { get; }
    internal bool CanWrite => Mode is BindingMode.TwoWay or BindingMode.OneWayToSource;
    internal bool HasPending => _pending.HasValue;
    public BindingDiagnostic? Diagnostic { get { Owner.VerifyAccess(); return _diagnostic; } }
    public event EventHandler? DiagnosticChanged
    {
        add { Owner.VerifyAccess(); _diagnosticChanged += value; }
        remove { Owner.VerifyAccess(); _diagnosticChanged -= value; }
    }

    internal abstract BindingUpdateResult ReadAndPublish(BindingObservation observation, out bool latch);
    internal abstract BindingUpdateResult Write(BindingObservation observation, object? value);

    public BindingUpdateResult UpdateTarget()
    {
        Owner.VerifyAccess();
        if (!_active || _disposed || Mode == BindingMode.OneWayToSource) { return BindingUpdateResult.Unavailable; }
        if (_latched) { return BindingUpdateResult.Unchanged; }
        if (VisualTree.IsPreparingOnThread)
        {
            QueueUpdate(Volatile.Read(ref _generation));
            return BindingUpdateResult.Pending;
        }
        if (_updating) { _afterUpdate = true; return BindingUpdateResult.Pending; }
        _updating = true;
        int generation = _generation;
        try
        {
            BindingUpdateResult result = ReadAndPublish(Observe(generation), out bool latch);
            if (generation == _generation && latch && Mode == BindingMode.OneTime)
            {
                _latched = true;
                Unsubscribe();
            }
            return result;
        }
        finally { FinishUpdate(generation); }
    }

    public BindingUpdateResult UpdateSource()
    {
        Owner.VerifyAccess();
        if (!_active || _disposed || !CanWrite) { return BindingUpdateResult.Unavailable; }
        if (!_pending.HasValue) { return BindingUpdateResult.Unchanged; }
        if (_updating || VisualTree.IsPreparingOnThread) { return BindingUpdateResult.Pending; }

        object? value = _pending.Value;
        _pending = default;
        _updating = true;
        int generation = _generation;
        BindingUpdateResult result = BindingUpdateResult.Rejected;
        try
        {
            if (!Owner.TryPrepareBindingEdit(Property, value, out string? error))
            {
                return Fail(BindingFailureKind.TargetValidation, error!, BindingUpdateResult.Rejected);
            }
            result = Write(Observe(generation), value);
            if (generation != _generation || !_active) { return result; }
            if (result == BindingUpdateResult.Applied && Mode == BindingMode.OneWayToSource)
            {
                PropertyObject.ApplyEdits([new(Owner, Property, value)]);
                Unsubscribe();
            }
        }
        finally
        {
            if (generation == _generation) { _afterUpdate = result == BindingUpdateResult.Applied && Mode == BindingMode.TwoWay; }
            FinishUpdate(generation);
        }
        return result;
    }

    public void CancelPendingEdit()
    {
        Owner.VerifyAccess();
        _pending = default;
    }

    public void Dispose()
    {
        Owner.VerifyAccess();
        if (_disposed) { return; }
        Owner.ReleaseBinding(this);
    }

    internal void Terminate()
    {
        _disposed = true;
        _diagnosticChanged = null;
        Suspend();
    }

    internal void Suspend()
    {
        _active = false;
        _pending = default;
        _afterUpdate = false;
        Interlocked.Increment(ref _generation);
        if (Queues.TryGetValue(Dispatcher, out var updates)) { updates.Forget(this); }
        Unsubscribe();
    }

    internal void Resume()
    {
        if (_disposed || _active || Owner is Visual visual && visual.Tree?.Dispatcher != Dispatcher) { return; }
        _active = true;
        if (_latched || Mode == BindingMode.OneWayToSource) { return; }
        if (_updating) { QueueUpdate(_generation); }
        else { _ = UpdateTarget(); }
    }

    internal void ChangeSource(Action install)
    {
        Owner.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        bool resume = _active;
        Suspend();
        _latched = false;
        OwnsValue = false;
        install();
        if (resume) { Resume(); }
        if (!OwnsValue && ReferenceEquals(Owner.GetBinding(Property), this)) { Owner.ClearBoundValue(Property); }
    }

    internal BindingUpdateResult Edit<T>(Property<T> property, T value, BindingEditStage stage, out string? error)
    {
        if (!CanWrite || !_active)
        {
            error = "The binding cannot accept an edit.";
            return BindingUpdateResult.Rejected;
        }
        if (!Owner.TryPrepareBindingEdit(property, value, out error))
        {
            CancelPendingEdit();
            return Fail(BindingFailureKind.TargetValidation, error!, BindingUpdateResult.Rejected);
        }
        if (PropertyObject.RuntimeValuesEqual(property, Owner.ReadUnanimated(property).Value, value))
        {
            _pending = default;
            return BindingUpdateResult.Unchanged;
        }
        _pending = new(true, value);
        bool submit = Trigger == BindingUpdateTrigger.PropertyChanged ||
            Trigger == BindingUpdateTrigger.EditCommit && stage != BindingEditStage.Change ||
            Trigger == BindingUpdateTrigger.FocusLost && stage == BindingEditStage.FocusLost;
        if (!submit) { return BindingUpdateResult.Pending; }
        BindingUpdateResult result = UpdateSource();
        error = result is BindingUpdateResult.Rejected or BindingUpdateResult.Unavailable ? Diagnostic?.Message : null;
        return result;
    }

    internal bool IsCurrent(BindingObservation observation) =>
        !_disposed && _active && ReferenceEquals(_observation, observation) &&
        ReferenceEquals(Owner.GetBinding(Property), this);

    internal bool TryPublish(BindingObservation observation, object? value, out string? error)
    {
        if (!IsCurrent(observation))
        {
            error = "The binding source changed during this update.";
            return false;
        }
        if (!Owner.TrySetBoundValue(Property, value, out error)) { return false; }
        if (IsCurrent(observation)) { OwnsValue = true; }
        return true;
    }

    internal void SetDiagnostic(BindingDiagnostic? diagnostic)
    {
        if (_diagnostic == diagnostic) { return; }
        _diagnostic = diagnostic;
        _diagnosticChanged?.Invoke(this, EventArgs.Empty);
    }

    internal BindingUpdateResult Fail(BindingFailureKind kind, string message, BindingUpdateResult result,
        Exception? error = null)
    {
        SetDiagnostic(new(kind, Property, message, error));
        return result;
    }

    private BindingObservation Observe(int generation)
    {
        BindingObservation observation = _observation ??= new(() => Changed(generation));
        observation.Begin();
        return observation;
    }

    private void Unsubscribe()
    {
        BindingObservation? previous = _observation;
        _observation = null;
        previous?.Dispose();
    }

    private void Changed(int generation)
    {
        if (generation != Volatile.Read(ref _generation)) { return; }
        if (Dispatcher.CheckAccess() && _updating) { _afterUpdate = true; return; }
        QueueUpdate(generation);
    }

    private void QueueUpdate(int generation) => Queues.GetValue(Dispatcher, static key => new(key))
        .Enqueue(this, generation);

    private void FinishUpdate(int generation)
    {
        _updating = false;
        if (generation == _generation) { _observation?.Trim(); }
        if (!_afterUpdate) { return; }
        _afterUpdate = false;
        if (!_active || _latched || generation != _generation) { return; }
        var dispatch = InteractionDispatch.Current;
        dispatch.Admit();
        dispatch.Enqueue(() =>
        {
            if (generation == _generation) { _ = UpdateTarget(); }
        });
    }

    private sealed class PendingUpdates(IPlatformDispatcher dispatcher)
    {
        private readonly Dictionary<BindingHandle, int> _pending = [];
        private bool _posted;

        internal void Enqueue(BindingHandle handle, int generation)
        {
            lock (_pending)
            {
                _pending[handle] = generation;
                if (_posted) { return; }
                _posted = true;
                try { dispatcher.Post(Drain); }
                catch (InvalidOperationException)
                {
                    _posted = false;
                    _pending.Clear();
                }
            }
        }

        internal void Forget(BindingHandle handle)
        {
            lock (_pending) { _pending.Remove(handle); }
        }

        private void Drain()
        {
            KeyValuePair<BindingHandle, int>[] current;
            lock (_pending)
            {
                current = [.. _pending];
                _pending.Clear();
                _posted = false;
            }
            Exception? failure = null;
            foreach (var (handle, generation) in current)
            {
                try { if (handle._generation == generation) { _ = handle.UpdateTarget(); } }
                catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
            }
            CallbackFailures.Throw(failure);
        }
    }
}

public sealed class BindingHandle<TSource> : BindingHandle
{
    private BindingSource<TSource> _source;
    private readonly Func<BindingHandle<TSource>, BindingObservation, (BindingUpdateResult Result, bool Latch)> _read;
    private readonly Func<BindingHandle<TSource>, BindingObservation, object?, BindingUpdateResult> _write;

    internal BindingHandle(PropertyObject owner, PropertyDefinition property, IPlatformDispatcher dispatcher,
        BindingSource<TSource> source, BindingMode mode, BindingUpdateTrigger trigger,
        Func<BindingHandle<TSource>, BindingObservation, (BindingUpdateResult, bool)> read,
        Func<BindingHandle<TSource>, BindingObservation, object?, BindingUpdateResult> write)
        : base(owner, property, dispatcher, mode, trigger)
    {
        _source = source;
        _read = read;
        _write = write;
    }

    public void ReplaceSource(BindingSource<TSource> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (CanWrite && !source.CanWrite) { throw new ArgumentException("The binding requires a write accessor.", nameof(source)); }
        ChangeSource(() => _source = source);
    }

    internal BindingSource<TSource>.Reading Read(BindingObservation observation) => _source.Read(observation);

    internal override BindingUpdateResult ReadAndPublish(BindingObservation observation, out bool latch)
    {
        var result = _read(this, observation);
        latch = result.Latch;
        return result.Result;
    }

    internal override BindingUpdateResult Write(BindingObservation observation, object? value) =>
        _write(this, observation, value);
}
