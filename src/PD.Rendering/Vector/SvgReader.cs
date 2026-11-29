using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using PD.Geometry;
using PD.Rendering.Images;

namespace PD.Rendering.Vector;

internal sealed class SvgReader
{
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string Identity = "id";
    private const string NodeAttributes = "transform opacity clip-path";
    private const string PaintAttributes = "fill stroke fill-rule fill-opacity stroke-opacity stroke-width stroke-linecap stroke-linejoin stroke-miterlimit color color-interpolation";
    private readonly Dictionary<string, Gradient> _gradients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, VectorClip> _clips = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private int _operations;

    internal VectorAsset Import(XElement root) => Located<VectorAsset>(root, () =>
    {
        if (root.Name != XName.Get("svg", SvgNamespace))
        {
            throw SvgNumbers.Invalid("Expected an SVG namespace root element.");
        }
        Attributes(root, $"width height viewBox preserveAspectRatio version {PaintAttributes} {NodeAttributes}");
        foreach (XElement element in root.DescendantsAndSelf())
        {
            if (element.Name.NamespaceName != SvgNamespace) { throw At(element, SvgNumbers.Unsupported(element.Name.ToString())); }
            if (Get(element, Identity) is string id && (!ValidId(id) || !_ids.Add(id)))
            {
                throw At(element, SvgNumbers.Invalid("An SVG id is invalid or duplicated."));
            }
        }

        foreach (XElement definitions in root.Elements("{" + SvgNamespace + "}defs"))
        {
            Located(definitions, () =>
            {
                Attributes(definitions, "");
                foreach (XElement item in Children(definitions))
                {
                    Located(item, () =>
                    {
                        string id = Get(item, Identity) ?? throw SvgNumbers.Invalid("A definition requires an id.");
                        switch (item.Name.LocalName)
                        {
                            case "linearGradient":
                            case "radialGradient":
                                _gradients.Add(id, ReadGradient(item));
                                break;
                            case "clipPath":
                                _clips.Add(id, ReadClip(item));
                                break;
                            default:
                                throw SvgNumbers.Unsupported(item.Name.LocalName);
                        }
                        return true;
                    });
                }
                return true;
            });
        }

        Rect2D? viewBox = null;
        if (Get(root, "viewBox") is string value)
        {
            var numbers = new SvgNumbers(value);
            viewBox = new Rect2D(numbers.Number(), numbers.Number(true), numbers.Number(true), numbers.Number(true));
            numbers.End();
        }
        double width = Length(root, "width", viewBox?.Width ?? 0);
        double height = Length(root, "height", viewBox?.Height ?? 0);
        if (width <= 0 || height <= 0 || viewBox is { Width: 0 } or { Height: 0 })
        {
            throw SvgNumbers.Invalid("SVG requires a positive viewport and viewBox dimensions.");
        }

        Rect2D viewport = new(0, 0, width, height);
        Rect2D authored = viewBox ?? viewport;
        string aspect = Get(root, "preserveAspectRatio") ?? "xMidYMid meet";
        Rect2D fitted = aspect switch
        {
            "none" => viewport,
            "xMidYMid" or "xMidYMid meet" => AssetPlacement.Contain(authored.Width, authored.Height, viewport),
            _ => throw SvgNumbers.Unsupported($"preserveAspectRatio {aspect}")
        };
        Affine2D map = Affine2D.CreateTranslation(-authored.X, -authored.Y)
            .Then(Affine2D.CreateScale(fitted.Width / authored.Width, fitted.Height / authored.Height))
            .Then(Affine2D.CreateTranslation(fitted.X, fitted.Y));
        Style style = ReadStyle(root, Style.Default);
        var nodes = new List<VectorNode>();
        foreach (XElement child in Children(root))
        {
            if (child.Name.LocalName == "defs") { continue; }
            if (ReadNode(child, style) is { } node) { nodes.Add(node); }
        }
        Affine2D transform = map.Then(SvgGeometryReader.Transform(Get(root, "transform")));
        return new(viewport, new VectorGroup(nodes.ToArray(), transform, Opacity(root, "opacity", 1), Clip(root)));
    });

    private VectorNode? ReadNode(XElement element, Style inherited) => Located<VectorNode?>(element, () =>
    {
        string kind = element.Name.LocalName;
        if (kind is "title" or "desc")
        {
            Attributes(element, "");
            if (element.HasElements) { throw SvgNumbers.Unsupported($"nested content in {kind}"); }
            return null;
        }
        Style style = ReadStyle(element, inherited);
        Affine2D map = SvgGeometryReader.Transform(Get(element, "transform"));
        double opacity = Opacity(element, "opacity", 1);
        VectorClip? clip = Clip(element);
        if (kind == "g")
        {
            Attributes(element, $"{NodeAttributes} {PaintAttributes}");
            var children = new List<VectorNode>();
            foreach (XElement child in Children(element))
            {
                if (ReadNode(child, style) is { } node) { children.Add(node); }
            }
            return new VectorGroup(children.ToArray(), map, opacity, clip);
        }

        VectorGeometry geometry = Geometry(element, style.Rule, $"{NodeAttributes} {PaintAttributes}");
        VectorPaint? fill = Paint(style.Fill, style.FillOpacity, style.Color, geometry);
        VectorPaint? stroke = Paint(style.Stroke, style.StrokeOpacity, style.Color, geometry);
        if (style.StrokeWidth == 0) { stroke = null; }
        StrokeStyle? strokeStyle = stroke is null ? null : new(style.StrokeWidth, style.Cap, style.Join, style.Miter);
        return new VectorShape(geometry, fill, stroke, strokeStyle, map, opacity, clip);
    });

    private VectorGeometry Geometry(XElement element, FillRule rule, string allowed)
    {
        if (Children(element).Any()) { throw SvgNumbers.Unsupported($"children of {element.Name.LocalName}"); }
        string kind = element.Name.LocalName;
        string parameters = kind switch
        {
            "rect" => "x y width height rx ry",
            "ellipse" => "cx cy rx ry",
            "circle" => "cx cy r",
            "line" => "x1 y1 x2 y2",
            "polygon" or "polyline" => "points",
            "path" => "d",
            _ => throw SvgNumbers.Unsupported(kind)
        };
        Attributes(element, $"{allowed} {parameters}");
        switch (kind)
        {
            case "rect":
                Rect2D bounds = new(Length(element, "x"), Length(element, "y"),
                    Dimension(element, "width"), Dimension(element, "height"));
                double? rx = Get(element, "rx") is null ? null : Dimension(element, "rx");
                double? ry = Get(element, "ry") is null ? null : Dimension(element, "ry");
                double x = Math.Min(rx ?? ry ?? 0, bounds.Width / 2), y = Math.Min(ry ?? rx ?? 0, bounds.Height / 2);
                return x == 0 || y == 0 ? new VectorGeometry.Rectangle(bounds) :
                    new VectorGeometry.RoundedRectangle(new(bounds, new(x, y)));
            case "ellipse":
            case "circle":
                double rX = Dimension(element, kind == "circle" ? "r" : "rx");
                double rY = kind == "circle" ? rX : Dimension(element, "ry");
                return new VectorGeometry.Ellipse(new(new(Length(element, "cx") - rX,
                    Length(element, "cy") - rY, 2 * rX, 2 * rY)));
            case "line":
                return new VectorGeometry.Line(new(new(Length(element, "x1"), Length(element, "y1")),
                    new(Length(element, "x2"), Length(element, "y2"))));
            case "path":
                return new VectorGeometry.Path(SvgGeometryReader.Path(Get(element, "d") ?? "", rule, ref _operations));
            default:
                return new VectorGeometry.Path(SvgGeometryReader.Points(Get(element, "points") ?? "",
                    kind == "polygon", rule, ref _operations));
        }
    }

    private VectorClip ReadClip(XElement element)
    {
        Attributes(element, "clipPathUnits transform clip-rule");
        if (Get(element, "clipPathUnits") is not (null or "userSpaceOnUse"))
        {
            throw SvgNumbers.Unsupported("clipPath units other than userSpaceOnUse");
        }
        XElement[] items = Children(element).Take(2).ToArray();
        if (items.Length != 1) { throw SvgNumbers.Unsupported("a clipPath with other than one geometry"); }
        XElement child = items[0];
        return Located(child, () =>
        {
            FillRule rule = Rule(Get(child, "clip-rule") ?? Get(element, "clip-rule"), FillRule.NonZero);
            VectorGeometry geometry = Geometry(child, rule, "transform clip-rule");
            Affine2D transform = SvgGeometryReader.Transform(Get(child, "transform"))
                .Then(SvgGeometryReader.Transform(Get(element, "transform")));
            return new VectorClip(ClipPath(geometry, rule), transform);
        });
    }

    private static Path2D ClipPath(VectorGeometry geometry, FillRule rule)
    {
        switch (geometry)
        {
            case VectorGeometry.Path path: return path.Shape;
            case VectorGeometry.Line: return new([], rule);
            case VectorGeometry.Ellipse ellipse:
                Rect2D e = ellipse.Shape.Bounds;
                if (e.Width == 0 || e.Height == 0) { return new([], rule); }
                Point2D left = new(e.X, e.Y + e.Height / 2), right = new(e.Right, left.Y);
                return new([new(left, [new EllipticalArcSegment2D(right, e.Width / 2, e.Height / 2, 0, false, true),
                    new EllipticalArcSegment2D(left, e.Width / 2, e.Height / 2, 0, false, true)], true)], rule);
        }
        var rectangle = geometry as VectorGeometry.Rectangle;
        var rounded = geometry as VectorGeometry.RoundedRectangle;
        Rect2D r = rectangle?.Bounds ?? rounded!.Shape.Bounds;
        if (r.Width == 0 || r.Height == 0) { return new([], rule); }
        if (rounded is null)
        {
            return new([new(new(r.X, r.Y), [Line(r.Right, r.Y), Line(r.Right, r.Bottom), Line(r.X, r.Bottom)], true)], rule);
        }

        Size2D radius = rounded.Shape.CornerRadii;
        Point2D start = new(r.X + radius.Width, r.Y);
        return new([new(start, [Line(r.Right - radius.Width, r.Y), Arc(r.Right, r.Y + radius.Height),
            Line(r.Right, r.Bottom - radius.Height), Arc(r.Right - radius.Width, r.Bottom),
            Line(r.X + radius.Width, r.Bottom), Arc(r.X, r.Bottom - radius.Height),
            Line(r.X, r.Y + radius.Height), Arc(start.X, start.Y)], true)], rule);

        static LinePathSegment2D Line(double x, double y) => new(new(x, y));
        EllipticalArcSegment2D Arc(double x, double y) => new(new(x, y), radius.Width, radius.Height, 0, false, true);
    }

    private Gradient ReadGradient(XElement element)
    {
        bool radial = element.Name.LocalName == "radialGradient";
        string coordinates = radial ? "cx cy r fx fy fr" : "x1 y1 x2 y2";
        Attributes(element, $"gradientUnits gradientTransform spreadMethod color color-interpolation {coordinates}");
        EnsureSrgb(Get(element, "color-interpolation"));
        if (Get(element, "spreadMethod") is not (null or "pad")) { throw SvgNumbers.Unsupported("gradient spread other than pad"); }
        bool box = Get(element, "gradientUnits") switch
        {
            null or "objectBoundingBox" => true,
            "userSpaceOnUse" => false,
            string value => throw SvgNumbers.Unsupported($"gradient units {value}")
        };
        List<GradientStop> stops = [];
        ColorRgba32 current = Color(Get(element, "color") ?? "black");
        foreach (XElement stop in Children(element))
        {
            Located(stop, () =>
            {
                if (stop.Name.LocalName != "stop" || Children(stop).Any())
                {
                    throw SvgNumbers.Unsupported("gradient children other than empty stop elements");
                }
                Attributes(stop, "offset stop-color stop-opacity color");
                if (stops.Count >= VectorAsset.MaximumStops) { throw VectorAsset.Limit("gradient stops"); }
                double offset = Math.Clamp(SvgNumbers.Fraction(Get(stop, "offset") ?? "0"), 0, 1);
                if (stops.Count > 0 && offset <= stops[^1].Offset)
                {
                    throw SvgNumbers.Unsupported("gradient stops with overlapping or descending offsets");
                }
                string value = Get(stop, "stop-color") ?? "black";
                ColorRgba32 color = value == "currentColor" ? Get(stop, "color") is string local ? Color(local) : current : Color(value);
                stops.Add(new(offset, WithOpacity(color, Opacity(stop, "stop-opacity", 1))));
                return true;
            });
        }
        Affine2D transform = SvgGeometryReader.Transform(Get(element, "gradientTransform"));
        double a = Coordinate(radial ? "cx" : "x1", radial ? 0.5 : 0);
        double b = Coordinate(radial ? "cy" : "y1", radial ? 0.5 : 0);
        double c = Coordinate(radial ? "r" : "x2", radial ? 0.5 : 1);
        double d = radial ? 0 : Coordinate("y2", 0);
        if (radial && (c < 0 || Coordinate("fr", 0) != 0 || Coordinate("fx", a) != a || Coordinate("fy", b) != b))
        {
            throw SvgNumbers.Unsupported("a radial gradient with invalid radius or a distinct focus");
        }
        DrawingBrush brush = stops.Count == 0 ? new SolidBrush(default) :
            stops.Count == 1 || (radial ? c == 0 : a == c && b == d) ? new SolidBrush(stops[^1].Color) :
            radial ? new RadialGradientBrush(new(a, b), c, stops.ToArray()) :
            new LinearGradientBrush(new(a, b), new(c, d), stops.ToArray());
        return new(brush, box, transform);

        double Coordinate(string name, double fallback)
        {
            if (Get(element, name) is not string attribute)
            {
                if (!box && (name is "cx" or "cy" or "r" or "x2")) { throw SvgNumbers.Unsupported($"implicit user-space percentage for {name}"); }
                return fallback;
            }
            return box ? SvgNumbers.Fraction(attribute) : SvgNumbers.Scalar(attribute, allowPixels: true);
        }
    }

    private VectorPaint? Paint(string value, double opacity, ColorRgba32 current, VectorGeometry geometry)
    {
        if (value == "none") { return null; }
        if (value.StartsWith("url", StringComparison.Ordinal))
        {
            string id = Reference(value);
            if (!_gradients.TryGetValue(id, out Gradient? gradient))
            {
                throw SvgNumbers.Invalid($"Unknown local gradient '{id}'.");
            }
            Affine2D map = gradient.Transform;
            if (gradient.Box)
            {
                Rect2D bounds = geometry switch
                {
                    VectorGeometry.Rectangle rectangle => rectangle.Bounds,
                    VectorGeometry.RoundedRectangle rounded => rounded.Shape.Bounds,
                    VectorGeometry.Ellipse ellipse => ellipse.Shape.Bounds,
                    _ => throw SvgNumbers.Unsupported("object-bounding-box gradient on this geometry")
                };
                if (bounds.Width == 0 || bounds.Height == 0) { return null; }
                map = map.Then(Affine2D.CreateScale(bounds.Width, bounds.Height))
                    .Then(Affine2D.CreateTranslation(bounds.X, bounds.Y));
            }
            return new(gradient.Brush, map, opacity, VectorGradientInterpolation.StraightSrgb);
        }
        return new(new SolidBrush(value == "currentColor" ? current : Color(value)), opacity: opacity);
    }

    private VectorClip? Clip(XElement element)
    {
        string? value = Get(element, "clip-path");
        if (value is null or "none") { return null; }
        string id = Reference(value);
        return _clips.TryGetValue(id, out VectorClip? clip) ? clip : throw SvgNumbers.Invalid($"Unknown local clip path '{id}'.");
    }

    private static Style ReadStyle(XElement element, Style parent)
    {
        EnsureSrgb(Get(element, "color-interpolation"));
        return new(Get(element, "fill") ?? parent.Fill, Get(element, "stroke") ?? parent.Stroke,
            Rule(Get(element, "fill-rule"), parent.Rule), Opacity(element, "fill-opacity", parent.FillOpacity),
            Opacity(element, "stroke-opacity", parent.StrokeOpacity), Dimension(element, "stroke-width", parent.StrokeWidth),
            Get(element, "stroke-linecap") switch
            {
                null => parent.Cap, "butt" => StrokeCap.Butt, "round" => StrokeCap.Round, "square" => StrokeCap.Square,
                string value => throw SvgNumbers.Unsupported($"stroke cap {value}")
            },
            Get(element, "stroke-linejoin") switch
            {
                null => parent.Join, "miter" => StrokeJoin.Miter, "round" => StrokeJoin.Round, "bevel" => StrokeJoin.Bevel,
                string value => throw SvgNumbers.Unsupported($"stroke join {value}")
            },
            Length(element, "stroke-miterlimit", parent.Miter) is double miter && miter >= 1 ? miter :
                throw SvgNumbers.Invalid("An SVG miter limit must be at least one."),
            Get(element, "color") is string current and not "currentColor" ? Color(current) : parent.Color);
    }

    private static void EnsureSrgb(string? interpolation)
    {
        if (interpolation is not (null or "auto" or "sRGB"))
        {
            throw SvgNumbers.Unsupported($"color interpolation {interpolation}");
        }
    }

    private static FillRule Rule(string? rule, FillRule inherited) => rule switch
    {
        null => inherited, "nonzero" => FillRule.NonZero, "evenodd" => FillRule.EvenOdd,
        _ => throw SvgNumbers.Unsupported($"fill or clip rule {rule}")
    };

    private static ColorRgba32 Color(string value)
    {
        if (value == "transparent") { return default; }
        if (value.StartsWith('#'))
        {
            string hex = value[1..];
            if (hex.Length is 3 or 4) { hex = string.Concat(hex.Select(c => new string(c, 2))); }
            if (hex.Length is not (6 or 8) || !uint.TryParse(hex, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out uint color)) { throw SvgNumbers.Invalid("Invalid SVG hex color."); }
            if (hex.Length == 6) { color = color << 8 | 255; }
            return new((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);
        }
        if (value.StartsWith("rgb(", StringComparison.Ordinal) && value.EndsWith(')'))
        {
            string[] components = value[4..^1].Split(',');
            if (components.Length != 3) { throw SvgNumbers.Unsupported("non-comma SVG rgb color"); }
            return new(Component(components[0]), Component(components[1]), Component(components[2]));
        }
        if (value.All(char.IsAsciiLetter) && Enum.TryParse(value, true, out System.Drawing.KnownColor known) &&
            Enum.IsDefined(known))
        {
            System.Drawing.Color named = System.Drawing.Color.FromKnownColor(known);
            if (!named.IsSystemColor) { return new(named.R, named.G, named.B, named.A); }
        }
        throw SvgNumbers.Unsupported($"paint '{value}'");

        static byte Component(string text) => (byte)Math.Round(Math.Clamp(text.TrimEnd().EndsWith('%')
            ? SvgNumbers.Fraction(text) * 255 : SvgNumbers.Scalar(text), 0, 255), MidpointRounding.AwayFromZero);
    }

    private static ColorRgba32 WithOpacity(ColorRgba32 color, double opacity) => new(color.Red, color.Green,
        color.Blue, (byte)Math.Round(color.Alpha * opacity, MidpointRounding.AwayFromZero));

    private static string Reference(string value)
    {
        if (!value.StartsWith("url(#", StringComparison.Ordinal) || !value.EndsWith(')') || !ValidId(value[5..^1]))
        {
            throw SvgNumbers.Unsupported("non-local or invalid paint/clip reference");
        }
        return value[5..^1];
    }

    private static bool ValidId(string value) => value.Length is > 0 and <= 128 &&
        (char.IsAsciiLetter(value[0]) || value[0] == '_') &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.');

    private static IEnumerable<XElement> Children(XElement element)
    {
        foreach (XNode child in element.Nodes())
        {
            if (child is XElement item) { yield return item; }
            else if (child is XText text && !string.IsNullOrWhiteSpace(text.Value))
            {
                throw At(element, SvgNumbers.Unsupported("text inside drawing elements"));
            }
        }
    }

    private static void Attributes(XElement element, string supported)
    {
        string[] attributes = supported.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (XAttribute attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration) { continue; }
            if (attribute.Name.NamespaceName.Length != 0 ||
                (attribute.Name.LocalName != Identity && !attributes.Contains(attribute.Name.LocalName, StringComparer.Ordinal)))
            {
                throw SvgNumbers.Unsupported($"attribute {attribute.Name}");
            }
        }
    }

    private static string? Get(XElement element, string name) => element.Attribute(name)?.Value.Trim();

    private static double Length(XElement element, string name, double fallback = 0) =>
        Get(element, name) is string value ? SvgNumbers.Scalar(value, allowPixels: true) : fallback;

    private static double Dimension(XElement element, string name, double fallback = 0)
    {
        double length = Length(element, name, fallback);
        if (length < 0) { throw SvgNumbers.Invalid($"SVG {name} must be nonnegative."); }
        return length;
    }

    private static double Opacity(XElement element, string name, double fallback) =>
        Get(element, name) is string value ? Math.Clamp(SvgNumbers.Fraction(value), 0, 1) : fallback;

    private static T Located<T>(XElement element, Func<T> read)
    {
        try { return read(); }
        catch (AssetException failure) when (failure.LineNumber == 0) { throw At(element, failure); }
        catch (ArgumentException failure) { throw At(element, SvgNumbers.Invalid(failure.Message)); }
        catch (ArithmeticException failure) { throw At(element, SvgNumbers.Invalid(failure.Message)); }
    }

    private static AssetException At(XElement element, AssetException failure)
    {
        var location = (IXmlLineInfo)element;
        return new(failure.Failure, failure.Message, location.LineNumber, location.LinePosition, failure);
    }

    private sealed record Gradient(DrawingBrush Brush, bool Box, Affine2D Transform);

    private sealed record Style(string Fill, string Stroke, FillRule Rule, double FillOpacity, double StrokeOpacity,
        double StrokeWidth, StrokeCap Cap, StrokeJoin Join, double Miter, ColorRgba32 Color)
    {
        internal static readonly Style Default = new("black", "none", FillRule.NonZero, 1, 1, 1,
            StrokeCap.Butt, StrokeJoin.Miter, 4, new ColorRgba32(0, 0, 0));
    }
}
