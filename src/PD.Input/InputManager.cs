using PD.Core;
using PD.Geometry;
using PD.Platform;

namespace PD.Input;

/// <summary>Owns interaction for one dispatcher-owned retained tree.</summary>
public sealed partial class InputManager : IDisposable
{
    private readonly Thread _owner = Thread.CurrentThread;
    private readonly InteractionDispatch _dispatch = InteractionDispatch.Current;
    private readonly Dictionary<PointerId, PointerInteraction> _pointers = new();
    private IPlatformInputPeer? _peer;
    private bool _disposed;
    private ulong _bindingVersion;
    private ulong _spatialVersion;
    private ulong _presentationSafety;
    private VisualSnapshot? _presented;
    private bool _keyboardActive;
    private CursorShape? _cursor;
    private HashSet<Visual> _hoveredAncestors = new(ReferenceEqualityComparer.Instance);

    internal Func<Visual?, bool>? InterceptPrimaryPress { get; set; }
    internal Func<Visual?, bool>? InterceptSecondaryPress { get; set; }
    internal Action? PopupViewportLost { get; set; }

    public InputManager(VisualTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        tree.VerifyInteractionAccess();
        if (tree.InteractionChanged is not null)
        {
            throw new InvalidOperationException("The visual tree already has an input manager.");
        }

        Tree = tree;
        tree.InteractionChanged = ReconcileVisuals;
        tree.InteractionDisposing = DisposeFromTree;
    }

    public VisualTree Tree { get; }
    public static InputManager? GetForTree(VisualTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        _ = tree.Root;
        return tree.InteractionChanged?.Target as InputManager;
    }
    public VisualSnapshot? PresentedSnapshot { get { VerifyAccess(); return _presented; } }
    public bool IsKeyboardActive { get { VerifyAccess(); return _keyboardActive; } }
    public Visual? FocusedVisual { get { VerifyAccess(); return _focused; } }

    public void Dispose()
    {
        VerifyAccess();
        Dispose(PointerChangeReason.AttachmentDisposed);
    }

    internal void Bind(IPlatformInputPeer peer)
    {
        VerifyOperation();
        if (_peer is not null) { throw new InvalidOperationException("The input manager is already bound."); }
        _bindingVersion++;
        _peer = peer;
    }

    internal void Unbind(IPlatformInputPeer peer, PointerChangeReason reason)
    {
        if (!ReferenceEquals(_peer, peer)) { return; }
        _dispatch.Run(() =>
        {
            _bindingVersion++;
            ClearSpatial(reason);
            SetKeyboardActive(false);
            _preferredFocus = null;
            _peer = null;
            AttemptNative(peer.Detach);
            _cursor = null;
            _pointers.Clear();
        });
    }

    internal void SetPresented(IPlatformInputPeer peer, VisualSnapshot snapshot)
    {
        if (!ReferenceEquals(_peer, peer)) { return; }
        bool changed = !ReferenceEquals(_presented, snapshot);
        _presented = snapshot;
        if (!changed || !_pointers.Values.Any(pointer => pointer.Sample.IsInClient)) { return; }

        ulong binding = _bindingVersion;
        _dispatch.Enqueue(() =>
        {
            if (binding != _bindingVersion || !ReferenceEquals(_presented, snapshot)) { return; }
            foreach (PointerInteraction pointer in _pointers.Values.ToArray())
            {
                if (binding != _bindingVersion || !ReferenceEquals(_presented, snapshot)) { break; }
                UpdateHover(pointer, new(pointer.Sample, PointerPacketKind.Move), snapshot);
            }
        });
    }

    internal void InvalidatePresentation(IPlatformInputPeer peer, bool viewportChanged)
    {
        if (!ReferenceEquals(_peer, peer)) { return; }
        _dispatch.Run(() =>
        {
            if (viewportChanged)
            {
                ClearSpatial(PointerChangeReason.ViewportChanged);
                PopupViewportLost?.Invoke();
            }
            else
            {
                _presentationSafety++;
                _presented = null;
                foreach (PointerInteraction pointer in _pointers.Values)
                {
                    ClearHover(pointer, clearClientState: false);
                }
                RefreshCursor();
            }
        });
    }

    internal void SetKeyboardActive(IPlatformInputPeer peer, bool active)
    {
        if (ReferenceEquals(_peer, peer)) { _dispatch.Run(() => SetKeyboardActive(active)); }
    }

    internal void SuspendPointer(IPlatformInputPeer peer, PointerChangeReason reason)
    {
        if (!ReferenceEquals(_peer, peer)) { return; }
        _dispatch.Run(() =>
        {
            _spatialVersion++;
            foreach (PointerInteraction pointer in _pointers.Values)
            {
                CancelPointer(pointer, reason);
                ClearHover(pointer);
            }
            RefreshCursor();
        });
    }

    private void DisposeFromTree() => Dispose(PointerChangeReason.TreeDisposed);

    private void Dispose(PointerChangeReason reason)
    {
        if (_disposed) { return; }
        _disposed = true;
        Tree.InteractionChanged = null;
        Tree.InteractionDisposing = null;
        if (_peer is { } peer) { Unbind(peer, reason); }
        _preferredFocus = null;
        InterceptPrimaryPress = null;
        InterceptSecondaryPress = null;
        PopupViewportLost = null;
    }

    private void ClearSpatial(PointerChangeReason reason)
    {
        _spatialVersion++;
        foreach (PointerInteraction pointer in _pointers.Values)
        {
            CancelPointer(pointer, reason);
            ClearHover(pointer);
        }
        _presented = null;
        RefreshCursor();
    }

    private void ReconcileVisuals()
    {
        if (_focused is { } focused && !CanFocus(focused))
        {
            _preferredFocus = null;
            ChangeFocus(null);
        }
        if (_preferredFocus is { } preferred && !CanFocus(preferred)) { _preferredFocus = null; }

        foreach (PointerInteraction pointer in _pointers.Values)
        {
            if (pointer.Capture is { } captured && !captured.IsInputEligible(Tree))
            {
                CancelPointer(pointer, PointerChangeReason.VisualInvalidated);
            }
            else
            {
                for (int index = 1; index < pointer.Pressed.Length; index++)
                {
                    if (pointer.Pressed[index] is { } pressed && !pressed.IsInputEligible(Tree))
                    {
                        pointer.Pressed[index] = null;
                        QueuePointerCancel(pointer, pressed, PointerChangeReason.VisualInvalidated);
                    }
                }
            }

            if (pointer.Over is { } over &&
                (!over.IsEffectivelyEnabled || _presented?.IsCurrentInputPath(over, Tree) != true))
            {
                ClearHover(pointer, clearClientState: false);
            }
        }
        RefreshCursor();
    }

    private void PublishHover()
    {
        var hovered = new HashSet<Visual>(ReferenceEqualityComparer.Instance);
        foreach (PointerInteraction pointer in _pointers.Values)
        {
            for (Visual? visual = pointer.Over; visual is not null && hovered.Add(visual); visual = visual.Parent) { }
        }
        List<PropertyEdit> changes = [];
        foreach (Visual visual in _hoveredAncestors)
        {
            if (!hovered.Contains(visual)) { changes.Add(Visual.HoverEdit(visual, false)); }
        }
        foreach (Visual visual in hovered)
        {
            if (!_hoveredAncestors.Contains(visual)) { changes.Add(Visual.HoverEdit(visual, true)); }
        }
        try { PropertyObject.ApplyEdits(changes, () => _hoveredAncestors = hovered); }
        catch (Exception failure) { _dispatch.Record(failure); }
    }

    private void VerifyAccess()
    {
        if (Thread.CurrentThread != _owner)
        {
            throw new InvalidOperationException("The input manager belongs to another thread.");
        }
    }

    private void VerifyOperation()
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        PropertyObject.VerifyMutationAllowed();
    }

    private bool Deliver<TArgs>(Visual source, RoutedEvent<TArgs> descriptor, TArgs args,
        bool requireVisible = true, Func<bool>? stillEligible = null) where TArgs : RoutedEventArgs
    {
        try
        {
            return source.DeliverInput(descriptor, args, requireVisible, stillEligible) && !args.Handled;
        }
        catch (Exception exception)
        {
            _dispatch.Record(exception);
            return false;
        }
    }

    private void NotifyLoss<TArgs>(Visual source, RoutedEvent<TArgs> descriptor, TArgs args)
        where TArgs : RoutedEventArgs
    {
        AttachmentStamp stamp = new(source);
        _dispatch.Enqueue(() =>
        {
            if (stamp.IsCurrent && (source.Tree is null || ReferenceEquals(source.Tree, Tree)))
            {
                Deliver(source, descriptor, args, requireVisible: false);
            }
        });
    }

    private void AttemptNative(Action operation)
    {
        try { operation(); }
        catch (Exception exception) { _dispatch.Record(exception); }
    }
}

