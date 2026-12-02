using PD.Core;
using PD.Platform;

namespace PD.Input;

public sealed partial class InputManager
{
    private Visual? _focused;
    private Visual? _preferredFocus;
    private ulong _focusVersion;
    private ulong _focusRequest;

    public bool TryFocus(Visual? visual)
    {
        VerifyOperation();
        visual?.VerifyAccess();
        if (visual is not null && !CanFocus(visual)) { return false; }

        _dispatch.Admit();
        _dispatch.Run(() => RequestFocus(visual));
        return true;
    }

    internal void ReceiveKey(IPlatformInputPeer peer, KeyInput input, bool pressed, bool isSystemKey = false)
    {
        if (!ReferenceEquals(_peer, peer) || !_keyboardActive) { return; }
        ulong binding = _bindingVersion;
        _dispatch.Admit();
        _dispatch.Enqueue(() =>
        {
            if (binding != _bindingVersion || !_keyboardActive) { return; }
            if (_compositionTarget is { } composition)
            {
                if (pressed && input.LogicalKey == Key.Escape) { CancelTextComposition(composition); }
                return;
            }

            Visual? target = KeyboardTarget();
            ulong focusRequest = _focusRequest;
            bool useDefault = target is null || Deliver(target,
                pressed ? InputEvents.KeyPressed : InputEvents.KeyReleased, new(input, isSystemKey),
                stillEligible: () => binding == _bindingVersion && _keyboardActive);
            const KeyModifiers commandModifiers = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta;
            if (useDefault && binding == _bindingVersion && _keyboardActive && _focusRequest == focusRequest &&
                pressed && !input.IsRepeat && input.LogicalKey == Key.Tab && (input.Modifiers & commandModifiers) == 0)
            {
                Traverse((input.Modifiers & KeyModifiers.Shift) != 0);
            }
        });
    }

    internal void ReceiveText(IPlatformInputPeer peer, string text, int repeatCount)
    {
        if (!ReferenceEquals(_peer, peer) || !_keyboardActive) { return; }
        ulong binding = _bindingVersion;
        _dispatch.Admit();
        _dispatch.Enqueue(() =>
        {
            if (binding == _bindingVersion && _keyboardActive && KeyboardTarget() is { } target)
            {
                Deliver(target, InputEvents.TextInput, new(text, repeatCount),
                    stillEligible: () => binding == _bindingVersion && _keyboardActive);
            }
        });
    }

    private Visual? KeyboardTarget() => _focused ?? (Tree.Root is { Visibility: Visibility.Visible,
        IsEffectivelyEnabled: true } root ? root : null);

    private bool CanFocus(Visual visual) => visual.IsInputEligible(Tree) && visual.Focusable;

    private void RequestFocus(Visual? target)
    {
        _focusRequest++;
        _preferredFocus = target;
        if (_keyboardActive) { ChangeFocus(target); }
    }

    private void SetKeyboardActive(bool active)
    {
        if (_keyboardActive == active) { return; }

        _keyboardActive = active;
        if (active)
        {
            if (_preferredFocus is { } target && CanFocus(target)) { ChangeFocus(target); }
        }
        else
        {
            ChangeFocus(null);
            if (_peer is { } peer)
            {
                SuspendPointer(peer, PointerChangeReason.WindowDeactivated);
            }
            PopupViewportLost?.Invoke();
        }
    }

    private void ChangeFocus(Visual? current)
    {
        Visual? previous = _focused;
        if (ReferenceEquals(previous, current)) { return; }

        EndTextComposition(null);
        _focused = current;
        ulong version = ++_focusVersion;
        if (_peer is { } peer) { AttemptNative(peer.ResetText); }

        if (previous is not null) { NotifyLoss(previous, InputEvents.FocusLost, new(previous, current)); }
        if (current is not null)
        {
            _dispatch.Enqueue(() =>
            {
                if (version == _focusVersion && CanFocus(current))
                {
                    Deliver(current, InputEvents.FocusGained, new(previous, current),
                        stillEligible: () => version == _focusVersion);
                }
            });
        }
        Tree.PublishInputFocus(current);
    }

    private void Traverse(bool reverse)
    {
        if (Tree.Root is not { } root) { return; }
        var candidates = new List<(Visual Visual, int Order)>();
        var pending = new Stack<Visual>();
        pending.Push(root);
        while (pending.TryPop(out Visual? visual))
        {
            if (visual.Visibility != Visibility.Visible || !visual.IsEffectivelyEnabled) { continue; }
            if (visual.Focusable && visual.IsEligibleTabStop) { candidates.Add((visual, candidates.Count)); }
            IReadOnlyList<Visual> children = visual.ChildNodes;
            for (int index = children.Count - 1; index >= 0; index--) { pending.Push(children[index]); }
        }
        if (candidates.Count == 0) { return; }
        candidates.Sort(static (first, second) =>
        {
            int priority = first.Visual.TabIndex.CompareTo(second.Visual.TabIndex);
            return priority == 0 ? first.Order.CompareTo(second.Order) : priority;
        });

        int current = candidates.FindIndex(candidate => ReferenceEquals(candidate.Visual, _focused));
        int next = reverse
            ? (current <= 0 ? candidates.Count - 1 : current - 1)
            : (current + 1) % candidates.Count;
        RequestFocus(candidates[next].Visual);
    }
}

