using PD.Core;
using PD.Geometry;
using PD.Platform;

namespace PD.Input;

public sealed partial class InputManager
{
    private bool _changingNativeCapture;

    public PointerState? GetPointerState(PointerId id)
    {
        VerifyAccess();
        return _pointers.TryGetValue(id, out PointerInteraction? pointer)
            ? new(pointer.Sample, pointer.Over, pointer.Capture, pointer.Drag?.Source)
            : null;
    }

    public Visual? GetPressedVisual(PointerId id, PointerButton button)
    {
        VerifyAccess();
        if (button == PointerButton.None || !Enum.IsDefined(button)) { return null; }

        return _pointers.TryGetValue(id, out PointerInteraction? pointer) ? pointer.Pressed[(int)button] : null;
    }

    public bool TryCapturePointer(PointerId id, Visual visual)
    {
        VerifyOperation();
        ArgumentNullException.ThrowIfNull(visual);
        visual.VerifyAccess();
        if (!_pointers.TryGetValue(id, out PointerInteraction? pointer) || !CanCapture(pointer, visual))
        {
            return false;
        }

        _dispatch.Admit();
        bool captured = false;
        _dispatch.Run(() => captured = AcquireCapture(pointer, visual));
        return captured;
    }

    public bool ReleasePointerCapture(PointerId id, Visual owner)
    {
        VerifyOperation();
        ArgumentNullException.ThrowIfNull(owner);
        if (!_pointers.TryGetValue(id, out PointerInteraction? pointer) || !ReferenceEquals(pointer.Capture, owner))
        {
            return false;
        }

        _dispatch.Admit();
        return ReleaseGesture(pointer, owner, PointerChangeReason.Released);
    }

    public bool TryBeginDrag(PointerId id, Visual source, PointerButton button)
    {
        VerifyOperation();
        ArgumentNullException.ThrowIfNull(source);
        source.VerifyAccess();
        if (!_pointers.TryGetValue(id, out PointerInteraction? pointer) || pointer.ActivePress is not { } press ||
            press.Packet.ChangedButton != button || pointer.Drag is not null || !CanCapture(pointer, source))
        {
            return false;
        }

        _dispatch.Admit();
        bool started = false;
        _dispatch.Run(() =>
        {
            if (!AcquireCapture(pointer, source) || !ReferenceEquals(pointer.Capture, source)) { return; }
            var drag = new Drag(source, button, new(press.Packet.Sample.X, press.Packet.Sample.Y));
            pointer.Drag = drag;
            started = true;
            var args = MakeDragArgs(pointer, drag, press.Snapshot);
            _dispatch.Enqueue(() =>
            {
                if (ReferenceEquals(pointer.Drag, drag) && source.IsVisibleIn(Tree))
                {
                    drag.Started = true;
                    Deliver(source, InputEvents.DragStarted, args, stillEligible: () => ReferenceEquals(pointer.Drag, drag));
                }
            });
        });
        return started;
    }

    public bool CancelDrag(PointerId id, Visual source)
    {
        VerifyOperation();
        ArgumentNullException.ThrowIfNull(source);
        if (!_pointers.TryGetValue(id, out PointerInteraction? pointer) || !ReferenceEquals(pointer.Drag?.Source, source))
        {
            return false;
        }

        _dispatch.Admit();
        return ReleaseGesture(pointer, source, PointerChangeReason.ExplicitCancellation);
    }

    internal void CaptureLost(IPlatformInputPeer peer, PointerId id)
    {
        if (!ReferenceEquals(_peer, peer) || !_pointers.TryGetValue(id, out PointerInteraction? pointer) ||
            pointer.ReleasingCapture) { return; }

        _dispatch.Run(() =>
        {
            if (pointer.Capture is not null || _changingNativeCapture)
            {
                CancelPointer(pointer, PointerChangeReason.NativeCaptureLost, releaseNative: false);
            }
        });
    }

    internal void ReceivePointer(IPlatformInputPeer peer, PointerPacket packet)
    {
        if (!ReferenceEquals(_peer, peer)) { return; }

        ulong binding = _bindingVersion;
        ulong spatial = _spatialVersion;
        ulong safety = _presentationSafety;
        VisualSnapshot? snapshot = _presented;
        try { _dispatch.Admit(); }
        catch
        {
            // A dropped release or leave must never leave a gesture active.
            if (packet.Kind is PointerPacketKind.Release or PointerPacketKind.Leave &&
                _pointers.TryGetValue(packet.Sample.Id, out PointerInteraction? pointer))
            {
                _dispatch.Run(() => CancelPointer(pointer, PointerChangeReason.NativeCanceled));
            }
            throw;
        }

        _dispatch.Enqueue(() =>
        {
            if (binding == _bindingVersion && spatial == _spatialVersion)
            {
                ProcessPointer(packet, safety == _presentationSafety ? snapshot : null, binding, spatial);
            }
        });
    }

    private void ProcessPointer(PointerPacket packet, VisualSnapshot? snapshot, ulong binding, ulong spatial)
    {
        if (!_pointers.TryGetValue(packet.Sample.Id, out PointerInteraction? pointer))
        {
            pointer = new(packet.Sample);
            _pointers.Add(packet.Sample.Id, pointer);
        }
        pointer.Sample = packet.Sample;
        ReconcileButtons(pointer, packet);

        Visual? hit = UpdateHover(pointer, packet, snapshot, out Visual? top);
        if (packet.Kind == PointerPacketKind.Leave || !IsCurrent()) { return; }
        if (packet.ChangedButton is PointerButton.Primary or PointerButton.Secondary)
        {
            bool primary = packet.ChangedButton == PointerButton.Primary;
            PointerButtons changed = primary ? PointerButtons.Primary : PointerButtons.Secondary;
            if (packet.Kind == PointerPacketKind.Release && (pointer.SuppressedReleases & changed) != 0)
            {
                pointer.SuppressedReleases &= ~changed;
                return;
            }
            if (packet.Kind == PointerPacketKind.Press)
            {
                pointer.SuppressedReleases &= ~changed;
                if (snapshot is not null && packet.Sample.IsInClient && pointer.Capture is null &&
                    (top is null || snapshot.IsCurrentInputPath(top, Tree)) &&
                    (primary ? InterceptPrimaryPress : InterceptSecondaryPress)?.Invoke(top) == true)
                {
                    pointer.SuppressedReleases |= changed;
                    return;
                }
            }
        }

        Visual? target = pointer.Capture ?? hit;
        bool captured = pointer.Capture is not null;
        VisualSnapshot? coordinates = target is not null && snapshot?.IsCurrentInputPath(target, Tree) == true
            ? snapshot : null;
        var args = new PointerEventArgs(packet, coordinates);

        bool Eligible() => IsCurrent() && (captured
            ? ReferenceEquals(pointer.Capture, target)
            : target is { IsEffectivelyEnabled: true } && snapshot?.IsCurrentInputPath(target, Tree) == true);

        switch (packet.Kind)
        {
            case PointerPacketKind.Press when target is not null && Eligible():
                int index = (int)packet.ChangedButton;
                pointer.Pressed[index] = target;
                ulong request = _focusRequest;
                pointer.ActivePress = new(packet, coordinates);
                bool useDefault;
                try { useDefault = Deliver(target, InputEvents.PointerPressed, args, stillEligible: Eligible); }
                finally { pointer.ActivePress = null; }

                if (useDefault && Eligible() && packet.ChangedButton == PointerButton.Primary && request == _focusRequest)
                {
                    for (Visual? visual = target; visual is not null; visual = visual.Parent)
                    {
                        if (!CanFocus(visual)) { continue; }
                        RequestFocus(visual);
                        break;
                    }
                }
                break;

            case PointerPacketKind.Move:
                if (target is not null && Eligible())
                {
                    Deliver(target, InputEvents.PointerMoved, args, stillEligible: Eligible);
                }
                if (IsCurrent() && pointer.Drag is { Started: true } dragging &&
                    ReferenceEquals(pointer.Capture, dragging.Source))
                {
                    Deliver(dragging.Source, InputEvents.DragUpdated, MakeDragArgs(pointer, dragging, coordinates),
                        stillEligible: () => ReferenceEquals(pointer.Drag, dragging));
                }
                break;

            case PointerPacketKind.Release:
                Drag? releasedDrag = pointer.Drag;
                if (target is not null && Eligible())
                {
                    Deliver(target, InputEvents.PointerReleased, args, stillEligible: Eligible);
                }
                if (!IsCurrent()) { break; }

                pointer.Pressed[(int)packet.ChangedButton] = null;
                if (releasedDrag is not null && releasedDrag.Button == packet.ChangedButton &&
                    ReferenceEquals(pointer.Drag, releasedDrag))
                {
                    pointer.Drag = null;
                    if (releasedDrag.Started)
                    {
                        Deliver(releasedDrag.Source, InputEvents.DragCompleted,
                            MakeDragArgs(pointer, releasedDrag, coordinates));
                    }
                }
                if (pointer.Sample.Buttons == PointerButtons.None && pointer.Capture is { } owner &&
                    TryReleaseNativeCapture(pointer) && ReferenceEquals(pointer.Capture, owner))
                {
                    ChangeCapture(pointer, null, PointerChangeReason.ButtonsReleased, releaseNative: false);
                }
                break;

            case PointerPacketKind.Wheel when target is not null && Eligible():
                Deliver(target, InputEvents.PointerWheel, args, stillEligible: Eligible);
                break;
        }
        RefreshCursor();

        bool IsCurrent() => binding == _bindingVersion && spatial == _spatialVersion;
    }

    private void UpdateHover(PointerInteraction pointer, PointerPacket packet, VisualSnapshot? snapshot) =>
        UpdateHover(pointer, packet, snapshot, out _);

    private Visual? UpdateHover(PointerInteraction pointer, PointerPacket packet, VisualSnapshot? snapshot, out Visual? top)
    {
        top = null;
        Visual? hit = null;
        if (packet.Sample.IsInClient && snapshot is not null)
        {
            top = snapshot.HitTest(new(packet.Sample.X, packet.Sample.Y))?.Visual;
            if (top is { IsEffectivelyEnabled: true } && snapshot.IsCurrentInputPath(top, Tree)) { hit = top; }
        }
        Visual? previous = pointer.Over;
        if (!ReferenceEquals(previous, hit))
        {
            pointer.Over = hit;
            PublishHover();
            ulong spatial = _spatialVersion;
            if (previous is not null)
            {
                Deliver(previous, InputEvents.PointerExited, new(packet, snapshot), requireVisible: false);
            }
            if (hit is not null && spatial == _spatialVersion && ReferenceEquals(pointer.Over, hit) &&
                snapshot!.IsCurrentInputPath(hit, Tree))
            {
                Deliver(hit, InputEvents.PointerEntered, new(packet, snapshot),
                    stillEligible: () => spatial == _spatialVersion && snapshot.IsCurrentInputPath(hit, Tree));
            }
        }

        RefreshCursor();
        return hit;
    }

    private void ClearHover(PointerInteraction pointer, bool clearClientState = true)
    {
        if (clearClientState) { pointer.Sample = pointer.Sample with { IsInClient = false }; }
        if (pointer.Over is not { } previous) { return; }

        pointer.Over = null;
        PublishHover();
        NotifyLoss(previous, InputEvents.PointerExited, new PointerEventArgs(
            new(pointer.Sample, PointerPacketKind.Leave), _presented));
    }

    private void ReconcileButtons(PointerInteraction pointer, PointerPacket packet)
    {
        if (packet.Kind == PointerPacketKind.Leave && pointer.Capture is null)
        {
            CancelPointer(pointer, PointerChangeReason.NativeCanceled);
            return;
        }

        for (int index = 1; index < pointer.Pressed.Length; index++)
        {
            if (pointer.Pressed[index] is not { } pressed ||
                (packet.Kind == PointerPacketKind.Release && (int)packet.ChangedButton == index) ||
                IsDown(pointer.Sample.Buttons, (PointerButton)index)) { continue; }

            if (pointer.Capture is not null)
            {
                CancelPointer(pointer, PointerChangeReason.NativeCanceled);
                return;
            }
            pointer.Pressed[index] = null;
            QueuePointerCancel(pointer, pressed, PointerChangeReason.NativeCanceled);
        }
    }

    private bool CanCapture(PointerInteraction pointer, Visual visual) =>
        !_changingNativeCapture && _peer is not null && !pointer.Canceling && !pointer.ReleasingCapture &&
        visual.IsInputEligible(Tree) && pointer.Sample.Buttons != PointerButtons.None &&
        (pointer.Capture is not null || pointer.Pressed.Any(static pressed => pressed is not null));

    private bool AcquireCapture(PointerInteraction pointer, Visual visual)
    {
        if (_peer is not { } peer || !CanCapture(pointer, visual)) { return false; }
        PointerId id = pointer.Sample.Id;
        if (pointer.Capture is { } current)
        {
            if (!peer.HasCapture(id))
            {
                CancelPointer(pointer, PointerChangeReason.NativeCaptureLost, releaseNative: false);
                return false;
            }
            if (!ReferenceEquals(current, visual))
            {
                CancelGesture(pointer, PointerChangeReason.Transferred, clearPresses: false);
                for (int index = 1; index < pointer.Pressed.Length; index++)
                {
                    if (ReferenceEquals(pointer.Pressed[index], current)) { pointer.Pressed[index] = null; }
                }
                ChangeCapture(pointer, visual, PointerChangeReason.Transferred, releaseNative: false);
            }
            return true;
        }

        ulong spatial = _spatialVersion;
        ulong gesture = pointer.GestureVersion;
        _changingNativeCapture = true;
        try
        {
            bool requested;
            try { requested = peer.TryCapture(id); }
            catch
            {
                AttemptNative(() =>
                {
                    if (peer.HasCapture(id)) { peer.ReleaseCapture(id); }
                });
                throw;
            }
            if (!peer.HasCapture(id)) { return false; }
            if (!requested || !ReferenceEquals(_peer, peer) || spatial != _spatialVersion ||
                gesture != pointer.GestureVersion || !visual.IsInputEligible(Tree))
            {
                if (peer.HasCapture(id)) { peer.ReleaseCapture(id); }
                return false;
            }
            ChangeCapture(pointer, visual, PointerChangeReason.Acquired, releaseNative: false);
            return true;
        }
        finally { _changingNativeCapture = false; }
    }

    private bool ReleaseGesture(PointerInteraction pointer, Visual owner, PointerChangeReason reason)
    {
        bool released = false;
        _dispatch.Run(() =>
        {
            released = TryReleaseNativeCapture(pointer);
            if (released && ReferenceEquals(pointer.Capture, owner))
            {
                CancelPointer(pointer, reason, releaseNative: false);
            }
        });
        return released;
    }

    private bool TryReleaseNativeCapture(PointerInteraction pointer)
    {
        if (pointer.ReleasingCapture) { return false; }

        PointerId id = pointer.Sample.Id;
        if (_peer is not { } peer || !peer.HasCapture(id)) { return true; }

        pointer.ReleasingCapture = true;
        try
        {
            try { peer.ReleaseCapture(id); }
            catch (Exception failure)
            {
                if (peer.HasCapture(id)) { throw; }
                _dispatch.Record(failure);
            }
            if (peer.HasCapture(id))
            {
                throw new InvalidOperationException("The platform still owns pointer capture after release.");
            }
            return true;
        }
        finally { pointer.ReleasingCapture = false; }
    }

    private void ChangeCapture(PointerInteraction pointer, Visual? current, PointerChangeReason reason, bool releaseNative)
    {
        Visual? previous = pointer.Capture;
        if (ReferenceEquals(previous, current)) { return; }

        pointer.Capture = current;
        ulong version = ++pointer.CaptureVersion;
        PointerId id = pointer.Sample.Id;
        if (releaseNative) { AttemptNative(() => TryReleaseNativeCapture(pointer)); }
        if (previous is not null)
        {
            NotifyLoss(previous, InputEvents.PointerCaptureChanged, new(id, previous, current, reason));
        }
        if (current is not null)
        {
            _dispatch.Enqueue(() =>
            {
                if (version == pointer.CaptureVersion && current.IsInputEligible(Tree))
                {
                    Deliver(current, InputEvents.PointerCaptureChanged, new(id, previous, current, reason),
                        stillEligible: () => version == pointer.CaptureVersion);
                }
            });
        }
        RefreshCursor();
    }

    private void CancelPointer(PointerInteraction pointer, PointerChangeReason reason, bool releaseNative = true)
    {
        if (pointer.Canceling) { return; }
        pointer.Canceling = true;
        try
        {
            CancelGesture(pointer, reason, clearPresses: true);
            ChangeCapture(pointer, null, reason, releaseNative);
            pointer.Sample = pointer.Sample with { Buttons = PointerButtons.None, Modifiers = KeyModifiers.None };
        }
        finally { pointer.Canceling = false; }
    }

    private void CancelGesture(PointerInteraction pointer, PointerChangeReason reason, bool clearPresses)
    {
        pointer.GestureVersion++;
        if (pointer.Drag is { } drag)
        {
            pointer.Drag = null;
            if (drag.Started)
            {
                NotifyLoss(drag.Source, InputEvents.DragCanceled, MakeDragArgs(pointer, drag, _presented, reason));
            }
        }

        if (pointer.Capture is { } captured) { QueuePointerCancel(pointer, captured, reason); }
        if (!clearPresses) { return; }

        HashSet<Visual>? notified = null;
        foreach (Visual? pressed in pointer.Pressed)
        {
            if (pressed is null || ReferenceEquals(pressed, pointer.Capture)) { continue; }
            notified ??= new(ReferenceEqualityComparer.Instance);
            if (notified.Add(pressed)) { QueuePointerCancel(pointer, pressed, reason); }
        }
        Array.Clear(pointer.Pressed);
    }

    private void QueuePointerCancel(PointerInteraction pointer, Visual source, PointerChangeReason reason) =>
        NotifyLoss(source, InputEvents.PointerCanceled, new PointerEventArgs(
            new(pointer.Sample with { Buttons = PointerButtons.None, Modifiers = KeyModifiers.None },
                PointerPacketKind.Leave), _presented, reason));

    private void RefreshCursor()
    {
        if (_peer is not { } peer) { return; }

        Visual? source = null;
        foreach (PointerInteraction pointer in _pointers.Values)
        {
            if (pointer.Capture is { } captured)
            {
                source = captured;
                break;
            }
            source ??= pointer.Over;
        }
        CursorShape cursor = CursorShape.Arrow;
        for (Visual? visual = source; visual is not null; visual = visual.Parent)
        {
            if (visual.Cursor is not { } requested) { continue; }
            cursor = requested;
            break;
        }
        if (_cursor == cursor) { return; }

        _cursor = cursor;
        AttemptNative(() => peer.SetCursor(cursor));
    }

    private DragEventArgs MakeDragArgs(PointerInteraction pointer, Drag drag, VisualSnapshot? snapshot,
        PointerChangeReason? reason = null) =>
        new(pointer.Sample, drag.Button, drag.Start,
            snapshot?.IsCurrentInputPath(drag.Source, Tree) == true ? snapshot : null, reason);

    private static bool IsDown(PointerButtons buttons, PointerButton button) =>
        (buttons & (PointerButtons)(1 << ((int)button - 1))) != 0;

    private sealed class PointerInteraction(PointerSample sample)
    {
        internal readonly Visual?[] Pressed = new Visual?[6];
        internal PointerSample Sample = sample;
        internal Visual? Over;
        internal Visual? Capture;
        internal PressContext? ActivePress;
        internal Drag? Drag;
        internal bool Canceling;
        internal bool ReleasingCapture;
        internal PointerButtons SuppressedReleases;
        internal ulong GestureVersion;
        internal ulong CaptureVersion;
    }

    private readonly record struct PressContext(PointerPacket Packet, VisualSnapshot? Snapshot);

    private sealed class Drag(Visual source, PointerButton button, Point2D start)
    {
        internal Visual Source { get; } = source;
        internal PointerButton Button { get; } = button;
        internal Point2D Start { get; } = start;
        internal bool Started { get; set; }
    }
}

