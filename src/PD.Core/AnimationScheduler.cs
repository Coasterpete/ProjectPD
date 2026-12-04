using PD.Geometry;
using PD.Platform;
using PD.Rendering;

namespace PD.Core;

public enum AnimationFill { Release, Hold }
public enum AnimationOutcome { Completed, Cancelled, Superseded, TargetDetached, Faulted }

public sealed record AnimationOptions(TimeSpan Duration)
{
    public TimeSpan Delay { get; init; }
    public EasingFunction? Easing { get; init; }
    public int Iterations { get; init; } = 1;
    public bool AutoReverse { get; init; }
    public AnimationFill Fill { get; init; }
}

public sealed class AnimationPlayback : IDisposable
{
    private readonly TaskCompletionSource<AnimationOutcome> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action<AnimationOutcome>? _cancel;

    internal AnimationPlayback(Action<AnimationOutcome> cancel) => _cancel = cancel;

    public Task<AnimationOutcome> Completion => _completion.Task;
    public Exception? Failure { get; private set; }
    public void Cancel() => _cancel?.Invoke(AnimationOutcome.Cancelled);
    public void Dispose() => Cancel();

    internal void Finish(AnimationOutcome outcome, Exception? failure = null, bool hold = false)
    {
        if (!hold) { _cancel = null; }
        if (_completion.Task.IsCompleted) { return; }
        Failure = failure;
        _completion.TrySetResult(outcome);
    }
}

public sealed class AnimationScheduler : IDisposable
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(1000d / 60);
    private static readonly TimeSpan MaximumTimerDelay = TimeSpan.FromDays(1);
    private readonly IPlatformDispatcher _dispatcher;
    private readonly TimeProvider _clock;
    private readonly ITimer _timer;
    private readonly Dictionary<(Visual Target, PropertyDefinition Property), Entry> _entries = [];
    private readonly HashSet<VisualTree> _suspended = [];
    private bool _motionEnabled = true;
    private bool _disposed;
    private int _posted;

    public AnimationScheduler(IPlatformDispatcher dispatcher, TimeProvider? clock = null)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        VerifyAccess();
        _clock = clock ?? TimeProvider.System;
        _timer = _clock.CreateTimer(_ => QueueTick(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public bool MotionEnabled
    {
        get { VerifyAccess(); return _motionEnabled; }
        set
        {
            VerifyLive();
            if (_motionEnabled == value) { return; }
            _motionEnabled = value;
            Tick();
        }
    }

    public AnimationPlayback Start<T>(Visual target, Property<T> property, T from, T to, AnimationOptions options) =>
        Start(target, property, from, to, options, transition: false)!;

    internal AnimationPlayback? Start<T>(Visual target, Property<T> property, T from, T to,
        AnimationOptions options, bool transition)
    {
        VerifyLive();
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(options);
        if (target.Tree is not { } tree || tree.Dispatcher != _dispatcher ||
            !property.TargetType.IsInstanceOfType(target) || property.IsReadOnly || !property.Metadata.IsAnimatable)
        {
            throw new ArgumentException("Use a compatible animatable property on an attached visual.", nameof(property));
        }
        if (options.Duration <= TimeSpan.Zero || options.Delay < TimeSpan.Zero || options.Iterations < 1 ||
            !Enum.IsDefined(options.Fill))
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
        var key = (target, (PropertyDefinition)property);
        if (transition && _entries.TryGetValue(key, out var explicitEntry) && !explicitEntry.IsTransition) { return null; }
        Func<double, object?> interpolate = CreateInterpolator(property, from, to);
        PropertyObject.Validate(() =>
        {
            property.ValidateFor(target, from, true);
            property.ValidateFor(target, to, true);
        });

        var entry = new Entry(target, property, tree, options, interpolate, _clock.GetTimestamp(), transition);
        entry.Playback = new(outcome => Remove(entry, outcome));
        entry.OnAttachment = attached =>
        {
            if (!attached) { Remove(entry, AnimationOutcome.TargetDetached); }
        };
        _entries.Remove(key, out Entry? previous);
        if (previous is not null) { Complete(previous, AnimationOutcome.Superseded); }
        _entries[key] = entry;
        target.RuntimeAttachmentChanged += entry.OnAttachment;
        try
        {
            if (options.Delay > TimeSpan.Zero && previous is not null && _motionEnabled)
            {
                PropertyObject.ApplyEdits([entry.Restore()]);
            }
            Tick();
        }
        catch
        {
            Remove(entry, AnimationOutcome.Faulted);
            throw;
        }
        return entry.Playback;
    }

    public void SetSuspended(VisualTree tree, bool suspended)
    {
        VerifyLive();
        ArgumentNullException.ThrowIfNull(tree);
        if (tree.Dispatcher != _dispatcher) { throw new ArgumentException("The tree uses a different dispatcher.", nameof(tree)); }
        if (suspended && _suspended.Add(tree)) { ArmTimer(); }
        if (!suspended && _suspended.Remove(tree)) { Tick(); }
    }

    public void Dispose()
    {
        VerifyAccess();
        if (_disposed) { return; }
        _disposed = true;
        _timer.Dispose();
        Entry[] entries = [.. _entries.Values];
        _entries.Clear();
        _suspended.Clear();
        try { PropertyObject.ApplyEdits(entries.Select(entry => entry.Restore()).ToArray()); }
        finally { foreach (Entry entry in entries) { Complete(entry, AnimationOutcome.Cancelled); } }
    }

    private void QueueTick()
    {
        if (Interlocked.Exchange(ref _posted, 1) != 0) { return; }
        try
        {
            _dispatcher.Post(() =>
            {
                Volatile.Write(ref _posted, 0);
                if (!_disposed) { Tick(); }
            });
        }
        catch (InvalidOperationException) { Volatile.Write(ref _posted, 0); }
    }

    private void Tick()
    {
        if (VisualTree.IsPreparingOnThread) { QueueTick(); return; }
        long now = _clock.GetTimestamp();
        List<(Entry Entry, PropertyEdit Edit, bool Done, Exception? Error)> changes = [];
        foreach (Entry entry in _entries.Values.ToArray())
        {
            if (entry.Held || _motionEnabled && _suspended.Contains(entry.Tree)) { continue; }
            double elapsed = (_clock.GetElapsedTime(entry.StartTime, now) - entry.Options.Delay).TotalSeconds;
            if (_motionEnabled && elapsed < 0) { continue; }
            double cycles = elapsed / entry.Options.Duration.TotalSeconds;
            int legs = entry.Options.AutoReverse ? 2 : 1;
            bool done = !_motionEnabled || cycles >= (double)entry.Options.Iterations * legs;
            double position = done ? entry.Options.AutoReverse ? 0 : 1 : cycles - Math.Floor(cycles);
            bool reverse = !done && legs == 2 && Math.Floor(cycles) % 2 == 1;
            try
            {
                if (position is > 0 and < 1 && entry.Options.Easing is { } easing)
                {
                    position = easing.Evaluate(position).Value;
                    if (!double.IsFinite(position)) { throw new InvalidOperationException("The easing value is not finite."); }
                    position = Math.Clamp(position, 0, 1);
                }
                if (reverse) { position = 1 - position; }
                PropertyEdit edit = done && entry.Options.Fill == AnimationFill.Release ? entry.Restore()
                    : new(entry.Target, entry.Property, entry.Interpolate(position), Layer: PropertyValueSource.Animation);
                changes.Add((entry, edit, done, null));
            }
            catch (Exception error) { changes.Add((entry, entry.Restore(), true, error)); }
        }
        changes.RemoveAll(change => _entries.GetValueOrDefault(change.Entry.Key) != change.Entry);
        if (changes.Count == 0) { ArmTimer(); return; }

        var batch = new PropertyObject.PropertyBatch();
        try { batch.Prepare(changes.Select(change => change.Edit).ToArray()); }
        catch (ArgumentException error)
        {
            foreach (var change in changes) { Remove(change.Entry, AnimationOutcome.Faulted, error); }
            ArmTimer();
            return;
        }
        batch.Commit(() =>
        {
            foreach (var change in changes)
            {
                if (!change.Done || _entries.GetValueOrDefault(change.Entry.Key) != change.Entry) { continue; }
                bool hold = change.Error is null && change.Entry.Options.Fill == AnimationFill.Hold;
                if (hold) { change.Entry.Held = true; }
                else { _entries.Remove(change.Entry.Key); }
                Complete(change.Entry, change.Error is null ? AnimationOutcome.Completed : AnimationOutcome.Faulted,
                    change.Error, hold);
            }
        }, admit: batch.HasEdits);
        ArmTimer();
    }

    private void Remove(Entry entry, AnimationOutcome outcome, Exception? error = null)
    {
        VerifyAccess();
        if (_entries.GetValueOrDefault(entry.Key) != entry) { return; }
        var batch = new PropertyObject.PropertyBatch();
        batch.Prepare([entry.Restore()]);
        try
        {
            batch.Commit(() =>
            {
                _entries.Remove(entry.Key);
                Complete(entry, outcome, error);
            }, admit: batch.HasEdits);
        }
        finally { if (!_disposed) { ArmTimer(); } }
    }

    private static void Complete(Entry entry, AnimationOutcome outcome, Exception? error = null, bool hold = false)
    {
        if (!hold) { entry.Target.RuntimeAttachmentChanged -= entry.OnAttachment; }
        entry.Playback.Finish(outcome, error, hold);
    }

    private void ArmTimer()
    {
        if (_disposed) { return; }
        TimeSpan due = Timeout.InfiniteTimeSpan;
        long now = _clock.GetTimestamp();
        foreach (Entry entry in _entries.Values)
        {
            if (entry.Held || _suspended.Contains(entry.Tree)) { continue; }
            TimeSpan untilStart = entry.Options.Delay - _clock.GetElapsedTime(entry.StartTime, now);
            TimeSpan next = untilStart > TimeSpan.Zero ? Min(untilStart, MaximumTimerDelay) : FrameInterval;
            if (due == Timeout.InfiniteTimeSpan || next < due) { due = next; }
        }
        _timer.Change(due, Timeout.InfiniteTimeSpan);
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static Func<double, object?> CreateInterpolator<T>(Property<T> property, T from, T to)
    {
        Func<double, object?> interpolate = (from, to) switch
        {
            (double a, double b) when double.IsFinite(a) && double.IsFinite(b) =>
                property == (PropertyDefinition)Visual.RotationRadiansProperty
                    ? progress => Rotation(a, b, progress) : progress => Lerp(a, b, progress),
            (Point2D a, Point2D b) => progress => new Point2D(Lerp(a.X, b.X, progress), Lerp(a.Y, b.Y, progress)),
            (Vector2D a, Vector2D b) => progress => new Vector2D(Lerp(a.X, b.X, progress), Lerp(a.Y, b.Y, progress)),
            (ColorRgba32 a, ColorRgba32 b) => progress => Color(a, b, progress),
            (SolidBrush a, SolidBrush b) => progress => new SolidBrush(Color(a.Color, b.Color, progress)),
            _ => throw new ArgumentException("This property and endpoint pair cannot be interpolated.", nameof(to))
        };
        return progress => progress == 0 ? from : progress == 1 ? to : interpolate(progress);
    }

    private static double Rotation(double from, double to, double progress)
    {
        double start = Math.IEEERemainder(from, Math.Tau);
        double delta = Math.IEEERemainder(Math.IEEERemainder(to, Math.Tau) - start, Math.Tau);
        return start + (delta == -Math.PI ? Math.PI : delta) * progress;
    }

    private static double Lerp(double from, double to, double progress) =>
        Math.Sign(from) == Math.Sign(to) ? from + (to - from) * progress : from * (1 - progress) + to * progress;

    private static ColorRgba32 Color(ColorRgba32 from, ColorRgba32 to, double progress)
    {
        double opacity = Lerp(from.Alpha, to.Alpha, progress);
        if (opacity == 0) { return default; }
        byte Channel(byte a, byte b) => ToByte(Lerp(a * from.Alpha, b * to.Alpha, progress) / opacity);
        return new(Channel(from.Red, to.Red), Channel(from.Green, to.Green), Channel(from.Blue, to.Blue), ToByte(opacity));
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value, MidpointRounding.ToEven), 0, 255);

    private void VerifyAccess()
    {
        if (!_dispatcher.CheckAccess()) { throw new InvalidOperationException("Use the animation dispatcher's owning thread."); }
    }

    private void VerifyLive()
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        PropertyObject.VerifyMutationAllowed();
    }

    private sealed class Entry(Visual target, PropertyDefinition property, VisualTree tree, AnimationOptions options,
        Func<double, object?> interpolate, long startTime, bool isTransition)
    {
        internal Visual Target { get; } = target;
        internal PropertyDefinition Property { get; } = property;
        internal VisualTree Tree { get; } = tree;
        internal AnimationOptions Options { get; } = options;
        internal Func<double, object?> Interpolate { get; } = interpolate;
        internal long StartTime { get; } = startTime;
        internal bool IsTransition { get; } = isTransition;
        internal bool Held { get; set; }
        internal AnimationPlayback Playback { get; set; } = null!;
        internal Action<bool> OnAttachment { get; set; } = null!;
        internal (Visual, PropertyDefinition) Key => (Target, Property);
        internal PropertyEdit Restore() => new(Target, Property, null, Set: false, Layer: PropertyValueSource.Animation);
    }
}
