using PD.Geometry;

namespace PD.Rendering;

internal sealed class PortableFrame
{
    internal PortableFrame(DrawingCommandList commands, ColorRgba32 clearColor, Affine2D? sceneToViewport = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        Commands = commands;
        ClearColor = clearColor;
        SceneToViewport = sceneToViewport ?? Affine2D.Identity;
    }

    internal DrawingCommandList Commands { get; }
    internal ColorRgba32 ClearColor { get; }
    internal Affine2D SceneToViewport { get; }
}

internal readonly record struct RenderViewport(
    double LogicalWidth, double LogicalHeight,
    int PixelWidth, int PixelHeight, double ScaleFactor);

internal interface ICpuRenderer
{
    ICpuRenderSurface CreateSurface(int pixelWidth, int pixelHeight);
}

internal interface ICpuRenderSurface : IDisposable
{
    void Draw(PortableFrame frame, RenderViewport viewport);

    // Borrowed until the next Draw or Dispose. The caller must finish consuming it synchronously.
    ReadOnlySpan<byte> GetPixels();

    int Stride { get; }
}
