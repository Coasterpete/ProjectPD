using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Controls;

public sealed record SelectionItem(string Text, string? AccessibleName = null);
public readonly record struct ItemRenderState(int Index, bool IsSelected, bool IsActive, bool IsEnabled);
public delegate void ItemRenderer(DrawingContext context, ItemsControl owner, SelectionItem item,
    Rect2D bounds, ItemRenderState state);

internal static class SingleSelection
{
    internal static int Offset(int index, int count, int distance, bool wrap)
    {
        if (count == 0) { return -1; }
        if (index < 0) { return distance < 0 ? count - 1 : 0; }
        long next = (long)index + distance;
        return wrap ? (int)((next % count + count) % count) : (int)Math.Clamp(next, 0, count - 1);
    }
}

public abstract class ItemsControl : Control
{
    private const PropertyEffects SizeAndPaint = PropertyEffects.Measure | PropertyEffects.Render;
    public static readonly Property<ImmutableArray<SelectionItem>> ItemsProperty =
        Property<ImmutableArray<SelectionItem>>.Register<ItemsControl>(nameof(Items),
            new([], SizeAndPaint, items => !items.IsDefault && items.All(item => item is { Text: not null })));
    public static readonly Property<int> SelectedIndexProperty =
        Property<int>.Register<ItemsControl>(nameof(SelectedIndex), new(-1, PropertyEffects.Render));
    private static readonly PropertyKey<SelectionItem?> SelectedItemKey =
        Property<SelectionItem?>.RegisterReadOnly<ItemsControl>(nameof(SelectedItem), new(null));
    public static readonly Property<SelectionItem?> SelectedItemProperty = SelectedItemKey.Property;
    public static readonly Property<double> ItemHeightProperty =
        Appearance<ItemsControl, double>(nameof(ItemHeight), 24, SizeAndPaint, IsPositive);
    public static readonly Property<double> ItemSpacingProperty =
        Appearance<ItemsControl, double>(nameof(ItemSpacing), 0, SizeAndPaint, IsExtent);
    public static readonly Property<DrawingBrush?> SelectionBrushProperty =
        Appearance<ItemsControl, DrawingBrush?>(nameof(SelectionBrush), null);
    public static readonly Property<DrawingBrush?> ActiveItemBrushProperty =
        Appearance<ItemsControl, DrawingBrush?>(nameof(ActiveItemBrush), null);
    public static readonly Property<ItemRenderer?> ItemRendererProperty =
        Appearance<ItemsControl, ItemRenderer?>(nameof(ItemRenderer), null);

    private readonly Dictionary<string, TextLayout> _rowText = new(StringComparer.Ordinal);
    private ControlTextServices? _rowServices;
    private TextFormat? _rowFormat;
    internal ulong ItemsVersion { get; private set; }

    protected ItemsControl() => Focusable = true;
    public ImmutableArray<SelectionItem> Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public int SelectedIndex { get => GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }
    public SelectionItem? SelectedItem => GetValue(SelectedItemProperty);
    public double ItemHeight { get => GetValue(ItemHeightProperty); set => SetValue(ItemHeightProperty, value); }
    public double ItemSpacing { get => GetValue(ItemSpacingProperty); set => SetValue(ItemSpacingProperty, value); }
    public DrawingBrush? SelectionBrush { get => GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }
    public DrawingBrush? ActiveItemBrush { get => GetValue(ActiveItemBrushProperty); set => SetValue(ActiveItemBrushProperty, value); }
    public ItemRenderer? ItemRenderer { get => GetValue(ItemRendererProperty); set => SetValue(ItemRendererProperty, value); }
    public event EventHandler<ValueChangedEventArgs<int>>? SelectionChanged;

    private int? _projectedSelection;

    internal void SetProjectedItems(ImmutableArray<SelectionItem> items, int selected)
    {
        _projectedSelection = selected;
        try
        {
            ApplyEdits([PropertyEdit.Write(this, ItemsProperty, items),
                PropertyEdit.Write(this, SelectedIndexProperty, selected)], () => _projectedSelection = null);
        }
        finally { _projectedSelection = null; }
    }

    internal double Pitch => Math.Min(double.MaxValue, ItemHeight + ItemSpacing);
    internal double ItemsHeight => Items.Length == 0 ? 0 :
        Math.Min(double.MaxValue, (Items.Length - 1) * Pitch + ItemHeight);

    protected override void ValidatePropertyValue<T>(Property<T> property, T value)
    {
        base.ValidatePropertyValue(property, value);
        if (ReferenceEquals(property, SelectedIndexProperty) && (SelectedIndex < -1 || SelectedIndex >= Items.Length))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "The selected index must identify a current item or be -1.");
        }
    }

    internal override void CollectDependentEdits(PropertyBatch batch)
    {
        base.CollectDependentEdits(batch);
        bool itemsChanged = batch.Changed(this, ItemsProperty);
        if (itemsChanged)
        {
            batch.Add(PropertyEdit.Write(this, SelectedIndexProperty, _projectedSelection ?? -1));
            batch.OnCommit(() => ItemsVersion++);
        }
        if (itemsChanged || batch.Changed(this, SelectedIndexProperty))
        {
            int index = SelectedIndex;
            if (index < -1 || index >= Items.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(SelectedIndex), "The index must identify a current item or be -1.");
            }
            batch.Add(PropertyEdit.Write(this, SelectedItemKey, index < 0 ? null : Items[index]));
            batch.Add(SelectedEdit(this, index >= 0));
        }
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIndexProperty)
        {
            ControlEvents.Notify(SelectionChanged, this, (int)change.OldValue!, (int)change.NewValue!);
        }
    }

    internal override void OnEffectivePropertyChanged(PropertyDefinition property)
    {
        base.OnEffectivePropertyChanged(property);
        if ((property.Effects & (PropertyEffects.Render | PropertyEffects.Measure)) != 0)
        {
            InvalidateRows((property.Effects & PropertyEffects.Measure) != 0);
        }
    }

    internal virtual void InvalidateRows(bool measure) { }

    protected virtual void DrawItem(DrawingContext context, SelectionItem item, Rect2D bounds, ItemRenderState state)
    {
        if (ItemRenderer is { } renderer)
        {
            renderer(context, this, item, bounds, state);
            return;
        }
        DrawingBrush? fill = state.IsActive ? ActiveItemBrush ?? SelectionBrush :
            state.IsSelected ? SelectionBrush : null;
        if (fill is not null) { context.FillRectangle(bounds, fill); }
        if (Foreground is { } foreground && GetRowText(item.Text) is { } layout)
        {
            var metrics = layout.Measurement;
            Rect2D ink = metrics.InkBounds;
            double y = bounds.Y + (bounds.Height - metrics.LogicalBounds.Height) / 2 - metrics.LogicalBounds.Y;
            if (ink.Height > 0)
            {
                double freeHeight = bounds.Height - ink.Height;
                if (freeHeight >= 0)
                {
                    double gutter = Math.Min(1, freeHeight / 2);
                    double top = bounds.Y - ink.Y + gutter;
                    y = Math.Clamp(y, top, Math.Max(top, bounds.Bottom - ink.Bottom - gutter));
                }
                else { y = bounds.Y + freeHeight / 2 - ink.Y; }
            }
            double x = bounds.X + Math.Min(4, bounds.Width) - Math.Min(0, ink.X);
            context.DrawText(layout, new(x, y), foreground);
        }
    }

    internal void DrawRow(DrawingContext context, int index, Rect2D bounds, bool active, bool markSelected = true)
    {
        if ((uint)index >= (uint)Items.Length) { return; }
        context.PushClip(bounds);
        DrawItem(context, Items[index], bounds, new(index, markSelected && index == SelectedIndex, active, IsEffectivelyEnabled));
        context.Pop();
    }

    internal int MoveIndex(Key key, int current, double viewport)
    {
        int count = Items.Length;
        if (count == 0) { return -1; }
        int page = Math.Max(1, (int)Math.Min(count, Math.Floor(viewport / Pitch)));
        return key switch
        {
            Key.Up => SingleSelection.Offset(current, count, -1, wrap: false),
            Key.Down => SingleSelection.Offset(current, count, 1, wrap: false),
            Key.Home => 0,
            Key.End => count - 1,
            Key.PageUp => SingleSelection.Offset(Math.Max(0, current), count, -page, wrap: false),
            Key.PageDown => SingleSelection.Offset(current, count, page, wrap: false),
            _ => current
        };
    }

    internal TextLayout? GetRowText(string text)
    {
        ControlTextServices? services = TextServices;
        TextFormat? format = TextFormat ?? services?.DefaultFormat;
        if (!ReferenceEquals(services, _rowServices) || !ReferenceEquals(format, _rowFormat))
        {
            _rowText.Clear();
            (_rowServices, _rowFormat) = (services, format);
        }
        if (services is null || format is null) { return null; }
        if (_rowText.TryGetValue(text, out TextLayout? layout)) { return layout; }
        if (_rowText.Count == 128) { _rowText.Clear(); }
        layout = services.Engine.Layout(text, services.Fonts, format);
        _rowText.Add(text, layout);
        return layout;
    }
}

public sealed class ListBox : ItemsControl
{
    private static readonly PropertyKey<double> OffsetKey =
        Property<double>.RegisterReadOnly<ListBox>(nameof(VerticalOffset), new(0));
    public static readonly Property<double> VerticalOffsetProperty = OffsetKey.Property;
    private readonly ItemViewport _viewport;

    public ListBox()
    {
        _viewport = new(this, index => SelectedIndex = index, () => -1, () => TryFocus(), PublishOffset);
        AddFrameworkChild(_viewport);
        ProtectChildren = true;
        AddHandler(InputEvents.KeyPressed, KeyPressed);
    }

    public double VerticalOffset => GetValue(VerticalOffsetProperty);

    internal Rect2D? AccessibilityItemBounds(int index)
    {
        if (Input?.PresentedSnapshot is not { } snapshot || !snapshot.TryGetPlacement(_viewport, out var placement) ||
            !snapshot.TryConvertPoint(_viewport, this, default, out var origin)) { return null; }
        double top = index * ItemHeight - VerticalOffset;
        double first = Math.Max(0, top), last = Math.Min(placement.LocalBounds.Height, top + ItemHeight);
        return last > first ? new(origin.X, origin.Y + first, placement.LocalBounds.Width, last - first) : null;
    }

    public void ScrollIntoView(int index)
    {
        VerifyMutationAllowed();
        if ((uint)index >= (uint)Items.Length) { throw new ArgumentOutOfRangeException(nameof(index)); }
        _viewport.Reveal(index);
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.ListBox;

    internal override void InvalidateRows(bool measure)
    {
        if (_viewport is null) { return; }
        if (measure) { _viewport.InvalidateMeasure(); }
        else { _viewport.InvalidateRender(); }
    }

    private void PublishOffset(double offset)
    {
        if (offset != VerticalOffset) { SetValue(OffsetKey, offset); }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        Key key = e.Input.LogicalKey;
        if (key is not (Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown) ||
            (e.Input.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) { return; }
        int index = MoveIndex(key, SelectedIndex, _viewport.CommittedHeight);
        if (index < 0) { return; }
        e.Handled = true;
        SelectedIndex = index;
        if (index == SelectedIndex) { ScrollIntoView(index); }
    }
}

internal sealed class ItemViewport : LayoutElement
{
    private readonly ItemsControl _owner;
    private readonly Action<int> _choose;
    private readonly Func<int> _active;
    private readonly Action? _focus;
    private readonly Action<double>? _offsetChanged;
    private readonly ScrollBar _bar;
    private RowFrame? _frame;
    private double _offset;
    private double _committedHeight;
    private int? _reveal;
    private bool _synchronizing;
    private RowPress? _press;
    private ulong _scrollVersion;

    internal ItemViewport(ItemsControl owner, Action<int> choose, Func<int> active,
        Action? focus = null, Action<double>? offsetChanged = null)
    {
        _owner = owner;
        _choose = choose;
        _active = active;
        _focus = focus;
        _offsetChanged = offsetChanged;
        ClipToBounds = true;
        _bar = new() { Focusable = false, IsTabStop = false };
        _bar.ValueChanged += (_, e) => { if (!_synchronizing) { _ = ScrollTo(e.NewValue); } };
        AddFrameworkChild(_bar);
        ProtectChildren = true;
        AddHandler(InputEvents.PointerPressed, Press);
        AddHandler(InputEvents.PointerReleased, Release);
        AddHandler(InputEvents.PointerCanceled, (_, e) =>
        {
            if (_press?.Pointer == e.Sample.Id) { _press = null; }
        }, handledEventsToo: true);
        AddHandler(InputEvents.PointerCaptureChanged, (_, e) =>
        {
            if (_press?.Pointer == e.PointerId && e.Current != this) { _press = null; }
        }, handledEventsToo: true);
        AddHandler(InputEvents.PointerWheel, (_, e) =>
        {
            if (ScrollTo(_offset - e.WheelDeltaY * Math.Min(96, _owner.Pitch) * 3)) { e.Handled = true; }
        });
    }

    internal double CommittedHeight => _committedHeight;

    internal void Reveal(int index)
    {
        _reveal = index;
        _scrollVersion++;
        InvalidateArrange();
    }

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        _ = MeasureChild(_bar, available);
        return new(0, Math.Min(available.Height ?? double.MaxValue, _owner.ItemsHeight));
    }

    protected override void ArrangeOverride(Rect2D bounds)
    {
        double maximum = Math.Max(0, _owner.ItemsHeight - bounds.Height);
        double offset = _offset;
        if (_reveal is int index && index < _owner.Items.Length)
        {
            double top = index * _owner.Pitch;
            if (top < offset) { offset = top; }
            else if (top + _owner.ItemHeight > offset + bounds.Height)
            {
                offset = Math.Min(top, top + _owner.ItemHeight - bounds.Height);
            }
        }
        offset = Math.Clamp(offset, 0, maximum);
        double bar = maximum > 0 ? Math.Min(12, bounds.Width) : 0;
        ArrangeChild(_bar, new(bounds.Right - bar, bounds.Y, bar, bounds.Height));
        _bar.StageViewport(bounds.Height, maximum, offset);
        var candidate = new RowFrame(new(bounds.X, bounds.Y, bounds.Width - bar, bounds.Height),
            offset, _owner.ItemsVersion, _owner.Pitch, _owner.ItemHeight);
        if (candidate != _frame) { RefreshArrangedRecording(); }
        _frame = candidate;
        VisualTree tree = Tree!;
        ulong version = _scrollVersion;
        tree.AfterPreparation(() =>
        {
            if (tree != Tree || version != _scrollVersion) { return; }
            _offset = candidate.Offset;
            _committedHeight = bounds.Height;
            _reveal = null;
            List<PropertyEdit> edits = [];
            _bar.AddViewportEdits(edits, bounds.Height, maximum, candidate.Offset);
            _synchronizing = true;
            try { ApplyEdits(edits); }
            finally { _synchronizing = false; _bar.ClearStagedViewport(); }
            _offsetChanged?.Invoke(candidate.Offset);
        });
    }

    internal override object? CaptureInteractionState() => _frame;

    protected override void OnRender(DrawingContext context, Rect2D localBounds)
    {
        if (_frame is not { } frame || frame.Viewport.Width == 0 || frame.Viewport.Height == 0 || _owner.Items.Length == 0)
        {
            return;
        }
        if (_owner.Background is { } background) { context.FillRectangle(localBounds, background); }
        context.PushClip(frame.Viewport);
        int first = (int)Math.Min(_owner.Items.Length, frame.Offset / frame.Pitch);
        int active = _active();
        for (int index = first; index < _owner.Items.Length; index++)
        {
            double y = frame.Viewport.Y + (index * frame.Pitch - frame.Offset);
            if (y >= frame.Viewport.Bottom || !double.IsFinite(y)) { break; }
            double top = Math.Max(y, frame.Viewport.Y);
            double bottom = Math.Min(frame.Viewport.Bottom, y + frame.Height);
            if (bottom > top)
            {
                _owner.DrawRow(context, index, new(frame.Viewport.X, y, frame.Viewport.Width, frame.Height), active == index);
            }
        }
        context.Pop();
    }

    private bool ScrollTo(double offset)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, _owner.ItemsHeight - _committedHeight));
        if (_offset == offset) { return false; }
        _offset = offset;
        _reveal = null;
        _scrollVersion++;
        InvalidateArrange();
        InvalidateRender();
        return true;
    }

    private int RowAt(PointerEventArgs e)
    {
        if (e.Snapshot?.Find(this)?.InteractionState is not RowFrame frame || frame.ItemsVersion != _owner.ItemsVersion ||
            !e.TryGetPosition(this, out Point2D point) || !Contains(frame.Viewport, point)) { return -1; }
        double y = point.Y - frame.Viewport.Y + frame.Offset;
        double index = Math.Floor(y / frame.Pitch);
        return index < 0 || index >= _owner.Items.Length || y - index * frame.Pitch >= frame.Height ? -1 : (int)index;
    }

    private void Press(object? sender, PointerEventArgs e)
    {
        if (e.OriginalSource != this || e.ChangedButton != PointerButton.Primary || _press is not null ||
            !_owner.IsEffectivelyEnabled || Tree is not { } tree) { return; }
        int row = RowAt(e);
        if (row < 0) { return; }
        _focus?.Invoke();
        if (InputManager.GetForTree(tree)?.TryCapturePointer(e.Sample.Id, this) != true) { return; }
        _press = new(e.Sample.Id, row, _owner.ItemsVersion);
        e.Handled = true;
        InvalidateRender();
    }

    private void Release(object? sender, PointerEventArgs e)
    {
        if (_press is not { } press || press.Pointer != e.Sample.Id || e.ChangedButton != PointerButton.Primary) { return; }
        _press = null;
        e.Handled = true;
        if (press.Version == _owner.ItemsVersion && _owner.IsEffectivelyEnabled && RowAt(e) == press.Row)
        {
            _choose(press.Row);
        }
    }

    private static bool Contains(Rect2D bounds, Point2D point) =>
        point.X >= bounds.X && point.X < bounds.Right && point.Y >= bounds.Y && point.Y < bounds.Bottom;

    private sealed record RowFrame(Rect2D Viewport, double Offset, ulong ItemsVersion, double Pitch, double Height);
    private sealed record RowPress(PointerId Pointer, int Row, ulong Version);
}
