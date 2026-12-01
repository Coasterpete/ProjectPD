using PD.Geometry;
using PD.Platform;
using PD.Rendering;

namespace PD.Core;

/// <summary>Owns one retained visual root and publishes complete logical snapshots.</summary>
public sealed class VisualTree : IDisposable
{
    private const int MaximumUpdateAttempts = 8;

    [ThreadStatic] private static VisualTree? _preparingTree;

    private readonly Thread _owner = Thread.CurrentThread;
    private Visual? _root;
    private VisualSnapshot? _snapshot;
    private LayoutState? _layout;
    private IDisposable? _host;
    private Action? _requestPaint;
    private bool _disposed;
    private bool _dirty = true;
    private bool _compositionDirty = true;
    private ulong _revision;
    private ulong _preparationRevision;
    private List<Action>? _afterPreparation;

    public VisualTree(IPlatformDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (!dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("Create the visual tree on its dispatcher thread.");
        }
        Dispatcher = dispatcher;
    }

    public IPlatformDispatcher Dispatcher { get; }

    public Visual? Root
    {
        get { VerifyAccess(); return _root; }
        set
        {
            VerifyAccess();
            VerifyLive();
            Visual.VerifyStructureAllowed();
            if (ReferenceEquals(_root, value)) { return; }

            if (value is not null && (value.Parent is not null || value.Tree is not null))
            {
                throw new InvalidOperationException("A visual root must be unparented and detached.");
            }

            List<Visual>? detaching = Visual.GetSubtree(_root);
            List<Visual>? attaching = Visual.GetSubtree(value);
            _root = value;
            Visual.CommitOwnership(detaching, null);
            Visual.CommitOwnership(attaching, this);
            Exception? failure = null;
            InteractionDispatch dispatch = InteractionDispatch.Current;
            dispatch.Enter();
            try
            {
                try { Invalidate(composition: true); }
                catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                try { InteractionChanged?.Invoke(); }
                catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                Visual.DeliverLifecycle(detaching, attaching, this, ref failure);
            }
            finally { dispatch.Exit(ref failure); }
            CallbackFailures.Throw(failure);
        }
    }

    /// <summary>The latest successfully prepared snapshot, even if native presentation failed.</summary>
    public VisualSnapshot? Snapshot { get { VerifyAccess(); return _snapshot; } }

    public VisualSnapshot Update(Size2D viewportSize)
    {
        VerifyAccess();
        VerifyLive();
        if (_host is not null)
        {
            throw new InvalidOperationException("The attached window controls this tree's updates.");
        }
        VisualSnapshot? snapshot = null;
        InteractionDispatch.Current.Run(() => snapshot = Prepare(viewportSize, host: null, targetStillCurrent: null));
        return snapshot!;
    }

    public void RequestUpdate()
    {
        VerifyAccess();
        VerifyLive();
        PropertyObject.VerifyMutationAllowed();
        if (ReferenceEquals(_preparingTree, this))
        {
            Invalidate(composition: false);
        }
        else
        {
            _requestPaint?.Invoke();
        }
    }

    public void Dispose()
    {
        VerifyAccess();
        if (_disposed) { return; }
        Visual.VerifyStructureAllowed();

        List<Visual>? detaching = Visual.GetSubtree(_root);
        IDisposable? host = _host;
        _disposed = true;
        _root = null;
        _snapshot = null;
        _layout = null;
        _host = null;
        _requestPaint = null;
        Visual.CommitOwnership(detaching, null);

        Exception? failure = null;
        InteractionDispatch dispatch = InteractionDispatch.Current;
        dispatch.Enter();
        try
        {
            try { InteractionDisposing?.Invoke(); }
            catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
            try { host?.Dispose(); }
            catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
            Visual.DeliverLifecycle(detaching, null, this, ref failure);
        }
        finally { dispatch.Exit(ref failure); }
        CallbackFailures.Throw(failure);
    }

    internal static bool IsPreparingOnThread => _preparingTree is not null;
    internal Action? InteractionChanged { get; set; }
    internal event Action<Visual?>? InputFocusChanged;
    internal void PublishInputFocus(Visual? visual) => InputFocusChanged?.Invoke(visual);
    internal Action? InteractionDisposing { get; set; }
    internal Action<PropertyDefinition>? GeometryChanged { get; set; }
    internal void VerifyInteractionAccess()
    {
        VerifyAccess();
        VerifyLive();
    }

    internal void Bind(IDisposable host, Action requestPaint)
    {
        VerifyAccess();
        VerifyLive();
        Visual.VerifyStructureAllowed();
        if (_host is not null)
        {
            throw new InvalidOperationException("The visual tree is already attached to a window.");
        }
        _host = host;
        _requestPaint = requestPaint;
    }

    internal void Unbind(IDisposable host)
    {
        VerifyAccess();
        if (!ReferenceEquals(_host, host)) { return; }
        _host = null;
        _requestPaint = null;
    }

    internal VisualSnapshot? PrepareForHost(IDisposable host, Size2D viewport, Func<bool> targetStillCurrent)
    {
        VerifyAccess();
        return ReferenceEquals(_host, host) && !_disposed ? Prepare(viewport, host, targetStillCurrent) : null;
    }

    internal void Invalidate(bool composition)
    {
        _dirty = true;
        _compositionDirty |= composition;
        _revision++;
        if (!ReferenceEquals(_preparingTree, this))
        {
            _requestPaint?.Invoke();
        }
    }

    internal void VerifyPreparationCurrent()
    {
        if (_revision != _preparationRevision)
        {
            throw new ObsoletePreparationException();
        }
    }

    internal void AfterPreparation(Action work)
    {
        if (!ReferenceEquals(_preparingTree, this))
        {
            throw new InvalidOperationException("The tree is not preparing a snapshot.");
        }
        (_afterPreparation ??= []).Add(work);
    }

    private VisualSnapshot? Prepare(Size2D viewport, IDisposable? host, Func<bool>? targetStillCurrent)
    {
        Visual.VerifyStructureAllowed();
        if (!_dirty && _snapshot?.ViewportSize == viewport)
        {
            return _snapshot;
        }

        _preparingTree = this;
        List<Action>? acceptedWork = null;
        try
        {
            for (int attempt = 0; attempt < MaximumUpdateAttempts; attempt++)
            {
                _afterPreparation = null;
                _preparationRevision = _revision;
                try
                {
                    RealizationDiagnostics.Current?.Probe?.Invoke("layout");
                    LayoutState? layout = _root is ILayoutRoot layoutRoot
                        ? layoutRoot.PrepareLayout(viewport, _layout) : null;
                    bool compose = _compositionDirty || _snapshot is null || !ReferenceEquals(layout, _layout);
                    var builder = new SnapshotBuilder(layout, _snapshot, compose);
                    builder.Capture(_root);
                    VisualSnapshot candidate = builder.Finish(checked((_snapshot?.Version ?? 0) + 1), viewport);
                    VerifyPreparationCurrent();
                    if (host is not null && (!ReferenceEquals(_host, host) || !targetStillCurrent!()))
                    {
                        return null;
                    }
                    VerifyPreparationCurrent();
                    builder.CommitRecordings();
                    _layout = layout;
                    _snapshot = candidate;
                    _dirty = false;
                    _compositionDirty = false;
                    acceptedWork = _afterPreparation;
                    return candidate;
                }
                catch (ObsoletePreparationException)
                {
                    if (host is not null && (!ReferenceEquals(_host, host) || !targetStillCurrent!()))
                    {
                        return null;
                    }
                    // A callback edited update inputs. The next attempt starts from committed caches.
                }
            }
        }
        finally
        {
            _preparingTree = null;
            _afterPreparation = null;
            if (acceptedWork is not null)
            {
                foreach (Action work in acceptedWork) { InteractionDispatch.Current.Enqueue(work); }
            }
        }

        throw new InvalidOperationException("The visual tree did not converge after eight update attempts.");
    }

    private void VerifyAccess()
    {
        if (Thread.CurrentThread != _owner)
        {
            throw new InvalidOperationException("The visual tree belongs to another thread.");
        }
    }

    private void VerifyLive() => ObjectDisposedException.ThrowIf(_disposed, this);

    private sealed class ObsoletePreparationException : Exception;
}
