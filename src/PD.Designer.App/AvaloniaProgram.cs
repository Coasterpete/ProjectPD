using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using PD.Themes;

namespace PD.Designer.App;

internal static class AvaloniaProgram
{
    [STAThread]
    public static int Main(string[] args)
    {
        var builder = BuildAvaloniaApp();
        if (args is ["--check-startup"] or ["--measure-startup"])
        {
            builder.SetupWithoutStarting();
            var window = new DesignerWindow();
            if (args[0] == "--measure-startup")
            {
                // Pump the dispatcher with the window hidden, including queued layout work.
                using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                Avalonia.Threading.Dispatcher.UIThread.MainLoop(stop.Token);
            }
            window.Close();
            return 0;
        }
        return builder.StartWithClassicDesktopLifetime(args);
    }

    internal static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<DesignerApplication>()
        .UseWin32()
        .UseSkia()
        .UseHarfBuzz()
        .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
}

internal sealed class DesignerApplication : Application
{
    public override void Initialize()
    {
        Name = "PDV Studio";
        Styles.Add(DesignerTheme.Create());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new DesignerWindow(desktop.Args?.FirstOrDefault());
        }
        base.OnFrameworkInitializationCompleted();
    }
}
