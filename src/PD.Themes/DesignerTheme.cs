using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace PD.Themes;

public static class DesignerTheme
{
    public static FluentTheme Create() => new();

    public static void Apply(Control root, bool dark)
    {
        if (root is Window window)
        {
            window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
        root.Resources["SystemAccentColor"] = Color.Parse(dark ? "#82B6FF" : "#205FC2");
        root.Resources["SystemControlBackgroundAltHighBrush"] = Brush(dark ? "#161C25" : "#EDF0F5");
        root.Resources["SystemControlForegroundBaseHighBrush"] = Brush(dark ? "#E6EDF6" : "#233146");
        root.Resources["SystemControlForegroundBaseMediumBrush"] = Brush(dark ? "#B4C2D5" : "#53647C");
        root.Resources["SystemControlBackgroundBaseLowBrush"] = Brush(dark ? "#2A3545" : "#F9FAFC");
        root.Resources["SystemControlForegroundBaseLowBrush"] = Brush(dark ? "#425268" : "#C5CEDB");
    }

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));
}
