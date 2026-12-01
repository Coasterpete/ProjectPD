using System.Runtime.InteropServices;
using SkiaSharp;

namespace PD.Rendering.Skia;

internal readonly record struct ReplayStatistics(
    ResourceCacheStatistics Paths, ResourceCacheStatistics Gradients, ResourceCacheStatistics Images,
    ResourceCacheStatistics TextBlobs, ResourceCacheStatistics Typefaces, long LayerAllocations, int PeakLayerBytes,
    ResourceCacheStatistics ScalarPlots);

internal sealed class SkiaCpuRenderer : ICpuRenderer
{
    internal const int MaximumBufferBytes = 128 * 1024 * 1024;

    internal SkiaCpuRenderer() { }

    ICpuRenderSurface ICpuRenderer.CreateSurface(int pixelWidth, int pixelHeight) =>
        CreateSurface(pixelWidth, pixelHeight);

    internal Surface CreateSurface(int pixelWidth, int pixelHeight) => new(pixelWidth, pixelHeight);

    internal sealed unsafe class Surface : ICpuRenderSurface
    {
        private readonly Thread _owner = Thread.CurrentThread;
        private readonly int _width;
        private readonly int _height;
        private readonly int _stride;
        private readonly int _length;
        private readonly GradientShaders _gradients = new();
        private readonly PathReplayCache _paths = new();
        private readonly AssetReplay _assets;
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
            _assets = new(_gradients, _paths);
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

        public void Draw(PortableFrame frame, RenderViewport viewport)
        {
            SKSurface surface = VerifyLive();
            _hasFrame = false;
            ArgumentNullException.ThrowIfNull(frame);
            float scale = (float)viewport.ScaleFactor;
            if (!double.IsFinite(viewport.LogicalWidth) || viewport.LogicalWidth < 0 ||
                !double.IsFinite(viewport.LogicalHeight) || viewport.LogicalHeight < 0 ||
                !float.IsFinite(scale) || scale <= 0 ||
                viewport.PixelWidth != _width || viewport.PixelHeight != _height)
            {
                throw new ArgumentOutOfRangeException(nameof(viewport), "The viewport must be finite and match the backing surface.");
            }

            SKCanvas canvas = surface.Canvas;
            canvas.Clear(DrawingReplay.ToColor(frame.ClearColor));
            DrawingReplay.Run(canvas, frame.Commands, frame.SceneToViewport, viewport.ScaleFactor, _gradients, _paths, _assets);
            _hasFrame = true;
        }

        internal ReplayStatistics GetReplayStatistics()
        {
            VerifyAccess();
            return new(_paths.Statistics, _gradients.Statistics, _assets.Images,
                _assets.TextBlobs, _assets.Typefaces, _assets.LayerAllocations, _assets.PeakLayerBytes, _assets.ScalarPlots);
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
                try { _assets.Dispose(); }
                finally
                {
                    try { _paths.Dispose(); }
                    finally { _gradients.Dispose(); }
                }
            }
            finally
            {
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

    }
}
