using PD.Geometry;
using SkiaSharp;

namespace PD.Rendering.Skia;

/// <summary>
/// Replays a portable <see cref="DrawingCommandList"/> onto a caller-owned Skia canvas through the same certified
/// conversion used by the CPU renderer. Hosts such as Avalonia supply the canvas they lease for a frame.
/// </summary>
/// <remarks>
/// The caller passes the complete local-to-device transform. Replay saves the canvas, resets its matrix, draws in
/// device pixels and restores the canvas, so the host's matrix and clip are left unchanged. Mathematical geometry
/// is converted in binary64 and checked against the 0.25 physical-pixel budget before it reaches Skia.
/// </remarks>
public static class SkiaCanvasReplay
{
    /// <summary>Replays <paramref name="commands"/> without retaining converted resources.</summary>
    public static void Draw(SKCanvas canvas, DrawingCommandList commands, Affine2D localToDevice)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(commands);
        int restore = canvas.Save();
        try
        {
            canvas.ResetMatrix();
            DrawingReplay.Run(canvas, commands, localToDevice, 1);
        }
        finally { canvas.RestoreToCount(restore); }
    }

    /// <summary>Replays <paramref name="commands"/> and reuses converted paths, shaders, glyphs and images in <paramref name="cache"/>.</summary>
    public static void Draw(SKCanvas canvas, DrawingCommandList commands, Affine2D localToDevice, SkiaReplayCache cache)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(cache);
        lock (cache.Gate)
        {
            if (cache.IsDisposed)
            {
                Draw(canvas, commands, localToDevice);
                return;
            }
            int restore = canvas.Save();
            try
            {
                canvas.ResetMatrix();
                DrawingReplay.Run(canvas, commands, localToDevice, 1, cache.Gradients, cache.Paths, cache.Assets);
            }
            finally { canvas.RestoreToCount(restore); }
        }
    }

    /// <summary>Reads a Skia canvas matrix as a binary64 affine transform. Perspective matrices are rejected.</summary>
    public static bool TryReadAffine(SKMatrix matrix, out Affine2D transform)
    {
        transform = default;
        if (matrix.Persp0 != 0 || matrix.Persp1 != 0 || matrix.Persp2 != 1) { return false; }
        try
        {
            // Affine2D maps x' = M11 x + M12 y + OffsetX and y' = M21 x + M22 y + OffsetY, like SKMatrix rows.
            transform = new Affine2D(matrix.ScaleX, matrix.SkewX, matrix.SkewY, matrix.ScaleY, matrix.TransX, matrix.TransY);
            return true;
        }
        catch (ArgumentException) { return false; }
    }
}

/// <summary>
/// Converted Skia resources retained between replays of related frames. Use from one rendering thread at a time;
/// <see cref="Dispose"/> may be called from another thread and waits for an active replay to finish.
/// </summary>
public sealed class SkiaReplayCache : IDisposable
{
    internal object Gate { get; } = new();
    internal GradientShaders Gradients { get; } = new();
    internal PathReplayCache Paths { get; }
    internal AssetReplay Assets { get; }
    internal bool IsDisposed { get; private set; }

    public SkiaReplayCache()
    {
        Paths = new();
        Assets = new(Gradients, Paths);
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (IsDisposed) { return; }
            IsDisposed = true;
            Assets.Dispose();
            Paths.Dispose();
            Gradients.Dispose();
        }
    }
}
