using System.Buffers;
using System.Text;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Controls;

public readonly record struct TextSelection(int AnchorIndex, TextCaret Caret)
{
    public TextRange Range
    {
        get
        {
            int start = Math.Min(AnchorIndex, Caret.Utf16Index);
            return new(start, checked(Math.Max(AnchorIndex, Caret.Utf16Index) - start));
        }
    }
}

public sealed partial class TextBox : Control, ITextCompositionTarget
{
    private const int TextLimit = 65_536;
    private const int LineLimit = 4_096;
    private const int HistoryEntries = 128;
    private const int HistoryUnits = 1_048_576;
    private const PropertyEffects TextEffects = PropertyEffects.Measure | PropertyEffects.Render;

    public static readonly Property<string> TextProperty = Property<string>.Register<TextBox>(
        nameof(Text), new("", TextEffects, value => value is not null && value.Length <= TextLimit));
    public static readonly Property<bool> IsMultilineProperty =
        Property<bool>.Register<TextBox>(nameof(IsMultiline), new(false, TextEffects));
    public static readonly Property<bool> IsReadOnlyProperty =
        Property<bool>.Register<TextBox>(nameof(IsReadOnly), new(false));
    public static readonly Property<int> MaxLengthProperty =
        Property<int>.Register<TextBox>(nameof(MaxLength), new(TextLimit, validate: length => length is >= 0 and <= TextLimit));
    public static readonly Property<DrawingBrush?> SelectionBrushProperty =
        Appearance<TextBox, DrawingBrush?>(nameof(SelectionBrush), null);
    public static readonly Property<DrawingBrush?> CaretBrushProperty =
        Appearance<TextBox, DrawingBrush?>(nameof(CaretBrush), null);

    private static readonly PropertyKey<TextSelection> SelectionKey =
        Property<TextSelection>.RegisterReadOnly<TextBox>(nameof(Selection), new(default, PropertyEffects.Render));
    private static readonly PropertyKey<bool> UndoKey = Property<bool>.RegisterReadOnly<TextBox>(nameof(CanUndo), new(false));
    private static readonly PropertyKey<bool> RedoKey = Property<bool>.RegisterReadOnly<TextBox>(nameof(CanRedo), new(false));
    private static readonly PropertyKey<double> HorizontalOffsetKey =
        Property<double>.RegisterReadOnly<TextBox>(nameof(HorizontalOffset), new(0));
    private static readonly PropertyKey<double> VerticalOffsetKey =
        Property<double>.RegisterReadOnly<TextBox>(nameof(VerticalOffset), new(0));
    public static readonly Property<TextSelection> SelectionProperty = SelectionKey.Property;
    public static readonly Property<bool> CanUndoProperty = UndoKey.Property;
    public static readonly Property<bool> CanRedoProperty = RedoKey.Property;
    public static readonly Property<double> HorizontalOffsetProperty = HorizontalOffsetKey.Property;
    public static readonly Property<double> VerticalOffsetProperty = VerticalOffsetKey.Property;

    private int[] _boundaries = [0];
    private readonly List<HistoryEntry> _undo = [], _redo = [];
    private int _historyUnits;
    private bool _historyEdit;
    private ulong _documentVersion;
    private ulong _editVersion;
    private bool _revealCaret = true;
    private PointerId? _selectionPointer;
    private double? _preferredX;
    private TextLayout? _mappedLayout;
    private TextCaretMap? _caretMap;
    private EditorFrame? _recordedFrame;
    private EditorFrame? _preparedFrame;
    private Vector2D _requestedOffset;
    private ITextClipboard? _clipboard;
    private string? _bindingDraft;
    private string EditingText => _bindingDraft ?? Text;

    public TextBox()
    {
        Focusable = true;
        Cursor = CursorShape.Text;
        AddHandler(InputEvents.KeyPressed, EditKey);
        AddHandler(InputEvents.TextInput, InputText);
        AddHandler(InputEvents.PointerPressed, PointerPressed);
        AddHandler(InputEvents.PointerMoved, PointerMoved);
        AddHandler(InputEvents.PointerReleased, (_, e) =>
        {
            if (_selectionPointer == e.Sample.Id && e.ChangedButton == PointerButton.Primary)
            {
                _selectionPointer = null;
                e.Handled = true;
            }
        });
        AddHandler(InputEvents.PointerCanceled, (_, e) =>
        {
            if (_selectionPointer == e.Sample.Id) { _selectionPointer = null; }
        }, handledEventsToo: true);
        AddHandler(InputEvents.PointerCaptureChanged, (_, e) =>
        {
            if (_selectionPointer == e.PointerId && e.Current != this) { _selectionPointer = null; }
        }, handledEventsToo: true);
        AddHandler(InputEvents.FocusLost, (_, _) =>
        {
            EndSelection();
            if (GetBinding(TextProperty)?.Trigger == BindingUpdateTrigger.FocusLost) { CommitBindingDraft(BindingEditStage.FocusLost); }
        }, handledEventsToo: true);
        AddHandler(InputEvents.FocusGained, (_, _) => InvalidateRender(), handledEventsToo: true);
        AddHandler(InputEvents.PointerWheel, Wheel);
    }

    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public bool IsMultiline { get => GetValue(IsMultilineProperty); set => SetValue(IsMultilineProperty, value); }
    public bool IsReadOnly { get => GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
    public int MaxLength { get => GetValue(MaxLengthProperty); set => SetValue(MaxLengthProperty, value); }
    public TextSelection Selection => GetValue(SelectionProperty);
    public bool CanUndo => GetValue(CanUndoProperty);
    public bool CanRedo => GetValue(CanRedoProperty);
    public double HorizontalOffset => GetValue(HorizontalOffsetProperty);
    public double VerticalOffset => GetValue(VerticalOffsetProperty);
    public DrawingBrush? SelectionBrush { get => GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }
    public DrawingBrush? CaretBrush { get => GetValue(CaretBrushProperty); set => SetValue(CaretBrushProperty, value); }
    public ITextClipboard? Clipboard
    {
        get { VerifyAccess(); return _clipboard; }
        set { VerifyAccess(); VerifyMutationAllowed(); _clipboard = value; }
    }

    public event EventHandler<ValueChangedEventArgs<string>>? TextChanged;
    public event EventHandler<ValueChangedEventArgs<TextSelection>>? SelectionChanged;

    public void Select(int anchorIndex, int caretIndex) => Select(anchorIndex, new TextCaret(caretIndex));

    public void Select(int anchorIndex, TextCaret caret)
    {
        VerifyAccess();
        VerifyBoundary(anchorIndex);
        VerifyBoundary(caret.Utf16Index);
        if (!Enum.IsDefined(caret.Affinity)) { throw new ArgumentOutOfRangeException(nameof(caret)); }
        _preferredX = null;
        SelectCore(new(anchorIndex, caret));
    }

    public void SelectAll() => Select(0, new TextCaret(EditingText.Length, TextAffinity.Upstream));

    public bool Copy()
    {
        if (!IsEffectivelyEnabled || ClipboardService is not { } clipboard || Selection.Range is not { Length: > 0 } range)
        {
            return false;
        }
        return clipboard.TryWriteText(EditingText.Substring(range.Start, range.Length));
    }

    public bool Cut()
    {
        if (!CanEdit || Selection.Range.Length == 0) { return false; }
        ulong version = _editVersion;
        AttachmentStamp stamp = new(this);
        return Copy() && stamp.IsCurrent && version == _editVersion && CanEdit && ReplaceSelection("");
    }

    public bool Paste()
    {
        if (!CanEdit || ClipboardService is not { } clipboard) { return false; }
        ulong version = _editVersion;
        AttachmentStamp stamp = new(this);
        return clipboard.TryReadText(out string? text) && stamp.IsCurrent && version == _editVersion && CanEdit &&
            ReplaceSelection(NormalizeInput(text));
    }

    public bool Undo() => RestoreHistory(_undo, _redo, undo: true);
    public bool Redo() => RestoreHistory(_redo, _undo, undo: false);

    public bool ScrollTo(double horizontalOffset, double verticalOffset)
    {
        VerifyAccess();
        VerifyMutationAllowed();
        if (!double.IsFinite(horizontalOffset) || !double.IsFinite(verticalOffset))
        {
            throw new ArgumentOutOfRangeException(nameof(horizontalOffset), "Offsets must be finite.");
        }
        if (_preparedFrame is not { } frame) { return false; }
        Vector2D offset = ClampOffset(new(horizontalOffset, verticalOffset), frame.Viewport, frame.Extent);
        if (offset == _requestedOffset) { return false; }
        PublishOffsets(offset, invalidate: true);
        return true;
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.TextBox;
    internal override StyleStates ControlStates =>
        base.ControlStates | (IsReadOnly ? StyleStates.ReadOnly : StyleStates.None);
    internal override bool AffectsValueCascade(PropertyDefinition property) =>
        property == IsReadOnlyProperty || base.AffectsValueCascade(property);

    protected override void ValidatePropertyValue<T>(Property<T> property, T value)
    {
        base.ValidatePropertyValue(property, value);
        if ((ReferenceEquals(property, TextProperty) || ReferenceEquals(property, IsMultilineProperty) ||
            ReferenceEquals(property, MaxLengthProperty)) &&
            !IsValid(Text, IsMultiline, MaxLength))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "The text is invalid for this editor's mode or limits.");
        }
    }

    internal override void CollectDependentEdits(PropertyBatch batch)
    {
        base.CollectDependentEdits(batch);
        bool replace = batch.Changed(this, TextProperty);
        bool resetHistory = !_historyEdit && (replace || batch.Changed(this, IsMultilineProperty) ||
            batch.Changed(this, MaxLengthProperty));
        if (replace)
        {
            string text = Text;
            if (!IsValid(text, IsMultiline, MaxLength))
            {
                throw new ArgumentOutOfRangeException(nameof(Text), "The value is invalid for this editor.");
            }
            int[] boundaries = GetBoundaries(text);
            if (!batch.TryGetEdit(this, SelectionProperty, out _))
            {
                TextSelection previous = Selection;
                batch.Add(PropertyEdit.Write(this, SelectionKey, new(
                    PreviousBoundary(boundaries, previous.AnchorIndex),
                    new(PreviousBoundary(boundaries, previous.Caret.Utf16Index), previous.Caret.Affinity))));
            }
            batch.OnCommit(() =>
            {
                _boundaries = boundaries;
                _documentVersion++;
                _preferredX = null;
            });
        }
        if (resetHistory)
        {
            batch.Add(PropertyEdit.Write(this, UndoKey, false));
            batch.Add(PropertyEdit.Write(this, RedoKey, false));
            batch.OnCommit(() =>
            {
                _undo.Clear();
                _redo.Clear();
                _historyUnits = 0;
            });
        }
        if (replace || batch.Changed(this, SelectionProperty) || batch.Changed(this, IsReadOnlyProperty))
        {
            batch.OnCommit(() => { _editVersion++; _revealCaret = true; });
        }
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (_composition is { } composition && composition.EditVersion != _editVersion)
        {
            Input?.CancelTextComposition(this);
        }
        if (change.Property == TextProperty)
        {
            _bindingDraft = null;
            ControlEvents.Notify(TextChanged, this, (string)change.OldValue!, (string)change.NewValue!);
        }
        else if (change.Property == SelectionProperty)
        {
            ControlEvents.Notify(SelectionChanged, this, (TextSelection)change.OldValue!, (TextSelection)change.NewValue!);
        }
    }

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        Size2D text = TextSize(LayoutText(EditingText));
        return new(Math.Min(text.Width + 1, available.Width ?? double.MaxValue),
            Math.Min(text.Height, available.Height ?? double.MaxValue));
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        var composition = _composition;
        string display = composition is { Update: { } update }
            ? string.Concat(EditingText.AsSpan(0, composition.Replacement.Start), update.Text,
                EditingText.AsSpan(composition.Replacement.Start + composition.Replacement.Length))
            : EditingText;
        TextLayout? layout = LayoutText(display);
        TextCaretMap? map = Map(layout);
        Size2D extent = layout is null ? default : new(layout.Measurement.AdvanceWidth + 1, TextSize(layout).Height);
        Vector2D offset = ClampOffset(_requestedOffset, bounds, extent);
        TextCaret caretPosition = composition?.Update is { } preedit
            ? new(PreviousBoundary(GetBoundaries(display), composition.Replacement.Start + preedit.Caret)) : Selection.Caret;
        Rect2D caret = map?.GetCaretBounds(caretPosition) ?? default;
        if (_revealCaret && map is not null)
        {
            offset = ClampOffset(new(Reveal(offset.X, bounds.Width, caret.X, caret.X + 1),
                Reveal(offset.Y, bounds.Height, caret.Y, caret.Bottom)), bounds, extent);
        }
        var localCaret = new Rect2D(bounds.X - offset.X + caret.X, bounds.Y - offset.Y + caret.Y, 1, caret.Height);
        EditorFrame frame = new(_documentVersion, map, bounds, extent, offset, localCaret);
        _recordedFrame = frame;
        if (Tree is { } tree)
        {
            ulong edit = _editVersion;
            tree.AfterPreparation(() =>
            {
                if (Tree != tree || edit != _editVersion || _documentVersion != frame.Version) { return; }
                _preparedFrame = frame;
                PublishOffsets(frame.Offset, invalidate: false);
            });
        }
        if (layout is null || map is null || bounds.Width <= 0 || bounds.Height <= 0) { return; }
        Point2D origin = new(bounds.X - offset.X, bounds.Y - offset.Y);
        context.PushClip(bounds);
        if (composition?.Update is { } active)
        {
            DrawCompositionClauses(context, map, origin, composition.Replacement.Start, active);
        }
        else if (SelectionBrush is { } selectionBrush)
        {
            foreach (Rect2D rect in map.GetSelectionBounds(Selection.Range))
            {
                context.FillRectangle(new(origin.X + rect.X, origin.Y + rect.Y, rect.Width, rect.Height), selectionBrush);
            }
        }
        if (Foreground is { } foreground) { context.DrawText(layout, origin, foreground); }
        if (IsFocused && CaretBrush is { } caretBrush)
        {
            context.FillRectangle(localCaret, caretBrush);
        }
        context.Pop();
    }

    internal override object? CaptureInteractionState() => _recordedFrame;

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        if (_bindingDraft is not null) { ResetBindingDraft(); }
        _composition = null;
        _selectionPointer = null;
        _preparedFrame = null;
        base.OnDetachedFromTree(tree);
    }

    private bool CanEdit => IsEffectivelyEnabled && !IsReadOnly;
    private ITextClipboard? ClipboardService => Clipboard ?? Root?.Clipboard;

    private void SelectCore(TextSelection selection)
    {
        if (selection != Selection) { SetValue(SelectionKey, selection); }
    }

    private bool ReplaceSelection(string replacement)
    {
        TextRange range = Selection.Range;
        return Replace(range.Start, range.Length, replacement);
    }

    internal bool ReplaceFromAccessibility(string value) =>
        CanEdit && IsValid(value, IsMultiline, MaxLength) &&
            (value == EditingText || Replace(0, EditingText.Length, value));

    private bool Replace(int start, int length, string replacement)
    {
        string current = EditingText;
        if (!CanEdit || replacement.Length > MaxLength - (current.Length - length)) { return false; }
        string text = string.Concat(current.AsSpan(0, start), replacement, current.AsSpan(start + length));
        if (text == current || !IsValid(text, IsMultiline, MaxLength)) { return false; }
        int intended = start + replacement.Length;
        int[] boundaries = GetBoundaries(text);
        int index = Array.BinarySearch(boundaries, intended);
        int cursor = boundaries[index < 0 ? ~index : index];
        TextSelection selection = new(cursor, new(cursor, TextAffinity.Upstream));
        var entry = new HistoryEntry(current, Selection, text, selection);
        return ApplyHistoryEdit(text, selection, canUndo: true, canRedo: false, () =>
        {
            foreach (HistoryEntry discarded in _redo) { _historyUnits -= discarded.Units; }
            _redo.Clear();
            _undo.Add(entry);
            _historyUnits += entry.Units;
            while (_undo.Count > HistoryEntries || _historyUnits > HistoryUnits)
            {
                _historyUnits -= _undo[0].Units;
                _undo.RemoveAt(0);
            }
        });
    }

    private bool RestoreHistory(List<HistoryEntry> source, List<HistoryEntry> destination, bool undo)
    {
        if (!CanEdit || source.Count == 0) { return false; }
        HistoryEntry entry = source[^1];
        return ApplyHistoryEdit(undo ? entry.Before : entry.After, undo ? entry.BeforeSelection : entry.AfterSelection,
            canUndo: undo ? source.Count > 1 : true, canRedo: !undo ? source.Count > 1 : true, () =>
            {
                source.RemoveAt(source.Count - 1);
                destination.Add(entry);
            });
    }

    private bool ApplyHistoryEdit(string text, TextSelection selection, bool canUndo, bool canRedo, Action history)
    {
        VerifyMutationAllowed();
        _historyEdit = true;
        try
        {
            if (GetBinding(TextProperty) is not null)
            {
                BindingUpdateResult result = EditValue(TextProperty, text, BindingEditStage.Change, out _);
                if (result is BindingUpdateResult.Rejected or BindingUpdateResult.Unavailable) { return false; }
                if (result == BindingUpdateResult.Pending || Text != text)
                {
                    _bindingDraft = text;
                    _boundaries = GetBoundaries(text);
                    _documentVersion++;
                    _editVersion++;
                    InvalidateLayout(measure: true);
                }
                ApplyEdits([PropertyEdit.Write(this, SelectionKey, selection), PropertyEdit.Write(this, UndoKey, canUndo),
                    PropertyEdit.Write(this, RedoKey, canRedo)], history);
                return true;
            }
            ApplyEdits([PropertyEdit.Write(this, TextProperty, text), PropertyEdit.Write(this, SelectionKey, selection),
                PropertyEdit.Write(this, UndoKey, canUndo), PropertyEdit.Write(this, RedoKey, canRedo)], () =>
                {
                    history();
                    _historyEdit = false;
                });
            return true;
        }
        finally { _historyEdit = false; }
    }

    private void InputText(object? sender, TextInputEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this) || IsReadOnly) { return; }
        e.Handled = true;
        if (_composition is not null) { return; }
        string text = NormalizeInput(e.Text);
        if (text.Length == 0 || e.RepeatCount > MaxLength / text.Length) { return; }
        _ = ReplaceSelection(e.RepeatCount == 1 ? text : string.Concat(Enumerable.Repeat(text, e.RepeatCount)));
    }

    private void CommitBindingDraft(BindingEditStage stage)
    {
        if (_bindingDraft is not { } draft) { return; }
        BindingUpdateResult result = EditValue(TextProperty, draft, stage, out _);
        if (result is BindingUpdateResult.Rejected or BindingUpdateResult.Unavailable or BindingUpdateResult.Unchanged)
        {
            ResetBindingDraft();
        }
    }

    private void ResetBindingDraft()
    {
        GetBinding(TextProperty)?.CancelPendingEdit();
        _bindingDraft = null;
        _boundaries = GetBoundaries(Text);
        TextSelection selection = Selection;
        SelectCore(new(PreviousBoundary(_boundaries, selection.AnchorIndex),
            new(PreviousBoundary(_boundaries, selection.Caret.Utf16Index), selection.Caret.Affinity)));
        _documentVersion++;
        _editVersion++;
        InvalidateLayout(measure: true);
    }

    private void EditKey(object? sender, KeyEventArgs e)
    {
        if (_composition is not null) { e.Handled = true; return; }
        if (!ReferenceEquals(e.OriginalSource, this) ||
            (e.Input.Modifiers & (KeyModifiers.Alt | KeyModifiers.Meta)) != 0) { return; }
        bool control = (e.Input.Modifiers & KeyModifiers.Control) != 0;
        bool shift = (e.Input.Modifiers & KeyModifiers.Shift) != 0;
        Key key = e.Input.LogicalKey;
        if (control)
        {
            switch (key)
            {
                case Key.Enter: case Key.NumpadEnter:
                    if (_bindingDraft is null) { return; }
                    CommitBindingDraft(BindingEditStage.Commit);
                    break;
                case Key.A: SelectAll(); break;
                case Key.C: _ = Copy(); break;
                case Key.X: _ = Cut(); break;
                case Key.V: _ = Paste(); break;
                case Key.Z: if (shift) { _ = Redo(); } else { _ = Undo(); } break;
                case Key.Y: _ = Redo(); break;
                case Key.Home: case Key.End: MoveCaret(key, shift, wholeDocument: true); break;
                default: return;
            }
        }
        else
        {
            switch (key)
            {
                case Key.Left: case Key.Right: case Key.Home: case Key.End:
                    MoveCaret(key, shift, wholeDocument: false); break;
                case Key.Up: case Key.Down:
                    if (!IsMultiline) { return; }
                    MoveCaret(key, shift, wholeDocument: false); break;
                case Key.Backspace: case Key.Delete: Delete(key == Key.Backspace); break;
                case Key.Enter: case Key.NumpadEnter:
                    if (!IsMultiline)
                    {
                        if (_bindingDraft is null) { return; }
                        CommitBindingDraft(BindingEditStage.Commit);
                        break;
                    }
                    _ = ReplaceSelection("\n");
                    break;
                case Key.Escape:
                    if (_selectionPointer is null && _bindingDraft is null) { return; }
                    if (_bindingDraft is not null) { ResetBindingDraft(); }
                    EndSelection();
                    break;
                default: return;
            }
        }
        e.Handled = true;
    }

    private void MoveCaret(Key key, bool extend, bool wholeDocument)
    {
        TextSelection selection = Selection;
        TextCaret caret = selection.Caret;
        TextCaretMap? map = Map(LayoutText(EditingText));
        if (key is Key.Up or Key.Down && map is not null)
        {
            _preferredX ??= map.GetCaretBounds(caret).X;
            caret = map.MoveVertical(caret, key == Key.Up ? -1 : 1, _preferredX.Value);
        }
        else
        {
            _preferredX = null;
            if (key is Key.Home or Key.End)
            {
                caret = wholeDocument || map is null ? new(key == Key.Home ? 0 : EditingText.Length) :
                    map.GetLineBoundary(caret, key == Key.End);
            }
            else
            {
                int delta = key == Key.Left ? -1 : 1;
                caret = map?.MoveHorizontal(caret, delta) ?? new(LogicalStep(caret.Utf16Index, delta));
            }
        }
        SelectCore(new(extend ? selection.AnchorIndex : caret.Utf16Index, caret));
    }

    private void Delete(bool previous)
    {
        if (!CanEdit) { return; }
        TextRange range = Selection.Range;
        if (range.Length > 0) { _ = ReplaceSelection(""); return; }
        int index = Selection.Caret.Utf16Index;
        int neighbor = LogicalStep(index, previous ? -1 : 1);
        if (neighbor != index) { _ = Replace(Math.Min(index, neighbor), Math.Abs(index - neighbor), ""); }
    }

    private void PointerPressed(object? sender, PointerEventArgs e)
    {
        if (_composition is not null && e.ChangedButton == PointerButton.Primary)
        {
            Input?.CancelTextComposition(this);
            e.Handled = true;
            return;
        }
        if (e.ChangedButton != PointerButton.Primary || _selectionPointer is not null ||
            !TryPointer(e, out EditorFrame? frame, out Point2D point)) { return; }
        _ = TryFocus();
        if (Input?.TryCapturePointer(e.Sample.Id, this) != true) { return; }
        _selectionPointer = e.Sample.Id;
        e.Handled = true;
        TextCaret caret = FrameCaret(frame!, point, frame!.Offset);
        Select((e.Sample.Modifiers & KeyModifiers.Shift) != 0 ? Selection.AnchorIndex : caret.Utf16Index, caret);
    }

    private void PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_selectionPointer != e.Sample.Id || !TryPointer(e, out EditorFrame? frame, out Point2D point)) { return; }
        EditorFrame current = frame!;
        double dx = Outside(point.X, current.Viewport.X, current.Viewport.Right);
        double dy = Outside(point.Y, current.Viewport.Y, current.Viewport.Bottom);
        Vector2D offset = current.Offset;
        if (dx != 0 || dy != 0)
        {
            _ = ScrollTo(_requestedOffset.X + dx, _requestedOffset.Y + dy);
            offset = _requestedOffset;
        }
        TextCaret caret = FrameCaret(current, point, offset);
        Select(Selection.AnchorIndex, caret);
        e.Handled = true;
    }

    private bool TryPointer(PointerEventArgs e, out EditorFrame? frame, out Point2D point)
    {
        frame = e.Snapshot?.Find(this)?.InteractionState as EditorFrame;
        point = default;
        return frame is { Map: not null } && frame.Version == _documentVersion && e.TryGetPosition(this, out point);
    }

    private void EndSelection()
    {
        PointerId? pointer = _selectionPointer;
        _selectionPointer = null;
        if (pointer is PointerId id && Input?.GetPointerState(id)?.Captured == this)
        {
            _ = Input.ReleasePointerCapture(id, this);
        }
        InvalidateRender();
    }

    private void Wheel(object? sender, PointerEventArgs e)
    {
        bool horizontal = !IsMultiline || (e.Sample.Modifiers & KeyModifiers.Shift) != 0;
        if (ScrollTo(HorizontalOffset + 36 * (e.WheelDeltaX - (horizontal ? e.WheelDeltaY : 0)),
            VerticalOffset - (horizontal ? 0 : 36 * e.WheelDeltaY))) { e.Handled = true; }
    }

    private void PublishOffsets(Vector2D offset, bool invalidate)
    {
        ApplyEdits([PropertyEdit.Write(this, HorizontalOffsetKey, offset.X),
            PropertyEdit.Write(this, VerticalOffsetKey, offset.Y)], () =>
            {
                _requestedOffset = offset;
                _revealCaret = false;
            });
        if (invalidate) { InvalidateRender(); }
    }

    private TextCaretMap? Map(TextLayout? layout)
    {
        if (!ReferenceEquals(layout, _mappedLayout))
        {
            _caretMap = layout?.CreateCaretMap();
            _mappedLayout = layout;
        }
        return _caretMap;
    }

    private static TextCaret FrameCaret(EditorFrame frame, Point2D point, Vector2D offset) =>
        frame.Map!.HitTest(new(point.X - frame.Viewport.X + offset.X, point.Y - frame.Viewport.Y + offset.Y));

    private static Vector2D ClampOffset(Vector2D offset, Rect2D viewport, Size2D extent) =>
        new(Math.Clamp(offset.X, 0, Math.Max(0, extent.Width - viewport.Width)),
            Math.Clamp(offset.Y, 0, Math.Max(0, extent.Height - viewport.Height)));

    private static double Reveal(double offset, double length, double start, double end) =>
        start < offset ? start : end > offset + length ? Math.Max(start - length + 1, end - length) : offset;
    private static double Outside(double position, double start, double end) =>
        position < start ? position - start : position > end ? position - end : 0;

    private void VerifyBoundary(int index)
    {
        if (Array.BinarySearch(_boundaries, index) < 0) { throw new ArgumentOutOfRangeException(nameof(index)); }
    }

    private int LogicalStep(int index, int direction) =>
        _boundaries[Math.Clamp(Array.BinarySearch(_boundaries, index) + direction, 0, _boundaries.Length - 1)];

    private static int PreviousBoundary(int[] boundaries, int position)
    {
        int index = Array.BinarySearch(boundaries, position);
        return boundaries[index < 0 ? ~index - 1 : index];
    }

    private static int[] GetBoundaries(string text) =>
        TextLayoutEngine.GetGraphemeClusters(text).Select(range => range.Start).Append(text.Length).ToArray();

    private string NormalizeInput(string text) =>
        text.Replace('\f', '\n').ReplaceLineEndings(IsMultiline ? "\n" : " ");

    private static bool IsValid(string? text, bool multiline, int maximum)
    {
        if (text is null || text.Length > maximum) { return false; }
        int lines = 1;
        for (int offset = 0; offset < text.Length;)
        {
            char first = text[offset];
            if (first == '\0' || Rune.DecodeFromUtf16(text.AsSpan(offset), out _, out int consumed) != OperationStatus.Done)
            {
                return false;
            }
            if (first is '\r' or '\n' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029')
            {
                if (!multiline || ++lines > LineLimit) { return false; }
                if (first == '\r' && offset + 1 < text.Length && text[offset + 1] == '\n') { consumed++; }
            }
            offset += consumed;
        }
        return true;
    }

    private sealed record HistoryEntry(string Before, TextSelection BeforeSelection, string After, TextSelection AfterSelection)
    {
        internal int Units => Before.Length + After.Length;
    }

    private sealed record EditorFrame(ulong Version, TextCaretMap? Map, Rect2D Viewport, Size2D Extent,
        Vector2D Offset, Rect2D Caret);
}
