using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using PD.Controls;
using PD.Geometry;

public sealed class Example : Application
{
    [STAThread]
    public static int Main(string[] args) => AppBuilder.Configure<Example>().UseWin32().UseSkia().UseHarfBuzz()
        .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] })
        .StartWithClassicDesktopLifetime(args);

    public override void Initialize() => Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        var plot = new TelemetryPlot
        {
            ShowCrosshair = true,
            Axes = new(HorizontalUnit: "s", VerticalUnit: "V",
                Presentation: new(HorizontalTitle: "Time", VerticalTitle: "Voltage", ShowRegionHeaders: false))
        };
        plot.SetSeries("a", new("Signal", new(22, 110, 180, 255), 2));
        plot.SetSeries("b", new("Reference", new(210, 92, 12, 255)));
        plot.Append("a", Enumerable.Range(0, 1001).Select(i => new Point2D(i / 100d, Math.Sin(i / 100d))).ToArray());
        plot.Append("b", [new(0, .5), new(10, .5)]);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        { desktop.MainWindow = new Window { Title = "Telemetry", Content = plot, Width = 840, Height = 480 }; }
        base.OnFrameworkInitializationCompleted();
    }
}
