using System.Collections.Immutable;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using Avalonia.Styling;
using AvaloniaControl = Avalonia.Controls.Control;
using DrawingBrush = PD.Rendering.DrawingBrush;
using GradientStop = PD.Rendering.GradientStop;
using LinearGradientBrush = PD.Rendering.LinearGradientBrush;
using RadialGradientBrush = PD.Rendering.RadialGradientBrush;
using SolidBrush = PD.Rendering.SolidBrush;
using Style = Avalonia.Styling.Style;

namespace PD.Designer;

internal sealed record CompiledGraph(DesignPlotView View, PlotAxisAppearance Axes, ImmutableArray<GraphSeries> Series,
    CompiledSharedRegions? Shared = null);
internal sealed record CompiledTimeline(DesignPlotView View, PlotAxisAppearance Axes, ImmutableArray<TimelineChannel> Channels,
    CompiledSharedRegions? Shared = null);
internal sealed record CompiledSharedRegions(SharedRegionModel Model, ImmutableArray<PlotAppearance> Appearances);
/// <summary>
/// An authored style compiled to an Avalonia selector and setters. State requirements become pseudo-classes;
/// properties without an Avalonia setter stay in the document and are listed in <see cref="NotRealized"/>.
/// </summary>
internal sealed record CompiledStyle(Type Target, string? StyleClass, StyleStates Required, StyleStates Excluded,
    ImmutableArray<(DesignPropertyDescriptor Property, object? Value)> Values)
{
    internal ImmutableArray<string> NotRealized =>
        [.. Values.Where(entry => !AvaloniaRealization.StyleSetters(Target, entry.Property, entry.Value).Any()).Select(entry => entry.Property.Id)];

    internal Style Create()
    {
        var style = new Style(Select);
        foreach (var (property, value) in Values)
        {
            foreach (var setter in AvaloniaRealization.StyleSetters(Target, property, value)) { style.Setters.Add(setter); }
        }
        return style;
    }

    private Selector Select(Selector? previous)
    {
        var selector = previous.OfType(Target);
        if (!string.IsNullOrEmpty(StyleClass)) { selector = selector.Class(StyleClass); }
        foreach (StyleStates state in Enum.GetValues<StyleStates>())
        {
            if (state == StyleStates.None) { continue; }
            if (Required.HasFlag(state) && State(selector, state) is { } required) { selector = required; }
            if (Excluded.HasFlag(state) && State(null, state) is not null)
            {
                selector = selector.Not(inner => State(inner, state)!);
            }
        }
        return selector;
    }

    /// <summary>The Avalonia pseudo-class or property selector of a legacy interaction state.</summary>
    internal Selector? State(Selector? selector, StyleStates state) => state switch
    {
        StyleStates.Disabled or StyleStates.CommandUnavailable => selector.Class(":disabled"),
        StyleStates.Hovered => selector.Class(":pointerover"),
        StyleStates.Pressed => selector.Class(":pressed"),
        StyleStates.Focused => selector.Class(":focus"),
        StyleStates.Selected => selector.Class(":selected"),
        StyleStates.Checked => selector.Class(":checked"),
        StyleStates.Expanded => selector.Class(":expanded"),
        StyleStates.ReadOnly when AvaloniaRealization.FindAvaloniaProperty(Target, "IsReadOnly") is { } readOnly =>
            selector.PropertyEquals(readOnly, true),
        _ => null
    };
}

/// <summary>An authored theme: named palette resources and ordered styles over an optional reference variant.</summary>
internal sealed record CompiledTheme(ImmutableArray<(string Name, object Value)> Palette, ImmutableArray<CompiledStyle> Styles,
    bool? ReferenceDark)
{
    internal ThemeVariant? Variant => ReferenceDark is bool dark ? (dark ? ThemeVariant.Dark : ThemeVariant.Light) : null;

    internal Styles Create()
    {
        var styles = new Styles();
        foreach (var (name, value) in Palette) { styles.Resources[name] = AvaloniaRealization.Resource(value); }
        foreach (var style in Styles) { styles.Add(style.Create()); }
        return styles;
    }
}

internal sealed class DesignResources(DesignDocument document, DesignControlRegistry registry)
{
    private readonly Dictionary<Guid, object> _values = [];
    private readonly HashSet<Guid> _active = [];
    private readonly HashSet<string> _validatedSvg = new(StringComparer.Ordinal);
    private int _work;
    private Dictionary<Type, bool>? _compatibleResources;
    private Dictionary<string, Guid>? _resourceIds;

    internal Dictionary<Guid, ImmutableArray<DesignResourceUse>> Uses { get; } = [];
    internal Dictionary<ControlTemplate, ControlAppearanceDefinition> Appearances { get; } = new(ReferenceEqualityComparer.Instance);
    internal IReadOnlyDictionary<Guid, object> Values => _values;
    internal IReadOnlyDictionary<Guid, DesignResource> Entries => document.ResourceLibrary;

    internal DesignResources Fork(DesignDocument candidate)
    {
        var next = new DesignResources(candidate, registry);
        foreach (var entry in _values) { next._values.Add(entry.Key, entry.Value); }
        foreach (var entry in _icons) { next._icons.Add(entry.Key, entry.Value); }
        foreach (var entry in Appearances) { next.Appearances.Add(entry.Key, entry.Value); }
        next._validatedSvg.UnionWith(_validatedSvg);
        next._compatibleResources = _compatibleResources;
        next._resourceIds = _resourceIds;
        return next;
    }

    internal bool HasCompatibleResource(Type type)
    {
        var compatible = _compatibleResources ??= [];
        if (compatible.TryGetValue(type, out bool exists)) { return exists; }
        Type raw = Nullable.GetUnderlyingType(type) ?? type;
        exists = document.Resources.Values.Any(value => value.LiteralType is { } stored &&
            raw.IsAssignableFrom(Nullable.GetUnderlyingType(stored) ?? stored)) ||
            _values.Values.Any(value => DesignValues.Accepts(type, value));
        compatible[type] = exists;
        return exists;
    }

    internal Guid? FindResourceId(string name)
    {
        var ids = _resourceIds ??= document.ResourceLibrary.Values.ToDictionary(resource => resource.Name,
            resource => resource.Id, StringComparer.Ordinal);
        return ids.TryGetValue(name, out Guid id) ? id : null;
    }

    internal void Validate()
    {
        if (document.ResourceLibrary.Count + document.Resources.Count > 1024)
        {
            throw new DesignRejection("The design exceeds the named resource limit.");
        }
        if (document.ResourceLibrary.IsEmpty && document.ThemeId is null) { return; }

        var names = new HashSet<string>(document.Resources.Keys, StringComparer.Ordinal);
        var provenance = new HashSet<string>(StringComparer.Ordinal);
        int encodedSvgBytes = 0;
        foreach (var entry in document.ResourceLibrary.OrderBy(pair => pair.Key))
        {
            var resource = entry.Value;
            if (resource is null || entry.Key == Guid.Empty || resource.Id != entry.Key ||
                string.IsNullOrWhiteSpace(resource.Name) || !names.Add(resource.Name) || resource.Value?.LiteralType is null ||
                !Enum.IsDefined(resource.Kind))
            {
                throw new DesignRejection("Library resources need unique nonempty identities, unique names, and typed definitions.");
            }
            if ((!resource.OriginalSvg.IsDefaultOrEmpty && resource.Kind is not (DesignResourceKind.Icon or DesignResourceKind.VectorArtwork)) ||
                (!resource.OriginalSvg.IsDefault && resource.OriginalSvg.Length > 4 * 1024 * 1024))
            {
                throw new DesignRejection($"SVG provenance is invalid for '{resource.Name}'.");
            }
            if (!resource.OriginalSvg.IsDefaultOrEmpty)
            {
                string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(resource.OriginalSvg.AsSpan()));
                if (provenance.Add(hash))
                {
                    if (resource.OriginalSvg.Length > 16 * 1024 * 1024 - encodedSvgBytes)
                    {
                        throw new DesignRejection("Original SVG sources exceed the document asset byte limit.");
                    }
                    encodedSvgBytes += resource.OriginalSvg.Length;
                }
                if (_validatedSvg.Add(hash)) { _ = SvgAssetCodec.Import(resource.OriginalSvg.AsSpan()); }
            }
            _ = Get(entry.Key);
        }
        if (document.ThemeId is Guid theme && Get(theme) is not CompiledTheme)
        {
            throw new DesignRejection("The active theme reference needs a theme resource.");
        }

        var uses = new Dictionary<Guid, ImmutableArray<DesignResourceUse>.Builder>();
        _ = DesignResourceEdits.Rewrite(document, value => value, (id, use) =>
        {
            if (!uses.TryGetValue(id, out var entries)) { uses.Add(id, entries = ImmutableArray.CreateBuilder<DesignResourceUse>()); }
            entries.Add(use);
            return id;
        });
        foreach (var entry in uses) { Uses.Add(entry.Key, entry.Value.ToImmutable()); }
    }

    internal object Get(Guid id)
    {
        if (_values.TryGetValue(id, out var value)) { return value; }
        if (!document.ResourceLibrary.TryGetValue(id, out var resource))
        {
            throw new DesignRejection($"Resource '{id}' does not exist.");
        }
        if (!_active.Add(id) || _active.Count > 64) { throw new DesignRejection("Resource references contain a cycle or exceed the dependency depth limit."); }
        try
        {
            value = Compile(resource.Value.LiteralValue) ?? throw new DesignRejection($"Resource '{resource.Name}' cannot be null.");
            bool correct = resource.Kind switch
            {
                DesignResourceKind.Color => value is ColorRgba32,
                DesignResourceKind.Brush => value is DrawingBrush,
                DesignResourceKind.Font => value is FontFace or FontDescription,
                DesignResourceKind.Typography => value is TextFormat,
                DesignResourceKind.RasterImage => value is RasterImage,
                DesignResourceKind.VectorArtwork or DesignResourceKind.Icon => value is VectorAsset,
                DesignResourceKind.Appearance => value is ControlTemplate,
                DesignResourceKind.Style => value is CompiledStyle,
                DesignResourceKind.Theme => value is CompiledTheme,
                DesignResourceKind.Graph => value is CompiledGraph,
                DesignResourceKind.Timeline => value is CompiledTimeline,
                DesignResourceKind.GridAppearance => value is GridAppearance { IsValid: true },
                DesignResourceKind.Function => value is FunctionDefinition,
                _ => false
            };
            if (!correct) { throw new DesignRejection($"Resource '{resource.Name}' has a value incompatible with {resource.Kind}."); }
            _values.Add(id, value);
            return value;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidOperationException or ArithmeticException or System.Reflection.TargetInvocationException)
        {
            throw new DesignRejection($"Resource '{resource.Name}': {failure.GetBaseException().Message}");
        }
        finally { _active.Remove(id); }
    }

    internal object? Resolve(DesignValue value, Type expected)
    {
        if (value is not DesignResourceIdReference reference)
        {
            if (expected == typeof(FontDescription) && value.LiteralValue is DesignFont font)
            {
                return Compile(font);
            }
            return DesignValues.Resolve(value, expected, document.Resources);
        }
        var result = Get(reference.Id);
        if (expected == typeof(ControlIcon) && result is VectorAsset icon)
        {
            if (document.ResourceLibrary[reference.Id].Kind != DesignResourceKind.Icon)
            {
                throw new DesignRejection("An icon assignment needs an icon resource.");
            }
            if (!_icons.TryGetValue(reference.Id, out var wrapped)) { _icons.Add(reference.Id, wrapped = new(icon)); }
            return wrapped;
        }
        return DesignValues.Accepts(expected, result) ? result :
            throw new DesignRejection($"Resource '{reference.Id}' must resolve to {expected.Name}.");
    }

    private readonly Dictionary<Guid, VectorControlIcon> _icons = [];

    internal T Resolve<T>(DesignValue value) => (T)Resolve(value, typeof(T))!;

    internal CompiledTheme? Theme => document.ThemeId is Guid id ? (CompiledTheme)Get(id) : null;

    internal void ApplyPlot(AvaloniaControl control, Guid id)
    {
        switch (control, Get(id))
        {
            case (GraphEditor editor, CompiledGraph graph):
                editor.Viewport = graph.View.Viewport;
                editor.AxisAppearance = graph.Axes;
                editor.Position = graph.View.Position;
                editor.Series = graph.Series;
                editor.SharedRegionStyles = graph.Shared?.Appearances ?? [];
                editor.SharedRegions = graph.Shared?.Model;
                if (graph.View.SharedRegionDisplay is { } graphDisplay)
                {
                    editor.HorizontalUnit = graphDisplay.HorizontalUnit;
                    editor.VerticalUnit = graphDisplay.VerticalUnit;
                    editor.ShowGrid = graphDisplay.ShowGrid;
                    editor.ShowAxisLabels = graphDisplay.ShowLabels;
                }
                break;
            case (TimelineEditor editor, CompiledTimeline timeline):
                editor.Viewport = timeline.View.Viewport;
                editor.AxisAppearance = timeline.Axes;
                editor.Position = timeline.View.Position;
                editor.Channels = timeline.Channels;
                editor.SharedRegionStyles = timeline.Shared?.Appearances ?? [];
                editor.SharedRegions = timeline.Shared?.Model;
                if (timeline.View.SharedRegionDisplay is { } timelineDisplay)
                {
                    editor.HorizontalUnit = timelineDisplay.HorizontalUnit;
                    editor.VerticalUnit = timelineDisplay.VerticalUnit;
                    editor.ShowGrid = timelineDisplay.ShowGrid;
                    editor.ShowAxisLabels = timelineDisplay.ShowLabels;
                }
                break;
            default: throw new DesignRejection("The resource does not match the graph or timeline control.");
        }
    }

    internal object? Compile(object? value) => value switch
    {
        FunctionDefinition function => ValidateFunction(function),
        ColorRgba32 or SolidBrush or LinearGradientBrush or RadialGradientBrush or FontFace or FontDescription or
            TextFormat or RasterImage or VectorAsset or GridAppearance => value,
        DesignSolidBrush solid => new SolidBrush(Resolve<ColorRgba32>(solid.Color)),
        DesignLinearBrush line => new LinearGradientBrush(line.Start, line.End, Stops(line.Stops)),
        DesignRadialBrush radial => new RadialGradientBrush(radial.Center, radial.Radius, Stops(radial.Stops)),
        DesignFont font => new FontDescription(Resolve<FontFace>(font.Face), font.Size, font.Variations),
        DesignTypography text => new TextFormat(Resolve<FontDescription>(text.Font), text.FallbackFamilies.AsSpan(),
            text.Direction, text.Alignment, text.Language, text.LineSpacingMultiplier, text.Kerning, text.StandardLigatures,
            text.Tracking),
        DesignVectorArtwork art => new VectorAsset(art.Viewport, (VectorGroup)Vector(art.Root, new(), 1)),
        DesignAppearance appearance => Appearance(appearance),
        DesignStyle style => Style(style),
        DesignTheme theme => BuildTheme(theme),
        DesignGraph graph => Graph(graph),
        DesignTimeline timeline => Timeline(timeline),
        _ => throw new DesignRejection("Use a supported declarative resource definition.")
    };

    private GradientStop[] Stops(ImmutableArray<DesignGradientStop> stops) =>
        [.. stops.Select(stop => new GradientStop(stop.Offset, Resolve<ColorRgba32>(stop.Color)))];

    private VectorNode Vector(DesignVectorNode node, HashSet<Guid> ids, int depth)
    {
        Charge();
        if (node is null || node.Id == Guid.Empty || !ids.Add(node.Id) || ids.Count > 8192 || depth > 32)
        {
            throw new DesignRejection("Vector artwork exceeds its limits or reuses a node identity.");
        }
        return node switch
        {
            DesignVectorGroup group => new VectorGroup(
                group.Children.Select(child => Vector(child, ids, depth + 1)).ToArray(), group.Transform,
                group.IsVisible ? group.Opacity : 0, group.Clip),
            DesignVectorShape shape => new VectorShape(shape.Geometry, Paint(shape.Fill), Paint(shape.Stroke),
                shape.StrokeStyle, shape.Transform, shape.IsVisible ? shape.Opacity : 0, shape.Clip),
            _ => throw new DesignRejection("Unknown vector node.")
        };
    }

    private VectorPaint? Paint(DesignVectorPaint? paint) => paint is null ? null :
        new(Resolve<DrawingBrush>(paint.Brush), paint.BrushToLocal, paint.Opacity, paint.Interpolation);

    private ControlTemplate Appearance(DesignAppearance appearance)
    {
        var definition = new ControlAppearanceDefinition(appearance.ContentInsets,
            [.. appearance.Variants.Select(variant => new AppearanceVariant(variant.Required, variant.Excluded,
                [.. variant.Layers.Select(layer =>
                {
                    Charge();
                    return new AppearanceLayer(layer.Slot, Resolve<VectorAsset>(layer.Artwork), layer.Target, layer.Scale,
                        layer.HorizontalAnchor, layer.VerticalAnchor, layer.ClipToTarget);
                })]))], appearance.ReplaceDefaultBackground, appearance.ReplaceDefaultFocus);
        var template = ControlTemplate.FromDefinition(definition);
        Appearances.Add(template, definition);
        return template;
    }

    private CompiledStyle Style(DesignStyle style)
    {
        Type target;
        IEnumerable<DesignPropertyDescriptor> properties;
        if (registry.TryGet(style.TargetTypeId, out var descriptor))
        {
            target = descriptor!.RuntimeType;
            properties = descriptor.Properties;
        }
        else if (style.TargetTypeId == "pd.menu-item")
        {
            target = typeof(Avalonia.Controls.MenuItem);
            properties = registry.Get("pd.button").Properties.Where(property => AvaloniaRealization.CanTarget(target, property)).Concat(
                [new("header", "Header", typeof(string), "") { Target = new DesignPropertyTarget.Member("Header") },
                 new("icon", "Icon", typeof(ControlIcon)) { Target = new DesignPropertyTarget.Composite("icon") }]);
        }
        else { throw new DesignRejection($"Unknown control type '{style.TargetTypeId}'."); }
        var allowed = properties.ToDictionary(property => property.Id, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var compiled = new CompiledStyle(target, style.StyleClass, style.Required, style.Excluded,
            [.. style.Setters.Select(setter =>
            {
                Charge();
                if (!seen.Add(setter.PropertyId) || !allowed.TryGetValue(setter.PropertyId, out var property))
                {
                    throw new DesignRejection($"The style property '{setter.PropertyId}' is unknown or repeated.");
                }
                return (property, Resolve(setter.Value, property.ValueType));
            })]);
        _ = compiled.Create();
        return compiled;
    }

    private CompiledTheme BuildTheme(DesignTheme theme)
    {
        var palette = ImmutableArray.CreateBuilder<(string, object)>();
        var seen = new HashSet<Guid>();
        foreach (Guid id in theme.PaletteIds)
        {
            Charge();
            var value = Get(id);
            if (!seen.Add(id) || value is CompiledTheme or CompiledStyle or CompiledGraph or CompiledTimeline)
            {
                throw new DesignRejection("Theme palette entries must be distinct reusable resource values.");
            }
            if (value is not (DrawingBrush or ColorRgba32 or FontFace or FontDescription or TextFormat or VectorAsset or
                RasterImage or ControlTemplate or GridAppearance))
            {
                throw new DesignRejection("Unsupported theme palette value.");
            }
            palette.Add((document.ResourceLibrary[id].Name, value));
        }
        seen.Clear();
        var styles = theme.StyleIds.Select(id =>
        {
            Charge();
            if (!seen.Add(id) || Get(id) is not CompiledStyle style)
            {
                throw new DesignRejection("A theme requires an ordered list of distinct styles.");
            }
            return style;
        }).ToImmutableArray();
        return new(palette.ToImmutable(), styles, theme.ReferenceDark);
    }

    private CompiledGraph Graph(DesignGraph graph)
    {
        if (graph.SharedRegions is not null && !graph.Series.IsEmpty)
        {
            throw new DesignRejection("Use a shared partition or independent graph series in each graph resource.");
        }
        var axes = Plot(graph.View);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return new(graph.View, axes, [.. graph.Series.Select<DesignGraphSeries, GraphSeries>(series =>
        {
            Charge();
            CheckPlotId(series.Id, ids);
            var appearance = Stroke(series.Appearance);
            return series switch
            {
                DesignGraphSeries.Parametric parametric when parametric.Curve is not null => new ParametricGraphSeries(series.Id, parametric.Curve, appearance),
                DesignGraphSeries.Scalar scalar => new ScalarGraphSeries(series.Id, Scalar(scalar.Function, 1), appearance),
                _ => throw new DesignRejection("Use a supported graph series definition.")
            };
        })], Shared(graph.SharedRegions));
    }

    private CompiledTimeline Timeline(DesignTimeline timeline)
    {
        if (timeline.SharedRegions is not null && !timeline.Channels.IsEmpty)
        {
            throw new DesignRejection("Use a shared partition or independent timeline channels in each timeline resource.");
        }
        var axes = Plot(timeline.View);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return new(timeline.View, axes, [.. timeline.Channels.Select(channel =>
        {
            Charge();
            CheckPlotId(channel.Id, ids);
            foreach (var key in channel.Keys) { Charge(); _ = Easing(key.Easing); }
            foreach (var region in channel.Regions) { Charge(); }
            var assignments = new Dictionary<(bool IsRegion, string Id), IScalarFunction>();
            foreach (var assignment in channel.Functions ?? [])
            {
                bool exists = assignment.IsRegion ? channel.Regions.Any(region => region.Id == assignment.ItemId) :
                    channel.Keys.Take(channel.Keys.Length - 1).Any(key => key.Id == assignment.ItemId);
                if (!exists || !assignments.TryAdd((assignment.IsRegion, assignment.ItemId), Scalar(assignment.Function, 1)))
                {
                    throw new DesignRejection("Assign one function to each existing region or outgoing keyframe segment.");
                }
            }
            var runtime = new TimelineChannel(channel.Id, channel.Name,
                [.. channel.Keys.Select(key => key with { TransitionFunction = assignments.GetValueOrDefault((false, key.Id)) })],
                [.. channel.Regions.Select(region => region with { Function = assignments.GetValueOrDefault((true, region.Id)) })],
                Stroke(channel.Appearance));
            _ = runtime.BuildFunction();
            foreach (var region in runtime.Regions.Where(region => region.Function is not null)) { _ = runtime.GetRegionFunction(region.Id); }
            return runtime;
        })], Shared(timeline.SharedRegions));
    }

    internal CompiledSharedRegions? Shared(DesignSharedRegions? shared) => shared is null ? null : new(
        new SharedRegionModel(shared.Boundaries, [.. shared.Channels.Select(channel => new SharedRegionChannel(
            channel.Id, channel.Name, [.. channel.Functions.Select(function => Scalar(function, 1))], channel.Joins))]),
        [.. shared.Channels.Select(channel => Stroke(channel.Appearance))]);

    private PlotAxisAppearance Plot(DesignPlotView view)
    {
        var x = view.Viewport.Horizontal;
        var y = view.Viewport.Vertical;
        if (!(x.Maximum > x.Minimum) || !(y.Maximum > y.Minimum) ||
            !double.IsFinite(x.Maximum - x.Minimum) || !double.IsFinite(y.Maximum - y.Minimum) ||
            view.Position is double position && !double.IsFinite(position))
        {
            throw new DesignRejection("A plot requires finite increasing domains and a finite optional marker.");
        }
        return new(view.GridBrush is { } grid ? Resolve<DrawingBrush>(grid) : null,
            view.LabelBrush is { } label ? Resolve<DrawingBrush>(label) : null, view.GridStroke);
    }

    private PlotAppearance Stroke(DesignPlotStroke stroke) =>
        new(Resolve<DrawingBrush>(stroke.Brush), stroke.Stroke ?? throw new DesignRejection("A graph series needs a stroke."))
        {
            WidthMode = Enum.IsDefined(stroke.WidthMode) ? stroke.WidthMode : throw new DesignRejection("Choose a defined stroke width mode.")
        };

    private static void CheckPlotId(string id, HashSet<string> seen)
    {
        if (string.IsNullOrWhiteSpace(id) || !seen.Add(id)) { throw new DesignRejection("Plot IDs must be nonempty and distinct."); }
    }

    internal IScalarFunction Scalar(DesignScalarFunction function, int depth)
    {
        Charge();
        if (depth > 64) { throw new DesignRejection("The scalar definition is too deeply nested."); }
        return function switch
        {
            DesignScalarFunction.Mathematical definition => new MathematicalScalarFunction(definition.Value.Create()),
            DesignScalarFunction.Resource resource => new MathematicalScalarFunction(
                Resolve<FunctionDefinition>(new DesignResourceIdReference(resource.Id)).Create()),
            DesignScalarFunction.Easing easing => Easing(easing.Value) ?? throw new DesignRejection("Missing easing definition."),
            DesignScalarFunction.Envelope envelope when envelope.Value is not null => envelope.Value,
            DesignScalarFunction.Spline spline => new ScalarSpline(spline.Definition, spline.Coefficients.AsSpan()),
            DesignScalarFunction.Segment segment => new FunctionSegment(segment.Domain, Scalar(segment.Function, depth + 1), segment.Scale, segment.Offset),
            DesignScalarFunction.Piecewise pieces => new PiecewiseScalarFunction(
                pieces.Segments.Select(piece => Scalar(piece, depth + 1)).ToArray(), pieces.Boundary, pieces.AllowDiscontinuities),
            DesignScalarFunction.Restriction restriction => new ScalarRegion(Scalar(restriction.Function, depth + 1), restriction.Domain),
            DesignScalarFunction.Remap map => new ScalarDomainMap(Scalar(map.Function, depth + 1), map.SourceDomain, map.Domain),
            DesignScalarFunction.Keyframes keys => Keyframes(keys),
            _ => throw new DesignRejection("Use a supported scalar definition instead of an executable callback.")
        };
    }

    private static FunctionDefinition ValidateFunction(FunctionDefinition function)
    {
        _ = function.Create();
        return function;
    }

    private PiecewiseScalarFunction Keyframes(DesignScalarFunction.Keyframes keys)
    {
        foreach (var key in keys.Keys) { Charge(); }
        var easing = Easing(keys.Easing);
        return keys.Interpolation switch
        {
            TimelineInterpolation.Eased => PiecewiseScalarFunction.FromKeyframes(keys.Keys.AsSpan(), easing, keys.Boundary),
            TimelineInterpolation.CubicHermite when easing is null => PiecewiseScalarFunction.CubicHermite(keys.Keys.AsSpan(), keys.Boundary),
            _ => throw new DesignRejection("Use either standard easing or cubic Hermite slopes for keyframes.")
        };
    }

    private static EasingFunction? Easing(EasingFunction? value) => value?.Kind == EasingKind.Custom
        ? throw new DesignRejection("Custom easing callbacks cannot be authored. Choose a built-in easing.")
        : value;

    private void Charge()
    {
        if (++_work > 100_000) { throw new DesignRejection("The design exceeds the advanced definition work limit."); }
    }
}
