using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;

namespace PD.Controls;

public enum ScrollBarVisibility { Disabled, Auto, Always }
public readonly record struct ScrollMetrics(Size2D Extent, Size2D Viewport, Vector2D Offset);

public sealed class ScrollViewer : ContentControl
{
    public static readonly Property<ScrollBarVisibility> HorizontalScrollBarVisibilityProperty =
        Property<ScrollBarVisibility>.Register<ScrollViewer>(nameof(HorizontalScrollBarVisibility),
            new(ScrollBarVisibility.Auto, PropertyEffects.Measure, Enum.IsDefined));
    public static readonly Property<ScrollBarVisibility> VerticalScrollBarVisibilityProperty =
        Property<ScrollBarVisibility>.Register<ScrollViewer>(nameof(VerticalScrollBarVisibility),
            new(ScrollBarVisibility.Auto, PropertyEffects.Measure, Enum.IsDefined));
    public static readonly Property<double> ScrollBarThicknessProperty =
        Appearance<ScrollViewer, double>(nameof(ScrollBarThickness), 14, PropertyEffects.Measure, IsExtent);
    private static readonly PropertyKey<ScrollMetrics> MetricsKey =
        Property<ScrollMetrics>.RegisterReadOnly<ScrollViewer>(nameof(Metrics), new(default));
    public static readonly Property<ScrollMetrics> MetricsProperty = MetricsKey.Property;

    private readonly ScrollPresenter _viewport;
    private readonly ScrollBar _horizontal;
    private readonly ScrollBar _vertical;
    private Vector2D _requestedOffset;
    private bool _synchronizing;
    private ulong _offsetVersion;

    public ScrollViewer() : this(new ScrollPresenter()) { }

    private ScrollViewer(ScrollPresenter presenter) : base(presenter)
    {
        _viewport = presenter;
        _horizontal = new() { Orientation = Orientation.Horizontal, Focusable = false, IsTabStop = false };
        _vertical = new() { Orientation = Orientation.Vertical, Focusable = false, IsTabStop = false };
        _horizontal.ValueChanged += (_, e) => { if (!_synchronizing) { _ = ScrollTo(e.NewValue, _requestedOffset.Y); } };
        _vertical.ValueChanged += (_, e) => { if (!_synchronizing) { _ = ScrollTo(_requestedOffset.X, e.NewValue); } };
        AddFrameworkChild(_horizontal);
        AddFrameworkChild(_vertical);
        Focusable = true;
        AddHandler(InputEvents.PointerWheel, Wheel);
        AddHandler(InputEvents.KeyPressed, ScrollKey);
    }

    public ScrollBarVisibility HorizontalScrollBarVisibility
    {
        get => GetValue(HorizontalScrollBarVisibilityProperty);
        set => SetValue(HorizontalScrollBarVisibilityProperty, value);
    }
    public ScrollBarVisibility VerticalScrollBarVisibility
    {
        get => GetValue(VerticalScrollBarVisibilityProperty);
        set => SetValue(VerticalScrollBarVisibilityProperty, value);
    }
    public double ScrollBarThickness { get => GetValue(ScrollBarThicknessProperty); set => SetValue(ScrollBarThicknessProperty, value); }
    public ScrollMetrics Metrics => GetValue(MetricsProperty);
    public event EventHandler<ValueChangedEventArgs<ScrollMetrics>>? ScrollChanged;

    public bool ScrollTo(double horizontalOffset, double verticalOffset)
    {
        VerifyAccess();
        VerifyMutationAllowed();
        if (!double.IsFinite(horizontalOffset) || !double.IsFinite(verticalOffset))
        {
            throw new ArgumentOutOfRangeException(nameof(horizontalOffset), "Offsets must be finite.");
        }
        Vector2D offset = Clamp(new(horizontalOffset, verticalOffset), Metrics.Extent, Metrics.Viewport);
        if (offset == _requestedOffset) { return false; }
        _requestedOffset = offset;
        _offsetVersion++;
        _viewport.InvalidateArrange();
        return true;
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.ScrollViewer;

    internal override void OnEffectivePropertyChanged(PropertyDefinition property)
    {
        base.OnEffectivePropertyChanged(property);
        if (property == HorizontalScrollBarVisibilityProperty || property == VerticalScrollBarVisibilityProperty)
        {
            _viewport?.InvalidateMeasure();
        }
    }

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        (_viewport.ScrollX, _viewport.ScrollY) = (HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility != ScrollBarVisibility.Disabled);
        bool horizontal = HorizontalScrollBarVisibility == ScrollBarVisibility.Always;
        bool vertical = VerticalScrollBarVisibility == ScrollBarVisibility.Always;
        Size2D extent = default;
        for (int pass = 0; pass < 3; pass++)
        {
            double? width = Remaining(available.Width, vertical ? ScrollBarThickness : 0);
            double? height = Remaining(available.Height, horizontal ? ScrollBarThickness : 0);
            extent = MeasureChild(_viewport, new(width, height));
            bool addHorizontal = !horizontal && _viewport.ScrollX && extent.Width > width;
            bool addVertical = !vertical && _viewport.ScrollY && extent.Height > height;
            if (!addHorizontal && !addVertical) { break; }
            horizontal |= addHorizontal;
            vertical |= addVertical;
        }
        _ = MeasureChild(_horizontal, available);
        _ = MeasureChild(_vertical, available);
        return new(Math.Min(available.Width ?? double.MaxValue, extent.Width + (vertical ? ScrollBarThickness : 0)),
            Math.Min(available.Height ?? double.MaxValue, extent.Height + (horizontal ? ScrollBarThickness : 0)));
    }

    protected override void ArrangeContent(Rect2D bounds)
    {
        Size2D extent = GetChildDesiredSize(_viewport);
        bool horizontal = HorizontalScrollBarVisibility == ScrollBarVisibility.Always;
        bool vertical = VerticalScrollBarVisibility == ScrollBarVisibility.Always;
        for (int pass = 0; pass < 2; pass++)
        {
            horizontal |= _viewport.ScrollX && extent.Width > Math.Max(0, bounds.Width - (vertical ? ScrollBarThickness : 0));
            vertical |= _viewport.ScrollY && extent.Height > Math.Max(0, bounds.Height - (horizontal ? ScrollBarThickness : 0));
        }
        double right = vertical ? Math.Min(bounds.Width, ScrollBarThickness) : 0;
        double bottom = horizontal ? Math.Min(bounds.Height, ScrollBarThickness) : 0;
        Size2D viewport = new(bounds.Width - right, bounds.Height - bottom);
        Vector2D offset = Clamp(_requestedOffset, extent, viewport);
        _viewport.Offset = offset;
        ArrangeChild(_viewport, new(bounds.X, bounds.Y, viewport.Width, viewport.Height));
        ArrangeChild(_horizontal, new(bounds.X, bounds.Y + viewport.Height, viewport.Width, bottom));
        ArrangeChild(_vertical, new(bounds.X + viewport.Width, bounds.Y, right, viewport.Height));
        double maxX = _viewport.ScrollX ? Math.Max(0, extent.Width - viewport.Width) : 0;
        double maxY = _viewport.ScrollY ? Math.Max(0, extent.Height - viewport.Height) : 0;
        _horizontal.StageViewport(viewport.Width, maxX, offset.X);
        _vertical.StageViewport(viewport.Height, maxY, offset.Y);
        VisualTree tree = Tree!;
        ulong version = _offsetVersion;
        tree.AfterPreparation(() =>
        {
            if (Tree == tree && version == _offsetVersion)
            {
                PublishMetrics(new(extent, viewport, offset), maxX, maxY);
            }
        });
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MetricsProperty)
        {
            ControlEvents.Notify(ScrollChanged, this, (ScrollMetrics)change.OldValue!, (ScrollMetrics)change.NewValue!);
        }
    }

    private void PublishMetrics(ScrollMetrics metrics, double maximumX, double maximumY)
    {
        var edits = new List<PropertyEdit>(11) { PropertyEdit.Write(this, MetricsKey, metrics) };
        _horizontal.AddViewportEdits(edits, metrics.Viewport.Width, maximumX, metrics.Offset.X);
        _vertical.AddViewportEdits(edits, metrics.Viewport.Height, maximumY, metrics.Offset.Y);
        _synchronizing = true;
        try
        {
            ApplyEdits(edits, () => _requestedOffset = metrics.Offset);
        }
        finally
        {
            _horizontal.ClearStagedViewport();
            _vertical.ClearStagedViewport();
            _synchronizing = false;
        }
    }

    private Vector2D Clamp(Vector2D offset, Size2D extent, Size2D viewport) =>
        new(HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled ? 0 :
            Math.Clamp(offset.X, 0, Math.Max(0, extent.Width - viewport.Width)),
            VerticalScrollBarVisibility == ScrollBarVisibility.Disabled ? 0 :
            Math.Clamp(offset.Y, 0, Math.Max(0, extent.Height - viewport.Height)));

    private void Wheel(object? sender, PointerEventArgs e)
    {
        bool shift = (e.Sample.Modifiers & KeyModifiers.Shift) != 0;
        if (ScrollTo(_requestedOffset.X + 36 * (e.WheelDeltaX - (shift ? e.WheelDeltaY : 0)),
            _requestedOffset.Y - (shift ? 0 : 36 * e.WheelDeltaY))) { e.Handled = true; }
    }

    private void ScrollKey(object? sender, KeyEventArgs e)
    {
        if ((e.Input.Modifiers & (KeyModifiers.Alt | KeyModifiers.Control | KeyModifiers.Meta)) != 0) { return; }
        double x = _requestedOffset.X, y = _requestedOffset.Y;
        switch (e.Input.LogicalKey)
        {
            case Key.Left: x -= 16; break;
            case Key.Right: x += 16; break;
            case Key.Up: y -= 16; break;
            case Key.Down: y += 16; break;
            case Key.PageUp: y -= Metrics.Viewport.Height; break;
            case Key.PageDown: y += Metrics.Viewport.Height; break;
            case Key.Home: y = 0; break;
            case Key.End: y = Math.Max(0, Metrics.Extent.Height - Metrics.Viewport.Height); break;
            default: return;
        }
        if (ScrollTo(x, y)) { e.Handled = true; }
    }

    private sealed class ScrollPresenter : ContentPresenter
    {
        internal bool ScrollX { get; set; }
        internal bool ScrollY { get; set; }
        internal Vector2D Offset { get; set; }

        protected override Size2D MeasureOverride(LayoutConstraint available) => Content is { } child
            ? MeasureChild(child, new(ScrollX ? null : available.Width, ScrollY ? null : available.Height)) : default;

        protected override void ArrangeOverride(Rect2D bounds)
        {
            if (Content is not { } child) { return; }
            Size2D desired = GetChildDesiredSize(child);
            ArrangeChild(child, new(bounds.X - Offset.X, bounds.Y - Offset.Y,
                ScrollX ? Math.Max(desired.Width, bounds.Width) : bounds.Width,
                ScrollY ? Math.Max(desired.Height, bounds.Height) : bounds.Height));
        }
    }
}
