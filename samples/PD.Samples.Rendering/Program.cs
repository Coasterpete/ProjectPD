using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;

ICpuRenderer renderer = new SkiaCpuRenderer();
if (args is ["--offscreen"])
{
    VerifyOffscreen(renderer);
    return;
}

using IPlatformBackend backend = WindowsPlatform.CreateBackend();
backend.Initialize();
using IPlatformWindow window = backend.CreateWindow(new WindowOptions
{
    Title = "ProjectPD — Rendering Sample",
    InitialClientSize = new WindowSize(800, 420)
});
IPlatformDispatcher dispatcher = backend.Dispatcher;
using IWindowRenderAttachment attachment = WindowsRendering.Attach(window, renderer, PrototypeDiagnosticScene.Create());
window.Closed += (_, _) => dispatcher.RequestStop();
window.SizeChanged += (_, _) => UpdateTitle();
window.ScaleChanged += (_, _) => UpdateTitle();

UpdateTitle();
window.IsVisible = true;
using var changeColor = new Timer(_ =>
{
    try
    {
        dispatcher.Post(() => attachment.SetScene(PrototypeDiagnosticScene.Create(alternate: true)));
    }
    catch (InvalidOperationException)
    {
        // The dispatcher has already stopped accepting callbacks.
    }
}, null, TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
dispatcher.Run();

void UpdateTitle()
{
    WindowSize logical = window.ClientSize;
    PixelSize pixels = window.ClientSizeInPixels;
    window.Title = FormattableString.Invariant(
        $"ProjectPD — Rendering Sample | {logical.Width:0.#} × {logical.Height:0.#} logical | {pixels.Width} × {pixels.Height} px | {window.ScaleFactor:P0}");
}

static void VerifyOffscreen(ICpuRenderer renderer)
{
    PrototypeScene scene = PrototypeDiagnosticScene.Create();
    foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
    {
        const int width = 800;
        const int height = 420;
        int pixelWidth = (int)(width * scale);
        int pixelHeight = (int)(height * scale);
        using ICpuRenderSurface surface = renderer.CreateSurface(pixelWidth, pixelHeight);
        surface.Draw(scene, new RenderViewport(width, height, pixelWidth, pixelHeight, scale));
        ReadOnlySpan<byte> pixels = surface.GetPixels();
        int rectangle = (int)(50 * scale) * surface.Stride + (int)(50 * scale) * 4;
        ReadOnlySpan<byte> expectedRectangle = [135, 88, 38, 255];
        ReadOnlySpan<byte> expectedClear = [248, 245, 242, 255];
        if (surface.Stride != pixelWidth * 4 || pixels.Length != pixelHeight * surface.Stride ||
            !pixels[..4].SequenceEqual(expectedClear) ||
            !pixels.Slice(rectangle, 4).SequenceEqual(expectedRectangle) ||
            !pixels[^4..].SequenceEqual(expectedClear))
        {
            throw new InvalidOperationException($"The offscreen pixel check failed at {scale:P0}.");
        }
    }
}
