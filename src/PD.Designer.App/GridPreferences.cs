using Avalonia.Media;
using PD.Controls;
using PD.Rendering;

namespace PD.Designer.App;

internal enum GridSpace { Artboard, Graph, Timeline, Vector }

internal sealed record GridPreferences
{
    public bool Visible { get; init; } = true;
    public bool Shared { get; init; }
    public GridPattern Pattern { get; init; } = GridPattern.Lines;
    public string ColorHex { get; init; } = "";
    public double Opacity { get; init; } = .55;
    public double Dot { get; init; } = 1.6;
    public double Stroke { get; init; } = .7;
    public double Minimum { get; init; } = 6;
    public double X { get; init; } = 8;
    public double Y { get; init; } = 8;
    public double OriginX { get; init; }
    public double OriginY { get; init; }
    public int MajorX { get; init; } = 5;
    public int MajorY { get; init; } = 5;
    public int MinorX { get; init; } = 1;
    public int MinorY { get; init; } = 1;
    public bool AutoX { get; init; }
    public bool AutoY { get; init; }
    public bool Snap { get; init; }
    public bool Landmarks { get; init; } = true;
    public double SnapX { get; init; } = 8;
    public double SnapY { get; init; } = 8;
    public double Radius { get; init; } = 6;
    public DragDirection Direction { get; init; }
    public double Frames { get; init; }
    public bool Zero { get; init; } = true;
    public bool Ticks { get; init; } = true;
    public bool Labels { get; init; } = true;
    public string TitleX { get; init; } = "X";
    public string TitleY { get; init; } = "Y";
    public string UnitX { get; init; } = "";
    public string UnitY { get; init; } = "";
    public int PrecisionX { get; init; } = 6;
    public int PrecisionY { get; init; } = 6;

    internal static SettingDefinition<GridPreferences> Setting(GridSpace space) =>
        new("grid." + space, space.ToString(), "Grid and snapping", "", space switch
        {
            GridSpace.Artboard => new() { Pattern = GridPattern.Dots, Snap = true },
            GridSpace.Vector => new() { Pattern = GridPattern.Crosses },
            _ => new() { X = .1, Y = .1, SnapX = .1, SnapY = .1, AutoX = true, AutoY = true,
                TitleX = space == GridSpace.Timeline ? "Time" : "X", TitleY = space == GridSpace.Timeline ? "Value" : "Y" }
        }, value => value is { Valid: true });

    internal bool Valid => ColorHex is not null && (ColorHex == "" || ColorHex.Length == 7 &&
        ColorHex[0] == '#' && Color.TryParse(ColorHex, out _)) &&
        Pattern is GridPattern.Dots or GridPattern.Lines or GridPattern.Crosses &&
        Enum.IsDefined(Direction) && Dot is > 0 and <= 64 && Stroke is > 0 and <= 32 &&
        Minimum is >= 1 and <= 500 && Radius is >= 0 and <= 256 && Frames is >= 0 and <= 1000000 &&
        SnapX > 0 && double.IsFinite(SnapX) && SnapY > 0 && double.IsFinite(SnapY) &&
        double.IsFinite(OriginX) && double.IsFinite(OriginY) && Appearance(false, this).IsValid &&
        Presentation.IsValid && UnitX is { Length: <= 64 } && UnitY is { Length: <= 64 };

    internal PlotPresentationOptions Presentation => new(new(Precision: PrecisionX), new(Precision: PrecisionY),
        TitleX, TitleY, ShowLegend: false, ShowRegionHeaders: false);

    internal GridAppearance Appearance(bool dark, GridPreferences preset)
    {
        var style = Shared ? preset : this;
        var color = Color.Parse(style.ColorHex.Length != 0 ? style.ColorHex : dark ? "#8799B3" : "#596F88");
        return new(style.Pattern, X, Y, new(OriginX, OriginY), default, MajorX, MajorY, MinorX, MinorY,
            MajorColor: new(color.R, color.G, color.B), MinorColor: new(color.R, color.G, color.B, 120),
            Opacity: style.Opacity, LineThickness: style.Stroke, DotDiameter: style.Dot, MinimumSpacingPixels: Minimum);
    }

    internal WorkspaceGrid Policy(Func<IEnumerable<PD.Geometry.Point2D>>? points = null) =>
        new(AutoX, AutoY, Ticks, Zero, Snap, SnapX, SnapY, Radius, Direction, Landmarks ? points : null, Frames);
}
