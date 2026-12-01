using System.Diagnostics;
using PD.Core;
using PD.Input;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering.Skia;
using PD.Samples.Controls;

if (args is ["--benchmark", string reportPath])
{
    GalleryBenchmarks.Run(reportPath);
    return;
}
bool smoke = args is ["--smoke"];
bool verifyDesktop = args is ["--verify-desktop"];
if (args.Length != 0 && !smoke && !verifyDesktop)
{
    throw new ArgumentException("Use --smoke, --verify-desktop, or --benchmark followed by a CSV path.");
}

using IPlatformBackend backend = WindowsPlatform.CreateBackend();
backend.Initialize();
IPlatformDispatcher dispatcher = backend.Dispatcher;
using IPlatformWindow window = backend.CreateWindow(new WindowOptions
{
    Title = "ProjectPD Control Gallery",
    InitialClientSize = new(Gallery.Width, Gallery.Height)
});

var gallery = new Gallery();
gallery.Root.Clipboard = WindowsPlatform.GetClipboard(window);
using var tree = new VisualTree(dispatcher) { Root = gallery.Root };
using var input = new InputManager(tree);
using IDisposable host = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(),
    new(240, 242, 243), input);
if (verifyDesktop)
{
    gallery.StateChanged += UpdateVerificationTitle;
    gallery.Root.AddHandler(InputEvents.KeyPressed, (_, _) => dispatcher.Post(UpdateVerificationTitle),
        handledEventsToo: true);
    gallery.Root.AddHandler(InputEvents.PointerReleased, (_, _) => dispatcher.Post(UpdateVerificationTitle),
        handledEventsToo: true);
    UpdateVerificationTitle();
}
window.Closed += (_, _) => dispatcher.RequestStop();
window.IsVisible = true;
long firstVersion = 0;
bool finished = false;
var timeout = Stopwatch.StartNew();
using Timer? smokeTimer = smoke ? new(_ =>
{
    try { dispatcher.Post(CheckPresentedFrames); }
    catch (InvalidOperationException) { }
}, null, 100, 100) : null;
dispatcher.Run();

void UpdateVerificationTitle()
{
    window.Title = "ProjectPD Control Gallery " + gallery.VerificationState +
        gallery.VerificationPositions(input.PresentedSnapshot);
}

void CheckPresentedFrames()
{
    if (finished) { return; }
    if (timeout.Elapsed.TotalSeconds > 6) { throw new InvalidOperationException("The gallery failed to present both appearances."); }
    if (input.PresentedSnapshot is not { } snapshot || !snapshot.TryGetPlacement(gallery.Editor, out _)) { return; }
    if (firstVersion == 0)
    {
        firstVersion = snapshot.Version;
        gallery.SwitchTheme();
    }
    else if (snapshot.Version > firstVersion)
    {
        finished = true;
        window.Close();
    }
}
