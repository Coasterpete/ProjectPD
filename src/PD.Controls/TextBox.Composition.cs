using PD.Geometry;
using PD.Input;
using PD.Rendering;
using PD.Rendering.Text;

namespace PD.Controls;

public sealed partial class TextBox
{
    private CompositionDraft? _composition;

    bool ITextCompositionTarget.BeginComposition()
    {
        if (!CanEdit) { return false; }
        _composition = new(Selection.Range, _editVersion, null);
        return true;
    }

    void ITextCompositionTarget.UpdateComposition(TextComposition update)
    {
        if (_composition is not { } draft || draft.EditVersion != _editVersion || !CanEdit) { return; }
        string text = NormalizeInput(update.Text);
        if (text.Length > MaxLength - (EditingText.Length - draft.Replacement.Length)) { return; }
        if (text != update.Text) { update = new(text, text.Length, []); }
        _composition = draft with { Update = update with { Caret = Math.Clamp(update.Caret, 0, text.Length) } };
        _revealCaret = true;
        InvalidateRender();
    }

    void ITextCompositionTarget.EndComposition(string? committedText)
    {
        if (_composition is not { } draft) { return; }
        _composition = null;
        _revealCaret = true;
        InvalidateRender();
        if (!string.IsNullOrEmpty(committedText) && draft.EditVersion == _editVersion)
        {
            string result = NormalizeInput(committedText);
            if (result.Length != 0) { Replace(draft.Replacement.Start, draft.Replacement.Length, result); }
        }
    }

    Rect2D? ITextCompositionTarget.GetCompositionCaret(object? presentedState) =>
        _composition is not null && presentedState is EditorFrame frame && frame.Version == _documentVersion ? frame.Caret : null;

    private void DrawCompositionClauses(DrawingContext context, TextCaretMap map, Point2D origin, int start, TextComposition update)
    {
        var clauses = update.Clauses.IsDefaultOrEmpty
            ? System.Collections.Immutable.ImmutableArray.Create(new CompositionClause(0, update.Text.Length, false))
            : update.Clauses;
        foreach (var clause in clauses)
        {
            int first = Math.Clamp(clause.Start, 0, update.Text.Length);
            int last = Math.Clamp(clause.End, first, update.Text.Length);
            foreach (var rect in map.GetSelectionBounds(new(start + first, last - first)))
            {
                if (clause.Selected && SelectionBrush is { } selected)
                {
                    context.FillRectangle(new(origin.X + rect.X, origin.Y + rect.Y, rect.Width, rect.Height), selected);
                }
                if ((CaretBrush ?? Foreground) is { } brush)
                {
                    double y = origin.Y + rect.Bottom - 1;
                    context.DrawLine(new(new(origin.X + rect.X, y), new(origin.X + rect.Right, y)), brush, new(1));
                }
            }
        }
    }

    private sealed record CompositionDraft(TextRange Replacement, ulong EditVersion, TextComposition? Update);
}
