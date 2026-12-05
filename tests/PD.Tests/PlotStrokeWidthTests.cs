using System.Collections.Immutable;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Serialization;
using PD.Serialization.CSharp;
using SkiaSharp;
using static PD.Tests.ResourceAuthoringTests;

namespace PD.Tests;

[TestClass]
public sealed class PlotStrokeWidthTests
{
    // Maps the unit square to device x 20..120 and y 20..40, so the axes scale by 100 and 20.
    private static readonly Affine2D Plot = new(100, 0, 0, 20, 20, 20);

    [TestMethod]
    public void GeometryScopeKeepsStrokeWidthUniformUnderIndependentAxisScaling()
    {
        foreach (double scale in new[] { 1d, 2d })
        {
            using var bitmap = Render(scale, context =>
            {
                context.PushGeometryTransform(Plot);
                context.StrokePath(Square(), new SolidBrush(new(0, 0, 0)), new StrokeStyle(4));
                context.Pop();
            });
            double vertical = Coverage(bitmap, horizontal: true, at: 30 * scale, from: 10 * scale, to: 30 * scale);
            double horizontal = Coverage(bitmap, horizontal: false, at: 70 * scale, from: 10 * scale, to: 30 * scale);
            Assert.AreEqual(4 * scale, vertical, .15 * scale, $"Left edge at scale {scale}");
            Assert.AreEqual(4 * scale, horizontal, .15 * scale, $"Top edge at scale {scale}");
        }

        // The graph-coordinate path keeps its transformed pen, which follows each axis scale.
        using var scaled = Render(1, context =>
        {
            context.PushTransform(Plot);
            context.StrokePath(Square(), new SolidBrush(new(0, 0, 0)), new StrokeStyle(.04));
            context.Pop();
        });
        Assert.AreEqual(4, Coverage(scaled, horizontal: true, at: 30, from: 10, to: 30), .15);
        Assert.IsLessThan(2, Coverage(scaled, horizontal: false, at: 70, from: 10, to: 30));
    }

    [TestMethod]
    public void FixedScalarPlotsAndGradientsKeepDeviceWidthAndGeometrySpaceShaders()
    {
        var function = PiecewiseScalarFunction.FromKeyframes([new(0, .5), new(1, .5)]);
        foreach (double verticalScale in new[] { 20d, 200d })
        {
            var map = new Affine2D(100, 0, 0, verticalScale, 20, 30 - .5 * verticalScale);
            using var bitmap = Render(1, context =>
            {
                context.PushGeometryTransform(map);
                context.DrawScalarFunction(function, new(0, 1), new SolidBrush(new(0, 0, 0)), new StrokeStyle(3));
                context.Pop();
            });
            Assert.AreEqual(3, Coverage(bitmap, horizontal: false, at: 70, from: 20, to: 40), .15, $"Vertical scale {verticalScale}");
        }

        // The gradient runs from the left of the unit square to its right in geometry coordinates.
        var gradient = new LinearGradientBrush(new(0, 0), new(1, 0), [new(0, new(255, 0, 0)), new(1, new(0, 0, 255))]);
        using var painted = Render(1, context =>
        {
            context.PushGeometryTransform(Plot);
            context.StrokePath(Square(), gradient, new StrokeStyle(6));
            context.Pop();
        });
        var left = painted.GetPixel(20, 30);
        var right = painted.GetPixel(120, 30);
        Assert.IsGreaterThan(right.Red, left.Red);
        Assert.IsGreaterThan(left.Blue, right.Blue);
    }

    [TestMethod]
    public void GraphEditorUsesAGeometryScopeOnlyForFixedSeries()
    {
        var curve = new SegmentCurve2D(new(1, 1), new CubicBezierSegment2D(new(3, 7), new(6, 2), new(9, 8)));
        var brush = new SolidBrush(new(35, 104, 163));
        Assert.IsEmpty(Commands(new PlotAppearance(brush, new(.05))).OfType<DrawingCommand.GeometryTransform>());
        var fixedCommands = Commands(new PlotAppearance(brush, new(2)) { WidthMode = PlotStrokeWidthMode.Fixed });
        Assert.HasCount(1, fixedCommands.OfType<DrawingCommand.GeometryTransform>());
        Assert.ThrowsExactly<ArgumentException>(() => new GraphEditor().Series =
            [new ParametricGraphSeries("bad", curve, new PlotAppearance(brush, new(2)) { WidthMode = (PlotStrokeWidthMode)7 })]);

        DrawingCommand[] Commands(PlotAppearance appearance)
        {
            var dispatcher = new M6AuthoringTests.QueueDispatcher();
            var graph = new GraphEditor { Viewport = new(new(0, 10), new(0, 10)), Series = [new ParametricGraphSeries("a", curve, appearance)] };
            using var tree = new VisualTree(dispatcher) { Root = new ControlRoot { Content = graph } };
            return tree.Update(new(500, 360)).Commands.Commands.ToArray();
        }
    }

    [TestMethod]
    public void FixedStrokesUseVersionSixAndEmitWidthModeOnlyWhenPresent()
    {
        var registry = DesignControlRegistry.CreateApplicationCatalog();
        var codec = new DesignDocumentCodec(registry);
        var graphCoordinates = Document(PlotStrokeWidthMode.GraphCoordinates);
        var fixedWidth = Document(PlotStrokeWidthMode.Fixed);

        string earlier = Write(graphCoordinates);
        Assert.IsFalse(earlier.Contains("\"version\": 6", StringComparison.Ordinal));
        Assert.IsFalse(earlier.Contains("widthMode", StringComparison.Ordinal));
        string current = Write(fixedWidth);
        StringAssert.Contains(current, "\"version\": 6");
        StringAssert.Contains(current, "\"widthMode\"");
        Assert.ThrowsExactly<DesignAuthoringException>(() => codec.Write(Stream.Null, fixedWidth, DesignDocumentFormatVersion.Version5));

        var reopened = codec.Read(new MemoryStream(Encoding.UTF8.GetBytes(current)));
        var series = ((DesignGraph)reopened.ResourceLibrary.Values.Single().Value.LiteralValue!).Series.Single();
        Assert.AreEqual(PlotStrokeWidthMode.Fixed, series.Appearance.WidthMode);
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(2.5), BitConverter.DoubleToInt64Bits(series.Appearance.Stroke.Width));
        Assert.AreEqual(current, Write(reopened));

        var generator = new CSharpFormGenerator(registry);
        foreach (var style in Enum.GetValues<CSharpFormSourceStyle>())
        {
            var options = new CSharpFormOptions("Strokes") { SourceStyle = style };
            Assert.IsFalse(Source(graphCoordinates, options).Contains("WidthMode", StringComparison.Ordinal));
            StringAssert.Contains(Source(fixedWidth, options), "WidthMode = global::PD.Controls.PlotStrokeWidthMode.Fixed");
        }

        string Write(DesignDocument document)
        {
            using var stream = new MemoryStream();
            codec.Write(stream, document);
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        string Source(DesignDocument document, CSharpFormOptions options) => Encoding.UTF8.GetString(generator.Generate(document, options)
            .Files.First(file => file.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal)).Bytes.AsSpan());
    }

    [TestMethod]
    public void NewSeriesDefaultToFixedAndTheModeSelectorSwitchesInOneStep()
    {
        using var scene = new Scene(new Size2D(1600, 1400));
        scene.Call("CreateResource", DesignResourceKind.Graph, null);
        scene.Publish();
        var host = scene.Field<Border>("_editorHost");
        scene.Press(host, "Add series");
        Assert.AreEqual(PlotStrokeWidthMode.Fixed, Stroke().WidthMode);
        Assert.AreEqual(2d, Stroke().Stroke.Width);
        Assert.IsTrue(Descendants(host).OfType<TextBlock>().Any(text => text.Text == "Stroke width (display units)"));

        var mode = Descendants(host).OfType<ComboBox>().Single(combo => combo.AccessibleName == "Stroke width mode");
        Assert.AreEqual(0, mode.SelectedIndex);
        mode.SelectedIndex = 1;
        scene.Publish();
        Assert.AreEqual(PlotStrokeWidthMode.GraphCoordinates, Stroke().WidthMode);
        Assert.AreEqual(.06, Stroke().Stroke.Width, 1e-12);
        Assert.IsTrue(Descendants(host).OfType<TextBlock>().Any(text => text.Text == "Stroke width (graph units)"));
        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        scene.Publish();
        Assert.AreEqual(PlotStrokeWidthMode.Fixed, Stroke().WidthMode);
        Assert.AreEqual(0, mode.SelectedIndex);

        DesignPlotStroke Stroke() =>
            ((DesignGraph)scene.Session.Document.ResourceLibrary.Values.Single().Value.LiteralValue!).Series[0].Appearance;
    }

    private static DesignDocument Document(PlotStrokeWidthMode mode)
    {
        Guid graphId = new("6f0a6c2e-23a4-4d6f-9c18-2b5d1c3e7a10");
        var paint = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new SolidBrush(new(80, 130, 200))), new(2.5)) { WidthMode = mode };
        var curve = new SegmentCurve2D(new(1, 1), new CubicBezierSegment2D(new(3, 7), new(6, 2), new(9, 8)));
        var view = new DesignPlotView(new(new(0, 10), new(0, 10)), null, null, null, null);
        var graph = BuiltInDesignControls.Empty("pd.graph-editor") with { Id = new("0b7b8ad2-2f0c-4a2f-8f6f-63a1d6d4c9b1"), PlotResourceId = graphId };
        var root = BuiltInDesignControls.Empty("pd.canvas") with { Id = new("9f6d3c51-8d0b-4c41-a9c5-0f2cf1c1a2d4"),
            Children = [new("children", graph, BuiltInDesignControls.EmptyValues)] };
        return new DesignDocument(new("d43b9b7e-1f6a-4f9e-8d8c-7a0e5a3c2b11"), new(new("5a2e1d0c-3b4f-4e6a-9d8c-1b2a3c4d5e6f"),
            "StrokeForm", new(640, 480), root, BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues)
        {
            ResourceLibrary = ImmutableDictionary<Guid, DesignResource>.Empty.Add(graphId, new(graphId, "Graph", DesignResourceKind.Graph,
                new DesignLiteral<DesignGraph>(new(view, [new DesignGraphSeries.Parametric("series", paint, curve)]))))
        };
    }

    private static Path2D Square() => new([new(new(0, 0), [new LinePathSegment2D(new(1, 0)), new LinePathSegment2D(new(1, 1)),
        new LinePathSegment2D(new(0, 1))], isClosed: true)]);

    private static SKBitmap Render(double scale, Action<DrawingContext> draw)
    {
        var context = new DrawingContext();
        draw(context);
        var bitmap = new SKBitmap((int)(160 * scale), (int)(80 * scale));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        DrawingReplay.Run(canvas, context.Finish(), Affine2D.Identity, scale);
        return bitmap;
    }

    // Sums antialiased coverage across a scan line, which approximates the stroke thickness in pixels.
    private static double Coverage(SKBitmap bitmap, bool horizontal, double at, double from, double to)
    {
        double sum = 0;
        for (int i = (int)from; i < (int)to; i++)
        {
            sum += (horizontal ? bitmap.GetPixel(i, (int)at) : bitmap.GetPixel((int)at, i)).Alpha / 255d;
        }
        return sum;
    }
}
