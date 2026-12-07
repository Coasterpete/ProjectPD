using System.Collections.Immutable;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Geometry;
using PD.Rendering;
using PD.Serialization;
using PD.Serialization.CSharp;
using QuantumDynamix.Mathematics;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
public sealed class FunctionIntegrationTests
{
    [TestMethod]
    public void DefaultsAndStableIdsAgreeWithTheSharedEvaluator()
    {
        Assert.AreEqual(8, (int)EasingKind.Custom);
        Assert.AreEqual(16, (int)EasingKind.SmoothShoulder);
        Assert.AreEqual(2, (int)EasingDirection.InOut);
        foreach (var kind in Enum.GetValues<FunctionKind>())
        {
            var function = FunctionDefinition.Default(kind).Create();
            Assert.IsTrue(double.IsFinite(function.Evaluate(.37).Value), kind.ToString());
        }
        var preset = FunctionDefinition.Default(FunctionKind.Back) with
        {
            Parameters = [3], Domain = new(-3, 6), Scale = 4, Offset = -2, Reverse = true
        };
        var expected = MathFunction.Back(3).Remap(-3, 6, 4, -2, true);
        var actual = new MathematicalScalarFunction(preset.Create());
        var jet = expected.Evaluate(3);
        var integrated = actual.Evaluate(3);
        Assert.AreEqual(jet.DerivativeOrder, integrated.DerivativeOrder);
        for (int order = 0; order <= jet.DerivativeOrder; order++)
        {
            Assert.AreEqual(jet.Derivative(order), integrated.Derivative(order));
        }
        Assert.IsTrue(preset.Create().Enclose(-3, 6)?.Lower < -2);
        Assert.Throws<ArgumentException>(() => (preset with { Parameters = [65] }).Create());
        Assert.Throws<ArgumentException>(() => (preset with { Parameters = [] }).Create());
        Assert.Throws<ArgumentException>(() => (FunctionDefinition.Default(FunctionKind.Plateau) with { Parameters = [.8, .2, .5] }).Create());
        Assert.Throws<ArgumentException>(() => (FunctionDefinition.Default(FunctionKind.Step) with { Domain = new(.6, 1) }).Create());
        var identity = typeof(MathFunction).Assembly;
        Assert.AreEqual(new Version(0, 1, 0, 0), identity.GetName().Version);
        Assert.HasCount(1, AppDomain.CurrentDomain.GetAssemblies().Where(assembly => assembly.GetName().Name == identity.GetName().Name));
        using var dll = File.OpenRead(identity.Location);
        Assert.AreEqual("502F15682FD029171CC9DF4F464BEE2F34BAC3ECCB9C400A469899D1800466B0",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(dll)));
    }

    [TestMethod]
    public Task PickerAndSharedRegionUseExactSidesAndUnavailableDerivatives() => Ui(() =>
    {
        var definition = FunctionDefinition.Default(FunctionKind.Step) with { Parameters = [.4, -1, 3] };
        var picker = new FunctionPicker();
        int events = 0;
        picker.DefinitionChanged += (_, args) =>
        {
            events++;
            Assert.AreEqual(definition, args.Current);
        };
        picker.Definition = definition;
        Assert.AreEqual(1, events);
        Assert.AreEqual(-1d, picker.Evaluate(.4, MathEvaluationSide.Left).Value);
        Assert.AreEqual(3d, picker.Evaluate(.4, MathEvaluationSide.Right).Value);
        Assert.AreEqual(0, picker.Evaluate(.4).DerivativeOrder);
        Assert.AreEqual(-1, picker.Function.DiagnoseContinuity().Single().ContinuousOrder);
        Assert.IsTrue(MathFunction.Transition(MathEasingKind.Circular).Evaluate(1, MathEvaluationSide.Left).DerivativeOrder < 1);
        var selected = new MathematicalScalarFunction(picker.Function);
        var model = new SharedRegionModel([new("start", 0), new("middle", 1), new("end", 2)],
            [new("a", "A", [selected, new MathematicalScalarFunction(MathFunction.Constant(0, 1, 3))], [new("middle", true)])]);
        Assert.AreEqual(1d, model.Boundaries[1].Coordinate);
        Assert.AreEqual(-1d, model.Channels[0].Functions[0].Evaluate(.4, EvaluationSide.Left).Value);
        var plot = new GraphEditor { SharedRegions = model, Viewport = new(new(0, 2), new(-2, 4)) };
        var window = new Avalonia.Controls.Window { Content = plot, Width = 450, Height = 310 };
        try
        {
            window.Show();
            using var bitmap = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window);
            Assert.IsNotNull(bitmap);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public Task AuthoredFunctionsRoundTripAssignUndoAndGenerate() => Ui(() =>
    {
        var (form, pick, entry) = CreateFunctionForm();
        var definition = (FunctionDefinition)entry.Value.LiteralValue!;
        using var session = new DesignerSession(Avalonia.Threading.Dispatcher.UIThread, Registry, form, DesignerPreviewServices.Default);
        Assert.IsTrue(session.TryApply(new DesignEdit.SetProperty(pick.Id, "function", new DesignResourceIdReference(entry.Id)), out var error), error);
        Assert.HasCount(5, session.GetResourceUses(entry.Id));
        Assert.AreEqual(definition, ((FunctionPicker)session.Realization.Visuals[pick.Id]).Definition);
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.HasCount(4, session.GetResourceUses(entry.Id));
        Assert.IsTrue(session.TryRedo(out error), error);
        var codec = new DesignDocumentCodec(Registry);
        using var stream = new MemoryStream();
        Assert.ThrowsExactly<DesignAuthoringException>(() =>
            codec.Write(stream, session.Document, DesignDocumentFormatVersion.Version6));
        codec.Write(stream, session.Document);
        using var json = System.Text.Json.JsonDocument.Parse(stream.ToArray());
        Assert.AreEqual(7, json.RootElement.GetProperty("version").GetInt32());
        stream.Position = 0;
        var reopened = codec.Read(stream);
        var actual = (FunctionDefinition)reopened.ResourceLibrary[entry.Id].Value.LiteralValue!;
        Assert.AreEqual(definition.Parameters[0], actual.Parameters[0]);
        using var defaults = new MemoryStream();
        codec.Write(defaults, Form("Defaults", Element("pd.function-picker", "picker")));
        using var bare = System.Text.Json.JsonDocument.Parse(defaults.ToArray());
        Assert.AreEqual(7, bare.RootElement.GetProperty("version").GetInt32());
        var generator = new CSharpFormGenerator(Registry);
        foreach (var style in Enum.GetValues<CSharpFormSourceStyle>())
        {
            var result = generator.Generate(reopened, new("FunctionSample") { SourceStyle = style });
            Assert.IsTrue(result.RequiresProjectPD);
            string source = System.Text.Encoding.UTF8.GetString(result.Files.Single(file => file.RelativePath.EndsWith(".g.cs")).Bytes.AsSpan());
            StringAssert.Contains(source, "2.0000000000000004");
            StringAssert.Contains(source, "TransitionFunction");
            StringAssert.Contains(source, "__PdEasing");
        }
    });

    internal static (DesignDocument Form, DesignElement Picker, DesignResource Function) CreateFunctionForm()
    {
        var definition = FunctionDefinition.Default(FunctionKind.Back) with { Parameters = [2.0000000000000004] };
        var entry = new DesignResource(Guid.NewGuid(), "Overshoot", DesignResourceKind.Function, new DesignLiteral<FunctionDefinition>(definition));
        var pick = Element("pd.function-picker", "profilePicker") with
        {
            Properties = Values.Add("width", new DesignLiteral<double?>(420)).Add("height", new DesignLiteral<double?>(400))
        };
        var canvas = Element("pd.graph-editor", "curve") with { Properties = PlotPlacement(435, 0) };
        var timeline = Element("pd.timeline-editor", "timeline") with { Properties = PlotPlacement(435, 230) };
        var button = Element("pd.button", "action");
        var stroke = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new SolidBrush(new(52, 113, 180))), new StrokeStyle(2));
        var view = new DesignPlotView(new(new(0, 1), new(-1, 2)), null, null, null, null);
        var link = new DesignScalarFunction.Resource(entry.Id);
        var graph = new DesignResource(Guid.NewGuid(), "Graph", DesignResourceKind.Graph,
            new DesignLiteral<DesignGraph>(new(view, [new DesignGraphSeries.Scalar("overshoot", stroke, link)])));
        var track = new DesignTimelineChannel("channel", "Channel", [new("start", new(0, 0)), new("end", new(1, 1))],
            [new("region", "Region", new(0, .5))], stroke)
        {
            Functions = [new("start", false, link), new("region", true, link)]
        };
        var time = new DesignResource(Guid.NewGuid(), "Timeline", DesignResourceKind.Timeline,
            new DesignLiteral<DesignTimeline>(new(view, [track])));
        var form = Form("MainWindow", pick, canvas with { PlotResourceId = graph.Id }, timeline with { PlotResourceId = time.Id }, button) with
        {
            ResourceLibrary = new[] { entry, graph, time }.ToImmutableDictionary(item => item.Id),
            Features = new() { Transitions = [new(button.Id, "margin", new(TimeSpan.FromMilliseconds(300), TransitionTriggers.Hover)) { Function = link }] }
        };
        return (form, pick, entry);

        static ImmutableDictionary<string, DesignValue> PlotPlacement(double x, double y) =>
            Values.Add("width", new DesignLiteral<double?>(285)).Add("height", new DesignLiteral<double?>(205))
                .Add("layout.canvas.left", new DesignLiteral<double>(x)).Add("layout.canvas.top", new DesignLiteral<double>(y));
    }
}
