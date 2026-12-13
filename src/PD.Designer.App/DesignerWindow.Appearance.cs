using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using PD.Rendering;
using PD.Controls;
using DrawingBrush = PD.Rendering.DrawingBrush;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private static readonly FilePickerFileType ThemeFiles = new("PDV Studio themes") { Patterns = ["*.pdtheme"] };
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
        bool dark = GridDark;
        ResolvePalette(notices);
        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        Background = _palette["Window"];
        foreach (var root in _shellFontRoots) { StyleShell(root); }
        foreach (var host in _paneHosts.Values) { host.Background = _palette["Panel"]; }
        foreach (var (dialog, layout, _) in _shellDialogs) { StyleDialog(dialog, layout); }
        _code.Background = _palette["CodeBackground"];
        _dockedResourceEditor.Background = _palette["Panel"];
        if (_activeEditor is VectorView vector) { vector.Background = _palette["VectorBackground"]; }
        else if (_activeEditor is PdControl plot) { StylePlot(plot); }

        if (_surface is not null)
        {
            ApplyArtboard(GridValue(GridSpace.Artboard));
            _surface.SetWorkspaceBrush(_paints["Workspace"]);
            var defaults = new DesignerAdornments();
            _surface.SetAdornments(defaults with
            {
                SelectionOutline = _paints["SelectionOutline"],
                Marquee = Paint("Marquee", defaults.Marquee),
                HandleFill = _paints["HandleFill"],
                HandleOutline = Paint("HandleOutline", defaults.HandleOutline),
                DropRegion = Paint("DropRegion", new PD.Rendering.SolidBrush(new(34, 120, 207))),
                InsertionPreview = Paint("InsertionPreview", new PD.Rendering.SolidBrush(new(10, 155, 115))),
                RulerBackground = _paints["RulerBackground"],
                RulerTick = Paint("RulerTick", dark ? new PD.Rendering.SolidBrush(new(169, 192, 219)) : defaults.RulerTick),
                RulerText = Paint("RulerText", dark ? new PD.Rendering.SolidBrush(new(227, 238, 255)) : defaults.RulerText),
                HintBackground = Paint("HintBackground", Preset == ShellTheme.MutedDark ? _paints["Panel"] : defaults.HintBackground),
                HintText = Paint("HintText", Preset == ShellTheme.MutedDark ? _paints["MutedText"] : defaults.HintText),
                AlignmentGuide = _paints["AlignmentGuide"]
            }, _paints["Artboard"]);
        }
        if (notices.Count != 0) { _output.Text = string.Join(Environment.NewLine, notices); }

        DrawingBrush Paint(string key, DrawingBrush fallback) =>
            _customAppearance?.Get(key, notices) as DrawingBrush ?? fallback;
    }

    private async Task OpenDesignerTheme()
    {
        string? path = await PickFile("Open a PDV Studio theme", [ThemeFiles]);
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
