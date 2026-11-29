using System.Runtime.InteropServices;
using SkiaSharp;
using static PD.Rendering.PrototypeCommand;

namespace PD.Rendering.Skia;

internal sealed class SkiaCpuRenderer : ICpuRenderer
{
    internal const int MaximumBufferBytes = 128 * 1024 * 1024;

    internal SkiaCpuRenderer() { }

    ICpuRenderSurface ICpuRenderer.CreateSurface(int pixelWidth, int pixelHeight) =>
        new Surface(pixelWidth, pixelHeight);

    private sealed unsafe class Surface : ICpuRenderSurface
    {
        private readonly Thread _owner = Thread.CurrentThread;
        private readonly int _width;
        private readonly int _height;
        private readonly int _stride;
        private readonly int _length;
        private void* _pixels;
        private SKSurface? _surface;
        private bool _hasFrame;

        internal Surface(int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            int stride = checked(width * 4);
            long length = checked((long)stride * height);
            if (length > MaximumBufferBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(height), "The backing buffer exceeds 128 MiB.");
            }

            _width = width;
            _height = height;
            _stride = stride;
            _length = checked((int)length);
            using SKColorSpace colorSpace = SKColorSpace.CreateSrgb();
            _pixels = NativeMemory.Alloc((nuint)_length);
            try
            {
                var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, colorSpace);
                _surface = SKSurface.Create(info, (nint)_pixels, stride)
                    ?? throw new InvalidOperationException("Skia could not create a CPU surface.");
            }
            catch
            {
                NativeMemory.Free(_pixels);
                _pixels = null;
                throw;
            }
        }

        public int Stride
        {
            get
            {
                VerifyLive();
                return _stride;
            }
        }

        public void Draw(PrototypeScene scene, RenderViewport viewport)
        {
            SKSurface surface = VerifyLive();
            _hasFrame = false;
            ArgumentNullException.ThrowIfNull(scene);
            float scale = (float)viewport.ScaleFactor;
            if (!double.IsFinite(viewport.LogicalWidth) || viewport.LogicalWidth < 0 ||
                !double.IsFinite(viewport.LogicalHeight) || viewport.LogicalHeight < 0 ||
                !float.IsFinite(scale) || scale <= 0 ||
                viewport.PixelWidth != _width || viewport.PixelHeight != _height)
            {
                throw new ArgumentOutOfRangeException(nameof(viewport), "The viewport must be finite and match the backing surface.");
            }

            SKCanvas canvas = surface.Canvas;
            int restoreCount = canvas.Save();
            try
            {
                canvas.Clear(ToColor(scene.ClearColor));
                canvas.Scale(scale);
                using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Butt };
                foreach (PrototypeCommand command in scene.Commands)
                {
                    switch (command)
                    {
                        case FillRectangle rectangle:
                            Fill(paint, rectangle.Color);
                            canvas.DrawRect(ToRect(rectangle.Bounds), paint);
                            break;
                        case FillRoundedRectangle rounded:
                            Fill(paint, rounded.Color);
                            canvas.DrawRoundRect(ToRect(rounded.Bounds), rounded.Radius, rounded.Radius, paint);
                            break;
                        case FillEllipse ellipse:
                            Fill(paint, ellipse.Color);
                            canvas.DrawOval(ToRect(ellipse.Bounds), paint);
                            break;
                        case StrokeLine line:
                            Stroke(paint, line.Width, line.Color);
                            canvas.DrawLine(ToPoint(line.Start), ToPoint(line.End), paint);
                            break;
                        case StrokeQuadratic quadratic:
                            Stroke(paint, quadratic.Width, quadratic.Color);
                            using (var path = new SKPathBuilder())
                            {
                                path.MoveTo(ToPoint(quadratic.Start));
                                path.QuadTo(ToPoint(quadratic.Control), ToPoint(quadratic.End));
                                DrawPath(canvas, path, paint);
                            }
                            break;
                        case StrokeCubic cubic:
                            Stroke(paint, cubic.Width, cubic.Color);
                            using (var path = new SKPathBuilder())
                            {
                                path.MoveTo(ToPoint(cubic.Start));
                                path.CubicTo(ToPoint(cubic.Control1), ToPoint(cubic.Control2), ToPoint(cubic.End));
                                DrawPath(canvas, path, paint);
                            }
                            break;
                        case StrokeConic conic:
                            Stroke(paint, conic.Width, conic.Color);
                            using (var path = new SKPathBuilder())
                            {
                                path.MoveTo(ToPoint(conic.Start));
                                path.ConicTo(ToPoint(conic.Control), ToPoint(conic.End), conic.Weight);
                                DrawPath(canvas, path, paint);
                            }
                            break;
                    }
                }
            }
            finally
            {
                canvas.RestoreToCount(restoreCount);
            }

            _hasFrame = true;
        }

        public ReadOnlySpan<byte> GetPixels()
        {
            VerifyLive();
            if (!_hasFrame)
            {
                throw new InvalidOperationException("The surface has no completed frame.");
            }

            return new ReadOnlySpan<byte>(_pixels, _length);
        }

        public void Dispose()
        {
            VerifyAccess();
            if (_surface is not { } surface)
            {
                return;
            }

            _surface = null;
            try
            {
                surface.Dispose();
            }
            finally
            {
                NativeMemory.Free(_pixels);
                _pixels = null;
            }
        }

        private SKSurface VerifyLive()
        {
            VerifyAccess();
            return _surface ?? throw new ObjectDisposedException(nameof(Surface));
        }

        private void VerifyAccess()
        {
            if (Thread.CurrentThread != _owner)
            {
                throw new InvalidOperationException("CPU surfaces are confined to their creating thread.");
            }
        }

        private static void DrawPath(SKCanvas canvas, SKPathBuilder builder, SKPaint paint)
        {
            using SKPath path = builder.Detach();
            canvas.DrawPath(path, paint);
        }

        private static void Fill(SKPaint paint, PrototypeColor color)
        {
            paint.Style = SKPaintStyle.Fill;
            paint.Color = ToColor(color);
        }

        private static void Stroke(SKPaint paint, float width, PrototypeColor color)
        {
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = width;
            paint.Color = ToColor(color);
        }

        private static SKColor ToColor(PrototypeColor color) => new(color.Red, color.Green, color.Blue, color.Alpha);
        private static SKPoint ToPoint(PrototypePoint point) => new(point.X, point.Y);
        private static SKRect ToRect(PrototypeRect rect) => SKRect.Create(rect.X, rect.Y, rect.Width, rect.Height);
    }
}
