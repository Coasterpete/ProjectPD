using PD.Platform;

namespace PD.Samples.Windowing;

internal static class WindowingApplication
{
    internal static void Run(IPlatformBackend backend)
    {
        backend.Initialize();
        IPlatformDispatcher dispatcher = backend.Dispatcher;
        using IPlatformWindow window = backend.CreateWindow(new WindowOptions
        {
            Title = "ProjectPD — Windowing Sample",
            InitialClientSize = new WindowSize(1280, 720),
            IsResizable = true
        });

        window.Closed += (_, _) => dispatcher.RequestStop();
        window.ScaleChanged += (_, _) => UpdateTitle(window);
        window.SizeChanged += (_, _) => UpdateTitle(window);
        UpdateTitle(window);
        window.IsVisible = true;
        dispatcher.Run();
    }

    private static void UpdateTitle(IPlatformWindow window)
    {
        WindowSize logical = window.ClientSize;
        PixelSize pixels = window.ClientSizeInPixels;
        window.Title = FormattableString.Invariant(
            $"ProjectPD — {window.ScaleFactor:0.####}× | {logical.Width:0.###} × {logical.Height:0.###} logical | {pixels.Width} × {pixels.Height} px");
    }
}
