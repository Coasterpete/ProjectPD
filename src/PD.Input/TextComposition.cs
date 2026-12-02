using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Platform;

namespace PD.Input;

internal readonly record struct CompositionClause(int Start, int End, bool Selected);
internal sealed record TextComposition(string Text, int Caret, ImmutableArray<CompositionClause> Clauses);

internal interface ITextCompositionTarget
{
    bool BeginComposition();
    void UpdateComposition(TextComposition update);
    void EndComposition(string? committedText);
    Rect2D? GetCompositionCaret(object? presentedState);
}

public sealed partial class InputManager
{
    private Visual? _compositionTarget;
    internal bool HasTextComposition => _compositionTarget is not null;
    internal bool HasCompositionTarget => _focused is ITextCompositionTarget;

    internal bool BeginTextComposition(IPlatformInputPeer peer)
    {
        if (!ReferenceEquals(peer, _peer) || !_keyboardActive || _focused is not ITextCompositionTarget target ||
            !CanFocus(_focused)) { return false; }
        EndTextComposition(null);
        if (!target.BeginComposition()) { return false; }
        _compositionTarget = _focused;
        return true;
    }

    internal void UpdateTextComposition(IPlatformInputPeer peer, TextComposition update)
    {
        if (ReferenceEquals(peer, _peer) && _keyboardActive && ReferenceEquals(_compositionTarget, _focused) &&
            _compositionTarget is ITextCompositionTarget target) { target.UpdateComposition(update); }
    }

    internal void EndTextComposition(IPlatformInputPeer peer, string? result)
    {
        if (ReferenceEquals(peer, _peer)) { EndTextComposition(result); }
    }

    internal void CancelTextComposition(Visual requester)
    {
        if (ReferenceEquals(requester, _compositionTarget))
        {
            EndTextComposition(null);
            if (_peer is { } peer) { AttemptNative(peer.ResetText); }
        }
    }

    internal Rect2D? CompositionCaret(VisualSnapshot snapshot)
    {
        if (_compositionTarget is not ITextCompositionTarget target ||
            !snapshot.IsCurrentInputPath(_compositionTarget, Tree) ||
            target.GetCompositionCaret(snapshot.Find(_compositionTarget)?.InteractionState) is not { } rect ||
            !snapshot.TryConvertPoint(_compositionTarget, null, new(rect.X, rect.Y), out var top) ||
            !snapshot.TryConvertPoint(_compositionTarget, null, new(rect.Right, rect.Bottom), out var bottom)) { return null; }
        return new(Math.Min(top.X, bottom.X), Math.Min(top.Y, bottom.Y), Math.Abs(top.X - bottom.X), Math.Abs(top.Y - bottom.Y));
    }

    private void EndTextComposition(string? result)
    {
        Visual? visual = _compositionTarget;
        _compositionTarget = null;
        if (visual is ITextCompositionTarget target)
        {
            target.EndComposition(_keyboardActive && ReferenceEquals(visual, _focused) && CanFocus(visual) ? result : null);
        }
    }
}
