using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using PD.Rendering;
using PD.Themes;
using DrawingBrush = PD.Rendering.DrawingBrush;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private static readonly FilePickerFileType ThemeFiles = new("PD Designer themes") { Patterns = ["*.pdtheme"] };
    private ShellTheme? _customAppearance;

    private void RestoreAppearance()
    {
        if (_settings.TryGet("themePath", out var setting) && setting?.ToString() is { Length: > 0 } path)
        {
            try { _customAppearance = ShellTheme.Read(path); }
            catch (Exception error) when (SettingsStore.IsReadFailure(error))
            {
                _output.Text = error.Message;
            }
        }
        ApplyAppearance();
    }

    private void ApplyAppearance()
    {
        var notices = new List<string>();
        bool dark = _customAppearance is { } theme ? theme.Base != "Light" : _dark;
        DesignerTheme.Apply(_interface, dark);
        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        foreach (var (key, fluent) in new (string, string)[]
        {
            ("Window", "SystemControlBackgroundAltHighBrush"),
            ("Panel", "SystemControlBackgroundBaseLowBrush"),
            ("Text", "SystemControlForegroundBaseHighBrush"),
            ("MutedText", "SystemControlForegroundBaseMediumBrush"),
            ("Divider", "SystemControlForegroundBaseLowBrush")
        })
        {
            if (_customAppearance?.Get(key, notices) is DrawingBrush brush)
            {
                _interface.Resources[fluent] = AvaloniaRealization.Brush(brush);
            }
        }
        if (_customAppearance?.Get("Accent", notices) is PD.Rendering.SolidBrush accent)
        {
            _interface.Resources["SystemAccentColor"] = AvaloniaRealization.ToColor(accent.Color);
        }
        TextElement.SetFontFamily(_interface, new FontFamily("avares://PD.Designer.App/Assets/Fonts#Overpass Mono"));
        if (_customAppearance?.Get("Heading", notices) is ShellFont font)
        {
            TextElement.SetFontFamily(_interface, new FontFamily(font.Family));
            TextElement.SetFontSize(_interface, font.Size);
        }
        else { _interface.ClearValue(TextElement.FontSizeProperty); }

        if (_surface is not null)
        {
            if (_customAppearance?.Get("Workspace", notices) is DrawingBrush workspace) { _surface.SetWorkspaceBrush(workspace); }
            else { _surface.SetWorkspacePaint(dark ? new ColorRgba32(42, 53, 69) : new ColorRgba32(218, 221, 225)); }
            var defaults = new DesignerAdornments();
            _surface.SetAdornments(defaults with
            {
                SelectionOutline = Paint("SelectionOutline", defaults.SelectionOutline),
                Marquee = Paint("Marquee", defaults.Marquee),
                HandleFill = Paint("HandleFill", defaults.HandleFill),
                HandleOutline = Paint("HandleOutline", defaults.HandleOutline),
                AlignmentGuide = Paint("AlignmentGuide", defaults.AlignmentGuide)
            }, _customAppearance?.Get("Artboard", notices) as DrawingBrush);
        }
        if (notices.Count != 0) { _output.Text = string.Join(Environment.NewLine, notices); }

        DrawingBrush Paint(string key, DrawingBrush fallback) =>
            _customAppearance?.Get(key, notices) as DrawingBrush ?? fallback;
    }

    private async Task OpenDesignerTheme()
    {
        string? path = await PickFile("Open a PD Designer theme", [ThemeFiles]);
        if (path is null) { return; }
        _customAppearance = ShellTheme.Read(path);
        ApplyAppearance();
        SavePreference("themePath", System.Text.Json.Nodes.JsonValue.Create(path));
        Report($"Applied {_customAppearance.Name}.");
    }

    private async Task EditDesignerTheme()
    {
        var theme = _customAppearance ?? new ShellTheme("Designer theme", _dark ? "Dark" : "Light");
        var dialog = Dialog("Designer theme", out var panel);
        dialog.Width = 640;
        var editor = new TextBox { Text = Encoding.UTF8.GetString(theme.Bytes()), AcceptsReturn = true, Height = 340 };
        var feedback = new TextBlock { TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(new TextBlock { Text = "Edit the theme definition. Save a copy to keep these settings for future sessions.", TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(editor);
        panel.Children.Add(feedback);
        panel.Children.Add(DialogButtons(dialog, "Apply", () =>
        {
            try
            {
                _customAppearance = ShellTheme.Parse(Encoding.UTF8.GetBytes(editor.Text ?? ""));
                ApplyAppearance();
                dialog.Close(true);
            }
            catch (Exception error) when (SettingsStore.IsReadFailure(error) || error is JsonException) { feedback.Text = error.Message; }
        }));
        if (!await dialog.ShowDialog<bool>(this)) { return; }

        string? path = await PickSave("Save a new copy of the Designer theme", ThemeFiles, _customAppearance!.Name, "pdtheme");
        if (path is null) { return; }
        FilePublication.WriteNew(path, _customAppearance.Bytes());
        SavePreference("themePath", System.Text.Json.Nodes.JsonValue.Create(path));
        Report($"Saved {_customAppearance.Name}.");
    }
}
