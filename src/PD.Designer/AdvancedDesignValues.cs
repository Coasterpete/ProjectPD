using System.Collections.Immutable;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Designer;

public enum DesignResourceKind
{
    Color, Brush, Font, Typography, RasterImage, VectorArtwork, Icon,
    Appearance, Style, Theme, Graph, Timeline, GridAppearance, Function
}

public sealed record DesignResource(
    Guid Id, string Name, DesignResourceKind Kind, DesignValue Value,
    ImmutableArray<byte> OriginalSvg = default);

public sealed record DesignResourceIdReference(Guid Id) : DesignValue;
public enum DesignResourceOwnerKind { Window, Element, ChildSlot, Resource }
public sealed record DesignResourceUse(DesignResourceOwnerKind OwnerKind, Guid OwnerId, string Path);

public sealed record DesignVectorArtwork(Rect2D Viewport, DesignVectorGroup Root);
public abstract record DesignVectorNode(Guid Id, Affine2D Transform, double Opacity, VectorClip? Clip)
{
    public bool IsVisible { get; init; } = true;
    public bool IsLocked { get; init; }
    public Point2D TransformOrigin { get; init; }
}
public sealed record DesignVectorGroup(
    Guid Id, Affine2D Transform, double Opacity, VectorClip? Clip,
    ImmutableArray<DesignVectorNode> Children) : DesignVectorNode(Id, Transform, Opacity, Clip);
public sealed record DesignVectorShape(
    Guid Id, Affine2D Transform, double Opacity, VectorClip? Clip,
    VectorGeometry Geometry, DesignVectorPaint? Fill, DesignVectorPaint? Stroke,
    StrokeStyle? StrokeStyle) : DesignVectorNode(Id, Transform, Opacity, Clip);
public sealed record DesignVectorPaint(
    DesignValue Brush, Affine2D BrushToLocal, double Opacity,
    VectorGradientInterpolation Interpolation);

public sealed record DesignSolidBrush(DesignValue Color);
public sealed record DesignGradientStop(double Offset, DesignValue Color);
public sealed record DesignLinearBrush(Point2D Start, Point2D End, ImmutableArray<DesignGradientStop> Stops);
public sealed record DesignRadialBrush(Point2D Center, double Radius, ImmutableArray<DesignGradientStop> Stops);
public sealed record DesignFont(DesignValue Face, double Size)
{
    public ImmutableArray<FontVariation> Variations { get; init; } = [];
}
public sealed record DesignTypography(
    DesignValue Font, ImmutableArray<string> FallbackFamilies, TextDirection Direction,
    TextAlignment Alignment, string? Language, double LineSpacingMultiplier,
    bool Kerning, bool StandardLigatures)
{
    public double Tracking { get; init; }
}

public sealed record DesignAppearanceLayer(
    AppearanceSlot Slot, DesignValue Artwork, AppearanceTarget Target,
    AppearanceScale Scale, LayoutAlignment HorizontalAnchor,
    LayoutAlignment VerticalAnchor, bool ClipToTarget = true);
public sealed record DesignAppearanceVariant(
    StyleStates Required, StyleStates Excluded, ImmutableArray<DesignAppearanceLayer> Layers);
public sealed record DesignAppearance(
    Thickness ContentInsets, ImmutableArray<DesignAppearanceVariant> Variants,
    bool ReplaceDefaultBackground = true, bool ReplaceDefaultFocus = false);
public sealed record DesignStyleSetter(string PropertyId, DesignValue Value);
public sealed record DesignStyle(
    string TargetTypeId, string? StyleClass, StyleStates Required, StyleStates Excluded,
    ImmutableArray<DesignStyleSetter> Setters);
public sealed record DesignTheme(ImmutableArray<Guid> PaletteIds, ImmutableArray<Guid> StyleIds)
{
    public bool? ReferenceDark { get; init; }
}

public sealed record DesignPlotView(
    PlotViewport Viewport, DesignValue? GridBrush, DesignValue? LabelBrush,
    StrokeStyle? GridStroke, double? Position)
{
    public DesignPlotDisplay? SharedRegionDisplay { get; init; }
}
public sealed record DesignPlotDisplay(string HorizontalUnit, string VerticalUnit, bool ShowGrid, bool ShowLabels);
public sealed record DesignPlotStroke(DesignValue Brush, StrokeStyle Stroke)
{
    /// <summary>The unit of <see cref="Stroke"/>. Fixed strokes are stored in projectpd.form version 6.</summary>
    public PlotStrokeWidthMode WidthMode { get; init; }
}
public abstract record DesignGraphSeries(string Id, DesignPlotStroke Appearance)
{
    public sealed record Parametric(string Id, DesignPlotStroke Appearance, Curve2D Curve)
        : DesignGraphSeries(Id, Appearance);
    public sealed record Scalar(string Id, DesignPlotStroke Appearance, DesignScalarFunction Function)
        : DesignGraphSeries(Id, Appearance);
}
public abstract record DesignScalarFunction
{
    public sealed record Mathematical(FunctionDefinition Value) : DesignScalarFunction;
    public sealed record Resource(Guid Id) : DesignScalarFunction;
    public sealed record Easing(EasingFunction Value) : DesignScalarFunction;
    public sealed record Envelope(RiseHoldFallEnvelope Value) : DesignScalarFunction;
    public sealed record Spline(SplineDefinition Definition, ImmutableArray<double> Coefficients)
        : DesignScalarFunction;
    public sealed record Segment(
        ParameterInterval Domain, DesignScalarFunction Function, double Scale = 1, double Offset = 0)
        : DesignScalarFunction;
    public sealed record Piecewise(
        ImmutableArray<DesignScalarFunction> Segments, ScalarBoundary Boundary = ScalarBoundary.Reject,
        bool AllowDiscontinuities = false) : DesignScalarFunction;
    public sealed record Restriction(DesignScalarFunction Function, ParameterInterval Domain) : DesignScalarFunction;
    public sealed record Remap(DesignScalarFunction Function, ParameterInterval SourceDomain, ParameterInterval Domain) : DesignScalarFunction;
    public sealed record Keyframes(
        ImmutableArray<GraphKeyframe> Keys, TimelineInterpolation Interpolation,
        EasingFunction? Easing = null, ScalarBoundary Boundary = ScalarBoundary.Reject)
        : DesignScalarFunction
    {
        public new EasingFunction? Easing { get; init; } = Easing;
    }
}
public sealed record DesignSharedRegionChannel(string Id, string Name, DesignPlotStroke Appearance,
    ImmutableArray<DesignScalarFunction> Functions, ImmutableArray<SharedRegionJoin> Joins);
public sealed record DesignSharedRegions(ImmutableArray<SharedRegionBoundary> Boundaries,
    ImmutableArray<DesignSharedRegionChannel> Channels);
public sealed record DesignGraph(DesignPlotView View, ImmutableArray<DesignGraphSeries> Series)
{
    public DesignSharedRegions? SharedRegions { get; init; }
}
public sealed record DesignTimelineChannel(
    string Id, string Name, ImmutableArray<TimelineKey> Keys,
    ImmutableArray<TimelineRegion> Regions, DesignPlotStroke Appearance)
{
    public ImmutableArray<DesignTimelineFunction>? Functions { get; init; }
}
public sealed record DesignTimelineFunction(string ItemId, bool IsRegion, DesignScalarFunction Function);
public sealed record DesignTimeline(DesignPlotView View, ImmutableArray<DesignTimelineChannel> Channels)
{
    public DesignSharedRegions? SharedRegions { get; init; }
}
