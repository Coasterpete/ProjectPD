using PD.Core;
using PD.Geometry;
using PD.Rendering;

namespace PD.Layout;

public sealed class OverlayPanel : LayoutElement
{
    public OverlayPanel() { }

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        double width = 0;
        double height = 0;
        foreach (Visual visual in ChildNodes)
        {
            if (visual is not LayoutElement child || child.Visibility == Visibility.Collapsed) { continue; }
            Size2D desired = MeasureChild(child, available);
            width = Math.Max(width, desired.Width);
            height = Math.Max(height, desired.Height);
        }
        return new(width, height);
    }

    protected override void ArrangeOverride(Rect2D contentBounds)
    {
        foreach (Visual visual in ChildNodes)
        {
            if (visual is LayoutElement child) { ArrangeChild(child, contentBounds); }
        }
    }
}

public sealed class StackPanel : LayoutElement
{
    public static readonly Property<Orientation> OrientationProperty = Property<Orientation>.Register<StackPanel>(
        nameof(Orientation), new(Orientation.Vertical, PropertyEffects.Measure, Enum.IsDefined));
    public static readonly Property<double> SpacingProperty = Property<double>.Register<StackPanel>(
        nameof(Spacing), new(0, PropertyEffects.Measure, LayoutMath.Extent, PropertyValueOptions.Styleable));

    public StackPanel() { }

    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        bool horizontal = Orientation == Orientation.Horizontal;
        LayoutConstraint constraint = horizontal ? new(null, available.Height) : new(available.Width, null);
        double length = 0;
        double breadth = 0;
        double gap = 0;
        double spacing = Spacing;
        foreach (Visual visual in ChildNodes)
        {
            if (visual is not LayoutElement child || child.Visibility == Visibility.Collapsed) { continue; }
            Size2D desired = MeasureChild(child, constraint);
            length = LayoutMath.Add(LayoutMath.Add(length, gap), horizontal ? desired.Width : desired.Height);
            breadth = Math.Max(breadth, horizontal ? desired.Height : desired.Width);
            gap = spacing;
        }
        return horizontal ? new(length, breadth) : new(breadth, length);
    }

    protected override void ArrangeOverride(Rect2D contentBounds)
    {
        bool horizontal = Orientation == Orientation.Horizontal;
        double offset = horizontal ? contentBounds.X : contentBounds.Y;
        double spacing = Spacing;
        double gap = 0;
        foreach (Visual visual in ChildNodes)
        {
            if (visual is not LayoutElement child || child.Visibility == Visibility.Collapsed) { continue; }
            Size2D desired = GetChildDesiredSize(child);
            offset = LayoutMath.Add(offset, gap);
            Rect2D slot = horizontal
                ? new(offset, contentBounds.Y, desired.Width, contentBounds.Height)
                : new(contentBounds.X, offset, contentBounds.Width, desired.Height);
            ArrangeChild(child, slot);
            offset = LayoutMath.Add(offset, horizontal ? desired.Width : desired.Height);
            gap = spacing;
        }
    }
}

public sealed class Canvas : LayoutElement
{
    public static readonly Property<double> LeftProperty = Property<double>.RegisterAttached<Canvas, LayoutElement>(
        "Left", new(0, PropertyEffects.Measure, double.IsFinite));
    public static readonly Property<double> TopProperty = Property<double>.RegisterAttached<Canvas, LayoutElement>(
        "Top", new(0, PropertyEffects.Measure, double.IsFinite));

    public Canvas() { }

    public static double GetLeft(LayoutElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        return child.GetValue(LeftProperty);
    }

    public static void SetLeft(LayoutElement child, double value)
    {
        ArgumentNullException.ThrowIfNull(child);
        child.SetValue(LeftProperty, value);
    }

    public static double GetTop(LayoutElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        return child.GetValue(TopProperty);
    }

    public static void SetTop(LayoutElement child, double value)
    {
        ArgumentNullException.ThrowIfNull(child);
        child.SetValue(TopProperty, value);
    }

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        double width = 0;
        double height = 0;
        foreach (Visual visual in ChildNodes)
        {
            if (visual is not LayoutElement child || child.Visibility == Visibility.Collapsed) { continue; }
            Size2D desired = MeasureChild(child, default);
            width = Math.Max(width, LayoutMath.Add(GetLeft(child), desired.Width));
            height = Math.Max(height, LayoutMath.Add(GetTop(child), desired.Height));
        }
        return new(width, height);
    }

    protected override void ArrangeOverride(Rect2D contentBounds)
    {
        foreach (Visual visual in ChildNodes)
        {
            if (visual is not LayoutElement child || child.Visibility == Visibility.Collapsed) { continue; }
            Size2D desired = GetChildDesiredSize(child);
            ArrangeChild(child, new(LayoutMath.Add(contentBounds.X, GetLeft(child)),
                LayoutMath.Add(contentBounds.Y, GetTop(child)), desired.Width, desired.Height));
        }
    }
}

public sealed class Border : LayoutElement
{
    public static readonly Property<DrawingBrush?> BackgroundProperty = Property<DrawingBrush?>.Register<Border>(
        nameof(Background), new(null, PropertyEffects.Render));
    public static readonly Property<DrawingBrush?> BorderBrushProperty = Property<DrawingBrush?>.Register<Border>(
        nameof(BorderBrush), new(null, PropertyEffects.Render));
    public static readonly Property<double> BorderThicknessProperty = Property<double>.Register<Border>(
        nameof(BorderThickness), new(0, PropertyEffects.Measure | PropertyEffects.Render, LayoutMath.Extent));

    public Border() { }

    public LayoutElement? Child
    {
        get { VerifyAccess(); return ChildNodes.Count == 0 ? null : (LayoutElement)ChildNodes[0]; }
        set => ReplaceSingleChild(value);
    }

    public DrawingBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public DrawingBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public double BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }

    internal override void ValidateChild(Visual child, int newCount)
    {
        if (child is not LayoutElement || newCount > 1)
        {
            throw new InvalidOperationException("A Border accepts one layout child.");
        }
    }

    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        double thickness = BorderThickness;
        double inset = LayoutMath.Add(thickness, thickness);
        Size2D desired = Child is { } child
            ? MeasureChild(child, new(LayoutMath.Remaining(available.Width, inset),
                LayoutMath.Remaining(available.Height, inset)))
            : default;
        return new(LayoutMath.Add(desired.Width, inset), LayoutMath.Add(desired.Height, inset));
    }

    protected override void ArrangeOverride(Rect2D contentBounds)
    {
        if (Child is not { } child) { return; }

        double x = Math.Min(BorderThickness, contentBounds.Width / 2);
        double y = Math.Min(BorderThickness, contentBounds.Height / 2);
        ArrangeChild(child, LayoutMath.Inset(contentBounds, new(x, y, x, y)));
    }

    protected override void OnRender(DrawingContext context, Rect2D localBounds)
    {
        if (Background is { } background) { context.FillRectangle(localBounds, background); }
        if (BorderBrush is not { } brush || BorderThickness == 0 ||
            localBounds.Width == 0 || localBounds.Height == 0)
        {
            return;
        }

        double width = localBounds.Width;
        double height = localBounds.Height;
        double x = Math.Min(BorderThickness, width / 2);
        double y = Math.Min(BorderThickness, height / 2);
        double middle = height - 2 * y;
        if (middle == 0 || width - 2 * x == 0)
        {
            context.FillRectangle(localBounds, brush);
            return;
        }

        context.FillRectangle(new(0, 0, width, y), brush);
        context.FillRectangle(new(0, height - y, width, y), brush);
        context.FillRectangle(new(0, y, x, middle), brush);
        context.FillRectangle(new(width - x, y, x, middle), brush);
    }
}
