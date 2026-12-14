using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private static string StudioVersion => System.Reflection.CustomAttributeExtensions
        .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(typeof(DesignerWindow).Assembly)!
        .InformationalVersion.Split('+')[0];

    private readonly Avalonia.Media.Imaging.Bitmap _logo;

    private Image StudioLogo(double size) => new()
    {
        Source = _logo, Width = size, Height = size, Stretch = Stretch.Uniform
    };

    private Control WelcomePanel()
    {
        var panel = new DockPanel { Margin = new Avalonia.Thickness(12, 6) };
        var logo = StudioLogo(38);
        _welcome = panel;
        _shellFontRoots.Add(panel);
        DockPanel.SetDock(logo, Dock.Left);
        panel.Children.Add(logo);
        var dismiss = new Button { Content = "Dismiss", VerticalAlignment = VerticalAlignment.Center };
        dismiss.Click += (_, _) => panel.IsVisible = false;
        DockPanel.SetDock(dismiss, Dock.Right);
        panel.Children.Add(dismiss);
        var quick = new WrapPanel { ItemSpacing = 6 };
        foreach (string id in new[] { "file.new", "file.newProject", "file.addForm", "preferences.all" })
        {
            quick.Children.Add(CommandButton(id));
        }
        DockPanel.SetDock(quick, Dock.Right);
        panel.Children.Add(quick);
        panel.Children.Add(new TextBlock
        {
            Text = "Welcome to PDV Studio", FontWeight = FontWeight.SemiBold,
            Margin = new Avalonia.Thickness(12, 0), VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        return panel;
    }

    private async Task ShowAbout()
    {
        var dialog = Dialog("About PDV Studio", out var panel);
        panel.Children.Add(StudioLogo(128));
        panel.Children.Add(new TextBlock
        {
            Text = $"PDV Studio {StudioVersion}\nVisual C# authoring with ProjectPD",
            TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap
        });
        var close = DialogCommand(dialog, "dialog.cancel", "Close", dialog.Close);
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(close);
        await dialog.ShowDialog(this);
    }
}
