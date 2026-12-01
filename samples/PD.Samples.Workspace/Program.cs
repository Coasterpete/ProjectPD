using System.Diagnostics;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering.Skia;
using PD.Samples.Workspace;

if (args is ["--benchmark", string report])
{
    WorkspaceBenchmarks.Run(report);
    return;
}
bool smoke = args is ["--smoke"];
bool verify = args is ["--verify-desktop"];
if (args.Length != 0 && !smoke && !verify)
{
    throw new ArgumentException("Use --smoke, --verify-desktop, or --benchmark followed by a report path.");
}

using IPlatformBackend backend = WindowsPlatform.CreateBackend();
backend.Initialize();
var dispatcher = backend.Dispatcher;
using IPlatformWindow window = backend.CreateWindow(new WindowOptions
{
    Title = "ProjectPD Workspace",
    Chrome = WindowChromeMode.Custom,
    InitialClientSize = new(1180, 760),
    MinimumClientSize = new(680, 450)
});
var sample = new WorkspaceDemo(backend, window);
sample.Root.Clipboard = WindowsPlatform.GetClipboard(window);
using var tree = new VisualTree(dispatcher) { Root = sample.Root };
using var input = new InputManager(tree);
using var attachment = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(), WorkspaceDemo.ClearColor, input);

window.Closed += (_, _) => dispatcher.RequestStop();
window.IsVisible = true;
var elapsed = Stopwatch.StartNew();
int stage = 0;
long version = 0;
using Timer? timer = smoke || verify ? new(_ =>
{
    try { dispatcher.Post(Update); }
    catch (InvalidOperationException) { }
}, null, 80, 80) : null;
dispatcher.Run();

void Update()
{
    if (verify && input.PresentedSnapshot is { } current)
    {
        string next = "ProjectPD Workspace " + sample.VerificationState(current);
        if (window.Title != next) { window.Title = next; }
    }
    if (!smoke) { return; }
    if (elapsed.Elapsed > TimeSpan.FromSeconds(10)) { throw new InvalidOperationException("The workspace did not complete its native smoke check."); }
    if (input.PresentedSnapshot is not { } snapshot || !snapshot.TryGetPlacement(sample.Graph, out _)) { return; }
    if (stage == 0)
    {
        version = snapshot.Version;
        sample.SmokeEdit();
        stage = 1;
    }
    else if (stage == 1 && snapshot.Version > version)
    {
        stage++;
        window.Close();
    }
}

