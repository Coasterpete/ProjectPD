using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Controls;

public sealed class TextBlock : Control
{
    public static readonly Property<string> TextProperty = Property<string>.Register<TextBlock>(nameof(Text),
        new("", PropertyEffects.Measure | PropertyEffects.Render, text => text is not null));
    public static readonly Property<TextWrap> WrapProperty = Appearance<TextBlock, TextWrap>(nameof(Wrap),
        TextWrap.None, PropertyEffects.Measure | PropertyEffects.Render, Enum.IsDefined);

    private (ControlTextServices? Services, TextFormat? Format, string? Text) _naturalKey;
    private TextLayout? _naturalLayout;

    public TextBlock() { }
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public TextWrap Wrap { get => GetValue(WrapProperty); set => SetValue(WrapProperty, value); }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Text;
    protected override string? GetDefaultAccessibleName() => Text.Length == 0 ? null : Text;

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        TextLayout? layout = Wrap == TextWrap.None ? NaturalText() : LayoutText(Text, Wrap, available.Width);
        if (layout is null) { return default; }
        Thickness overhang = Overhang(layout);
        Size2D advance = TextSize(layout);
        return new(advance.Width + overhang.Left + overhang.Right, advance.Height + overhang.Top + overhang.Bottom);
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Foreground is not { } brush || bounds.Width <= 0 || bounds.Height <= 0) { return; }
        var natural = Wrap == TextWrap.None ? NaturalText() : LayoutText(Text, Wrap, bounds.Width);
        if (natural is null) { return; }
        Thickness overhang = Overhang(natural);
        double width = Wrap == TextWrap.None ? Math.Max(0, bounds.Width - overhang.Left - overhang.Right) : bounds.Width;
        TextLayout layout = LayoutText(Text, Wrap, width)!;
        Point2D origin = new(bounds.X + overhang.Left, bounds.Y + overhang.Top);
        Rect2D ink = layout.Measurement.InkBounds;
        bool clip = origin.X + ink.X < bounds.X || origin.Y + ink.Y < bounds.Y ||
            origin.X + ink.Right > bounds.Right || origin.Y + ink.Bottom > bounds.Bottom;
        if (clip) { context.PushClip(bounds); }
        context.DrawText(layout, origin, brush);
        if (clip) { context.Pop(); }
    }

    private TextLayout? NaturalText()
    {
        var key = (TextServices, TextFormat, Text);
        if (key != _naturalKey)
        {
            _naturalLayout = LayoutText(key.Text);
            _naturalKey = key;
        }
        return _naturalLayout;
    }

    private static Thickness Overhang(TextLayout layout)
    {
        var metrics = layout.Measurement;
        if (metrics.InkBounds.Width == 0 || metrics.InkBounds.Height == 0) { return default; }
        return new(Math.Max(0, metrics.LogicalBounds.X - metrics.InkBounds.X),
            Math.Max(0, metrics.LogicalBounds.Y - metrics.InkBounds.Y),
            Math.Max(0, metrics.InkBounds.Right - metrics.LogicalBounds.Right),
            Math.Max(0, metrics.InkBounds.Bottom - metrics.LogicalBounds.Bottom));
    }
}

public sealed class Separator : Control
{
    public static readonly Property<Orientation> OrientationProperty = Property<Orientation>.Register<Separator>(
        nameof(Orientation), new(Orientation.Horizontal, PropertyEffects.Measure | PropertyEffects.Render, Enum.IsDefined));
    public static readonly Property<double> LineThicknessProperty = Appearance<Separator, double>(nameof(LineThickness),
        1, PropertyEffects.Measure | PropertyEffects.Render, IsExtent);

    public Separator() { }
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
    public double LineThickness { get => GetValue(LineThicknessProperty); set => SetValue(LineThicknessProperty, value); }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Separator;
    protected override Size2D MeasureContent(LayoutConstraint available) =>
        Orientation == Orientation.Horizontal ? new(0, LineThickness) : new(LineThickness, 0);

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Foreground is not { } brush) { return; }
        if (Orientation == Orientation.Horizontal)
        {
            double height = Math.Min(LineThickness, bounds.Height);
            context.FillRectangle(new(bounds.X, bounds.Y + (bounds.Height - height) / 2, bounds.Width, height), brush);
        }
        else
        {
            double width = Math.Min(LineThickness, bounds.Width);
            context.FillRectangle(new(bounds.X + (bounds.Width - width) / 2, bounds.Y, width, bounds.Height), brush);
        }
    }
}

public sealed class ImageView : Control
{
    public static readonly Property<RasterImage?> SourceProperty = Property<RasterImage?>.Register<ImageView>(
        nameof(Source), new(null, PropertyEffects.Measure | PropertyEffects.Render));
    public static readonly Property<VectorFit> FitProperty = Appearance<ImageView, VectorFit>(nameof(Fit), VectorFit.Contain,
        validate: Enum.IsDefined);
    public static readonly Property<ImageFilter> FilterProperty = Appearance<ImageView, ImageFilter>(nameof(Filter),
        ImageFilter.Linear, validate: Enum.IsDefined);

    public ImageView() { }
    public RasterImage? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public VectorFit Fit { get => GetValue(FitProperty); set => SetValue(FitProperty, value); }
    public ImageFilter Filter { get => GetValue(FilterProperty); set => SetValue(FilterProperty, value); }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Image;
    protected override Size2D MeasureContent(LayoutConstraint available) =>
        Source is { } image ? new(image.PixelWidth, image.PixelHeight) : default;

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Source is { } image)
        {
            context.DrawImage(image, Fit == VectorFit.Contain ? image.FitWithin(bounds) : bounds, Filter);
        }
    }
}

public sealed class VectorView : Control
{
    public static readonly Property<VectorAsset?> SourceProperty = Property<VectorAsset?>.Register<VectorView>(
        nameof(Source), new(null, PropertyEffects.Measure | PropertyEffects.Render));
    public static readonly Property<VectorFit> FitProperty = Appearance<VectorView, VectorFit>(nameof(Fit), VectorFit.Contain,
        validate: Enum.IsDefined);

    public VectorView() { }
    public VectorAsset? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public VectorFit Fit { get => GetValue(FitProperty); set => SetValue(FitProperty, value); }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Image;
    protected override Size2D MeasureContent(LayoutConstraint available) =>
        Source is { } asset ? new(asset.Viewport.Width, asset.Viewport.Height) : default;

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Source is { } asset) { context.DrawVectorAsset(asset, bounds, Fit); }
    }
}
