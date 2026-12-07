using PD.Controls;
using System.Collections.Immutable;
using PD.Designer;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using QuantumDynamix.Mathematics;

namespace PD.Serialization;

internal sealed partial class ValueCodec
{
    private static Dictionary<Type, Shape> CreateShapes(bool phaseC, bool phaseD = false, bool phaseE = false, bool phaseF = false)
    {
        var shapes = new Dictionary<Type, Shape>();
        Add<Point2D>("point", "X Y");
        Add<Vector2D>("vector", "X Y");
        Add<Size2D>("size", "Width Height");
        Add<Rect2D>("rect", "X Y Width Height");
        Add<WindowSize>("window-size", "Width Height");
        Add<Affine2D>("affine", "M11 M12 M21 M22 OffsetX OffsetY");
        Add<Thickness>("thickness", "Left Top Right Bottom");
        Add<ColorRgba32>("rgba", "Red Green Blue Alpha");
        Add<GridAppearance>("v5-grid-appearance", "Pattern HorizontalSpacing VerticalSpacing Origin Offset HorizontalMajorInterval VerticalMajorInterval HorizontalSubdivisions VerticalSubdivisions ShowHorizontal ShowVertical ShowMinor MajorColor MinorColor Opacity LineThickness DotDiameter CrossSize MajorEmphasis MinimumSpacingPixels ClipToViewport");
        Add<NumericPresentation>("v5-numeric-presentation", "Notation Precision Unit");
        Add<PlotPresentationOptions>("v5-plot-presentation", "HorizontalNumbers VerticalNumbers HorizontalTitle VerticalTitle ShowMinorGrid ShowLegend ShowRegionHeaders ShadeRegions ShowCoordinates MajorGridColor MinorGridColor RegionColor");
        Add<SolidBrush>("solid", "Color");
        Add<GradientStop>("gradient-stop", "Offset Color");
        Add<LinearGradientBrush>("linear-gradient", "Start End Stops",
            a => new LinearGradientBrush((Point2D)a[0]!, (Point2D)a[1]!, (GradientStop[])a[2]!));
        Add<RadialGradientBrush>("radial-gradient", "Center Radius Stops",
            a => new RadialGradientBrush((Point2D)a[0]!, (double)a[1]!, (GradientStop[])a[2]!));
        Add<GridTrack>("grid-track", "Unit Value Min Max");
        Add<SplitDefinition>("split-definition", "Orientation FirstTrack SecondTrack CollapsedPane");
        Add<SelectionItem>("item", "Text AccessibleName");

        Add<FontStyle>("font-style", "Weight Slant Stretch");
        Add<FontDescription>("font-description", "Family Size Style Face", ReadFont,
            (a, values) => values[3] is null
                ? $"new {TypeName(typeof(FontDescription))}({a[0]}, {a[1]}, {a[2]})"
                : $"new {TypeName(typeof(FontDescription))}({a[3]}, {a[1]})");
        Add<TextFormat>("text-format", "Font FallbackFamilies Direction Alignment Language LineSpacingMultiplier Kerning StandardLigatures",
            a => new TextFormat((FontDescription)a[0]!, (string[])a[1]!, (TextDirection)a[2]!, (TextAlignment)a[3]!,
                (string?)a[4], (double)a[5]!, (bool)a[6]!, (bool)a[7]!));

        Add<LineSegment2D>("line", "Start End");
        Add<RoundedRect2D>("rounded-rect", "Bounds CornerRadii");
        Add<Ellipse2D>("ellipse", "Bounds");
        Add<LinePathSegment2D>("line-segment", "End");
        Add<QuadraticBezierSegment2D>("quadratic-bezier", "Control End");
        Add<CubicBezierSegment2D>("cubic-bezier", "Control1 Control2 End");
        Add<RationalQuadraticBezierSegment2D>("rational-quadratic", "Control End Weight");
        Add<EllipticalArcSegment2D>("ellipse-arc-segment", "End RadiusX RadiusY RotationTurns LargeArc SweepPositive");
        Add<CurvePathSegment2D>("curve-segment", "Curve");
        Add<PathContour2D>("path-contour", "Start Segments IsClosed",
            a => new PathContour2D((Point2D)a[0]!, (PathSegment2D[])a[1]!, (bool)a[2]!));
        Add<Path2D>("path", "Contours FillRule", a => new Path2D((PathContour2D[])a[0]!, (FillRule)a[1]!));
        Add<SegmentCurve2D>("segment-curve", "AuthoredStart Segment");
        Add<CircularArc2D>("circular-arc", "Center Radius StartTurns SweepTurns");
        Add<EllipticalArc2D>("elliptical-arc", "Center RadiusX RadiusY RotationTurns StartTurns SweepTurns");
        Add<PolylineCurve2D>("polyline", "Points IsClosed",
            a => new PolylineCurve2D((Point2D[])a[0]!, (bool)a[1]!));
        Add<CatmullRomCurve2D>("catmull-rom", "Points Parameterization Boundary",
            a => new CatmullRomCurve2D((Point2D[])a[0]!, (CatmullRomParameterization)a[1]!, (CatmullRomBoundary)a[2]!));
        Add<SplineDefinition>("spline-definition", "Degree Knots Weights IsPeriodic", ReadSpline,
            (a, values) => (bool)values[3]!
                ? $"{TypeName(typeof(SplineDefinition))}.UniformPeriodic({((IReadOnlyList<double>)values[1]!).Count - 2 * (int)values[0]! - 1}, {a[0]}, {a[2]})"
                : $"new {TypeName(typeof(SplineDefinition))}({a[0]}, {a[1]}, {a[2]})");
        Add<SplineCurve2D>("spline", "Definition ControlPoints IsClosed",
            a => new SplineCurve2D((SplineDefinition)a[0]!, (Point2D[])a[1]!, (bool)a[2]!));
        Add<ParameterInterval>("interval", "Minimum Maximum");
        Add<CurveSlice2D>("curve-slice", "Source Domain",
            a => ((Curve2D)a[0]!).Slice((ParameterInterval)a[1]!),
            (a, _) => $"{a[0]}.Slice({a[1]})");

        Add<VectorGeometry.Rectangle>("vector-rectangle", "Bounds");
        Add<VectorGeometry.RoundedRectangle>("vector-rounded-rectangle", "Shape");
        Add<VectorGeometry.Ellipse>("vector-ellipse", "Shape");
        Add<VectorGeometry.Line>("vector-line", "Shape");
        Add<VectorGeometry.Path>("vector-path", "Shape");
        Add<VectorPaint>("vector-paint", "Brush BrushToLocal Opacity Interpolation",
            a => new VectorPaint((DrawingBrush)a[0]!, (Affine2D)a[1]!, (double)a[2]!, (VectorGradientInterpolation)a[3]!));
        Add<VectorClip>("vector-clip", "Path ClipToLocal", a => new VectorClip((Path2D)a[0]!, (Affine2D)a[1]!));
        Add<StrokeStyle>("stroke-style", "Width Cap Join MiterLimit");
        Add<VectorGroup>("vector-group", "Children Transform Opacity Clip",
            a => new VectorGroup((VectorNode[])a[0]!, (Affine2D)a[1]!, (double)a[2]!, (VectorClip?)a[3]));
        Add<VectorShape>("vector-shape", "Geometry Fill Stroke StrokeStyle Transform Opacity Clip",
            a => new VectorShape((VectorGeometry)a[0]!, (VectorPaint?)a[1], (VectorPaint?)a[2], (StrokeStyle?)a[3],
                (Affine2D)a[4]!, (double)a[5]!, (VectorClip?)a[6]));
        Add<VectorAsset>("vector-asset", "Viewport Root");
        Add<DesignVectorArtwork>("design-vector", "Viewport Root");
        Add<DesignVectorGroup>("design-group", "Id Transform Opacity Clip Children");
        Add<DesignVectorShape>("design-shape", "Id Transform Opacity Clip Geometry Fill Stroke StrokeStyle");
        Add<DesignVectorPaint>("design-paint", "Brush BrushToLocal Opacity Interpolation");
        Add<DesignSolidBrush>("design-solid", "Color");
        Add<DesignGradientStop>("design-stop", "Offset Color");
        Add<DesignLinearBrush>("design-linear", "Start End Stops");
        Add<DesignRadialBrush>("design-radial", "Center Radius Stops");
        Add<DesignFont>("design-font", "Face Size");
        Add<DesignTypography>("design-typography", "Font FallbackFamilies Direction Alignment Language LineSpacingMultiplier Kerning StandardLigatures");
        Add<DesignAppearanceLayer>("design-layer", "Slot Artwork Target Scale HorizontalAnchor VerticalAnchor ClipToTarget");
        Add<DesignAppearanceVariant>("design-variant", "Required Excluded Layers");
        Add<DesignAppearance>("design-appearance", "ContentInsets Variants ReplaceDefaultBackground ReplaceDefaultFocus");
        Add<DesignStyleSetter>("design-setter", "PropertyId Value");
        Add<DesignStyle>("design-style", "TargetTypeId StyleClass Required Excluded Setters");
        Add<DesignTheme>("design-theme", "PaletteIds StyleIds");
        Add<DesignPlotView>("design-plot-view", "Viewport GridBrush LabelBrush GridStroke Position");
        Add<DesignPlotStroke>("design-plot-stroke", "Brush Stroke");
        Add<DesignGraphSeries.Parametric>("design-parametric-series", "Id Appearance Curve");
        Add<DesignGraphSeries.Scalar>("design-scalar-series", "Id Appearance Function");
        Add<DesignScalarFunction.Easing>("design-scalar-easing", "Value");
        Add<DesignScalarFunction.Envelope>("design-scalar-envelope", "Value");
        Add<DesignScalarFunction.Spline>("design-scalar-spline", "Definition Coefficients");
        Add<DesignScalarFunction.Segment>("design-scalar-segment", "Domain Function Scale Offset");
        Add<DesignScalarFunction.Piecewise>("design-scalar-piecewise", "Segments Boundary AllowDiscontinuities");
        Add<DesignScalarFunction.Keyframes>("design-scalar-keyframes", "Keys Interpolation Easing Boundary");
        Add<FunctionDefinition>("v7-function", "Kind Domain Direction Parameters Children Scale Offset Reverse AllowDiscontinuities Contacts Endpoints?");
        Add<FunctionEndpoints>("v7-function-endpoints", "Start End");
        Add<CompositionContact>("v7-composition-contact", "Coordinate OuterBreakpoint Left Right");
        Add<DesignScalarFunction.Mathematical>("v7-scalar-function", "Value");
        Add<DesignScalarFunction.Resource>("v7-scalar-resource", "Id");
        Add<DesignTimelineFunction>("v7-timeline-function", "ItemId IsRegion Function");
        Add<DesignGraph>("design-graph", "View Series");
        Add<DesignTimelineChannel>("design-channel", "Id Name Keys Regions Appearance");
        Add<DesignTimeline>("design-timeline", "View Channels");
        Add<PlotViewport>("design-viewport", "Horizontal Vertical");
        Add<PlotAxisAppearance>("design-axis-paint", "GridBrush LabelBrush GridStroke");
        Add<GraphKeyframe>("design-keyframe", "Coordinate Value Slope");
        Add<TimelineKey>("design-timeline-key", "Id Keyframe OutgoingInterpolation Easing");
        Add<TimelineRegion>("design-timeline-region", "Id Name Domain");
        Add<EasingFunction>("design-easing", "Kind Direction HoldStart HoldEnd HoldValue");
        Add<RiseHoldFallEnvelope>("design-envelope", "RiseEnd FallStart");
        Add<AppearanceLayer>("design-runtime-layer", "Slot Artwork Target Scale HorizontalAnchor VerticalAnchor ClipToTarget");
        Add<AppearanceVariant>("design-runtime-variant", "Required Excluded Layers");
        Add<ControlAppearanceDefinition>("design-runtime-appearance", "ContentInsets Variants ReplaceDefaultBackground ReplaceDefaultFocus");
        Add<VectorControlIcon>("design-runtime-icon", "Source");
        Add<DesignFormFeatures>("phase-form", "Sources Converters Bindings Commands Shortcuts Transitions Inspections CaptionButtons Workspaces Trees SharedResourceIds StartupPlacement IconResourceId",
            a => new()
            {
                Sources = (ImmutableArray<DesignBindingSourceDescriptor>)a[0]!,
                Converters = (ImmutableArray<DesignConverterDescriptor>)a[1]!,
                Bindings = (ImmutableArray<DesignBinding>)a[2]!, Commands = (ImmutableArray<DesignCommand>)a[3]!,
                Shortcuts = (ImmutableArray<DesignShortcut>)a[4]!, Transitions = (ImmutableArray<DesignTransition>)a[5]!,
                Inspections = (ImmutableArray<DesignInspectionConnection>)a[6]!,
                CaptionButtons = (ImmutableArray<DesignCaptionButton>)a[7]!, Workspaces = (ImmutableArray<DesignWorkspace>)a[8]!,
                Trees = (ImmutableArray<DesignTree>)a[9]!, SharedResourceIds = (ImmutableArray<Guid>)a[10]!,
                StartupPlacement = (WindowStartupPlacement)a[11]!, IconResourceId = (Guid?)a[12]
            });
        Add<DesignBindingSourceDescriptor>("phase-source", "Id ValueTag CanWrite");
        Add<DesignConverterDescriptor>("phase-converter", "Id SourceValueTag TargetValueTag CanConvertBack");
        Add<DesignBinding>("phase-binding", "TargetId PropertyId SourceId Mode UpdateTrigger ConverterId FallbackValue NullValue SampleValue");
        Add<DesignCommand>("phase-command", "TargetId CommandId Parameter");
        Add<DesignShortcut>("phase-shortcut", "ScopeId CommandId Gesture Parameter AllowRepeat AllowInTextEditor");
        Add<ShortcutGesture>("phase-gesture", "Key Modifiers KeyKind");
        Add<DesignTransition>("phase-transition", "TargetId PropertyId Options");
        Add<TransitionOptions>("phase-transition-options", "Duration Triggers Easing",
            a => new((TimeSpan)a[0]!, (TransitionTriggers)a[1]!) { Easing = (EasingFunction?)a[2] },
            (a, _) => $"new global::PD.Controls.TransitionOptions({a[0]}, {a[1]}) {{ Easing = {a[2]} }}");
        Add<DesignInspectionRow>("phase-inspection-row", "Id Label SampleValue");
        Add<DesignInspectionConnection>("phase-inspection", "TargetId SourceId SampleRows");
        Add<DesignCaptionButton>("phase-caption-button", "TargetId Action");
        Add<DesignWorkspace>("phase-workspace", "TargetId Layout");
        Add<WorkspaceLayout>("phase-workspace-layout", "Root HiddenPaneIds");
        Add<DockGroup>("group", "Id Role PaneIds SelectedPaneId");
        Add<DockSplit>("split", "Id Definition First Second");
        Add<DesignTree>("phase-tree", "TargetId Roots");
        Add<DesignTreeItem>("phase-tree-item", "Id Text Children IconResourceId");
        if (phaseC)
        {
            Add<FontVariation>("v4-font-coordinate", "Tag Value");
            Add<FontDescription>("font-description", "Family Size Style Face Variations", a =>
            {
                var basis = ReadFont(a);
                var variations = (ImmutableArray<FontVariation>)a[4]!;
                return variations.IsEmpty ? basis : new(basis.Face ??
                    throw new ArgumentException("Variation coordinates require an embedded font face."), basis.Size, variations);
            }, (a, v) => v[3] is null ? $"new {TypeName(typeof(FontDescription))}({a[0]}, {a[1]}, {a[2]})" :
                $"new {TypeName(typeof(FontDescription))}({a[3]}, {a[1]}, {a[4]})");
            Add<TextFormat>("text-format", "Font FallbackFamilies Direction Alignment Language LineSpacingMultiplier Kerning StandardLigatures Tracking",
                a => new((FontDescription)a[0]!, (string[])a[1]!, (TextDirection)a[2]!, (TextAlignment)a[3]!,
                    (string?)a[4], (double)a[5]!, (bool)a[6]!, (bool)a[7]!, (double)a[8]!));
            Add<DesignFont>("design-font", "Face Size Variations", a => new((DesignValue)a[0]!, (double)a[1]!)
                { Variations = (ImmutableArray<FontVariation>)a[2]! });
            Add<DesignTypography>("design-typography", "Font FallbackFamilies Direction Alignment Language LineSpacingMultiplier Kerning StandardLigatures Tracking",
                a => new((DesignValue)a[0]!, (ImmutableArray<string>)a[1]!, (TextDirection)a[2]!, (TextAlignment)a[3]!,
                    (string?)a[4], (double)a[5]!, (bool)a[6]!, (bool)a[7]!) { Tracking = (double)a[8]! });
            Add<DesignVectorGroup>("design-group", "Id Transform Opacity Clip Children IsVisible IsLocked TransformOrigin",
                a => new((Guid)a[0]!, (Affine2D)a[1]!, (double)a[2]!, (VectorClip?)a[3], (ImmutableArray<DesignVectorNode>)a[4]!)
                    { IsVisible = (bool)a[5]!, IsLocked = (bool)a[6]!, TransformOrigin = (Point2D)a[7]! });
            Add<DesignVectorShape>("design-shape", "Id Transform Opacity Clip Geometry Fill Stroke StrokeStyle IsVisible IsLocked TransformOrigin",
                a => new((Guid)a[0]!, (Affine2D)a[1]!, (double)a[2]!, (VectorClip?)a[3], (VectorGeometry)a[4]!,
                    (DesignVectorPaint?)a[5], (DesignVectorPaint?)a[6], (StrokeStyle?)a[7])
                    { IsVisible = (bool)a[8]!, IsLocked = (bool)a[9]!, TransformOrigin = (Point2D)a[10]! });
            Add<SharedRegionBoundary>("v4-boundary", "Id Coordinate");
            Add<SharedRegionJoin>("v4-join", "BoundaryId LinkValue ValueTolerance SlopeTolerance");
            Add<DesignPlotDisplay>("v4-plot-display", "HorizontalUnit VerticalUnit ShowGrid ShowLabels");
            Add<DesignPlotView>("design-plot-view", "Viewport GridBrush LabelBrush GridStroke Position SharedRegionDisplay",
                a => new((PlotViewport)a[0]!, (DesignValue?)a[1], (DesignValue?)a[2], (StrokeStyle?)a[3], (double?)a[4])
                    { SharedRegionDisplay = (DesignPlotDisplay?)a[5] });
            Add<DesignSharedRegionChannel>("v4-channel", "Id Name Appearance Functions Joins");
            Add<DesignSharedRegions>("v4-shared-regions", "Boundaries Channels");
            Add<DesignScalarFunction.Restriction>("v4-scalar-restriction", "Function Domain");
            Add<DesignScalarFunction.Remap>("v4-scalar-remap", "Function SourceDomain Domain");
            Add<DesignGraph>("design-graph", "View Series SharedRegions", a =>
                new((DesignPlotView)a[0]!, (ImmutableArray<DesignGraphSeries>)a[1]!) { SharedRegions = (DesignSharedRegions?)a[2] });
            Add<DesignTimeline>("design-timeline", "View Channels SharedRegions", a =>
                new((DesignPlotView)a[0]!, (ImmutableArray<DesignTimelineChannel>)a[1]!) { SharedRegions = (DesignSharedRegions?)a[2] });
        }
        if (phaseD)
        {
            Add<DesignTheme>("design-theme", "PaletteIds StyleIds ReferenceDark", a =>
                new((ImmutableArray<Guid>)a[0]!, (ImmutableArray<Guid>)a[1]!) { ReferenceDark = (bool?)a[2] });
        }
        if (phaseE)
        {
            Add<DesignPlotStroke>("v6-plot-stroke", "Brush Stroke WidthMode", a =>
                new((DesignValue)a[0]!, (StrokeStyle)a[1]!) { WidthMode = (PlotStrokeWidthMode)a[2]! });
        }
        if (phaseF)
        {
            Add<DesignTransition>("phase-transition", "TargetId PropertyId Options Function?", a =>
                new((Guid)a[0]!, (string)a[1]!, (TransitionOptions)a[2]!) { Function = (DesignScalarFunction?)a[3] });
            Add<DesignTimelineChannel>("design-channel", "Id Name Keys Regions Appearance Functions?", a =>
                new((string)a[0]!, (string)a[1]!, (ImmutableArray<TimelineKey>)a[2]!,
                    (ImmutableArray<TimelineRegion>)a[3]!, (DesignPlotStroke)a[4]!) { Functions = (ImmutableArray<DesignTimelineFunction>?)a[5] });
        }
        return shapes;

        void Add<T>(string tag, string properties, Func<object?[], T>? read = null,
            Func<string[], object?[], string>? construct = null) where T : notnull
        {
            // All runtime types and bound properties come from the checked-in table above.
            var fields = properties.Split(' ').Select(member =>
            {
                string name = member.TrimEnd('?');
                return new Field(char.ToLowerInvariant(name[0]) + name[1..], typeof(T).GetProperty(name)!, member.EndsWith('?'));
            }).ToArray();
            if (read is null)
            {
                var constructor = typeof(T).GetConstructor(fields.Select(f => f.Property.PropertyType).ToArray())
                    ?? throw new InvalidOperationException($"Missing registered constructor for {typeof(T).Name}.");
                shapes[typeof(T)] = new(typeof(T), tag, fields, constructor.Invoke, construct);
            }
            else { shapes[typeof(T)] = new(typeof(T), tag, fields, a => read(a), construct); }
        }
    }

    private static FontDescription ReadFont(object?[] args)
    {
        var description = args[3] is FontFace face
            ? new FontDescription(face, (double)args[1]!)
            : new FontDescription((string)args[0]!, (double)args[1]!, (FontStyle)args[2]!);
        if (description.Family != (string?)args[0] || description.Style != (FontStyle?)args[2])
        {
            throw new ArgumentException("The embedded face does not match the declared family and style.");
        }
        return description;
    }

    private static SplineDefinition ReadSpline(object?[] args)
    {
        int degree = (int)args[0]!;
        double[] knots = (double[])args[1]!;
        double[] weights = (double[])args[2]!;
        if (!(bool)args[3]!) { return new(degree, knots, weights); }
        if (degree is < 1 or > 16) { throw new ArgumentException("Invalid periodic spline degree."); }
        var result = SplineDefinition.UniformPeriodic(knots.Length - 2 * degree - 1, degree, weights);
        if (!result.Knots.Select(BitConverter.DoubleToInt64Bits).SequenceEqual(knots.Select(BitConverter.DoubleToInt64Bits)))
        {
            throw new ArgumentException("Periodic spline knots must match the uniform periodic definition.");
        }
        return result;
    }
}
