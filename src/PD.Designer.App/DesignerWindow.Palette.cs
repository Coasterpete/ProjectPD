using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using PD.Controls;
using DrawingBrush = PD.Rendering.DrawingBrush;
using SolidBrush = PD.Rendering.SolidBrush;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private sealed record StudioColor(string Key, string Label, string Dark, string Light, string Muted)
    {
        internal SolidBrush Default(string preset)
        {
            var color = Color.Parse(preset switch { "Light" => Light, ShellTheme.MutedDark => Muted, _ => Dark });
            return new(new(color.R, color.G, color.B));
        }
    }

    private static readonly StudioColor[] StudioColors =
    [
        new("Window", "Window", "#151B26", "#E7ECF4", "#25292F"),
        new("Panel", "Panels", "#242D3C", "#F8FAFE", "#2D3239"),
        new("DialogBackground", "Dialog background", "#202836", "#F6F8FC", "#2A2F36"),
        new("Text", "Primary text", "#E6EDF6", "#233146", "#C0C6CD"),
        new("MutedText", "Secondary text", "#B4C2D5", "#53647C", "#9DA7B2"),
        new("Field", "Control backgrounds", "#303B4D", "#FFFFFF", "#343A42"),
        new("Outline", "Control borders", "#53657D", "#A8B5C7", "#4A515B"),
        new("Accent", "Accent", "#82B6FF", "#205FC2", "#88A7BF"),
        new("CodeBackground", "Generated C# editor background", "#18202B", "#FDFEFF", "#23282E"),
        new("Workspace", "Workspace", "#1B222E", "#DADDE1", "#20242A"),
        new("Artboard", "Artboard background", "#F9F9FB", "#FFFFFF", "#373D45"),
        new("GraphBackground", "Graph Editor background", "#182333", "#F7FAFE", "#262C32"),
        new("TimelineBackground", "Timeline Editor background", "#182333", "#F7FAFE", "#292F36"),
        new("VectorBackground", "Vector Editor background", "#253348", "#F7FAFE", "#30363D"),
        new("FunctionBackground", "Function Library plot background", "#182333", "#F7FAFE", "#272D34"),
        new("AxisLabels", "Axis labels", "#E2EBF8", "#22354E", "#AAB4BF"),
        new("TickMarks", "Tick marks", "#B5C7DB", "#435C78", "#8793A0"),
        new("SelectionOutline", "Selection outline", "#1D5FAA", "#1D5FAA", "#85A8C6"),
        new("AlignmentGuide", "Alignment guides", "#108375", "#108375", "#78ABA4"),
        new("HandleFill", "Handle fill", "#FCFCFD", "#FCFCFD", "#A0B5C6"),
        new("RulerBackground", "Ruler background", "#2B394C", "#DDE4EA", "#30363E")
    ];

    private readonly Dictionary<string, DrawingBrush> _paints = [];
    private readonly Dictionary<string, IBrush> _palette = [];
    private FontFamily _studioFont = FontFamily.Default;
    private Control? _activeEditor;
    private string Preset => _customAppearance?.Preset ?? (_dark ? "Dark" : "Light");

    private void ResolvePalette(List<string> notices)
    {
        foreach (var color in StudioColors)
        {
            var paint = _customAppearance?.Get(color.Key, notices) as DrawingBrush ?? color.Default(Preset);
            if (paint is SolidBrush solid && _paints.GetValueOrDefault(color.Key) is SolidBrush current &&
                solid.Color == current.Color) { continue; }
            _paints[color.Key] = paint;
            _palette[color.Key] = AvaloniaRealization.Brush(paint)!;
        }
        _palette["Divider"] = _customAppearance?.Get("Divider", notices) is DrawingBrush divider
            ? AvaloniaRealization.Brush(divider)! : _palette["Outline"];
        _studioFont = _customAppearance?.Get("Heading", notices) is ShellFont heading
            ? new FontFamily(heading.Family) : FontFamily.Default;
    }

    // Only shell roots receive these resources. The document's ThemeVariantScope is a sibling.
    private void StyleShell(Control root)
    {
        var resources = root.Resources;
        void Set(string key, object value)
        {
            if (!resources.TryGetValue(key, out var existing) || !Equals(existing, value)) { resources[key] = value; }
        }
        TextElement.SetFontFamily(root, _studioFont);
        TextElement.SetForeground(root, _palette["Text"]);
        foreach (string key in new[] { "Text", "MutedText", "Outline", "Field", "FunctionBackground", "Panel", "Accent" })
        {
            Set("Studio" + key, _palette[key]);
        }
        Set("StudioHover", new SolidColorBrush(Color.Parse(Preset switch
        {
            "Light" => "#D9E8FC", ShellTheme.MutedDark => "#404954", _ => "#394D68"
        })));
        if (_palette["Accent"] is ISolidColorBrush accent) { Set("SystemAccentColor", accent.Color); }
        Set("SystemControlBackgroundAltHighBrush", _palette["Window"]);
        Set("SystemControlBackgroundBaseLowBrush", _palette["Panel"]);
        Set("SystemControlForegroundBaseHighBrush", _palette["Text"]);
        Set("SystemControlForegroundBaseMediumBrush", _palette["MutedText"]);
        Set("SystemControlForegroundBaseLowBrush", _palette["Divider"]);
    }

    private void StyleDialog(Window dialog, LayoutTransformControl layout)
    {
        dialog.RequestedThemeVariant = RequestedThemeVariant;
        dialog.Background = _palette["DialogBackground"];
        dialog.Foreground = _palette["Text"];
        StyleShell(layout);
    }

    private WorkspaceGrid WithAxisColors(WorkspaceGrid grid) => grid with
    {
        AxisLabels = _paints["AxisLabels"], TickMarks = _paints["TickMarks"]
    };

    private void StylePlot(PdControl editor)
    {
        editor.Background = _palette[editor is GraphEditor ? "GraphBackground" : "TimelineBackground"];
        editor.Foreground = _palette["AxisLabels"];
        editor.IndicatorBrush = Preset == ShellTheme.MutedDark ? _palette["Accent"] :
            new SolidColorBrush(Color.Parse(GridDark ? "#FFBB59" : "#A54200"));
        if (editor is GraphEditor graph && graph.Navigation.Workspace is { } graphGrid)
        {
            graph.Navigation = graph.Navigation with { Workspace = WithAxisColors(graphGrid) };
        }
        if (editor is TimelineEditor timeline && timeline.Navigation.Workspace is { } timeGrid)
        {
            timeline.Navigation = timeline.Navigation with { Workspace = WithAxisColors(timeGrid) };
        }
        editor.InvalidateVisual();
    }
}
