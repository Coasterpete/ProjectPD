using PD.Geometry;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Samples.Rendering;

ICpuRenderer renderer = new SkiaCpuRenderer();
if (args is ["--interactive"])
{
    InteractiveLaboratory.Run();
    return;
}
if (args is ["--benchmark-input" or "--benchmark-input-native", string inputReport])
{
    InputBenchmarks.Run(renderer, inputReport, native: args[0] == "--benchmark-input-native");
    return;
}

if (args is ["--retained" or "--retained-check"])
{
    RetainedLaboratory.Run(check: args[0] == "--retained-check");
    return;
}

if (args is ["--benchmark-retained" or "--benchmark-retained-native", string retainedReport])
{
    RetainedBenchmarks.Run(renderer, retainedReport, native: args[0] == "--benchmark-retained-native");
    return;
}

if (args is ["--offscreen"])
{
    VerifyOffscreen(renderer);
    return;
}

if (args is ["--capture-assets", string directory])
{
    AssetLaboratory.Capture(new(), renderer, directory);
    return;
}

if (args is ["--benchmark-assets", string report])
{
    AssetBenchmarks.Run(renderer, report);
    return;
}

if (args is ["--benchmark-rendering" or "--benchmark-rendering-native", string renderingReport])
{
    RenderingBenchmarks.Run(renderer, renderingReport, native: args[0] == "--benchmark-rendering-native");
    return;
}

bool assetView = args is ["--assets"] or ["--assets-zoom"];
string mode = args switch
{
    [] => "Laboratory",
    ["--zoom"] => "Zoom",
    ["--pan"] => "Pan",
    ["--zoom-pan"] => "Zoom + Pan",
    ["--curves"] => "Advanced Curves",
    ["--curves-zoom"] => "Advanced Curves Zoom",
    ["--graphs"] => "Scalar Graphs",
    ["--assets"] => "Typography and Assets",
    ["--assets-zoom"] => "Asset Zoom",
    ["--diagnostic"] => "Original Diagnostic",
    ["--diagnostic-alternate"] => "Alternate Diagnostic",
    _ => throw new ArgumentException("Use --zoom, --pan, --zoom-pan, --curves, --curves-zoom, --graphs, --assets, --assets-zoom, --capture-assets, --benchmark-assets, --benchmark-rendering, --benchmark-rendering-native, --diagnostic, --diagnostic-alternate, --offscreen, --retained, --retained-check, --interactive, --benchmark-input, --benchmark-input-native, --benchmark-retained, or --benchmark-retained-native.")
};
PortableFrame initialFrame = args switch
{
    ["--diagnostic"] => DiagnosticFrame(),
    ["--diagnostic-alternate"] => DiagnosticFrame(alternate: true),
    ["--curves"] => MathematicsFrame(graphs: false, zoom: 1),
    ["--curves-zoom"] => MathematicsFrame(graphs: false, zoom: 3),
    ["--graphs"] => MathematicsFrame(graphs: true, zoom: 1),
    ["--assets"] => new AssetLaboratory().Frame(zoom: false),
    ["--assets-zoom"] => new AssetLaboratory().Frame(zoom: true),
    _ => new(RenderingLaboratory.Record(), RenderingLaboratory.Background, LaboratoryView(mode))
};
PortableFrame? nextFrame = args is ["--diagnostic"] ? DiagnosticFrame(alternate: true) : null;
using IPlatformBackend backend = WindowsPlatform.CreateBackend();
backend.Initialize();
using IPlatformWindow window = backend.CreateWindow(new WindowOptions
{
    Title = "ProjectPD — Rendering Sample",
    InitialClientSize = assetView ? new WindowSize(AssetLaboratory.Width, AssetLaboratory.Height) :
        new WindowSize(RenderingLaboratory.Width, RenderingLaboratory.Height)
});
IPlatformDispatcher dispatcher = backend.Dispatcher;
using IWindowRenderAttachment attachment = WindowsRendering.Attach(window, renderer, initialFrame);
window.Closed += (_, _) => dispatcher.RequestStop();
window.SizeChanged += (_, _) => UpdateTitle();
window.ScaleChanged += (_, _) => UpdateTitle();

UpdateTitle();
window.IsVisible = true;
using var changeColor = nextFrame is null ? null : new Timer(_ =>
{
    try
    {
        dispatcher.Post(() => attachment.SetFrame(nextFrame));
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
        $"ProjectPD — Rendering Sample | {mode} | {logical.Width:0.#} × {logical.Height:0.#} logical | {pixels.Width} × {pixels.Height} px | {window.ScaleFactor:P0}");
}

static PortableFrame DiagnosticFrame(bool alternate = false) =>
    PrototypeDrawing.FrameFor(PrototypeDiagnosticScene.Create(alternate));

static PortableFrame MathematicsFrame(bool graphs, double zoom) => new(
    graphs ? MathematicsLaboratory.Graphs() : MathematicsLaboratory.Curves(), RenderingLaboratory.Background,
    zoom == 1 ? Affine2D.Identity :
        Affine2D.CreateTranslation(-195, -285).Then(Affine2D.CreateScale(zoom, zoom))
            .Then(Affine2D.CreateTranslation(395.25, 213.5)));

static Affine2D LaboratoryView(string mode) => RenderingLaboratory.View(
    mode is "Zoom" or "Zoom + Pan" ? 1.25 : 1,
    mode is "Pan" or "Zoom + Pan" ? new(28.5, 17.25) : default);

static void VerifyOffscreen(ICpuRenderer renderer)
{
    PortableFrame diagnostic = DiagnosticFrame();
    PortableFrame alternate = DiagnosticFrame(alternate: true);
    DrawingCommandList laboratory = RenderingLaboratory.Record();
    PortableFrame[] views = new[] { "Laboratory", "Zoom", "Pan", "Zoom + Pan" }
        .Select(mode => new PortableFrame(laboratory, RenderingLaboratory.Background, LaboratoryView(mode))).ToArray();
    var assets = new AssetLaboratory();
    PortableFrame[] assetFrames = [assets.Frame(zoom: false), assets.Frame(zoom: true)];
    PortableFrame[] mathematics = [MathematicsFrame(false, 1), MathematicsFrame(false, 3), MathematicsFrame(true, 1)];
    foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
    {
        const int width = 800;
        const int height = 420;
        int pixelWidth = (int)(width * scale);
        int pixelHeight = (int)(height * scale);
        using ICpuRenderSurface surface = renderer.CreateSurface(pixelWidth, pixelHeight);
        var viewport = new RenderViewport(width, height, pixelWidth, pixelHeight, scale);
        surface.Draw(diagnostic, viewport);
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

        surface.Draw(alternate, viewport);
        if (!surface.GetPixels().Slice(rectangle, 4).SequenceEqual(new byte[] { 31, 95, 167, 255 }))
        {
            throw new InvalidOperationException($"The alternate diagnostic pixel check failed at {scale:P0}.");
        }

        foreach (PortableFrame frame in views)
        {
            surface.Draw(frame, viewport);
            VerifyPixel(surface, viewport, frame, new(68, 86), RenderingLaboratory.SolidSample);
            if (surface.GetPixels()[..4].SequenceEqual(new byte[] { 228, 234, 237, 255 }) is false)
            {
                throw new InvalidOperationException($"The laboratory clear pixel check failed at {scale:P0}.");
            }
        }

        using (ICpuRenderSurface assetSurface = renderer.CreateSurface((int)(AssetLaboratory.Width * scale), (int)(AssetLaboratory.Height * scale)))
        {
            var assetViewport = new RenderViewport(AssetLaboratory.Width, AssetLaboratory.Height,
                (int)(AssetLaboratory.Width * scale), (int)(AssetLaboratory.Height * scale), scale);
            foreach (PortableFrame frame in assetFrames)
            {
                assetSurface.Draw(frame, assetViewport);
                ReadOnlySpan<byte> framePixels = assetSurface.GetPixels();
                if (framePixels.Length != assetViewport.PixelHeight * assetSurface.Stride ||
                    !framePixels[..4].SequenceEqual(new byte[] { 246, 249, 250, 255 }) ||
                    !framePixels.Contains((byte)27))
                {
                    throw new InvalidOperationException($"The asset laboratory check failed at {scale:P0}.");
                }
            }
        }

        foreach (PortableFrame frame in mathematics)
        {
            surface.Draw(frame, viewport);
            bool hasCurve = false;
            ReadOnlySpan<byte> framePixels = surface.GetPixels();
            ColorRgba32 accent = MathematicsLaboratory.AccentColor;
            ReadOnlySpan<byte> expectedCurve = [accent.Blue, accent.Green, accent.Red, accent.Alpha];
            for (int offset = 0; offset < framePixels.Length; offset += 4)
            {
                if (framePixels.Slice(offset, 4).SequenceEqual(expectedCurve))
                {
                    hasCurve = true;
                    break;
                }
            }
            if (!hasCurve) { throw new InvalidOperationException("The mathematics view has no visible curve in the accent color."); }
        }
    }
}

static void VerifyPixel(ICpuRenderSurface surface, RenderViewport viewport, PortableFrame frame, Point2D point, ColorRgba32 color)
{
    Point2D logical = frame.SceneToViewport.Transform(point);
    int x = (int)(logical.X * viewport.ScaleFactor);
    int y = (int)(logical.Y * viewport.ScaleFactor);
    ReadOnlySpan<byte> expected = [color.Blue, color.Green, color.Red, color.Alpha];
    if (!surface.GetPixels().Slice(y * surface.Stride + x * 4, 4).SequenceEqual(expected))
    {
        throw new InvalidOperationException($"The laboratory draw did not match its view at {viewport.ScaleFactor:P0}.");
    }
}
