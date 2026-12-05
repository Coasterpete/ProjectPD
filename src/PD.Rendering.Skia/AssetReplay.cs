using PD.Geometry;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using SkiaSharp;
using static PD.Rendering.DrawingCommand;

namespace PD.Rendering.Skia;

internal sealed class AssetReplay(GradientShaders gradients, PathReplayCache paths) : IDisposable
{
    private const int CacheBytes = 64 * 1024 * 1024;
    private readonly TypefaceCache _typefaces = new();
    private readonly ReplayResourceCache<ImageKey, SKImage> _images = new(64, CacheBytes);
    private readonly ReplayResourceCache<TextKey, SKTextBlob> _text = new(512, 2 * 1024 * 1024);
    private ScalarPlotReplay? _scalar;
    private int _layerBytes;
    internal ResourceCacheStatistics Images => _images.Statistics;
    internal ResourceCacheStatistics TextBlobs => _text.Statistics;
    internal ResourceCacheStatistics ScalarPlots => _scalar?.Statistics ?? default;
    internal ResourceCacheStatistics Typefaces => _typefaces.Statistics;
    internal long LayerAllocations { get; private set; }
    internal int PeakLayerBytes { get; private set; }

    internal void DrawScalar(SKCanvas canvas, DrawingCommand.ScalarPlot plot, DeviceTransform transform, SKPaint paint,
        DeviceTransform? strokeFrame = null) =>
        (_scalar ??= new(gradients)).Draw(canvas, plot, transform, paint, strokeFrame);

    internal void Text(SKCanvas canvas, TextDraw command, DeviceTransform transform)
    {
        if (transform.IsSingular) { return; }
        transform = transform.Prepend(Affine2D.CreateTranslation(command.Origin.X, command.Origin.Y));
        var conversion = new DrawingConversion(transform, default, nameof(TextDraw));
        var key = new TextKey(new(command.Layout), transform);
        if (!_text.TryGet(key, out var blob))
        {
            SKTextBlob? built = BuildText(command.Layout, conversion, out long weight);
            if (built is null) { return; }
            blob = _text.Add(key with { Layout = key.Layout.Weaken() }, built, weight);
        }

        using (blob)
        {
            using var paint = new SKPaint { IsAntialias = true };
            using var shader = command.Brush is SolidBrush ? default : gradients.Get(command.Brush, conversion);
            paint.Color = command.Brush is SolidBrush solid ? DrawingReplay.ToColor(solid.Color) : SKColors.White;
            paint.Shader = command.Brush is SolidBrush ? null : shader.Value;
            canvas.SetMatrix(conversion.Matrix);
            canvas.DrawText(blob.Value, 0, 0, paint);
        }
    }

    private SKTextBlob? BuildText(TextLayout layout, DrawingConversion conversion, out long weight)
    {
        using var builder = new SKTextBlobBuilder();
        weight = 256;
        Rect2D inkBounds = layout.Measurement.InkBounds;
        foreach (TextLine line in layout.Lines)
        {
            foreach (GlyphRun run in line.Runs)
            {
                if (run.Glyphs.Count == 0) { continue; }
                using var face = _typefaces.Get(run.Face);
                float size = (float)run.Size;
                if (!float.IsFinite(size) || size <= 0)
                {
                    throw conversion.Failure("text size", "The font size is outside the native range.");
                }
                using var font = new SKFont(face.Value, size)
                {
                    Hinting = SKFontHinting.None, LinearMetrics = true, Subpixel = true,
                    Edging = SKFontEdging.Antialias
                };
                SKPositionedRunBuffer buffer = builder.AllocatePositionedRun(font, run.Glyphs.Count);
                var glyphs = new ushort[run.Glyphs.Count];
                var positions = new SKPoint[run.Glyphs.Count];
                double extentX = 0, extentY = 0;
                for (int i = 0; i < run.Glyphs.Count; i++)
                {
                    glyphs[i] = run.Glyphs[i].GlyphId;
                    Point2D position = run.Glyphs[i].Origin;
                    positions[i] = conversion.Point(position);
                    if (run.Size != size && inkBounds.Width > 0 && inkBounds.Height > 0)
                    {
                        extentX = Math.Max(extentX, Math.Max(Math.Abs(inkBounds.X - position.X),
                            Math.Abs(inkBounds.Right - position.X)));
                        extentY = Math.Max(extentY, Math.Max(Math.Abs(inkBounds.Y - position.Y),
                            Math.Abs(inkBounds.Bottom - position.Y)));
                    }
                }
                conversion.CheckFontSize(run.Size, size, extentX, extentY);
                buffer.SetGlyphs(glyphs);
                buffer.SetPositions(positions);
                weight += 128 + 16L * run.Glyphs.Count;
            }
        }
        return builder.Build();
    }

    internal void Image(SKCanvas canvas, ImageDraw command, DeviceTransform transform)
    {
        if (transform.IsSingular || command.Opacity == 0 ||
            command.Destination.Width == 0 || command.Destination.Height == 0) { return; }

        var conversion = new DrawingConversion(transform,
            new(command.Destination.X, command.Destination.Y), nameof(ImageDraw));
        SKRect destination = conversion.Rectangle(command.Destination);
        using var image = Realize(command.Image, command.Source);
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(Alpha(command.Opacity)), IsAntialias = true };
        var sampling = new SKSamplingOptions(command.Filter == ImageFilter.Nearest ? SKFilterMode.Nearest : SKFilterMode.Linear);
        canvas.SetMatrix(conversion.Matrix);
        canvas.DrawImage(image.Value, destination, sampling, paint);
    }

    internal void Vector(SKCanvas canvas, VectorDraw command, DeviceTransform transform)
    {
        Rect2D source = command.Asset.Viewport;
        Rect2D destination = command.Fit == VectorFit.Contain
            ? AssetPlacement.Contain(source.Width, source.Height, command.Destination)
            : command.Destination;
        if (transform.IsSingular || destination.Width == 0 || destination.Height == 0 || command.Opacity == 0) { return; }

        using var paint = new SKPaint { IsAntialias = true };
        int saved = canvas.Save();
        try
        {
            DrawingReplay.ReplayShape(canvas, new ClipRectangle(destination), transform, paint, gradients, paths);
            Affine2D placement = Affine2D.CreateTranslation(-source.X, -source.Y)
                .Then(Affine2D.CreateScale(destination.Width / source.Width, destination.Height / source.Height))
                .Then(Affine2D.CreateTranslation(destination.X, destination.Y));
            DeviceTransform placed = transform.Prepend(placement);
            Composite(canvas, placed, command.Opacity, (target, map) =>
                Node(target, command.Asset.Root, map, paint));
        }
        finally { canvas.RestoreToCount(saved); }
    }

    private void Node(SKCanvas canvas, VectorNode node, DeviceTransform parent, SKPaint paint)
    {
        if (node.Opacity == 0) { return; }
        DeviceTransform transform = parent.Prepend(node.Transform);
        if (transform.IsSingular) { return; }
        int saved = canvas.Save();
        try
        {
            if (node.Clip is VectorClip clip)
            {
                DrawingReplay.ReplayShape(canvas, new ClipPath(clip.Path), transform.Prepend(clip.ClipToLocal), paint, gradients, paths);
            }
            Composite(canvas, transform, node.Opacity, (target, map) =>
            {
                if (node is VectorGroup group)
                {
                    foreach (VectorNode child in group.Children) { Node(target, child, map, paint); }
                }
                else
                {
                    var shape = (VectorShape)node;
                    Paint(shape.Fill, null);
                    Paint(shape.Stroke, shape.StrokeStyle);

                    void Paint(VectorPaint? style, StrokeStyle? stroke)
                    {
                        if (style is null || style.Opacity == 0) { return; }
                        Draw? draw = shape.Geometry switch
                        {
                            VectorGeometry.Rectangle rect => new Rectangle(rect.Bounds, style.Brush, stroke),
                            VectorGeometry.RoundedRectangle round => new RoundedRectangle(round.Shape, style.Brush, stroke),
                            VectorGeometry.Ellipse ellipse => new Ellipse(ellipse.Shape, style.Brush, stroke),
                            VectorGeometry.Line line when stroke is not null => new Line(line.Shape, style.Brush, stroke),
                            VectorGeometry.Path path => new PathDraw(path.Shape, style.Brush, stroke),
                            _ => null
                        };
                        if (draw is not null) { DrawingReplay.ReplayShape(target, draw, map, paint, gradients, paths, style); }
                    }
                }
            });
        }
        finally { canvas.RestoreToCount(saved); }
    }

    private void Composite(SKCanvas canvas, DeviceTransform transform, double opacity, Action<SKCanvas, DeviceTransform> draw)
    {
        if (opacity == 1)
        {
            draw(canvas, transform);
            return;
        }
        SKRectI clip = canvas.DeviceClipBounds;
        if (clip.IsEmpty) { return; }
        long bytes = (long)clip.Width * clip.Height * 4;
        if (bytes > SkiaCpuRenderer.MaximumBufferBytes - _layerBytes)
        {
            throw new AssetException(AssetFailure.ResourceLimit, "Live vector isolation layers exceed 128 MiB.");
        }

        _layerBytes += (int)bytes;
        try
        {
            using SKColorSpace color = SKColorSpace.CreateSrgb();
            var info = new SKImageInfo(clip.Width, clip.Height, SKColorType.Bgra8888, SKAlphaType.Premul, color);
            using SKSurface layer = SKSurface.Create(info) ?? throw new InvalidOperationException("Skia could not allocate a vector layer.");
            LayerAllocations++;
            PeakLayerBytes = Math.Max(PeakLayerBytes, _layerBytes);
            layer.Canvas.Clear(SKColors.Transparent);
            draw(layer.Canvas, transform with { X = transform.X - clip.Left, Y = transform.Y - clip.Top });
            using SKImage image = layer.Snapshot() ?? throw new InvalidOperationException("Skia could not snapshot a vector layer.");
            using var paint = new SKPaint { Color = SKColors.White.WithAlpha(Alpha(opacity)) };
            canvas.SetMatrix(SKMatrix.Identity);
            canvas.DrawImage(image, clip.Left, clip.Top, new SKSamplingOptions(SKFilterMode.Nearest), paint);
        }
        finally { _layerBytes -= (int)bytes; }
    }

    internal static BorrowedResource<SKShader> VectorShader(DrawingBrush brush, VectorPaint vector,
        DrawingConversion shapeConversion, GradientShaders gradients)
    {
        bool straight = vector.Interpolation == VectorGradientInterpolation.StraightSrgb;
        if (vector.BrushToLocal == Affine2D.Identity)
        {
            return gradients.Get(brush, shapeConversion, straight, brushDiagnostic: true);
        }

        Point2D anchor = brush is LinearGradientBrush linear ? linear.Start : ((RadialGradientBrush)brush).Center;
        DeviceTransform brushMap = shapeConversion.Transform.Prepend(vector.BrushToLocal);
        var ideal = new DrawingConversion(brushMap, anchor, "vector gradient");
        if (!shapeConversion.Matrix.TryInvert(out SKMatrix inverse))
        {
            throw shapeConversion.Failure("vector gradient", "The shape matrix cannot be inverted.");
        }
        SKMatrix local = SKMatrix.Concat(inverse, ideal.Matrix);
        if (!local.TryInvert(out _))
        {
            throw shapeConversion.Failure("vector gradient", "The local gradient matrix is singular.");
        }
        SKMatrix submitted = SKMatrix.Concat(shapeConversion.Matrix, local);
        var brushConversion = new DrawingConversion(brushMap, anchor, "vector gradient", submitted);
        var shader = gradients.Get(brush, brushConversion, straight);
        SKShader placed;
        try
        {
            placed = shader.Value.WithLocalMatrix(local)
                ?? throw brushConversion.Failure("vector gradient", "Skia could not place the gradient shader.");
        }
        catch
        {
            shader.Dispose();
            throw;
        }
        if (ReferenceEquals(placed, shader.Value)) { return shader; }
        shader.Dispose();
        return new(placed, owned: true);
    }

    private BorrowedResource<SKImage> Realize(RasterImage image, ImagePixelRect source)
    {
        var key = new ImageKey(image.Sha256, source);
        if (_images.TryGet(key, out var cached)) { return cached; }

        ImagePixelRect full = new(0, 0, image.PixelWidth, image.PixelHeight);
        SKImage result;
        if (source == full)
        {
            using SKColorSpace color = SKColorSpace.CreateSrgb();
            var info = new SKImageInfo(image.PixelWidth, image.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul, color);
            result = SKImage.FromPixelCopy(info, image.Pixels, image.Stride)
                ?? throw new InvalidOperationException("Skia could not realize the decoded image.");
        }
        else
        {
            using var parent = Realize(image, full);
            result = parent.Value.Subset(new(source.X, source.Y, source.X + source.Width, source.Y + source.Height))
                ?? throw new InvalidOperationException("Skia could not realize the image crop.");
        }

        // A subset can retain its entire source allocation.
        return _images.Add(key, result, image.Pixels.Length);
    }

    private readonly record struct ImageKey(string Sha256, ImagePixelRect Source);
    private readonly record struct TextKey(ReplayIdentity<TextLayout> Layout, DeviceTransform Transform);

    internal static byte Alpha(double opacity) => (byte)Math.Round(opacity * byte.MaxValue, MidpointRounding.AwayFromZero);

    public void Dispose()
    {
        try { _text.Dispose(); }
        finally
        {
            try { _typefaces.Dispose(); }
            finally
            {
                try { _images.Dispose(); }
                finally { _scalar?.Dispose(); }
            }
        }
    }

    // Skia's glyph strikes can retain distinct native typefaces after a draw.
    // Preserve face identity across frames within the owning CPU surface.
    private sealed class TypefaceCache : IDisposable
    {
        private const int MaximumEntries = 64;
        private Dictionary<(FontFaceId, string), SKTypeface>? _faces;
        private long _hits, _misses, _created;
        private int _bytes;
        internal ResourceCacheStatistics Statistics => new(_hits, _misses, _created, 0, _faces?.Count ?? 0, _bytes);

        internal BorrowedResource<SKTypeface> Get(FontFace face)
        {
            _faces ??= [];
            if (_faces.TryGetValue(face.InstanceKey, out SKTypeface? result))
            {
                _hits++;
                return new(result, owned: false);
            }

            _misses++;
            result = SkiaFontProvider.Realize(face);
            _created++;
            bool owned = face.Data.Length > CacheBytes - _bytes || _faces.Count == MaximumEntries;
            if (!owned)
            {
                try { _faces.Add(face.InstanceKey, result); }
                catch { result.Dispose(); throw; }
                _bytes += face.Data.Length;
            }
            return new(result, owned);
        }

        public void Dispose()
        {
            if (_faces is null) { return; }
            foreach (SKTypeface face in _faces.Values) { face.Dispose(); }
            _faces = null;
            _bytes = 0;
        }
    }
}
