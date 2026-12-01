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

    public TextBlock() { }
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public TextWrap Wrap { get => GetValue(WrapProperty); set => SetValue(WrapProperty, value); }
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Text;
    protected override string? GetDefaultAccessibleName() => Text.Length == 0 ? null : Text;

    protected override Size2D MeasureContent(LayoutConstraint available) =>
        TextSize(LayoutText(Text, Wrap, Wrap == TextWrap.None ? null : available.Width));

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Foreground is not { } brush || LayoutText(Text, Wrap, bounds.Width) is not { } layout) { return; }
        context.PushClip(bounds);
        context.DrawText(layout, new(bounds.X, bounds.Y), brush);
        context.Pop();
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
