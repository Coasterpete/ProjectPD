using System.Collections.Immutable;
using PD.Controls;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Designer;

internal static class DesignResourceEdits
{
    internal static DesignResourceKind Kind(DesignValue value) => value.LiteralValue switch
    {
        ColorRgba32 => DesignResourceKind.Color,
        DrawingBrush => DesignResourceKind.Brush,
        FontFace or FontDescription => DesignResourceKind.Font,
        TextFormat => DesignResourceKind.Typography,
        RasterImage => DesignResourceKind.RasterImage,
        VectorAsset => DesignResourceKind.VectorArtwork,
        _ => throw new DesignRejection("The legacy value does not have a library resource category.")
    };

    internal static DesignResource Duplicate(DesignResource source, Guid newId, string name)
    {
        var value = source.Value;
        if (value.LiteralValue is DesignVectorArtwork artwork)
        {
            value = new DesignLiteral<DesignVectorArtwork>(artwork with { Root = (DesignVectorGroup)Copy(artwork.Root) });
        }
        return source with { Id = newId, Name = name, Value = value };

        static DesignVectorNode Copy(DesignVectorNode node) => node switch
        {
            DesignVectorGroup group => group with { Id = Guid.NewGuid(), Children = [.. group.Children.Select(Copy)] },
            DesignVectorShape shape => shape with { Id = Guid.NewGuid() },
            _ => throw new DesignRejection("Unknown vector node.")
        };
    }

    internal static DesignDocument Rewrite(DesignDocument document, Func<DesignValue, DesignValue> map,
        Func<Guid, DesignResourceUse, Guid> reference)
    {
        int elements = 0;
        var window = document.Window;
        var windowUse = new DesignResourceUse(DesignResourceOwnerKind.Window, window.Id, "");
        var library = document.ResourceLibrary;
        foreach (var entry in document.ResourceLibrary)
        {
            var use = new DesignResourceUse(DesignResourceOwnerKind.Resource, entry.Key, "value");
            var old = entry.Value.Value;
            var changed = Walk(old, use);
            if (!ReferenceEquals(old, changed)) { library = library.SetItem(entry.Key, entry.Value with { Value = changed }); }
        }
        return document with
        {
            ResourceLibrary = library,
            ThemeId = document.ThemeId is Guid theme ? reference(theme, windowUse with { Path = "theme" }) : null,
            Features = document.Features with
            {
                Transitions = Map(document.Features.Transitions, (transition, _) => transition.Function is { } function
                    ? transition with { Function = Scalar(function,
                        new(DesignResourceOwnerKind.Element, transition.TargetId, $"transitions/{transition.PropertyId}"), 1) } : transition)
            },
            Window = window with
            {
                Properties = MapValues(window.Properties, windowUse),
                Content = window.Content is { } root ? Element(root, 1) : null
            }
        };

        DesignElement Element(DesignElement element, int depth)
        {
            if (++elements > 10_000 || depth > 64) { throw new DesignRejection("The design exceeds its element count or depth limit."); }
            var use = new DesignResourceUse(DesignResourceOwnerKind.Element, element.Id, "");
            return element with
            {
                Properties = MapValues(element.Properties, use),
                PlotResourceId = element.PlotResourceId is Guid plot ? reference(plot, use with { Path = "plotResource" }) : null,
                Children = [.. element.Children.Select(child => child with
                {
                    Element = Element(child.Element, depth + 1),
                    Properties = MapValues(child.Properties, new(DesignResourceOwnerKind.ChildSlot, child.Element.Id, child.SlotId))
                })]
            };
        }

        ImmutableDictionary<string, DesignValue> MapValues(ImmutableDictionary<string, DesignValue> values,
            DesignResourceUse owner)
        {
            foreach (var pair in values)
            {
                var changed = Walk(pair.Value, owner with { Path = $"{owner.Path}/{pair.Key}" });
                if (!ReferenceEquals(changed, pair.Value)) { values = values.SetItem(pair.Key, changed); }
            }
            return values;
        }

        DesignValue Walk(DesignValue value, DesignResourceUse owner)
        {
            if (value is DesignResourceIdReference byId)
            {
                Guid id = reference(byId.Id, owner);
                return id == byId.Id ? value : new DesignResourceIdReference(id);
            }
            if (value is DesignResourceReference) { return map(value); }
            return value.LiteralValue switch
            {
                DesignVectorArtwork art => Box(art, art with { Root = (DesignVectorGroup)Node(art.Root, owner) }),
                DesignSolidBrush solid => Box(solid, solid with { Color = Nested(solid.Color, "color", owner) }),
                DesignLinearBrush line => Box(line, line with { Stops = Stops(line.Stops, owner) }),
                DesignRadialBrush radial => Box(radial, radial with { Stops = Stops(radial.Stops, owner) }),
                DesignFont font => Box(font, font with { Face = Nested(font.Face, "face", owner) }),
                DesignTypography typography => Box(typography, typography with { Font = Nested(typography.Font, "font", owner) }),
                DesignAppearance appearance => Box(appearance, appearance with
                {
                    Variants = Map(appearance.Variants, (variant, index) => variant with
                    {
                        Layers = Map(variant.Layers, (layer, layerIndex) => layer with
                        {
                            Artwork = Nested(layer.Artwork, $"variants/{index}/layers/{layerIndex}/artwork", owner)
                        })
                    })
                }),
                DesignStyle style => Box(style, style with
                {
                    Setters = Map(style.Setters, (setter, index) => setter with
                    {
                        Value = Nested(setter.Value, $"setters/{index}/{setter.PropertyId}", owner)
                    })
                }),
                DesignTheme theme => Box(theme, theme with
                {
                    PaletteIds = Map(theme.PaletteIds, (id, index) => reference(id, Child("palette/" + index, owner))),
                    StyleIds = Map(theme.StyleIds, (id, index) => reference(id, Child("styles/" + index, owner)))
                }),
                DesignGraph graph => Box(graph, graph with
                {
                    View = View(graph.View, owner),
                    SharedRegions = Shared(graph.SharedRegions, owner),
                    Series = Map(graph.Series, (series, index) =>
                    {
                        var stroke = Stroke(series.Appearance, $"series/{index}", owner);
                        return series switch
                        {
                            DesignGraphSeries.Parametric parametric => parametric with { Appearance = stroke },
                            DesignGraphSeries.Scalar scalar => scalar with
                            {
                                Appearance = stroke, Function = Scalar(scalar.Function, Child($"series/{index}/function", owner), 1)
                            },
                            _ => throw new DesignRejection("Unknown graph series.")
                        };
                    })
                }),
                DesignTimeline timeline => Box(timeline, timeline with
                {
                    View = View(timeline.View, owner),
                    SharedRegions = Shared(timeline.SharedRegions, owner),
                    Channels = Map(timeline.Channels, (channel, index) => channel with
                    {
                        Appearance = Stroke(channel.Appearance, $"channels/{index}", owner),
                        Functions = channel.Functions is { } functions ? Map(functions, (entry, function) =>
                            entry with { Function = Scalar(entry.Function, Child($"channels/{index}/functions/{function}", owner), 1) }) : null
                    })
                }),
                _ => value
            };

            DesignValue Box<T>(T before, T after) =>
                EqualityComparer<T>.Default.Equals(before, after) ? value : new DesignLiteral<T>(after);
        }

        DesignValue Nested(DesignValue value, string path, DesignResourceUse owner) => Walk(value, Child(path, owner));

        ImmutableArray<DesignGradientStop> Stops(ImmutableArray<DesignGradientStop> stops, DesignResourceUse owner) =>
            Map(stops, (stop, index) => stop with { Color = Nested(stop.Color, $"stops/{index}/color", owner) });

        DesignPlotStroke Stroke(DesignPlotStroke stroke, string path, DesignResourceUse owner) =>
            stroke with { Brush = Nested(stroke.Brush, path + "/brush", owner) };

        DesignSharedRegions? Shared(DesignSharedRegions? shared, DesignResourceUse owner) => shared is null ? null : shared with
        {
            Channels = Map(shared.Channels, (channel, index) => channel with
            {
                Appearance = Stroke(channel.Appearance, $"sharedRegions/channels/{index}", owner),
                Functions = Map(channel.Functions, (function, region) =>
                    Scalar(function, Child($"sharedRegions/channels/{index}/functions/{region}", owner), 1))
            })
        };

        DesignScalarFunction Scalar(DesignScalarFunction function, DesignResourceUse owner, int depth)
        {
            if (depth > 64) { throw new DesignRejection("The scalar definition is too deeply nested."); }
            return function switch
            {
                DesignScalarFunction.Resource resource => resource with { Id = reference(resource.Id, owner) },
                DesignScalarFunction.Segment segment => segment with { Function = Scalar(segment.Function, owner, depth + 1) },
                DesignScalarFunction.Restriction restriction => restriction with { Function = Scalar(restriction.Function, owner, depth + 1) },
                DesignScalarFunction.Remap remap => remap with { Function = Scalar(remap.Function, owner, depth + 1) },
                DesignScalarFunction.Piecewise pieces => pieces with { Segments = Map(pieces.Segments, (piece, index) =>
                    Scalar(piece, Child($"segments/{index}", owner), depth + 1)) },
                _ => function
            };
        }

        DesignPlotView View(DesignPlotView view, DesignResourceUse owner) => view with
        {
            GridBrush = view.GridBrush is { } grid ? Nested(grid, "view/gridBrush", owner) : null,
            LabelBrush = view.LabelBrush is { } label ? Nested(label, "view/labelBrush", owner) : null
        };

        DesignVectorNode Node(DesignVectorNode node, DesignResourceUse owner) => node switch
        {
            DesignVectorGroup group => group with
                { Children = Map(group.Children, (child, index) => Node(child, Child($"children/{index}", owner))) },
            DesignVectorShape shape => shape with
            {
                Fill = shape.Fill is { } fill ? fill with { Brush = Nested(fill.Brush, "fill/brush", owner) } : null,
                Stroke = shape.Stroke is { } stroke ? stroke with { Brush = Nested(stroke.Brush, "stroke/brush", owner) } : null
            },
            _ => throw new DesignRejection("Unknown vector node.")
        };

        static DesignResourceUse Child(string path, DesignResourceUse owner) => owner with { Path = $"{owner.Path}/{path}" };
    }

    private static ImmutableArray<T> Map<T>(ImmutableArray<T> values, Func<T, int, T> rewrite)
    {
        ImmutableArray<T>.Builder? changes = null;
        for (int index = 0; index < values.Length; index++)
        {
            var updated = rewrite(values[index], index);
            if (EqualityComparer<T>.Default.Equals(values[index], updated)) { continue; }
            (changes ??= values.ToBuilder())[index] = updated;
        }
        return changes?.MoveToImmutable() ?? values;
    }
}
