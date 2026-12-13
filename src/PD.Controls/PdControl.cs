using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using SkiaSharp;
using AvaloniaContext = Avalonia.Media.DrawingContext;
using DrawingBrush = PD.Rendering.DrawingBrush;
using SolidBrush = PD.Rendering.SolidBrush;
using PdContext = PD.Rendering.DrawingContext;

namespace PD.Controls;

/// <summary>ProjectPD text shaping used by ProjectPD controls: a layout engine, its fonts and a default format.</summary>
public sealed class ControlTextServices
{
    private static readonly Lazy<ControlTextServices> s_default = new(() =>
    {
        var assets = SkiaAssetServices.Create();
        return new(assets.Text, assets.CreateFontCollection(default, includeSystemFonts: true, automaticSystemFallback: true),
            new TextFormat(new FontDescription("Segoe UI", 12)));
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    public ControlTextServices(TextLayoutEngine engine, FontCollection fonts, TextFormat defaultFormat)
    {
        Engine = engine ?? throw new ArgumentNullException(nameof(engine));
        Fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
        DefaultFormat = defaultFormat ?? throw new ArgumentNullException(nameof(defaultFormat));
    }

    /// <summary>System fonts with automatic fallback, used when no ancestor supplies text services.</summary>
    public static ControlTextServices Default => s_default.Value;
    public TextLayoutEngine Engine { get; }
    public FontCollection Fonts { get; }
    public TextFormat DefaultFormat { get; }
}

/// <summary>
/// Base class for controls that draw ProjectPD drawing commands. Content is recorded in binary64 through
/// <see cref="PdContext"/> and replayed onto Avalonia's Skia canvas through the certified conversion, so authored curves,
/// knots, weights and conics never pass through Avalonia's single-precision geometry. Ordinary Avalonia styling supplies
/// <see cref="TemplatedControl.Foreground"/>, <see cref="TemplatedControl.Background"/> and the border.
/// </summary>
public abstract class PdControl : TemplatedControl
{
    /// <summary>Inherited ProjectPD text services. A root window can install embedded fonts for a whole subtree.</summary>
    public static readonly AttachedProperty<ControlTextServices?> TextServicesProperty =
        AvaloniaProperty.RegisterAttached<PdControl, Control, ControlTextServices?>("TextServices", inherits: true);

    public static readonly StyledProperty<TextFormat?> TextFormatProperty =
        AvaloniaProperty.Register<PdControl, TextFormat?>(nameof(TextFormat));

    /// <summary>Accent used for selections, handles and position markers.</summary>
    public static readonly StyledProperty<IBrush?> IndicatorBrushProperty =
        AvaloniaProperty.Register<PdControl, IBrush?>(nameof(IndicatorBrush));

    private SkiaReplayCache _cache = new();
    private (ControlTextServices? Services, TextFormat? Format, string? Text, TextWrap Wrap, double? Width) _textKey;
    private TextLayout? _textLayout;

    static PdControl()
    {
        AffectsRender<PdControl>(TextServicesProperty, TextFormatProperty, IndicatorBrushProperty, ForegroundProperty,
            BackgroundProperty, BorderBrushProperty, BorderThicknessProperty, CornerRadiusProperty);
        AffectsMeasure<PdControl>(TextServicesProperty, TextFormatProperty);
    }

    public static ControlTextServices? GetTextServices(Control control) => control.GetValue(TextServicesProperty);
    public static void SetTextServices(Control control, ControlTextServices? value) => control.SetValue(TextServicesProperty, value);

    public ControlTextServices? TextServices { get => GetValue(TextServicesProperty); set => SetValue(TextServicesProperty, value); }
    public TextFormat? TextFormat { get => GetValue(TextFormatProperty); set => SetValue(TextFormatProperty, value); }
    public IBrush? IndicatorBrush { get => GetValue(IndicatorBrushProperty); set => SetValue(IndicatorBrushProperty, value); }

    internal DrawingBrush? PdForeground => PdBrushes.From(Foreground);
    internal DrawingBrush? PdBorderBrush => PdBrushes.From(BorderBrush);
    internal DrawingBrush? PdIndicatorBrush => PdBrushes.From(IndicatorBrush);

    /// <summary>The number of drawing commands recorded by the last render. Diagnostic only.</summary>
    internal int LastCommandCount { get; private set; }

    /// <summary>Records this control's content in local coordinates. <paramref name="bounds"/> excludes the border.</summary>
    protected abstract void OnRenderContent(PdContext context, Rect2D bounds);

    /// <summary>Records the content of <paramref name="size"/> without presenting it. Used by tests and exporters.</summary>
    internal DrawingCommandList RecordContent(Size size)
    {
        var recorder = new PdContext();
        OnRenderContent(recorder, ContentBounds(size));
        return recorder.Finish();
    }

    public sealed override void Render(AvaloniaContext context)
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) { return; }
        var border = BorderThickness;
        if (Background is not null || BorderBrush is not null && border != default)
        {
            var pen = BorderBrush is null || border == default ? null : new Pen(BorderBrush, Math.Max(border.Left, border.Top));
            double inset = pen is null ? 0 : pen.Thickness / 2;
            var rect = new Rect(size).Deflate(inset);
            var radius = CornerRadius;
            context.DrawRectangle(Background, pen, new RoundedRect(rect, radius.TopLeft, radius.TopRight, radius.BottomRight, radius.BottomLeft));
        }
        var commands = RecordContent(size);
        LastCommandCount = commands.Count;
        if (commands.Count > 0) { context.Custom(new PdDrawOperation(new Rect(size), commands, _cache)); }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // A draw operation still queued on the render thread falls back to uncached replay after disposal.
        _cache.Dispose();
        _cache = new();
        _textKey = default;
        _textLayout = null;
    }

    internal void InvalidateRender() => InvalidateVisual();

    internal bool TryFocus() => Focus();

    internal Rect2D ContentBounds(Size size)
    {
        var border = BorderThickness;
        double width = Math.Max(0, size.Width - border.Left - border.Right);
        double height = Math.Max(0, size.Height - border.Top - border.Bottom);
        return new(Math.Min(size.Width, border.Left), Math.Min(size.Height, border.Top), width, height);
    }

    internal Rect2D LocalBounds => ContentBounds(Bounds.Size);

    internal TextLayout? LayoutText(string text, TextWrap wrap = TextWrap.None, double? width = null)
    {
        var services = TextServices ?? ControlTextServices.Default;
        TextFormat format = TextFormat ?? services.DefaultFormat;
        var key = (services, format, text, wrap, width);
        if (!ReferenceEquals(key.services, _textKey.Services) || !ReferenceEquals(format, _textKey.Format) ||
            key.text != _textKey.Text || wrap != _textKey.Wrap || width != _textKey.Width)
        {
            _textLayout = services.Engine.Layout(text, services.Fonts, format, new(width, wrap));
            _textKey = key;
        }
        return _textLayout;
    }
}

/// <summary>Converts Avalonia brushes to ProjectPD brushes for recorded content.</summary>
public static class PdBrushes
{
    public static DrawingBrush? From(IBrush? brush)
    {
        switch (brush)
        {
            case null: return null;
            case ISolidColorBrush solid: return new SolidBrush(Color(solid.Color, solid.Opacity));
            case IGradientBrush gradient when gradient.GradientStops.Count >= 2 &&
                gradient.SpreadMethod == GradientSpreadMethod.Pad && gradient.Transform is null:
                var stops = gradient.GradientStops;
                if (stops.All(stop => stop.Offset is >= 0 and <= 1) &&
                    stops.Zip(stops.Skip(1)).All(pair => pair.First.Offset < pair.Second.Offset))
                {
                    PD.Rendering.GradientStop[] colors = [.. stops.Select(stop =>
                        new PD.Rendering.GradientStop(stop.Offset, Color(stop.Color, gradient.Opacity)))];
                    if (gradient is ILinearGradientBrush { StartPoint.Unit: RelativeUnit.Absolute,
                        EndPoint.Unit: RelativeUnit.Absolute } line && line.StartPoint != line.EndPoint)
                    {
                        return new PD.Rendering.LinearGradientBrush(new(line.StartPoint.Point.X, line.StartPoint.Point.Y),
                            new(line.EndPoint.Point.X, line.EndPoint.Point.Y), colors);
                    }
                    if (gradient is IRadialGradientBrush { Center.Unit: RelativeUnit.Absolute,
                        RadiusX.Unit: RelativeUnit.Absolute, RadiusX.Scalar: > 0 } radial &&
                        radial.Center == radial.GradientOrigin && radial.RadiusX == radial.RadiusY)
                    {
                        return new PD.Rendering.RadialGradientBrush(new(radial.Center.Point.X, radial.Center.Point.Y),
                            radial.RadiusX.Scalar, colors);
                    }
                }
                return new SolidBrush(Color(stops[0].Color, gradient.Opacity));
            case IGradientBrush gradient when gradient.GradientStops.Count > 0:
                // ProjectPD gradients are authored in absolute coordinates. A relative Avalonia gradient is represented by its first stop.
                return new SolidBrush(Color(gradient.GradientStops[0].Color, gradient.Opacity));
            default: return null;
        }
    }

    public static ColorRgba32 Color(Avalonia.Media.Color color, double opacity = 1) =>
        new(color.R, color.G, color.B, (byte)Math.Round(Math.Clamp(color.A * opacity, 0, 255)));

    public static IImmutableSolidColorBrush ToAvalonia(ColorRgba32 color) =>
        new ImmutableSolidColorBrush(Avalonia.Media.Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));
}

/// <summary>An Avalonia custom draw operation that replays ProjectPD commands on the leased Skia canvas.</summary>
internal sealed class PdDrawOperation(Rect bounds, DrawingCommandList commands, SkiaReplayCache cache) : ICustomDrawOperation
{
    public Rect Bounds { get; } = bounds;
    internal DrawingCommandList Commands { get; } = commands;

    public bool HitTest(Point p) => Bounds.Contains(p);

    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

    public void Dispose() { }

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature(typeof(ISkiaSharpApiLeaseFeature)) is not ISkiaSharpApiLeaseFeature feature) { return; }
        using ISkiaSharpApiLease lease = feature.Lease();
        SKCanvas canvas = lease.SkCanvas;
        if (!SkiaCanvasReplay.TryReadAffine(canvas.TotalMatrix, out Affine2D device)) { return; }
        double opacity = lease.CurrentOpacity;
        int restore = canvas.Save();
        try
        {
            if (opacity < 1)
            {
                using var paint = new SKPaint { Color = new SKColor(0, 0, 0, (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255)) };
                canvas.SaveLayer(paint);
            }
            SkiaCanvasReplay.Draw(canvas, Commands, device, cache);
        }
        finally { canvas.RestoreToCount(restore); }
    }
}
