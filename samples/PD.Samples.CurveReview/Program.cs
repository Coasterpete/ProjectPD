using PD.Controls;
using PD.Core;
using PD.Input;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering.Skia;
using PD.Themes;
using ProjectPD.ApplicationSupport;
using ProjectPD.CurveReview;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        var dispatcher = backend.Dispatcher;
        using var window = backend.CreateWindow(new WindowOptions
        {
            Title = "Curve Review",
            InitialClientSize = new(1050, 650),
            MinimumClientSize = new(505, 320),
            Chrome = WindowChromeMode.Custom
        });
        var assets = SkiaAssetServices.Create();
        var appearance = new FormAppearance(assets);
        var root = new ControlRoot { TextServices = appearance.Text, Clipboard = WindowsPlatform.GetClipboard(window) };
        Styling.SetTheme(root, appearance.Theme);
        var form = new MainWindow();
        form.InitializeComponent(root, assets);
        form.ConnectWindowEvents(window);
        form.MountReviewShell(root, window, args.Contains("--snap-experiment", StringComparer.Ordinal));
        using var tree = new VisualTree(dispatcher) { Root = root };
        using var input = new InputManager(tree);
        using var presentation = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(),
            FormAppearance.Background, input, enableAccessibility: true);
        window.Closed += (_, _) => dispatcher.RequestStop();
        window.IsVisible = true;
        if (args.Contains("--smoke", StringComparer.Ordinal))
        {
            dispatcher.Post(() =>
            {
                form.CheckReview();
                window.Close();
            });
        }
        dispatcher.Run();
    }
}
