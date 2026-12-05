using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Geometry;
using PD.Rendering;
using PD.Themes;

namespace PD.Serialization.CSharp;

public sealed partial class CSharpFormGenerator
{
    private sealed partial class FormEmitter
    {
        private readonly DesignResources _library = new(document, registry);
        private readonly SourceWriter _advancedResources = new();
        private readonly Dictionary<Guid, string> _libraryNames = [];
        private readonly Dictionary<Guid, string> _iconNames = [];
        private readonly Dictionary<object, Guid> _identities = new(ReferenceEqualityComparer.Instance);
        private readonly SortedDictionary<string, string> _svgNotices = new(StringComparer.Ordinal);
        private Guid? _emittingResource;

        private void PrepareLibrary(ValueCodec codec)
        {
            if (document.ResourceLibrary.IsEmpty) { return; }
            _library.Validate();
            foreach (var entry in _library.Values.OrderBy(pair => pair.Key))
            {
                if (!entry.Value.GetType().IsValueType) { _identities.TryAdd(entry.Value, entry.Key); }
            }
            codec.SharedExpression = value => _identities.TryGetValue(value, out Guid id) && id != _emittingResource
                ? LibraryExpression(id, codec) : null;
        }

        private string LibraryExpression(Guid id, ValueCodec codec)
        {
            if (_libraryNames.TryGetValue(id, out var local)) { return local; }
            var resource = document.ResourceLibrary[id];
            string path = "$.library." + id.ToString("D");
            if (!resource.OriginalSvg.IsDefaultOrEmpty)
            {
                string hash = BinaryAssets.Hash(resource.OriginalSvg.AsSpan());
                if (!document.AssetLicenses.TryGetValue(hash, out var license) || !license.AllowRedistribution ||
                    string.IsNullOrWhiteSpace(license.Notice))
                {
                    throw FormatRules.Fail("PD1102", path, $"Record redistribution permission and a notice for '{resource.Name}'.");
                }
                _svgNotices.TryAdd(hash, license.Notice);
            }

            local = "__library_" + id.ToString("N");
            Guid? previous = _emittingResource;
            _emittingResource = id;
            try
            {
                var value = _library.Get(id);
                string expression = value switch
                {
                    CompiledGraph graph => resource.Value.LiteralValue is DesignGraph { SharedRegions: { } sharedGraph }
                        ? SharedRegions(sharedGraph, graph.Shared!, codec, path) : Graph(graph, (DesignGraph)resource.Value.LiteralValue!, codec, path),
                    CompiledTimeline timeline => resource.Value.LiteralValue is DesignTimeline { SharedRegions: { } sharedTimeline }
                        ? SharedRegions(sharedTimeline, timeline.Shared!, codec, path) : Timeline(timeline, codec, path),
                    CompiledStyle style => Style(style, (DesignStyle)resource.Value.LiteralValue!, codec, path),
                    ControlTheme => Theme((DesignTheme)resource.Value.LiteralValue!, codec, path),
                    ControlTemplate template => $"global::PD.Controls.ControlTemplate.FromDefinition({Source(_library.Appearances[template])})",
                    _ => Source(value)
                };
                if (hosted && sharedResources.Contains(id))
                {
                    expression = $"__GetShared(new global::System.Guid(\"{id:D}\"), () => {expression})";
                }
                _advancedResources.Line($"var {local} = {expression};");
                _libraryNames.Add(id, local);
                return local;
            }
            finally { _emittingResource = previous; }

            string Source(object value) => codec.Source(value.GetType(), value, path, Asset);
        }

        private string IconExpression(Guid id, string source)
        {
            if (_iconNames.TryGetValue(id, out string? local)) { return local; }
            local = "__icon_" + id.ToString("N");
            _advancedResources.Line($"var {local} = new global::PD.Controls.VectorControlIcon({source});");
            _iconNames.Add(id, local);
            return local;
        }

        private string Theme(DesignTheme theme, ValueCodec codec, string path)
        {
            string palette = "global::PD.Themes.ResourceDictionary.Empty";
            foreach (Guid id in theme.PaletteIds)
            {
                var resource = document.ResourceLibrary[id];
                object value = _library.Get(id);
                var type = value is DrawingBrush ? typeof(DrawingBrush) : value.GetType();
                palette += $".With(new global::PD.Themes.ResourceKey<{ValueCodec.TypeName(type)}>({ValueCodec.Quote(resource.Name)}), " +
                    LibraryExpression(id, codec) + ")";
            }
            if (theme.StyleIds.IsDefault) { throw Mapping(document.Window.Id, path); }
            string styles = string.Join(", ", theme.StyleIds.Select(id => LibraryExpression(id, codec)));
            string authored = $"new global::PD.Themes.ControlTheme({palette}, new global::PD.Themes.StyleSheet({styles}))";
            return theme.ReferenceDark is bool dark
                ? $"global::PD.Controls.ReferenceControlThemes.{(dark ? "Dark" : "Light")}.WithOverlay({authored})" : authored;
        }

        private string Style(CompiledStyle style, DesignStyle authored, ValueCodec codec, string path)
        {
            var selector = style.Selector;
            string name = selector.StyleClass is { } text ? ValueCodec.Quote(text) : "null";
            string target = ValueCodec.TypeName(selector.TargetType);
            var setters = style.Values.Select((entry, index) =>
            {
                string value = Assignment(codec, entry.Property.ValueType, authored.Setters[index].Value, path);
                return $"global::PD.Themes.StyleSetter.Value({ValueCodec.TypeName(entry.Property.OwnerType)}.{entry.Property.Name}Property, {value})";
            }).ToArray();
            string args = string.Join(", ", setters);
            return $"new global::PD.Themes.Style(new global::PD.Themes.StyleSelector(typeof({target}), {name}, " +
                $"(global::PD.Themes.StyleStates){(int)selector.RequiredStates}, (global::PD.Themes.StyleStates){(int)selector.ExcludedStates})" +
                (args.Length == 0 ? ")" : $", {args})");
        }

        private string Graph(CompiledGraph compiled, DesignGraph graph, ValueCodec codec, string path)
        {
            var series = compiled.Series.Select((value, index) =>
            {
                string name = ValueCodec.Quote(value.Id);
                string paint = PlotStroke(value.Appearance, codec, path);
                return value switch
                {
                    ParametricGraphSeries parametric => $"new global::PD.Controls.ParametricGraphSeries({name}, " +
                        $"{codec.Source(typeof(Curve2D), parametric.Curve, path, Asset)}, {paint})",
                    ScalarGraphSeries => $"new global::PD.Controls.ScalarGraphSeries({name}, " +
                        $"{Scalar(((DesignGraphSeries.Scalar)graph.Series[index]).Function, codec, path)}, {paint})",
                    _ => throw Mapping(document.Window.Id, path)
                };
            });
            return ArrayExpression(typeof(GraphSeries), series);
        }

        private string Timeline(CompiledTimeline timeline, ValueCodec codec, string path)
        {
            var channels = timeline.Channels.Select(channel =>
                $"new global::PD.Controls.TimelineChannel({ValueCodec.Quote(channel.Id)}, {ValueCodec.Quote(channel.Name)}, " +
                $"{codec.Source(typeof(ImmutableArray<TimelineKey>), channel.Keys, path, Asset)}, " +
                $"{codec.Source(typeof(ImmutableArray<TimelineRegion>), channel.Regions, path, Asset)}, " +
                $"{PlotStroke(channel.Appearance, codec, path)})");
            return ArrayExpression(typeof(TimelineChannel), channels);
        }

        private static string ArrayExpression(Type itemType, IEnumerable<string> entries) =>
            $"global::System.Collections.Immutable.ImmutableArray.Create<{ValueCodec.TypeName(itemType)}>(" +
            string.Join(", ", entries) + ")";

        private string SharedRegions(DesignSharedRegions value, CompiledSharedRegions runtime, ValueCodec codec, string path)
        {
            string boundaries = codec.Source(typeof(ImmutableArray<SharedRegionBoundary>), value.Boundaries, path, Asset);
            var channels = value.Channels.Select(channel =>
                $"new global::PD.Geometry.SharedRegionChannel({ValueCodec.Quote(channel.Id)}, {ValueCodec.Quote(channel.Name)}, " +
                $"[{string.Join(", ", channel.Functions.Select(function => Scalar(function, codec, path)))}], " +
                $"{codec.Source(typeof(ImmutableArray<SharedRegionJoin>), channel.Joins, path, Asset)})");
            string styles = ArrayExpression(typeof(PlotAppearance), runtime.Appearances.Select(paint => PlotStroke(paint, codec, path)));
            return $"(new global::PD.Geometry.SharedRegionModel({boundaries}, [{string.Join(", ", channels)}]), {styles})";
        }

        // Graph-coordinate strokes keep the earlier expression, so existing generated files are unchanged.
        private string PlotStroke(PlotAppearance paint, ValueCodec codec, string path) =>
            $"new global::PD.Controls.PlotAppearance({codec.Source(typeof(DrawingBrush), paint.Brush, path, Asset)}, " +
            $"{codec.Source(typeof(StrokeStyle), paint.Stroke, path, Asset)})" +
            (paint.WidthMode == PlotStrokeWidthMode.GraphCoordinates ? "" :
                $" {{ WidthMode = global::PD.Controls.PlotStrokeWidthMode.{paint.WidthMode} }}");

        private string Scalar(DesignScalarFunction function, ValueCodec codec, string path)
        {
            return function switch
        {
            DesignScalarFunction.Easing easing => Source(typeof(EasingFunction), easing.Value),
            DesignScalarFunction.Envelope envelope => Source(typeof(RiseHoldFallEnvelope), envelope.Value),
            DesignScalarFunction.Spline spline => $"new global::PD.Geometry.ScalarSpline({Source(typeof(SplineDefinition), spline.Definition)}, " +
                $"{Source(typeof(ImmutableArray<double>), spline.Coefficients)})",
            DesignScalarFunction.Segment segment => $"new global::PD.Geometry.FunctionSegment({Source(typeof(ParameterInterval), segment.Domain)}, " +
                $"{Scalar(segment.Function, codec, path)}, {ValueCodec.Double(segment.Scale)}, {ValueCodec.Double(segment.Offset)})",
            DesignScalarFunction.Piecewise pieces => "new global::PD.Geometry.PiecewiseScalarFunction([" +
                string.Join(", ", pieces.Segments.Select(piece => Scalar(piece, codec, path))) +
                $"], {Source(typeof(ScalarBoundary), pieces.Boundary)}, {(pieces.AllowDiscontinuities ? "true" : "false")})",
            DesignScalarFunction.Restriction restriction => $"new global::PD.Geometry.ScalarRegion({Scalar(restriction.Function, codec, path)}, " +
                $"{Source(typeof(ParameterInterval), restriction.Domain)})",
            DesignScalarFunction.Remap map => $"new global::PD.Geometry.ScalarDomainMap({Scalar(map.Function, codec, path)}, " +
                $"{Source(typeof(ParameterInterval), map.SourceDomain)}, {Source(typeof(ParameterInterval), map.Domain)})",
            DesignScalarFunction.Keyframes keys when keys.Interpolation == TimelineInterpolation.CubicHermite =>
                $"global::PD.Geometry.PiecewiseScalarFunction.CubicHermite({Source(typeof(ImmutableArray<GraphKeyframe>), keys.Keys)}, " +
                $"{Source(typeof(ScalarBoundary), keys.Boundary)})",
            DesignScalarFunction.Keyframes keys =>
                $"global::PD.Geometry.PiecewiseScalarFunction.FromKeyframes({Source(typeof(ImmutableArray<GraphKeyframe>), keys.Keys)}, " +
                $"{Source(typeof(EasingFunction), keys.Easing)}, {Source(typeof(ScalarBoundary), keys.Boundary)})",
            _ => throw Mapping(document.Window.Id, path)
            };

            string Source(Type type, object? value) => codec.Source(type, value, path, Asset);
        }

        private string Source(Type type, object? value, ValueCodec codec, string path) => codec.Source(type, value, path, Asset);

        private void EmitPlot(SourceWriter output, string target, Guid id, ValueCodec codec)
        {
            string path = "$.library." + id.ToString("D");
            string collection = LibraryExpression(id, codec);
            var (view, axes, member, shared) = _library.Get(id) switch
            {
                CompiledGraph graph => (graph.View, graph.Axes, "Series", graph.Shared is not null),
                CompiledTimeline timeline => (timeline.View, timeline.Axes, "Channels", timeline.Shared is not null),
                _ => throw Mapping(document.Window.Id, path)
            };
            output.Line($"{target}.Viewport = {Source(typeof(PlotViewport), view.Viewport, codec, path)};");
            output.Line($"{target}.AxisAppearance = {Source(typeof(PlotAxisAppearance), axes, codec, path)};");
            output.Line($"{target}.Position = {Source(typeof(double?), view.Position, codec, path)};");
            if (shared)
            {
                output.Line($"{target}.SharedRegions = {collection}.Item1;");
                output.Line($"{target}.SharedRegionStyles = {collection}.Item2;");
            }
            else { output.Line($"{target}.{member} = {collection};"); }
            if (view.SharedRegionDisplay is { } display)
            {
                output.Line($"{target}.HorizontalUnit = {ValueCodec.Quote(display.HorizontalUnit)};");
                output.Line($"{target}.VerticalUnit = {ValueCodec.Quote(display.VerticalUnit)};");
                output.Line($"{target}.ShowGrid = {(display.ShowGrid ? "true" : "false")};");
                output.Line($"{target}.ShowAxisLabels = {(display.ShowLabels ? "true" : "false")};");
            }
        }
    }
}
