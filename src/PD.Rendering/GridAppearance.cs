using PD.Geometry;

namespace PD.Rendering;

[Flags]
public enum GridPattern
{
    None = 0, Lines = 1, Dots = 2, Crosses = 4,
    LinesAndDots = Lines | Dots, LinesAndCrosses = Lines | Crosses,
    DotsAndCrosses = Dots | Crosses, All = Lines | Dots | Crosses
}

/// <summary>A visual grid in local coordinates. Spacing is the distance between base divisions.</summary>
public sealed record GridAppearance(
    GridPattern Pattern = GridPattern.Lines,
    double HorizontalSpacing = 16, double VerticalSpacing = 16,
    Point2D Origin = default, Vector2D Offset = default,
    int HorizontalMajorInterval = 4, int VerticalMajorInterval = 4,
    int HorizontalSubdivisions = 1, int VerticalSubdivisions = 1,
    bool ShowHorizontal = true, bool ShowVertical = true, bool ShowMinor = true,
    ColorRgba32? MajorColor = null, ColorRgba32? MinorColor = null,
    double Opacity = 1, double LineThickness = .6, double DotDiameter = 1.5,
    Size2D CrossSize = default, double MajorEmphasis = 1.5,
    double MinimumSpacingPixels = 5, bool ClipToViewport = true)
{
    public static GridAppearance Artboard { get; } = new(GridPattern.Dots, HorizontalSpacing: 12, VerticalSpacing: 12,
        MajorColor: new(139, 153, 171, 155), MinorColor: new(139, 153, 171, 112), DotDiameter: 1.15);

    public bool IsValid => Enum.IsDefined(Pattern) && Positive(HorizontalSpacing) && Positive(VerticalSpacing) &&
        HorizontalMajorInterval is >= 1 and <= 256 && VerticalMajorInterval is >= 1 and <= 256 &&
        HorizontalSubdivisions is >= 1 and <= 64 && VerticalSubdivisions is >= 1 and <= 64 &&
        double.IsFinite(Opacity) && Opacity is >= 0 and <= 1 && Positive(LineThickness) && Positive(DotDiameter) &&
        Positive(MajorEmphasis) && Positive(MinimumSpacingPixels) &&
        double.IsFinite(HorizontalSpacing * HorizontalMajorInterval) && double.IsFinite(VerticalSpacing * VerticalMajorInterval) &&
        double.IsFinite(LineThickness * MajorEmphasis) && double.IsFinite(DotDiameter * MajorEmphasis) &&
        double.IsFinite(CrossSize.Width * MajorEmphasis) && double.IsFinite(CrossSize.Height * MajorEmphasis) &&
        double.IsFinite(Origin.X + Offset.X) && double.IsFinite(Origin.Y + Offset.Y);

    private static bool Positive(double value) => value > 0 && double.IsFinite(value);
}
