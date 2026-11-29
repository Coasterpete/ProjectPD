namespace PD.Rendering;

internal readonly record struct RenderViewport(
    double LogicalWidth, double LogicalHeight,
    int PixelWidth, int PixelHeight, double ScaleFactor);

internal interface ICpuRenderer
{
    ICpuRenderSurface CreateSurface(int pixelWidth, int pixelHeight);
}

internal interface ICpuRenderSurface : IDisposable
{
    void Draw(PrototypeScene scene, RenderViewport viewport);

    // Borrowed until the next Draw or Dispose. The caller must finish consuming it synchronously.
    ReadOnlySpan<byte> GetPixels();

    int Stride { get; }
}
