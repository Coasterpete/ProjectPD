using System.Collections.Immutable;
using PD.Controls;
using PD.Designer;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using AM = Avalonia.Media;

namespace PD.Serialization.CSharp;

public sealed partial class CSharpFormGenerator
{
    private sealed partial class FormEmitter
    {
        private readonly DesignResources _library = new(document, registry);
        private readonly Dictionary<Guid, string> _libraryNames = [];
        private readonly Dictionary<object, Guid> _identities = new(ReferenceEqualityComparer.Instance);
        private readonly SortedDictionary<string, string> _svgNotices = new(StringComparer.Ordinal);
        private Guid? _emittingResource;

        private void PrepareLibrary()
        {
            if (document.ResourceLibrary.IsEmpty) { return; }
            _library.Validate();
            foreach (var entry in document.ResourceLibrary.OrderBy(pair => pair.Key))
            {
                var value = _library.Get(entry.Key);
                if (!value.GetType().IsValueType) { _identities.TryAdd(value, entry.Key); }
                // Text in Avalonia controls finds embedded fonts by family name.
                if (value is FontFace face) { _embeddedFonts.TryAdd(face.Family, face); }
            }
            _codec.SharedExpression = value => _identities.TryGetValue(value, out Guid id) && id != _emittingResource
                ? LibraryExpression(id) : null;
        }

        /// <summary>
        /// A local holding a library resource as a ProjectPD value, for ProjectPD controls: graphs, timelines, shared
        /// regions, vector artwork and grid appearances. Avalonia members receive converted values instead.
        /// </summary>
        private string LibraryExpression(Guid id)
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

            Guid? previous = _emittingResource;
            _emittingResource = id;
            try
            {
                var value = _library.Get(id);
                if (value is CompiledTheme theme) { return Theme(id, theme, (DesignTheme)resource.Value.LiteralValue!); }
                string expression = value switch
                {
                    CompiledGraph graph => resource.Value.LiteralValue is DesignGraph { SharedRegions: { } sharedGraph }
                        ? SharedRegions(sharedGraph, graph.Shared!, path) : Graph(graph, (DesignGraph)resource.Value.LiteralValue!, path),
                    CompiledTimeline timeline => resource.Value.LiteralValue is DesignTimeline { SharedRegions: { } sharedTimeline }
                        ? SharedRegions(sharedTimeline, timeline.Shared!, path) : Timeline(timeline, (DesignTimeline)resource.Value.LiteralValue!, path),
                    CompiledStyle style => Style(style, resource.Name),
                    ControlTemplate => throw FormatRules.Fail("PD2003", path, "Declarative appearances are preserved but have no Avalonia equivalent."),
                    _ => PdSource(value.GetType(), value, path)
                };
                local = Local(readable ? LocalHint(resource.Name) : "library");
                _resources.Line($"var {local} = {expression};");
                _libraryNames.Add(id, local);
                return local;
            }
            finally { _emittingResource = previous; }
        }

        // ---- Themes and styles ----------------------------------------------------------------------------------

        private void EmitTheme(SourceWriter output)
        {
            if (document.ThemeId is not Guid id) { return; }
            var theme = (CompiledTheme)_library.Get(id);
            string styles = LibraryExpression(id);
            output.Line();
            output.Line($"// The {document.ResourceLibrary[id].Name} theme: palette resources and styles for this window.");
            output.Line($"Styles.Add({styles});");
            if (theme.Variant is { } variant)
            {
                string value = $"{T(typeof(Avalonia.Styling.ThemeVariant))}.{(variant == Avalonia.Styling.ThemeVariant.Dark ? "Dark" : "Light")}";
                if (IsView)
                {
                    output.Line("var __content = Content as global::Avalonia.Controls.Control;");
                    output.Line("Content = null;");
                    output.Line($"Content = new global::Avalonia.Controls.ThemeVariantScope {{ Child = __content, RequestedThemeVariant = {value} }};");
                }
                else { output.Line($"RequestedThemeVariant = {value};"); }
            }
        }

        private string Theme(Guid id, CompiledTheme theme, DesignTheme authored)
        {
            if (authored.StyleIds.IsDefault) { throw Mapping(document.Window.Id, "$.library." + id.ToString("D")); }
            var styles = authored.StyleIds.Select(LibraryExpression).ToArray();
            string local = Local(readable ? LocalHint(document.ResourceLibrary[id].Name) : "theme");
            _resources.Line($"var {local} = new {T(typeof(Avalonia.Styling.Styles))}();");
            foreach (var (name, value) in theme.Palette)
            {
                if (value is ControlTemplate)
                {
                    Note($"Theme {document.ResourceLibrary[id].Name}: the appearance {name} is preserved but has no Avalonia equivalent.");
                    continue;
                }
                _resources.Line($"{local}.Resources[{ValueCodec.Quote(name)}] = {PaletteValue(value)};");
            }
            foreach (string style in styles) { _resources.Line($"{local}.Add({style});"); }
            _libraryNames.Add(id, local);
            return local;
        }

        private string PaletteValue(object value) => value switch
        {
            RasterImage image => BitmapLocal(image, "$.theme.palette"),
            _ => AvaloniaRealization.Resource(value) is var converted && IsAvaloniaValue(converted)
                ? Value(converted) : PdSource(value.GetType(), value, "$.theme.palette")
        };

        /// <summary>An Avalonia style: a selector of type, class and states, and the setters that Avalonia can apply.</summary>
        private string Style(CompiledStyle style, string name)
        {
            string selector = SelectorCall("selector", $"OfType<{T(style.Target)}>", "");
            if (!string.IsNullOrEmpty(style.StyleClass)) { selector = SelectorCall(selector, "Class", ValueCodec.Quote(style.StyleClass)); }
            foreach (StyleStates state in Enum.GetValues<StyleStates>())
            {
                if (state == StyleStates.None) { continue; }
                if (style.Required.HasFlag(state) && StateSelector(style.Target, state) is { } required)
                {
                    selector = SelectorCall(selector, required.Method, required.Arguments);
                }
                if (style.Excluded.HasFlag(state) && StateSelector(style.Target, state) is { } excluded)
                {
                    selector = SelectorCall(selector, "Not", "inner => " + SelectorCall("inner", excluded.Method, excluded.Arguments));
                }
            }
            selector = "selector => " + selector;
            var setters = new List<string>();
            foreach (var (property, value) in style.Values)
            {
                var generated = StyleSetters(style.Target, property, value).ToArray();
                if (generated.Length == 0)
                {
                    Note($"Style {name}: {property.DisplayName} is preserved in the design but has no Avalonia style setter.");
                }
                setters.AddRange(generated);
            }
            string setterType = T(typeof(Avalonia.Styling.Setter));
            return $"new {T(typeof(Avalonia.Styling.Style))}({selector})" + (setters.Count == 0 ? "" :
                " { Setters = { " + string.Join(", ", setters.Select(setter => $"new {setterType}({setter})")) + " } }");
        }

        /// <summary>
        /// A call of an Avalonia selector extension method: <c>selector.Class("x")</c> in readable source, which imports
        /// <c>Avalonia.Styling</c>, and the static <c>Selectors.Class(selector, "x")</c> form in fully qualified source.
        /// </summary>
        private string SelectorCall(string receiver, string method, string arguments)
        {
            if (readable)
            {
                _usings.Add("Avalonia.Styling");
                return $"{receiver}.{method}({arguments})";
            }
            return $"global::Avalonia.Styling.Selectors.{method}({receiver}{(arguments.Length == 0 ? "" : ", " + arguments)})";
        }

        /// <summary>Mirrors <c>CompiledStyle.State</c>: the selector method of a legacy interaction state.</summary>
        private (string Method, string Arguments)? StateSelector(Type target, StyleStates state) => state switch
        {
            StyleStates.Disabled or StyleStates.CommandUnavailable => ("Class", "\":disabled\""),
            StyleStates.Hovered => ("Class", "\":pointerover\""),
            StyleStates.Pressed => ("Class", "\":pressed\""),
            StyleStates.Focused => ("Class", "\":focus\""),
            StyleStates.Selected => ("Class", "\":selected\""),
            StyleStates.Checked => ("Class", "\":checked\""),
            StyleStates.Expanded => ("Class", "\":expanded\""),
            StyleStates.ReadOnly when AvaloniaRealization.FindAvaloniaProperty(target, "IsReadOnly") is not null =>
                ("PropertyEquals", $"{PropertyField(target, "IsReadOnly")}, true"),
            _ => null
        };

        /// <summary>Mirrors <see cref="AvaloniaRealization.StyleSetters"/>: "property, value" argument pairs.</summary>
        private IEnumerable<string> StyleSetters(Type target, DesignPropertyDescriptor property, object? value)
        {
            switch (property.Target)
            {
                case DesignPropertyTarget.Member member when AvaloniaRealization.FindAvaloniaProperty(target, member.Name) is { } avalonia:
                    yield return $"{PropertyField(target, member.Name)}, {Literal(avalonia.PropertyType, member.Name, value, "$.style")}";
                    break;
                case DesignPropertyTarget.Attached attached when AvaloniaRealization.FindAvaloniaProperty(attached.Owner, attached.Name) is { } avalonia:
                    yield return $"{PropertyField(attached.Owner, attached.Name)}, {Literal(avalonia.PropertyType, attached.Name, value, "$.style")}";
                    break;
                case DesignPropertyTarget.Composite { Kind: "visibility" }:
                    yield return $"{PropertyField(typeof(Avalonia.Visual), "IsVisible")}, {Bool(value is not Visibility hidden || hidden == Visibility.Visible)}";
                    break;
                case DesignPropertyTarget.Composite { Kind: "font" } when value is TextFormat format:
                    foreach (var (name, setting) in AvaloniaRealization.FontValues(format))
                    {
                        if (AvaloniaRealization.FindAvaloniaProperty(target, name) is not null) { yield return $"{PropertyField(target, name)}, {Value(setting)}"; }
                    }
                    break;
            }
        }

        /// <summary>The static field of an Avalonia property, named through the type that declares it.</summary>
        private string PropertyField(Type type, string name)
        {
            var field = type.GetField(name + "Property", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static |
                System.Reflection.BindingFlags.FlattenHierarchy) ?? throw FormatRules.Fail("PD2003", "$", $"No Avalonia property {name}.");
            return $"{T(field.DeclaringType!)}.{field.Name}";
        }

        // ---- Graphs, timelines and shared regions ---------------------------------------------------------------

        private string Graph(CompiledGraph compiled, DesignGraph graph, string path)
        {
            var series = compiled.Series.Select((value, index) =>
            {
                string name = ValueCodec.Quote(value.Id);
                string paint = PlotStroke(value.Appearance, path);
                return value switch
                {
                    ParametricGraphSeries parametric => $"new global::PD.Controls.ParametricGraphSeries({name}, " +
                        $"{PdSource(typeof(Curve2D), parametric.Curve, path)}, {paint})",
                    ScalarGraphSeries => $"new global::PD.Controls.ScalarGraphSeries({name}, " +
                        $"{Scalar(((DesignGraphSeries.Scalar)graph.Series[index]).Function, path)}, {paint})",
                    _ => throw Mapping(document.Window.Id, path)
                };
            });
            return ArrayExpression(typeof(GraphSeries), series);
        }

        private string Timeline(CompiledTimeline timeline, DesignTimeline authored, string path)
        {
            var channels = timeline.Channels.Select((channel, index) =>
            {
                var definitions = (authored.Channels[index].Functions ?? []).ToDictionary(entry => (entry.IsRegion, entry.ItemId));
                string keys = definitions.Count == 0 ? PdSource(typeof(ImmutableArray<TimelineKey>), channel.Keys, path) :
                    ArrayExpression(typeof(TimelineKey), channel.Keys.Select(key => WithFunction(typeof(TimelineKey), key, false, key.Id, "TransitionFunction")));
                string regions = definitions.Count == 0 ? PdSource(typeof(ImmutableArray<TimelineRegion>), channel.Regions, path) :
                    ArrayExpression(typeof(TimelineRegion), channel.Regions.Select(region => WithFunction(typeof(TimelineRegion), region, true, region.Id, "Function")));
                return $"new global::PD.Controls.TimelineChannel({ValueCodec.Quote(channel.Id)}, {ValueCodec.Quote(channel.Name)}, " +
                    $"{keys}, {regions}, {PlotStroke(channel.Appearance, path)})";

                string WithFunction(Type type, object value, bool isRegion, string id, string member)
                {
                    string source = PdSource(type, value, path);
                    return definitions.TryGetValue((isRegion, id), out var entry)
                        ? $"{source} {{ {member} = {Scalar(entry.Function, path)} }}" : source;
                }
            });
            return ArrayExpression(typeof(TimelineChannel), channels);
        }

        private static string ArrayExpression(Type itemType, IEnumerable<string> entries) =>
            $"global::System.Collections.Immutable.ImmutableArray.Create<{ValueCodec.TypeName(itemType)}>(" +
            string.Join(", ", entries) + ")";

        private string SharedRegions(DesignSharedRegions value, CompiledSharedRegions runtime, string path)
        {
            string boundaries = PdSource(typeof(ImmutableArray<SharedRegionBoundary>), value.Boundaries, path);
            var channels = value.Channels.Select(channel =>
                $"new global::PD.Geometry.SharedRegionChannel({ValueCodec.Quote(channel.Id)}, {ValueCodec.Quote(channel.Name)}, " +
                $"[{string.Join(", ", channel.Functions.Select(function => Scalar(function, path)))}], " +
                $"{PdSource(typeof(ImmutableArray<SharedRegionJoin>), channel.Joins, path)})");
            string styles = ArrayExpression(typeof(PlotAppearance), runtime.Appearances.Select(paint => PlotStroke(paint, path)));
            return $"(new global::PD.Geometry.SharedRegionModel({boundaries}, [{string.Join(", ", channels)}]), {styles})";
        }

        // Graph-coordinate strokes keep the earlier expression, so existing generated files are unchanged.
        private string PlotStroke(PlotAppearance paint, string path) =>
            $"new global::PD.Controls.PlotAppearance({PdSource(typeof(DrawingBrush), paint.Brush, path)}, " +
            $"{PdSource(typeof(StrokeStyle), paint.Stroke, path)})" +
            (paint.WidthMode == PlotStrokeWidthMode.GraphCoordinates ? "" :
                $" {{ WidthMode = global::PD.Controls.PlotStrokeWidthMode.{paint.WidthMode} }}");

        private string Scalar(DesignScalarFunction function, string path)
        {
            return function switch
            {
                DesignScalarFunction.Mathematical definition =>
                    $"new global::PD.Geometry.MathematicalScalarFunction({PdSource(typeof(FunctionDefinition), definition.Value, path)}.Create())",
                DesignScalarFunction.Resource resource =>
                    $"new global::PD.Geometry.MathematicalScalarFunction({LibraryExpression(resource.Id)}.Create())",
                DesignScalarFunction.Easing easing => Source(typeof(EasingFunction), easing.Value),
                DesignScalarFunction.Envelope envelope => Source(typeof(RiseHoldFallEnvelope), envelope.Value),
                DesignScalarFunction.Spline spline => $"new global::PD.Geometry.ScalarSpline({Source(typeof(SplineDefinition), spline.Definition)}, " +
                    $"{Source(typeof(ImmutableArray<double>), spline.Coefficients)})",
                DesignScalarFunction.Segment segment => $"new global::PD.Geometry.FunctionSegment({Source(typeof(ParameterInterval), segment.Domain)}, " +
                    $"{Scalar(segment.Function, path)}, {ValueCodec.Double(segment.Scale)}, {ValueCodec.Double(segment.Offset)})",
                DesignScalarFunction.Piecewise pieces => "new global::PD.Geometry.PiecewiseScalarFunction([" +
                    string.Join(", ", pieces.Segments.Select(piece => Scalar(piece, path))) +
                    $"], {Source(typeof(ScalarBoundary), pieces.Boundary)}, {(pieces.AllowDiscontinuities ? "true" : "false")})",
                DesignScalarFunction.Restriction restriction => $"new global::PD.Geometry.ScalarRegion({Scalar(restriction.Function, path)}, " +
                    $"{Source(typeof(ParameterInterval), restriction.Domain)})",
                DesignScalarFunction.Remap map => $"new global::PD.Geometry.ScalarDomainMap({Scalar(map.Function, path)}, " +
                    $"{Source(typeof(ParameterInterval), map.SourceDomain)}, {Source(typeof(ParameterInterval), map.Domain)})",
                DesignScalarFunction.Keyframes keys when keys.Interpolation == TimelineInterpolation.CubicHermite =>
                    $"global::PD.Geometry.PiecewiseScalarFunction.CubicHermite({Source(typeof(ImmutableArray<GraphKeyframe>), keys.Keys)}, " +
                    $"{Source(typeof(ScalarBoundary), keys.Boundary)})",
                DesignScalarFunction.Keyframes keys =>
                    $"global::PD.Geometry.PiecewiseScalarFunction.FromKeyframes({Source(typeof(ImmutableArray<GraphKeyframe>), keys.Keys)}, " +
                    $"{Source(typeof(EasingFunction), keys.Easing)}, {Source(typeof(ScalarBoundary), keys.Boundary)})",
                _ => throw Mapping(document.Window.Id, path)
            };

            string Source(Type type, object? value) => PdSource(type, value, path);
        }

        /// <summary>Mirrors <see cref="DesignResources.ApplyPlot"/>, in the same assignment order.</summary>
        private void EmitPlot(SourceWriter output, string target, Guid id)
        {
            string path = "$.library." + id.ToString("D");
            string collection = LibraryExpression(id);
            var (view, axes, member, shared) = _library.Get(id) switch
            {
                CompiledGraph graph => (graph.View, graph.Axes, "Series", graph.Shared is not null),
                CompiledTimeline timeline => (timeline.View, timeline.Axes, "Channels", timeline.Shared is not null),
                _ => throw Mapping(document.Window.Id, path)
            };
            output.Line($"{target}.Viewport = {PdSource(typeof(PlotViewport), view.Viewport, path)};");
            output.Line($"{target}.AxisAppearance = {PdSource(typeof(PlotAxisAppearance), axes, path)};");
            if (view.Position is double position) { output.Line($"{target}.Position = {D(position)};"); }
            if (shared)
            {
                output.Line($"{target}.SharedRegionStyles = {collection}.Item2;");
                output.Line($"{target}.SharedRegions = {collection}.Item1;");
            }
            else { output.Line($"{target}.{member} = {collection};"); }
            if (view.SharedRegionDisplay is { } display)
            {
                output.Line($"{target}.HorizontalUnit = {ValueCodec.Quote(display.HorizontalUnit)};");
                output.Line($"{target}.VerticalUnit = {ValueCodec.Quote(display.VerticalUnit)};");
                output.Line($"{target}.ShowGrid = {Bool(display.ShowGrid)};");
                output.Line($"{target}.ShowAxisLabels = {Bool(display.ShowLabels)};");
            }
        }
    }
}
