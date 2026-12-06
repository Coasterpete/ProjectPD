using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using PD.Rendering.Vector;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Tests;

[TestClass]
public sealed class DesignerPersistenceTests
{
    private static readonly DesignControlRegistry Registry = DesignControlRegistry.CreateBuiltIn();
    private static readonly ImmutableDictionary<string, DesignValue> Values = ImmutableDictionary<string, DesignValue>.Empty;
    private static readonly ImmutableDictionary<string, string> Strings = ImmutableDictionary<string, string>.Empty;
    private static readonly DesignDocumentCodec Codec = new(Registry);

    [TestMethod]
    public void RoundTripPreservesOrderAndExactAuthoredValues()
    {
        var button = Element("pd.button", "submit") with
        {
            EventHandlers = Strings.Add("activated", "OnSubmit"),
            Properties = Values.Add("is-enabled", new DesignLiteral<bool>(true))
                .Add("width", new DesignLiteral<double?>(null))
                .Add("layout.canvas.left", new DesignLiteral<double>(-0d))
                .Add("layout.canvas.top", new DesignLiteral<double>(double.Epsilon))
                .Add("background", new DesignResourceReference("accent"))
        };
        var second = Element("pd.text-block", "label") with
        {
            Properties = Values.Add("text", new DesignLiteral<string>("Résumé \U0001F3A2 \"\\"))
        };
        var document = Document(Element("pd.canvas") with { Children = [Edge(button), Edge(second)] }) with
        {
            Resources = Values.Add("maximum", new DesignLiteral<double>(double.MaxValue))
                .Add("smallest", new DesignLiteral<long>(long.MinValue))
                .Add("unsigned", new DesignLiteral<ulong>(ulong.MaxValue))
                .Add("accent", new DesignLiteral<DrawingBrush>(new SolidBrush(new(1, 2, 3))))
        };

        var data = Save(document);
        var result = Load(data);
        CollectionAssert.AreEqual(data, Save(result));
        Assert.AreEqual(document.Id, result.Id);
        Assert.AreEqual(document.Window.Id, result.Window.Id);
        var first = result.Window.Content!.Children[0].Element;
        Assert.AreEqual(button.Id, first.Id);
        Assert.AreEqual(second.Id, result.Window.Content.Children[1].Element.Id);
        Assert.AreEqual("children", result.Window.Content.Children[0].SlotId);
        Assert.AreEqual("OnSubmit", first.EventHandlers["activated"]);
        Assert.AreEqual(result.Window.Content.Children[1].Element.Properties["text"], second.Properties["text"]);
        Assert.AreEqual(new DesignResourceReference("accent"), first.Properties["background"]);
        Assert.AreEqual(new DesignLiteral<double?>(null), first.Properties["width"]);
        Assert.AreEqual(new DesignLiteral<bool>(true), first.Properties["is-enabled"]);
        Assert.IsFalse(first.Properties.ContainsKey("is-tab-stop"));
        Assert.AreEqual(long.MinValue, BitConverter.DoubleToInt64Bits(((DesignLiteral<double>)first.Properties["layout.canvas.left"]).Value));
        Assert.AreEqual(1L, BitConverter.DoubleToInt64Bits(((DesignLiteral<double>)first.Properties["layout.canvas.top"]).Value));
        Assert.AreEqual(document.Resources["maximum"], result.Resources["maximum"]);
        Assert.AreEqual(document.Resources["smallest"], result.Resources["smallest"]);
        Assert.AreEqual(document.Resources["unsigned"], result.Resources["unsigned"]);
    }

    [TestMethod]
    public void GeometryAndSharedResourcesSurviveSaveLoadAndGeneration()
    {
        var definition = new SplineDefinition(2, [0, 0, 0, 1, 1, 1], [1, 0.5, 2]);
        var spline = new SplineCurve2D(definition, [new(1, 1), new(3, 8), new(9, 1)]);
        var periodic = new SplineCurve2D(SplineDefinition.UniformPeriodic(4, 2),
            [new(0, 0), new(4, 0), new(4, 4), new(0, 4)]);
        var catmull = new CatmullRomCurve2D([new(0, 0), new(4, 1), new(10, 2)]);
        var arc = new CircularArc2D(new(2, 2), 1, 0, 0.25);
        var path = new Path2D([
            new(new(0, 0), [new QuadraticBezierSegment2D(new(0.5, 2), new(1, 1)),
                new CurvePathSegment2D(spline), new EllipticalArcSegment2D(new(0, 0), 7, 5, 0, false, true)], true),
            new(periodic.Start, [new CurvePathSegment2D(periodic)], true),
            new(catmull.Start, [new CurvePathSegment2D(catmull)]),
            new(arc.Start, [new CurvePathSegment2D(arc)])
        ], FillRule.EvenOdd);
        var asset = new VectorAsset(new(0, 0, 12, 12), new([
            new VectorShape(new VectorGeometry.Path(path), stroke: new(new SolidBrush(new(1, 2, 3))),
                strokeStyle: new(1, StrokeCap.Round), transform: Affine2D.CreateScale(2, 1))
        ]));
        var vector = Element("pd.vector-view", "diagram") with { Properties = Values.Add("source", new DesignResourceReference("asset")) };
        var document = Document(Element("pd.stack-panel") with
        {
            Children = [Edge(vector), Edge(vector with { Id = Guid.NewGuid(), Name = null })]
        }) with { Resources = Values.Add("asset", new DesignLiteral<VectorAsset>(asset)) };

        var bytes = Save(document);
        var restored = Load(bytes);
        CollectionAssert.AreEqual(bytes, Save(restored));
        var decoded = ((DesignLiteral<VectorAsset>)restored.Resources["asset"]).Value;
        var restoredPath = ((VectorGeometry.Path)((VectorShape)decoded.Root.Children[0]).Geometry).Shape;
        var restoredSpline = (SplineCurve2D)((CurvePathSegment2D)restoredPath.Contours[0].Segments[1]).Curve;
        Assert.AreEqual(FillRule.EvenOdd, restoredPath.FillRule);
        CollectionAssert.AreEqual(definition.Knots.ToArray(), restoredSpline.Definition.Knots.ToArray());
        CollectionAssert.AreEqual(definition.Weights.ToArray(), restoredSpline.Definition.Weights.ToArray());
        Assert.AreEqual(spline.Evaluate(0.9375).Position, restoredSpline.Evaluate(0.9375).Position);
        Assert.IsTrue(((CurvePathSegment2D)restoredPath.Contours[1].Segments[0]).Curve.IsPeriodic);
        Assert.IsInstanceOfType<CatmullRomCurve2D>(((CurvePathSegment2D)restoredPath.Contours[2].Segments[0]).Curve);
        string source = Generate(restored);
        StringAssert.Contains(source, "SplineDefinition.UniformPeriodic");
        Assert.AreEqual(2, source.Split(".Source = __resource1;", StringSplitOptions.None).Length - 1, source);
    }

    [TestMethod]
    public void GeneratorEscapesIdentifiersStringsAndSlotsDeterministically()
    {
        var label = Element("pd.text-block", "record") with
        {
            Properties = Values.Add("text", new DesignLiteral<string>("A\" \r\n B\\ \u2028"))
        };
        var tabs = Element("pd.tab-control") with
        {
            Children = [new("tabs", label, Values.Add("header", new DesignLiteral<string>("\"Header\"")))],
            EventHandlers = Strings.Add("selection-changed", "OnSelected")
        };
        var document = Document(tabs);
        document = document with { Window = document.Window with { EventHandlers = Strings.Add("closed", "OnClosed") } };
        string first = Generate(document);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.AreEqual(first, Generate(Load(Save(document))));
        }
        finally { CultureInfo.CurrentCulture = culture; }

        StringAssert.Contains(first, "this.@record");
        StringAssert.Contains(first, ".SelectionChanged += @OnSelected");
        StringAssert.Contains(first, "Closed += @OnClosed");
        StringAssert.Contains(first, "\\u2028");
        StringAssert.Contains(first, "\\\"Header\\\"");
        Assert.ThrowsExactly<DesignAuthoringException>(() => new CSharpFormGenerator(Registry).Generate(document, new("Bad namespace")));
        var reserved = document with { Window = document.Window with { Name = "InitializeComponent" } };
        Assert.ThrowsExactly<DesignAuthoringException>(() => Generate(reserved));
    }

    [TestMethod]
    public void VersionUnknownAndDuplicateFieldsFailWithDiagnostics()
    {
        string json = Encoding.UTF8.GetString(Save(Document(null)));
        foreach (string bad in new[]
        {
            json.Replace("\"version\": 1", "\"version\": 2"),
            json.Replace("\"version\": 1", "\"version\": 1, \"unexpected\": true"),
            json.Replace("\"version\": 1", "\"version\": 1, \"version\": 1"),
            json.Replace("\"content\": null", "\"content\": { \"id\": \"invalid\" }")
        })
        {
            Assert.ThrowsExactly<DesignAuthoringException>(() => Load(Encoding.UTF8.GetBytes(bad)));
        }
    }

    [TestMethod]
    public void RejectsIncompatibleLayoutUnsupportedEnumAndWriterLimits()
    {
        var child = Element("pd.text-block") with { Properties = Values.Add("layout.grid.row", new DesignLiteral<int>(4)) };
        var root = Element("pd.grid") with { Children = [Edge(child)] };
        Assert.ThrowsExactly<DesignAuthoringException>(() => Save(Document(root)));
        var unsupported = Document(null) with { Resources = Values.Add("locale", new DesignLiteral<DayOfWeek>(DayOfWeek.Sunday)) };
        Assert.AreEqual("PD1005", Assert.ThrowsExactly<DesignAuthoringException>(() => Save(unsupported)).Diagnostic.Code);
        var excessive = Document(Element("pd.text-block") with
        {
            Properties = Values.Add("text", new DesignLiteral<string>(new('x', 65_537)))
        });
        Assert.AreEqual("PD1003", Assert.ThrowsExactly<DesignAuthoringException>(() => Save(excessive)).Diagnostic.Code);
    }

    [TestMethod]
    [TestCategory("WindowsIntegration")]
    public Task OriginalRasterBytesAndLicensingAreChecked() => AvaloniaDesignerTests.Ui(() =>
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAADAAAAAaCAIAAAB+V0iAAAAAXklEQVR4nGPQCCrCimzru7Ciq0tCsaJnDy9hRaSazzDqoFEHUeqggbIYl/mjDhp1EMUOGiiLcZk/6qBRB1HsoIGyGJf5ow4adRDFDhooi3GZP+qgUQdR7KCBshiX+QDTAdz6ey0haQAAAABJRU5ErkJggg==";
        byte[] bytes = Convert.FromBase64String(png);
        var assets = SkiaAssetServices.Create();
        var codec = new DesignDocumentCodec(Registry, assets);
        var image = assets.Images.DecodeForAuthoring(bytes);
        var element = Element("pd.image-view") with { Properties = Values.Add("source", new DesignResourceReference("image")) };
        var document = Document(element) with { Resources = Values.Add("image", new DesignLiteral<RasterImage>(image)) };
        var data = Save(document, codec);
        var loaded = Load(data, codec);
        CollectionAssert.AreEqual(bytes, ((DesignLiteral<RasterImage>)loaded.Resources["image"]).Value.EncodedSource.ToArray());
        string hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        string mutated = Encoding.UTF8.GetString(data).Replace(hash, new string('a', 64));
        Assert.AreEqual("PD1101", Assert.ThrowsExactly<DesignAuthoringException>(() =>
            Load(Encoding.UTF8.GetBytes(mutated), codec)).Diagnostic.Code);
        Assert.AreEqual("PD2101", Assert.ThrowsExactly<DesignAuthoringException>(() => Generate(loaded)).Diagnostic.Code);
        var licensed = loaded with { AssetLicenses = loaded.AssetLicenses.Add(hash, new("Fixture license", true)) };
        var output = new CSharpFormGenerator(Registry).Generate(licensed, new("Fixture"));
        CollectionAssert.AreEqual(bytes, output.Files.Single(file => file.RelativePath.EndsWith(".png")).Bytes.ToArray());
        var unavailable = document with { Resources = Values.Add("image", new DesignLiteral<RasterImage>(assets.Images.Decode(bytes))) };
        Assert.AreEqual("PD1101", Assert.ThrowsExactly<DesignAuthoringException>(() => Save(unavailable, codec)).Diagnostic.Code);
    });

    private static DesignDocument Document(DesignElement? root) =>
        new(Guid.NewGuid(), new(Guid.NewGuid(), "MainWindow", new(740, 550), root, Values), Values);

    private static DesignElement Element(string type, string? name = null) =>
        new(Guid.NewGuid(), type, name, [], Values, Strings, Strings);

    private static DesignChild Edge(DesignElement child) => new("children", child, Values);

    private static byte[] Save(DesignDocument document, DesignDocumentCodec? codec = null)
    {
        using var stream = new MemoryStream();
        (codec ?? Codec).Write(stream, document);
        return stream.ToArray();
    }

    private static DesignDocument Load(byte[] bytes, DesignDocumentCodec? codec = null)
    {
        using var stream = new MemoryStream(bytes);
        return (codec ?? Codec).Read(stream);
    }

    private static string Generate(DesignDocument document) => Encoding.UTF8.GetString(
        new CSharpFormGenerator(Registry).Generate(document, new("Application.Forms")).Files[0].Bytes.AsSpan());
}
