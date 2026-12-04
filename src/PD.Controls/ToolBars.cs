using System.Collections.Immutable;
using PD.Core;
using PD.Layout;

namespace PD.Controls;

public sealed class ToolBar : Control
{
    public static readonly Property<Orientation> OrientationProperty = Appearance<ToolBar, Orientation>(
        nameof(Orientation), Orientation.Horizontal, PropertyEffects.Measure, Enum.IsDefined);
    public static readonly Property<double> ItemSpacingProperty = Appearance<ToolBar, double>(
        nameof(ItemSpacing), 0, PropertyEffects.Measure, IsExtent);
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _view;
    private ImmutableArray<LayoutElement> _items = [];

    public ToolBar()
    {
        ProtectChildren = true;
        _view = new() { Content = _strip, Focusable = false, IsTabStop = false };
        AddFrameworkChild(_view);
        UpdateOrientation();
    }

    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public double ItemSpacing { get => GetValue(ItemSpacingProperty); set => SetValue(ItemSpacingProperty, value); }
    public ImmutableArray<LayoutElement> Items
    {
        get { VerifyAccess(); return _items; }
        set => BarItems.Replace(_strip, ref _items, value);
    }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.ToolBar;

    protected override void OnAttachedToTree(VisualTree tree)
    {
        base.OnAttachedToTree(tree);
        tree.InputFocusChanged += RevealFocused;
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        tree.InputFocusChanged -= RevealFocused;
        base.OnDetachedFromTree(tree);
    }

    private void RevealFocused(Visual? focused)
    {
        if (focused is null || Input?.PresentedSnapshot is not { } snapshot) { return; }
        for (Visual? node = focused; node is not null; node = node.Parent)
        {
            if (node.Parent != _strip) { continue; }
            if (!snapshot.TryConvertPoint(node, _strip, default, out var origin) ||
                !snapshot.TryGetPlacement(node, out var item)) { return; }
            var metrics = _view.Metrics;
            if (Orientation == Orientation.Horizontal)
            {
                double offset = FindOffset(origin.X, item.LocalBounds.Width, metrics.Viewport.Width, metrics.Offset.X);
                _view.ScrollTo(offset, 0);
            }
            else
            {
                double offset = FindOffset(origin.Y, item.LocalBounds.Height, metrics.Viewport.Height, metrics.Offset.Y);
                _view.ScrollTo(0, offset);
            }
            return;
        }
    }

    private static double FindOffset(double start, double extent, double viewport, double current) =>
        start < current ? start : start + extent > current + viewport ? Math.Min(start + extent - viewport, start) : current;

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OrientationProperty) { UpdateOrientation(); }
        if (change.Property == ItemSpacingProperty) { _strip.Spacing = ItemSpacing; }
    }

    private void UpdateOrientation()
    {
        _strip.Orientation = Orientation;
        _view.HorizontalScrollBarVisibility = Orientation == Orientation.Horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        _view.VerticalScrollBarVisibility = Orientation == Orientation.Vertical ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }
}

public sealed class StatusBar : Control
{
    public static readonly Property<Orientation> OrientationProperty = Appearance<StatusBar, Orientation>(
        nameof(Orientation), Orientation.Horizontal, PropertyEffects.Measure, Enum.IsDefined);
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
    private ImmutableArray<LayoutElement> _items = [];

    public StatusBar()
    {
        ProtectChildren = true;
        AddFrameworkChild(_strip);
    }

    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public ImmutableArray<LayoutElement> Items
    {
        get { VerifyAccess(); return _items; }
        set => BarItems.Replace(_strip, ref _items, value);
    }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.StatusBar;

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == OrientationProperty) { _strip.Orientation = Orientation; }
    }
}

internal static class BarItems
{
    internal static void Replace<T>(StackPanel panel, ref ImmutableArray<T> field, ImmutableArray<T> items)
        where T : LayoutElement
    {
        panel.VerifyAccess();
        Visual.VerifyStructureAllowed();
        if (items.IsDefault) { throw new ArgumentException("Use an initialized item array.", nameof(items)); }
        var incoming = new HashSet<Visual>(ReferenceEqualityComparer.Instance);
        foreach (T item in items)
        {
            if (item is null || !incoming.Add(item) || (item.Parent is not null && item.Parent != panel) ||
                (item.Tree is not null && item.Parent != panel))
            {
                throw new InvalidOperationException("Every item must belong to this bar or be detached.");
            }
        }
        field = items;
        foreach (Visual child in panel.Children.ToArray())
        {
            if (!incoming.Contains(child)) { panel.RemoveChild(child); }
        }
        for (int index = 0; index < items.Length; index++)
        {
            T item = items[index];
            if (item.Parent is null) { panel.InsertChild(index, item); }
            else if (panel.Children[index] != item)
            {
                int existing = index + 1;
                while (panel.Children[existing] != item) { existing++; }
                panel.MoveChild(existing, index);
            }
        }
    }
}

public static class ToolTipService
{
    private sealed class ToolTipProperties : PropertyObject;
    public static readonly Property<string?> TextProperty = Property<string?>.RegisterAttached<ToolTipProperties, Visual>(
        "ToolTipText", new(null));
    public static readonly Property<TimeSpan> DelayProperty = Property<TimeSpan>.RegisterAttached<ToolTipProperties, Visual>(
        "ToolTipDelay", new(TimeSpan.FromMilliseconds(500),
            validate: value => value >= TimeSpan.Zero && value.TotalMilliseconds <= uint.MaxValue - 1d));

    public static string? GetText(Visual owner) => owner.GetValue(TextProperty);
    public static void SetText(Visual owner, string? value) => owner.SetValue(TextProperty, value);
    public static TimeSpan GetDelay(Visual owner) => owner.GetValue(DelayProperty);
    public static void SetDelay(Visual owner, TimeSpan value) => owner.SetValue(DelayProperty, value);
}

