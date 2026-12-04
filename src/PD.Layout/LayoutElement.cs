using PD.Core;
using PD.Geometry;

namespace PD.Layout;

/// <summary>A visual whose logical placement is determined by measure and arrange.</summary>
public abstract class LayoutElement : Visual, ILayoutRoot
{
    public static readonly Property<double?> WidthProperty = Property<double?>.Register<LayoutElement>(
        nameof(Width), new(null, PropertyEffects.Measure, LayoutMath.OptionalExtent) { IsAnimatable = true });
    public static readonly Property<double?> HeightProperty = Property<double?>.Register<LayoutElement>(
        nameof(Height), new(null, PropertyEffects.Measure, LayoutMath.OptionalExtent) { IsAnimatable = true });
    public static readonly Property<double> MinWidthProperty = Property<double>.Register<LayoutElement>(
        nameof(MinWidth), new(0, PropertyEffects.Measure, LayoutMath.Extent));
    public static readonly Property<double> MinHeightProperty = Property<double>.Register<LayoutElement>(
        nameof(MinHeight), new(0, PropertyEffects.Measure, LayoutMath.Extent));
    public static readonly Property<double?> MaxWidthProperty = Property<double?>.Register<LayoutElement>(
        nameof(MaxWidth), new(null, PropertyEffects.Measure, LayoutMath.OptionalExtent));
    public static readonly Property<double?> MaxHeightProperty = Property<double?>.Register<LayoutElement>(
        nameof(MaxHeight), new(null, PropertyEffects.Measure, LayoutMath.OptionalExtent));
    public static readonly Property<Thickness> MarginProperty = Property<Thickness>.Register<LayoutElement>(
        nameof(Margin), new(default, PropertyEffects.Measure));
    public static readonly Property<Thickness> PaddingProperty = Property<Thickness>.Register<LayoutElement>(
        nameof(Padding), new(default, PropertyEffects.Measure, null, PropertyValueOptions.Styleable));
    public static readonly Property<LayoutAlignment> HorizontalAlignmentProperty = Property<LayoutAlignment>.Register<LayoutElement>(
        nameof(HorizontalAlignment), new(LayoutAlignment.Stretch, PropertyEffects.Arrange, Enum.IsDefined));
    public static readonly Property<LayoutAlignment> VerticalAlignmentProperty = Property<LayoutAlignment>.Register<LayoutElement>(
        nameof(VerticalAlignment), new(LayoutAlignment.Stretch, PropertyEffects.Arrange, Enum.IsDefined));

    protected LayoutElement() { }

    public double? Width { get => GetValue(WidthProperty); set => SetValue(WidthProperty, value); }
    public double? Height { get => GetValue(HeightProperty); set => SetValue(HeightProperty, value); }
    public double MinWidth { get => GetValue(MinWidthProperty); set => SetValue(MinWidthProperty, value); }
    public double MinHeight { get => GetValue(MinHeightProperty); set => SetValue(MinHeightProperty, value); }
    public double? MaxWidth { get => GetValue(MaxWidthProperty); set => SetValue(MaxWidthProperty, value); }
    public double? MaxHeight { get => GetValue(MaxHeightProperty); set => SetValue(MaxHeightProperty, value); }
    public Thickness Margin { get => GetValue(MarginProperty); set => SetValue(MarginProperty, value); }
    public Thickness Padding { get => GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }
    public LayoutAlignment HorizontalAlignment
    {
        get => GetValue(HorizontalAlignmentProperty);
        set => SetValue(HorizontalAlignmentProperty, value);
    }
    public LayoutAlignment VerticalAlignment
    {
        get => GetValue(VerticalAlignmentProperty);
        set => SetValue(VerticalAlignmentProperty, value);
    }

    public void InvalidateMeasure() => InvalidateLayout(measure: true);
    public void InvalidateArrange() => InvalidateLayout(measure: false);

    protected sealed override Rect2D GetLocalBounds() =>
        Tree?.Snapshot is { } snapshot && snapshot.TryGetPlacement(this, out VisualPlacement placement)
            ? placement.LocalBounds : default;

    protected override void ValidatePropertyValue<T>(Property<T> property, T value)
    {
        if ((ReferenceEquals(property, MinWidthProperty) && (double)(object)value! > MaxWidth) ||
            (ReferenceEquals(property, MinHeightProperty) && (double)(object)value! > MaxHeight) ||
            (ReferenceEquals(property, MaxWidthProperty) && (double?)(object?)value < MinWidth) ||
            (ReferenceEquals(property, MaxHeightProperty) && (double?)(object?)value < MinHeight))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "A minimum dimension cannot exceed its maximum.");
        }
    }

    protected virtual Size2D MeasureOverride(LayoutConstraint available) => default;
    protected virtual void ArrangeOverride(Rect2D contentBounds) { }

    protected Size2D MeasureChild(LayoutElement child, LayoutConstraint available) =>
        LayoutPass.MeasureChild(this, child, available);

    protected Size2D GetChildDesiredSize(LayoutElement child) => LayoutPass.GetChildDesiredSize(this, child);

    protected void ArrangeChild(LayoutElement child, Rect2D slot) => LayoutPass.ArrangeChild(this, child, slot);

    internal override void ValidateChild(Visual child, int newCount) { }
    internal virtual bool CanReuseArrangement => true;

    LayoutState ILayoutRoot.PrepareLayout(Size2D viewport, LayoutState? previous) =>
        LayoutPass.Prepare(this, viewport, previous);

    internal (Size2D Extent, Size2D Outer) EvaluateMeasure(LayoutConstraint available)
    {
        Thickness margin = Margin;
        Thickness padding = Padding;
        double? width = Width;
        double? height = Height;
        double minWidth = MinWidth;
        double minHeight = MinHeight;
        double? maxWidth = MaxWidth;
        double? maxHeight = MaxHeight;

        double? widthConstraint = AxisConstraint(available.Width, margin.Horizontal, width, minWidth, maxWidth);
        double? heightConstraint = AxisConstraint(available.Height, margin.Vertical, height, minHeight, maxHeight);
        Size2D content = MeasureOverride(new(
            LayoutMath.Remaining(widthConstraint, padding.Horizontal),
            LayoutMath.Remaining(heightConstraint, padding.Vertical)));
        Tree!.VerifyPreparationCurrent();

        var extent = new Size2D(
            LayoutMath.Clamp(width ?? LayoutMath.Add(content.Width, padding.Horizontal), minWidth, maxWidth),
            LayoutMath.Clamp(height ?? LayoutMath.Add(content.Height, padding.Vertical), minHeight, maxHeight));
        return (extent, new(LayoutMath.Add(extent.Width, margin.Horizontal),
            LayoutMath.Add(extent.Height, margin.Vertical)));
    }

    internal Rect2D CalculateArrangement(Rect2D slot, Size2D desiredExtent)
    {
        Thickness margin = Margin;
        (double x, double width) = ArrangeAxis(slot.X, slot.Width, margin.Left, margin.Horizontal,
            Width, MinWidth, MaxWidth, HorizontalAlignment, desiredExtent.Width);
        (double y, double height) = ArrangeAxis(slot.Y, slot.Height, margin.Top, margin.Vertical,
            Height, MinHeight, MaxHeight, VerticalAlignment, desiredExtent.Height);
        return new(x, y, width, height);
    }

    internal void EvaluateArrange(Rect2D bounds)
    {
        ArrangeOverride(LayoutMath.Inset(new(0, 0, bounds.Width, bounds.Height), Padding));
        Tree!.VerifyPreparationCurrent();
    }

    private static double? AxisConstraint(double? available, double margin, double? explicitSize,
        double min, double? max)
    {
        if (explicitSize is double size) { return LayoutMath.Clamp(size, min, max); }

        double? room = LayoutMath.Remaining(available, margin);
        return room is double finite ? LayoutMath.Clamp(finite, min, max) : max;
    }

    private static (double Origin, double Length) ArrangeAxis(double origin, double available,
        double leadingMargin, double totalMargin, double? explicitSize, double min, double? max,
        LayoutAlignment alignment, double desired)
    {
        double room = LayoutMath.Remaining(available, totalMargin);
        double length = LayoutMath.Clamp(explicitSize ?? (alignment == LayoutAlignment.Stretch ? room : desired),
            min, max);
        double offset = alignment switch
        {
            LayoutAlignment.Center => (room - length) / 2,
            LayoutAlignment.End => room - length,
            _ => 0
        };
        return (LayoutMath.Add(LayoutMath.Add(origin, leadingMargin), offset), length);
    }
}
