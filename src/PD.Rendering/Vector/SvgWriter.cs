using System.Text;
using System.Xml;
using PD.Geometry;
using static PD.Rendering.Vector.SvgCurveExport;

namespace PD.Rendering.Vector;

internal sealed class SvgWriter(double tolerance)
{
    private const string Namespace = "http://www.w3.org/2000/svg";
    private readonly SvgCurveExport _curves = new(tolerance);
    private readonly Dictionary<VectorPaint, string> _paint = [];
    private readonly Queue<string> _clips = [];
    private XmlWriter _xml = null!;
    private int _elements, _ids;

    internal SvgExportResult Export(VectorAsset asset)
    {
        try
        {
            using var output = new LimitedWriter();
            using (XmlWriter xml = XmlWriter.Create(output, new XmlWriterSettings
            {
                OmitXmlDeclaration = true,
                NamespaceHandling = NamespaceHandling.OmitDuplicates
            }))
            {
                _xml = xml;
                Rect2D viewport = asset.Viewport;
                Element("svg");
                Attr("width", viewport.Width);
                Attr("height", viewport.Height);
                Attr("viewBox", Join(viewport.X, viewport.Y, viewport.Width, viewport.Height));
                // Reserve the root clip reference before its definition is written.
                string? rootClip = asset.Root.Clip is null ? null : NewId();
                WriteNodeAttributes(asset.Root, rootClip);
                Element("defs");
                WriteDefinitions(asset.Root, 1d, rootClip);
                _xml.WriteEndElement();
                foreach (VectorNode node in asset.Root.Children)
                {
                    WriteNode(node, Stretch(asset.Root.Transform));
                }
                _xml.WriteEndElement();
            }
            return new(output.ToString(), _curves.MaximumError, _curves.Approximated);
        }
        catch (ArithmeticException failure)
        {
            throw OutOfBudget(failure.Message);
        }
        catch (ArgumentException failure)
        {
            throw OutOfBudget(failure.Message);
        }
    }

    private void WriteDefinitions(VectorNode node, ExactBinary parent, string? rootClip = null)
    {
        ExactBinary stretch = parent * Stretch(node.Transform);
        if (node.Clip is VectorClip clip)
        {
            string id = rootClip ?? NewId();
            if (rootClip is null) { _clips.Enqueue(id); }
            Element("clipPath");
            Attr("id", id);
            WriteMatrix("transform", clip.ClipToLocal);
            Element("path");
            Attr("d", _curves.Path(clip.Path, stretch * Stretch(clip.ClipToLocal), fills: true));
            if (clip.Path.FillRule == FillRule.EvenOdd) { Attr("clip-rule", "evenodd"); }
            _xml.WriteEndElement();
            _xml.WriteEndElement();
        }

        if (node is VectorShape shape)
        {
            WritePaintDefinition(shape.Fill);
            WritePaintDefinition(shape.Stroke);
        }
        else
        {
            foreach (VectorNode child in ((VectorGroup)node).Children) { WriteDefinitions(child, stretch); }
        }
    }

    private void WritePaintDefinition(VectorPaint? paint)
    {
        if (paint is null || paint.Brush is SolidBrush || _paint.ContainsKey(paint)) { return; }
        IReadOnlyList<GradientStop> stops = paint.Brush is LinearGradientBrush line ? line.Stops :
            ((RadialGradientBrush)paint.Brush).Stops;
        if (paint.Interpolation == VectorGradientInterpolation.PremultipliedSrgb)
        {
            for (int i = 1; i < stops.Count; i++)
            {
                ColorRgba32 a = stops[i - 1].Color, b = stops[i].Color;
                if (a.Alpha != b.Alpha && (a.Red != b.Red || a.Green != b.Green || a.Blue != b.Blue))
                {
                    throw SvgNumbers.Unsupported("export of a premultiplied gradient with changing color and alpha");
                }
            }
        }

        string id = NewId();
        _paint.Add(paint, id);
        Element(paint.Brush is LinearGradientBrush ? "linearGradient" : "radialGradient");
        Attr("id", id);
        Attr("gradientUnits", "userSpaceOnUse");
        WriteMatrix("gradientTransform", paint.BrushToLocal);
        if (paint.Brush is LinearGradientBrush linear)
        {
            Attr("x1", linear.Start.X); Attr("y1", linear.Start.Y);
            Attr("x2", linear.End.X); Attr("y2", linear.End.Y);
        }
        else
        {
            var radial = (RadialGradientBrush)paint.Brush;
            Attr("cx", radial.Center.X); Attr("cy", radial.Center.Y); Attr("r", radial.Radius);
        }
        foreach (GradientStop stop in stops)
        {
            Element("stop");
            Attr("offset", stop.Offset);
            Attr("stop-color", Hex(stop.Color, includeAlpha: false));
            if (stop.Color.Alpha != 255) { Attr("stop-opacity", stop.Color.Alpha / 255d); }
            _xml.WriteEndElement();
        }
        _xml.WriteEndElement();
    }

    private void WriteNode(VectorNode node, ExactBinary parent)
    {
        ExactBinary stretch = parent * Stretch(node.Transform);
        string? clip = node.Clip is null ? null : _clips.Dequeue();
        if (node is VectorGroup group)
        {
            Element("g");
            WriteNodeAttributes(node, clip);
            foreach (VectorNode child in group.Children) { WriteNode(child, stretch); }
        }
        else
        {
            var shape = (VectorShape)node;
            Geometry(shape, stretch);
            WriteNodeAttributes(node, clip);
            WritePaint("fill", shape.Fill);
            WritePaint("stroke", shape.Stroke);
            if (shape.StrokeStyle is StrokeStyle stroke)
            {
                Attr("stroke-width", stroke.Width);
                Attr("stroke-linecap", stroke.Cap.ToString().ToLowerInvariant());
                Attr("stroke-linejoin", stroke.Join.ToString().ToLowerInvariant());
                Attr("stroke-miterlimit", stroke.MiterLimit);
            }
        }
        _xml.WriteEndElement();
    }

    private void Geometry(VectorShape shape, ExactBinary stretch)
    {
        switch (shape.Geometry)
        {
            case VectorGeometry.Rectangle rectangle:
                Rectangle(rectangle.Bounds);
                break;
            case VectorGeometry.RoundedRectangle rounded:
                Rectangle(rounded.Shape.Bounds);
                Attr("rx", rounded.Shape.CornerRadii.Width);
                Attr("ry", rounded.Shape.CornerRadii.Height);
                break;
            case VectorGeometry.Ellipse ellipse:
                Element("ellipse");
                Rect2D bounds = ellipse.Shape.Bounds;
                double rx = bounds.Width / 2, ry = bounds.Height / 2;
                double cx = bounds.X + rx, cy = bounds.Y + ry;
                ExactBinary error = ((ExactBinary)(cx - rx) - bounds.X).Abs() +
                    ((ExactBinary)(cy - ry) - bounds.Y).Abs() +
                    ((ExactBinary)(2 * rx) - bounds.Width).Abs() + ((ExactBinary)(2 * ry) - bounds.Height).Abs();
                if (error * stretch > tolerance || (bounds.Width > 0 && rx == 0) || (bounds.Height > 0 && ry == 0))
                {
                    throw OutOfBudget("Ellipse coordinates exceed the SVG numerical tolerance.");
                }
                _curves.RecordError(error * stretch);
                Attr("cx", cx); Attr("cy", cy); Attr("rx", rx); Attr("ry", ry);
                break;
            case VectorGeometry.Line line:
                Element("line");
                Attr("x1", line.Shape.Start.X); Attr("y1", line.Shape.Start.Y);
                Attr("x2", line.Shape.End.X); Attr("y2", line.Shape.End.Y);
                break;
            case VectorGeometry.Path path:
                Element("path");
                Attr("d", _curves.Path(path.Shape, stretch, shape.Fill is not null));
                if (path.Shape.FillRule == FillRule.EvenOdd) { Attr("fill-rule", "evenodd"); }
                break;
        }
    }

    private void Rectangle(Rect2D bounds)
    {
        Element("rect");
        Attr("x", bounds.X); Attr("y", bounds.Y);
        Attr("width", bounds.Width); Attr("height", bounds.Height);
    }

    private void WritePaint(string name, VectorPaint? value)
    {
        string paint = value?.Brush switch
        {
            null => "none",
            SolidBrush solid => Hex(solid.Color),
            _ => $"url(#{_paint[value]})"
        };
        Attr(name, paint);
        if (value is { Opacity: not 1 }) { Attr(name + "-opacity", value.Opacity); }
    }

    private void WriteNodeAttributes(VectorNode node, string? clip)
    {
        WriteMatrix("transform", node.Transform);
        if (node.Opacity != 1) { Attr("opacity", node.Opacity); }
        if (clip is not null) { Attr("clip-path", $"url(#{clip})"); }
    }

    private void WriteMatrix(string name, Affine2D value)
    {
        if (value != Affine2D.Identity)
        {
            Attr(name, $"matrix({Join(value.M11, value.M21, value.M12, value.M22, value.OffsetX, value.OffsetY)})");
        }
    }

    private void Element(string name)
    {
        if (++_elements > VectorAsset.MaximumNodes) { throw VectorAsset.Limit("SVG output element count"); }
        _xml.WriteStartElement(name, Namespace);
    }

    private void Attr(string name, double value) => Attr(name, Number(value));
    private void Attr(string name, string value) => _xml.WriteAttributeString(name, value);
    private string NewId() => FormattableString.Invariant($"pd{++_ids}");

    private static ExactBinary Stretch(Affine2D map) => ExactBinary.Max(
        ((ExactBinary)map.M11).Abs() + ((ExactBinary)map.M21).Abs(),
        ((ExactBinary)map.M12).Abs() + ((ExactBinary)map.M22).Abs());

    private static string Join(params double[] values) => string.Join(' ', values.Select(Number));

    private static string Hex(ColorRgba32 value, bool includeAlpha = true) => includeAlpha && value.Alpha != 255
        ? $"#{value.Red:x2}{value.Green:x2}{value.Blue:x2}{value.Alpha:x2}"
        : $"#{value.Red:x2}{value.Green:x2}{value.Blue:x2}";

    // All emitted names, numbers, and generated references are ASCII.
    private sealed class LimitedWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char[] buffer, int index, int count)
        {
            if (count > SvgAssetCodec.EncodedLimit - GetStringBuilder().Length)
            {
                throw VectorAsset.Limit("SVG output length");
            }
            base.Write(buffer, index, count);
        }
    }
}
