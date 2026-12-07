using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace ProjectPD.CurveReview;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => AppBuilder.Configure<ReviewApp>()
        .UseWin32().UseSkia().UseHarfBuzz()
        .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
        .StartWithClassicDesktopLifetime(args);
}

internal sealed class ReviewApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
