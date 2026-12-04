using System.Collections.Immutable;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Tests;

[TestClass]
public sealed class M6PhaseCTests
{
    [TestMethod]
    public void RationalRefinementPreservesPositionsAndSidedDerivatives()
    {
        var definition = new SplineDefinition(2, [2, 2, 2, 7, 7, 7], [1, .75, 1.25]);
        var curve = new SplineCurve2D(definition, [new(0, 1), new(4, 8), new(9, 3)]);
        var inserted = SplineRefinement.InsertKnot(curve, 4.25, out double insertionError);
        var repeated = SplineRefinement.InsertKnot(inserted, 4.25, out double repeatedError);
        var elevated = SplineRefinement.ElevateDegree(curve, out double elevationError);
        Assert.AreEqual(3, elevated.Definition.Degree);
        Assert.AreEqual(curve.Domain, elevated.Domain);
        Assert.AreEqual(2, repeated.Definition.Knots.Count(value => value == 4.25));
        Assert.IsLessThan(1e-11, insertionError + repeatedError + elevationError);
        foreach (var candidate in new[] { inserted, repeated, elevated })
        {
            foreach (double parameter in Enumerable.Range(0, 81).Select(index => 2 + index / 16d).Append(4.25))
            foreach (var side in new[] { EvaluationSide.Left, EvaluationSide.Right })
            {
                var expected = curve.Evaluate(parameter, 3, side);
                var actual = candidate.Evaluate(parameter, 3, side);
                Assert.AreEqual(expected.Position.X, actual.Position.X, 1e-12);
                Assert.AreEqual(expected.Position.Y, actual.Position.Y, 1e-12);
                for (int order = 1; order <= 3; order++)
                {
                    Assert.AreEqual(expected.Derivative(order).X, actual.Derivative(order).X, 2e-12);
                    Assert.AreEqual(expected.Derivative(order).Y, actual.Derivative(order).Y, 2e-12);
                }
            }
        }
        var scalar = new ScalarSpline(definition, [1, 8, 3]);
        var refinedScalar = SplineRefinement.InsertKnot(scalar, 4.25, out _);
        Assert.AreEqual(scalar.Evaluate(5).Value, refinedScalar.Evaluate(5).Value, 1e-12);
        Assert.ThrowsExactly<ArgumentException>(() => SplineRefinement.ElevateDegree(inserted, out _));
    }

    [TestMethod]
    public void SharedRegionsRemapContinuityLinkSplitMergeAndSupportTransactions()
    {
        var boundaries = ImmutableArray.Create(new SharedRegionBoundary("start", 0), new("first", 10),
            new("second", 25), new("third", 60), new("end", 100));
        var model = new SharedRegionModel(boundaries, [.. Enumerable.Range(0, 5).Select(index =>
            new SharedRegionChannel($"c{index}", $"Channel {index}", [Transition(index, index + 2),
                Transition(index + 2, index - 1), Transition(index - 1, index + 4), Transition(index + 4, index + 2)],
                [new("first", true), new("second", true), new("third", true)]))]);
        var moved = model.MoveBoundary("first", 14);
        for (int index = 0; index < 5; index++)
        {
            var original = model.Function($"c{index}");
            var stretched = moved.Function($"c{index}");
            Assert.AreEqual(original.Evaluate(5).Value, stretched.Evaluate(7).Value, 1e-13);
            Assert.AreEqual(original.Evaluate(5).Derivative(1) * 10 / 14, stretched.Evaluate(7).Derivative(1), 1e-13);
            Assert.AreEqual(index + 2d, stretched.Evaluate(14, EvaluationSide.Left).Value);
        }
        var split = moved.Split("inserted", 8);
        var merged = split.Merge("inserted");
        for (int x = 0; x <= 100; x++)
        {
            Assert.AreEqual(moved.Function("c0").Evaluate(x).Value, split.Function("c0").Evaluate(x).Value, 5e-14);
            Assert.AreEqual(moved.Function("c0").Evaluate(x).Value, merged.Function("c0").Evaluate(x).Value, 5e-14);
        }
        var linked = moved.SetEndpointValue("c0", "first", EvaluationSide.Left, 7);
        Assert.AreEqual(7d, linked.Function("c0").Evaluate(14, EvaluationSide.Left).Value);
        Assert.AreEqual(7d, linked.Function("c0").Evaluate(14, EvaluationSide.Right).Value);
        Assert.AreEqual(3d, linked.Function("c1").Evaluate(14, EvaluationSide.Right).Value);
        var independent = linked.SetJoin("c0", new("first", false)).SetEndpointValue("c0", "first", EvaluationSide.Right, 5);
        Assert.AreEqual(7d, independent.Function("c0").Evaluate(14, EvaluationSide.Left).Value);
        Assert.AreEqual(5d, independent.Function("c0").Evaluate(14, EvaluationSide.Right).Value);
        var failure = Assert.ThrowsExactly<SharedRegionContinuityException>(() => independent.SetJoin("c0", new("first", true)));
        StringAssert.Contains(failure.Message, "Adjust the adjoining endpoint values");
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => moved.MoveBoundary("first", 25));
        var smooth = new SharedRegionModel([new("start", 0), new("join", 10), new("end", 20)],
            [new("linear", "Linear", [Transition(0, 10), Transition(10, 20)], [new("join", true, SlopeTolerance: 1e-12)])]);
        var slopeFailure = Assert.ThrowsExactly<SharedRegionContinuityException>(() => smooth.MoveBoundary("join", 12));
        StringAssert.Contains(slopeFailure.Message, "Adjust the adjoining slopes");
        Assert.AreEqual(1, slopeFailure.Diagnostic.RequiredOrder);

        var history = new EditHistory();
        var editor = new GraphEditor { SharedRegions = model, EditSink = history };
        Assert.IsTrue(editor.TryMoveSharedBoundary("first", 14));
        Assert.IsFalse(editor.TryMoveSharedBoundary("first", 25));
        StringAssert.Contains(editor.SharedRegionEditError, "strictly between");
        Assert.IsTrue(history.Undo());
        Assert.AreEqual(10d, editor.SharedRegions!.Boundaries[1].Coordinate);
        Assert.IsTrue(history.Redo());
        Assert.AreEqual(14d, editor.SharedRegions!.Boundaries[1].Coordinate);

        static IScalarFunction Transition(double from, double to) => PiecewiseScalarFunction.FromKeyframes([new(0, from), new(1, to)]);
    }

    [TestMethod]
    public void AttachedMenuDoesNotConsumeTheVisualInsertionIndex()
    {
        var appearance = new DesignerAppearance();
        var root = BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid() };
        using var session = new DesignerSession(new RetainedVisualTests.TestDispatcher(), DesignControlRegistry.CreateApplicationCatalog(),
            new(Guid.NewGuid(), new(Guid.NewGuid(), "InsertionForm", new(400, 300), root, BuiltInDesignControls.EmptyValues),
                BuiltInDesignControls.EmptyValues), new(appearance.Text, appearance.Theme));
        Guid canvas = root.Id;
        Assert.IsTrue(session.TryApply(new DesignEdit.Place("pd.context-menu", new(canvas, "context-menu", 0),
            BuiltInDesignControls.EmptyValues), out string? error), error);
        var before = session.Realization.Visuals[canvas];
        Assert.IsTrue(session.TryApply(new DesignEdit.Place("pd.button", new(canvas, "children", 0),
            BuiltInDesignControls.EmptyValues), out error), error);
        Assert.AreSame(before, session.Realization.Visuals[canvas]);
        Assert.AreEqual(1, before.Children.Count);
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.AreEqual(0, session.Realization.Visuals[canvas].Children.Count);
        Assert.IsTrue(session.TryRedo(out error), error);
        Assert.AreEqual(1, session.Realization.Visuals[canvas].Children.Count);
    }

    [TestMethod]
    public void RectilinearBooleansHonorHolesAndStraightStrokeBounds()
    {
        var outer = Box(0, 0, 10, 10);
        var center = Box(2, 3, 7, 8);
        var ring = RectilinearPathOperations.Combine(outer, center, PathBooleanOperation.Subtraction);
        Assert.AreEqual(2, ring.Contours.Count);
        Assert.AreEqual(FillClassification.Inside, GeometryQueries2D.ClassifyFill(ring, new(1, 1), new(1e-6)));
        Assert.AreEqual(FillClassification.Outside, GeometryQueries2D.ClassifyFill(ring, new(4, 4), new(1e-6)));
        Assert.AreEqual(1, RectilinearPathOperations.Combine(outer, center, PathBooleanOperation.Intersection).Contours.Count);
        Assert.AreEqual(1, RectilinearPathOperations.Combine(outer, Box(10, 0, 20, 10), PathBooleanOperation.Union).Contours.Count);
        Assert.AreEqual(2, RectilinearPathOperations.Combine(outer, Box(10, 10, 20, 20), PathBooleanOperation.ExclusiveOr).Contours.Count);
        var outline = RectilinearPathOperations.OutlineStraightStroke(new(new(0, 0), new(5, 0)), 2, true, out double error);
        var bounds = GeometryQueries2D.GetConservativeBounds(outline);
        Assert.AreEqual(-1, bounds.X, 1e-12);
        Assert.AreEqual(6, bounds.Right, 1e-12);
        Assert.AreEqual(-1, bounds.Y, 1e-12);
        Assert.IsLessThan(1e-12, error);

        static Path2D Box(double x, double y, double right, double bottom) => new([new(new(x, y),
            [new LinePathSegment2D(new(right, y)), new LinePathSegment2D(new(right, bottom)), new LinePathSegment2D(new(x, bottom))], true)]);
    }

    [TestMethod]
    public void TrackingKeepsLigaturesAndOutlinesKeepNativeCurves()
    {
        using Stream stream = typeof(PhaseCTextTests).Assembly.GetManifestResourceStream("ProjectPD.Fonts.NotoSans-Regular.ttf")!;
        var service = SkiaAssetServices.Create();
        var face = service.Fonts.Load(stream);
        var collection = service.CreateFontCollection([face]);
        var description = new FontDescription(face, 30);
        var original = service.Text.Layout("ffi AV", collection, new(description));
        var tracked = service.Text.Layout("ffi AV", collection, new(description, [], TextDirection.Auto, TextAlignment.Start, null, 1, true, true, 2));
        Assert.AreEqual(original.Lines[0].Runs.Sum(run => run.Glyphs.Count), tracked.Lines[0].Runs.Sum(run => run.Glyphs.Count));
        Assert.AreEqual(original.Lines[0].AdvanceWidth + 6, tracked.Lines[0].AdvanceWidth, 1e-12);
        var shapes = SkiaAssetServices.GetTextOutlines(tracked);
        Assert.IsGreaterThan(0, shapes.Length);
        Assert.IsTrue(shapes.SelectMany(path => path.Contours).SelectMany(contour => contour.Segments)
            .Any(segment => segment is QuadraticBezierSegment2D or CubicBezierSegment2D or RationalQuadraticBezierSegment2D));
    }

    [TestMethod]
    public void VariableFontInstanceChangesShapingAndNativeOutlines()
    {
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "bahnschrift.ttf");
        if (!OperatingSystem.IsWindows() || !File.Exists(file)) { Assert.Inconclusive("The Windows Bahnschrift variable face is unavailable."); }
        var service = SkiaAssetServices.Create();
        var face = service.Fonts.LoadFile(file);
        var weight = face.VariationAxes.Single(axis => axis.Tag == "wght");
        var light = new FontDescription(face, 28, [new("wght", weight.Minimum)]);
        var heavy = new FontDescription(face, 28, [new("wght", weight.Maximum)]);
        var fonts = service.CreateFontCollection([face]);
        var a = service.Text.Layout("Variable AV", fonts, new(light));
        var b = service.Text.Layout("Variable AV", fonts, new(heavy));
        Assert.AreNotEqual(a.Lines[0].Runs[0].Face.InstanceKey, b.Lines[0].Runs[0].Face.InstanceKey);
        Assert.AreNotEqual(a.Measurement.InkBounds, b.Measurement.InkBounds);
        var outlinesA = SkiaAssetServices.GetTextOutlines(a);
        var outlinesB = SkiaAssetServices.GetTextOutlines(b);
        Assert.AreNotEqual(GeometryQueries2D.GetConservativeBounds(outlinesA[0]), GeometryQueries2D.GetConservativeBounds(outlinesB[0]));
        var root = BuiltInDesignControls.Empty("pd.text-block") with { Id = Guid.NewGuid(), Properties =
            BuiltInDesignControls.Values(("text-format", new DesignLiteral<TextFormat>(new(heavy, [], TextDirection.Auto,
                TextAlignment.Start, null, 1, true, true, 1.25)))) };
        var document = new DesignDocument(Guid.NewGuid(), new(Guid.NewGuid(), "TypographyForm", new(300, 200), root,
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues);
        var codec = new DesignDocumentCodec(DesignControlRegistry.CreateBuiltIn(), service);
        using var data = new MemoryStream();
        codec.Write(data, document);
        data.Position = 0;
        var format = (TextFormat)codec.Read(data).Window.Content!.Properties["text-format"].LiteralValue!;
        Assert.AreEqual(heavy.Variations[0], format.Font.Variations[0]);
        Assert.AreEqual(1.25, format.Tracking);
    }

    [TestMethod]
    public void VersionFourRoundTripsAndEmitsBothSourceStylesDeterministically()
    {
        var registry = DesignControlRegistry.CreateApplicationCatalog();
        var graph = BuiltInDesignControls.Empty("pd.graph-editor") with { Id = Guid.NewGuid() };
        var timeline = BuiltInDesignControls.Empty("pd.timeline-editor") with { Id = Guid.NewGuid() };
        Guid graphId = Guid.NewGuid(), timelineId = Guid.NewGuid();
        var boundaries = ImmutableArray.Create(new SharedRegionBoundary("start", 0), new("a", 12), new("b", 35),
            new("c", 58), new("end", 100));
        var paint = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new SolidBrush(new(80, 130, 200))), new(.1));
        var shared = new DesignSharedRegions(boundaries, [.. Enumerable.Range(0, 5).Select(i => new DesignSharedRegionChannel(
            $"ch{i}", $"Channel {i}", paint, [.. Enumerable.Range(0, 4).Select<int, DesignScalarFunction>(region =>
                new DesignScalarFunction.Keyframes([new(0, i + region), new(1, i + region + 1)], TimelineInterpolation.Eased))], []))]);
        var view = new DesignPlotView(new(new(0, 100), new(0, 9)), null, null, null, 35)
            { SharedRegionDisplay = new("distance", "value", true, true) };
        var root = BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid(), Children =
            [new("children", graph with { PlotResourceId = graphId }, BuiltInDesignControls.EmptyValues),
             new("children", timeline with { PlotResourceId = timelineId }, BuiltInDesignControls.EmptyValues)] };
        var document = new DesignDocument(Guid.NewGuid(), new(Guid.NewGuid(), "RegionForm", new(650, 500), root,
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues)
        {
            ResourceLibrary = ImmutableDictionary<Guid, DesignResource>.Empty
                .Add(graphId, new(graphId, "Graph", DesignResourceKind.Graph, new DesignLiteral<DesignGraph>(new(view, []) { SharedRegions = shared })))
                .Add(timelineId, new(timelineId, "Timeline", DesignResourceKind.Timeline, new DesignLiteral<DesignTimeline>(new(view, []) { SharedRegions = shared })))
        };
        var codec = new DesignDocumentCodec(registry);
        using var stream = new MemoryStream();
        codec.Write(stream, document);
        byte[] bytes = stream.ToArray();
        StringAssert.Contains(Encoding.UTF8.GetString(bytes), "\"version\": 4");
        Assert.ThrowsExactly<DesignAuthoringException>(() => codec.Write(Stream.Null, document, DesignDocumentFormatVersion.Version3));
        stream.Position = 0;
        DesignDocument reopened = codec.Read(stream);
        using var again = new MemoryStream();
        codec.Write(again, reopened);
        CollectionAssert.AreEqual(bytes, again.ToArray());
        var generator = new CSharpFormGenerator(registry);
        foreach (var style in Enum.GetValues<CSharpFormSourceStyle>())
        {
            var options = new CSharpFormOptions("PhaseC") { SourceStyle = style };
            var first = generator.Generate(document, options).Files.First(file => file.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal));
            var next = generator.Generate(reopened, options).Files.First(file => file.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal));
            CollectionAssert.AreEqual(first.Bytes.ToArray(), next.Bytes.ToArray());
            string source = Encoding.UTF8.GetString(next.Bytes.AsSpan());
            StringAssert.Contains(source, ".SharedRegions =");
            StringAssert.Contains(source, "PD.Geometry.SharedRegionModel");
            Assert.IsFalse(source.Contains("PD.Designer", StringComparison.Ordinal));
        }
    }
}
