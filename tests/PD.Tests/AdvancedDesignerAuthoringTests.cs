using System.Collections.Immutable;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Vector;
using PD.Serialization;
using PD.Serialization.CSharp;
using PD.Themes;

namespace PD.Tests;

[TestClass]
public sealed class AdvancedDesignerAuthoringTests
{
    private static readonly DesignControlRegistry Registry = DesignControlRegistry.CreateBuiltIn();
    private static readonly ImmutableDictionary<string, DesignValue> Values = ImmutableDictionary<string, DesignValue>.Empty;
    private static readonly ImmutableDictionary<string, string> Strings = ImmutableDictionary<string, string>.Empty;
    private static readonly DesignDocumentCodec Codec = new(Registry);

    [TestMethod]
    public void ColorAndGradientEditorsOnlyCommitValidChanges()
    {
        var color = new ColorEditor { Color = new(19, 41, 73, 0) };
        var gradient = new LinearGradientBrush(new(0, 0), new(1, 0),
            [new(0, color.Color), new(1, new(224, 160, 40, 192))]);
        var brush = new BrushEditor { Brush = gradient };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        panel.AddChild(color);
        panel.AddChild(brush);
        var root = new ControlRoot { Content = panel };
        using var tree = new VisualTree(new RetainedVisualTests.TestDispatcher()) { Root = root };
        using var input = new InputManager(tree);
        var peer = new InputFixture.TestPeer();
        input.Bind(peer);
        input.SetKeyboardActive(peer, true);
        int colorCommits = 0, brushCommits = 0;
        color.EditCommitted += (_, _) => colorCommits++;
        brush.EditCommitted += (_, _) => brushCommits++;

        var fields = color.Children.Single().Children.OfType<TextBox>().ToArray();
        Enter(fields[2], fields[2].Text);
        Assert.AreEqual(new ColorRgba32(19, 41, 73, 0), color.Color);
        Enter(fields[0], "#11223300");
        Assert.AreEqual(new ColorRgba32(17, 34, 51, 0), color.Color);
        Enter(fields[1], "256, 4, 7, 0");
        Assert.AreEqual(1, colorCommits);
        Enter(fields[2], "150, 0, 0.5, 1");
        Assert.IsTrue(fields[2].Text.StartsWith("150,", StringComparison.Ordinal));
        Enter(fields[2], "150, 1, 0.5, 1");
        Assert.AreEqual(new ColorRgba32(0, 128, 64), color.Color);
        Assert.AreEqual(3, colorCommits);

        var geometry = brush.Children.Single().Children.OfType<TextBox>()
            .Single(field => field.AccessibleName?.StartsWith("Linear x1", StringComparison.Ordinal) == true);
        Enter(geometry, "0, 0, 0, 0");
        Assert.AreSame(gradient, brush.Brush);
        Enter(geometry, "0, 0, NaN, 1");
        Assert.AreSame(gradient, brush.Brush);
        Enter(geometry, "0, 0, 2, 1");
        Assert.AreEqual(1, brushCommits);
        var changed = (LinearGradientBrush)brush.Brush!;
        Assert.AreEqual(new Point2D(2, 1), changed.End);
        CollectionAssert.AreEqual(gradient.Stops.ToArray(), changed.Stops.ToArray());

        var preview = brush.Children.Single().Children[1];
        var snapshot = tree.Update(new(750, 680));
        input.SetPresented(peer, snapshot);
        Assert.IsTrue(snapshot.TryGetPlacement(preview, out var placement));
        double stripWidth = placement.LocalBounds.Width - 12;
        double stripBottom = placement.LocalBounds.Height - 5;
        Point2D right = placement.LocalToViewport.Transform(new Point2D(6 + stripWidth, stripBottom));
        Point2D middle = placement.LocalToViewport.Transform(new Point2D(6 + .5 * stripWidth, stripBottom));
        Send(PointerPacketKind.Press, right, PointerButtons.Primary, PointerButton.Primary);
        Send(PointerPacketKind.Move, middle, PointerButtons.Primary);
        Assert.AreSame(changed, brush.Brush);
        Send(PointerPacketKind.Release, middle, PointerButtons.None, PointerButton.Primary);
        Assert.AreEqual(2, brushCommits);
        Assert.AreEqual(.5, ((LinearGradientBrush)brush.Brush!).Stops[1].Offset, 1e-10);

        void Send(PointerPacketKind kind, Point2D point, PointerButtons buttons, PointerButton changedButton = default) =>
            input.ReceivePointer(peer, new(new(InputFixture.Mouse, PointerDeviceKind.Mouse,
                point.X, point.Y, buttons, KeyModifiers.None, true), kind, changedButton));

        void Enter(TextBox field, string value)
        {
            field.Text = value;
            input.SetPresented(peer, tree.Update(new(750, 680)));
            Assert.IsTrue(field.TryFocus());
            var key = new KeyInput(Key.Enter, Key.Enter, KeyModifiers.None, 1, false);
            input.ReceiveKey(peer, key, true);
            input.ReceiveKey(peer, key, false);
        }
    }

    [TestMethod]
    public void Version2RoundTripPreservesAdvancedDefinitionsAndBothGenerators()
    {
        var document = Fixture();
        using var stream = new MemoryStream();
        Codec.Write(stream, document);
        byte[] original = stream.ToArray();
        StringAssert.Contains(Encoding.UTF8.GetString(original), "\"version\": 2");
        stream.Position = 0;
        var loaded = Codec.Read(stream);
        using var again = new MemoryStream();
        Codec.Write(again, loaded);
        CollectionAssert.AreEqual(original, again.ToArray());
        var art = (DesignVectorArtwork)loaded.ResourceLibrary.Values.Single(item => item.Name == "Curve artwork").Value.LiteralValue!;
        var contour = ((VectorGeometry.Path)((DesignVectorShape)art.Root.Children[0]).Geometry).Shape.Contours[0];
        var curve = (SplineCurve2D)((CurvePathSegment2D)contour.Segments[0]).Curve;
        CollectionAssert.AreEqual(new[] { 1d, 0.4, 1.5, 1d }, curve.Definition.Weights.ToArray());
        Assert.AreEqual(long.MinValue, BitConverter.DoubleToInt64Bits(curve.ControlPoints[0].X));
        var generator = new CSharpFormGenerator(Registry);
        foreach (var style in Enum.GetValues<CSharpFormSourceStyle>())
        {
            var options = new CSharpFormOptions("PhaseC.Application") { SourceStyle = style };
            var generated = generator.Generate(loaded, options);
            CollectionAssert.AreEqual(generated.Files[0].Bytes.ToArray(), generator.Generate(document, options).Files[0].Bytes.ToArray());
            string text = Encoding.UTF8.GetString(generated.Files[0].Bytes.AsSpan());
            StringAssert.Contains(text, "ControlTemplate.FromDefinition");
            StringAssert.Contains(text, "new global::PD.Geometry.SplineCurve2D");
            StringAssert.Contains(text, "new global::PD.Controls.TimelineChannel");
            StringAssert.Contains(text, "new global::PD.Themes.ControlTheme");
            StringAssert.Contains(text, "this.@OnSubmit");
            Assert.IsFalse(text.Contains("global::PD.Designer", StringComparison.Ordinal));
            Assert.AreEqual(style == CSharpFormSourceStyle.Readable, text.Contains("using __PdControlRoot", StringComparison.Ordinal));
        }

        if (Environment.GetEnvironmentVariable("PD_PHASE_C_EXPORT_EVIDENCE") is { Length: > 0 } output)
        {
            ExportFixtures(document, output);
        }
    }

    [TestMethod]
    public void Version1WriteIsAtomicAndVersion2RequiresItsOwnFields()
    {
        var empty = Document(null);
        using var content = new MemoryStream();
        Codec.Write(content, empty);
        string old = Encoding.UTF8.GetString(content.ToArray());
        StringAssert.Contains(old, "\"version\": 1");
        long before = content.Position;
        Assert.ThrowsExactly<DesignAuthoringException>(() => Codec.Write(content, Fixture(), DesignDocumentFormatVersion.Version1));
        Assert.AreEqual(before, content.Position);
        Assert.AreEqual(old, Encoding.UTF8.GetString(content.ToArray()));
        using var invalid = new MemoryStream(Encoding.UTF8.GetBytes(old.Replace("\"version\": 1", "\"version\": 2")));
        Assert.ThrowsExactly<DesignAuthoringException>(() => Codec.Read(invalid));
        using var explicitVersion = new MemoryStream();
        Codec.Write(explicitVersion, empty, DesignDocumentFormatVersion.Version2);
        explicitVersion.Position = 0;
        Assert.AreEqual(empty.Id, Codec.Read(explicitVersion).Id);
    }

    [TestMethod]
    public void SharedIdentityRenamePromotionReplacementAndUndoAreCoherent()
    {
        var left = Element("pd.text-block") with { Properties = Values.Add("background", new DesignResourceReference("accent")) };
        var right = Element("pd.text-block") with { Properties = left.Properties };
        var root = Element("pd.canvas") with { Children = [Edge(left), Edge(right)] };
        var brush = new SolidBrush(new(1, 2, 3));
        var document = Document(root) with { Resources = Values.Add("accent", new DesignLiteral<DrawingBrush>(brush)) };
        using var session = Session(document);
        Guid id = Guid.NewGuid();
        Require(session.TryApply(new DesignEdit.PromoteResource("accent", id, "accent"), out string? error), error);
        Assert.HasCount(2, session.GetResourceUses(id));
        Assert.AreEqual(new DesignResourceIdReference(id), session.Document.Window.Content!.Children[0].Element.Properties["background"]);
        Assert.AreSame(((Control)session.Realization.Visuals[left.Id]).Background, ((Control)session.Realization.Visuals[right.Id]).Background);
        Require(session.TryApply(new DesignEdit.SetResourceEntry(session.Document.ResourceLibrary[id] with { Name = "renamed" }), out error), error);
        Assert.HasCount(2, session.GetResourceUses(id));
        long before = session.DocumentRevision;
        Assert.IsFalse(session.TryApply(new DesignEdit.RemoveResourceEntry(id), out _));
        Assert.AreEqual(before, session.DocumentRevision);
        var replacement = new DesignResource(Guid.NewGuid(), "Replacement", DesignResourceKind.Brush,
            new DesignLiteral<DrawingBrush>(new SolidBrush(new(3, 2, 1))));
        Require(session.TryApply(new DesignEdit.Batch("Replace brush", [new DesignEdit.SetResourceEntry(replacement),
            new DesignEdit.RemoveResourceEntry(id, replacement.Id)]), out error), error);
        Assert.HasCount(2, session.GetResourceUses(replacement.Id));
        Require(session.TryUndo(out error), error);
        Assert.HasCount(2, session.GetResourceUses(id));
        Require(session.TryRedo(out error), error);
        Assert.HasCount(2, session.GetResourceUses(replacement.Id));
    }

    [TestMethod]
    public void InvalidDependenciesAndCallbacksLeaveAuthoredStateAndHistoryAlone()
    {
        using var session = Session(Document(null));
        var a = new DesignResource(Guid.NewGuid(), "First", DesignResourceKind.Theme, new DesignLiteral<DesignTheme>(new([], [])));
        var b = a with { Id = Guid.NewGuid(), Name = "Second", Value = new DesignLiteral<DesignTheme>(new([a.Id], [])) };
        a = a with { Value = new DesignLiteral<DesignTheme>(new([b.Id], [])) };
        Assert.IsFalse(session.TryApply(new DesignEdit.Batch("Cycle", [new DesignEdit.SetResourceEntry(a), new DesignEdit.SetResourceEntry(b)]), out string? error));
        StringAssert.Contains(error!, "cycle");
        Assert.IsFalse(session.CanUndo);
        var scalar = new DesignGraphSeries.Scalar("callback", new(new DesignLiteral<DrawingBrush>(new SolidBrush(new(1, 2, 3))), new(1)),
            new DesignScalarFunction.Easing(EasingFunction.Custom((p, _) => new(p))));
        var graph = new DesignGraph(PlotView(), [scalar]);
        Assert.IsFalse(session.TryApply(new DesignEdit.SetResourceEntry(new(Guid.NewGuid(), "Plot", DesignResourceKind.Graph,
            new DesignLiteral<DesignGraph>(graph))), out error));
        StringAssert.Contains(error!, "callbacks");
        Assert.AreEqual(0, session.DocumentRevision);
    }

    [TestMethod]
    public void VectorDefinitionsRetainWeightsControlsAndSplitIntervals()
    {
        var shape = VectorAuthoring.Create(Guid.NewGuid(), VectorTool.Nurbs, new(3, 5), new(90, 70));
        var controls = VectorAuthoring.Points(shape).Where(point => point.Kind == VectorPointKind.Control).ToArray();
        Assert.HasCount(4, controls);
        Assert.IsTrue(VectorAuthoring.Points(shape).Any(point => point.Kind == VectorPointKind.Evaluated));
        var moved = VectorAuthoring.MovePoint(shape, controls[1], new(25, 7), VectorTangentLink.Independent);
        var curve = (SplineCurve2D)((CurvePathSegment2D)((VectorGeometry.Path)moved.Geometry).Shape.Contours[0].Segments[0]).Curve;
        Assert.AreEqual(new Point2D(25, 7), curve.ControlPoints[1]);
        Assert.AreEqual(.65, curve.Definition.Weights[1]);
        var sections = VectorAuthoring.Split(curve.Start, new CurvePathSegment2D(curve), .34);
        var left = (CurveSlice2D)((CurvePathSegment2D)sections[0]).Curve;
        var right = (CurveSlice2D)((CurvePathSegment2D)sections[1]).Curve;
        Assert.AreSame(curve, left.Source);
        Assert.AreSame(curve, right.Source);
        Assert.AreEqual(curve.Evaluate(.34).Position, left.End);
        Assert.AreEqual(left.End, right.Start);
        Assert.ThrowsExactly<ArgumentException>(() => _ = new SplineDefinition(3, [0, 0, 0, 0, 1, 1, 1, 1], [1, -1, 1, 1]));
    }

    [TestMethod]
    public void AppearanceValidationAndLocalPrecedencePreserveActivation()
    {
        var document = Fixture();
        using var session = Session(document);
        var button = (Button)session.Realization.Visuals[document.Window.Content!.Children[0].Element.Id];
        Assert.IsNotNull(button.Template);
        Assert.IsNull(button.Background);
        Assert.AreEqual(PropertyValueSource.Local, button.InspectValue(Control.BackgroundProperty).EffectiveSource);
        int activated = 0;
        button.AddHandler(ButtonBase.ActivatedEvent, (_, _) => activated++);
        Assert.IsTrue(button.CanActivate());
        button.RequestActivation();
        Assert.AreEqual(1, activated);
        button.IsEnabled = false;
        Assert.IsFalse(button.CanActivate());
        button.RequestActivation();
        Assert.AreEqual(1, activated);
        Assert.ThrowsExactly<ArgumentException>(() => ControlTemplate.FromDefinition(new(new Thickness(2),
            [new(StyleStates.Checked, StyleStates.Checked, [])])));
    }

    [TestMethod]
    public void IncrementalMovesEditsAndChildrenMatchIndependentFullRealizations()
    {
        var first = Element("pd.text-block") with { Properties = Values.Add("text", new DesignLiteral<string>("First")) };
        var second = Element("pd.text-block") with { Properties = Values.Add("text", new DesignLiteral<string>("Second")) };
        var root = Element("pd.canvas") with { Children = [Edge(first), Edge(second)] };
        using var incremental = Session(Document(root));
        var unchanged = incremental.Realization.Visuals[second.Id];
        Require(incremental.TryApply(new DesignEdit.SetProperty(first.Id, "layout.canvas.left", new DesignLiteral<double>(42)), out string? error), error);
        Assert.AreEqual("properties", incremental.LastRealizationPath);
        Compare();
        Require(incremental.TryApply(new DesignEdit.SetProperty(first.Id, "text", new DesignLiteral<string>("Updated")), out error), error);
        Compare();
        Require(incremental.TryApply(new DesignEdit.Place("pd.button", new(root.Id, "children", 1), Values), out error), error);
        Assert.AreEqual("children", incremental.LastRealizationPath);
        Compare();
        Require(incremental.TryUndo(out error), error);
        Assert.AreEqual("children", incremental.LastRealizationPath);
        Compare();
        Require(incremental.TryRedo(out error), error);
        Compare();

        void Compare()
        {
            using var full = Session(incremental.Document);
            Assert.AreSame(unchanged, incremental.Realization.Visuals[second.Id]);
            foreach (var (id, visual) in full.Realization.Visuals)
            {
                var reuse = incremental.Realization.Visuals[id];
                Assert.AreNotSame(visual, reuse);
                Assert.AreEqual(full.Realization.Model.Get(id).ParentId, incremental.Realization.Model.Get(id).ParentId);
                Assert.AreEqual(full.Realization.Model.Get(id).Slot.Id, incremental.Realization.Model.Get(id).Slot.Id);
                Assert.AreEqual(full.Realization.Snapshot.TryGetPlacement(visual, out var expected),
                    incremental.Realization.Snapshot.TryGetPlacement(reuse, out var actual));
                Assert.AreEqual(expected, actual);
                Assert.AreEqual(visual.InspectValue(LayoutElement.WidthProperty), reuse.InspectValue(LayoutElement.WidthProperty));
            }
        }
    }

    [TestMethod]
    public void LocalizedV2EditsReuseUnchangedResourceObjects()
    {
        var document = Fixture();
        using var session = Session(document);
        Guid label = document.Window.Content!.Children[1].Element.Id;
        Guid vector = document.Window.Content.Children[2].Element.Id;
        var previous = (VectorView)session.Realization.Visuals[vector];
        var previousSource = previous.Source;
        Require(session.TryApply(new DesignEdit.SetProperty(label, "text", new DesignLiteral<string>("New text")),
            out var error), error);
        Assert.AreEqual("properties", session.LastRealizationPath);
        Assert.AreSame(previous, session.Realization.Visuals[vector]);
        Assert.AreSame(previousSource, ((VectorView)session.Realization.Visuals[vector]).Source);
    }

    [TestMethod]
    public void IncrementalFailureBeforePublicationRetainsRevisionAndRestoresVisualState()
    {
        string[] stages = ["validation", "resource resolution", "assignment", "layout", "recording", "publication", "attachment"];
        foreach (string stage in stages)
        {
            var first = Element("pd.text-block") with { Properties = Values.Add("text", new DesignLiteral<string>("Original")) };
            var root = Element("pd.canvas") with { Children = [Edge(first)] };
            using var session = Session(Document(root));
            var before = session.Document;
            var selection = session.SelectedIds;
            bool fired = false;
            var diagnostics = new RealizationDiagnostics
            {
                Probe = reached =>
                {
                    if (!fired && reached == stage)
                    {
                        fired = true;
                        throw new InvalidOperationException("Injected " + stage);
                    }
                }
            };
            RealizationDiagnostics.Current = diagnostics;
            try
            {
                DesignEdit edit = stage == "attachment"
                    ? new DesignEdit.Place("pd.button", new(root.Id, "children", 1), Values)
                    : new DesignEdit.SetProperty(first.Id, "text", new DesignLiteral<string>("Candidate"));
                Assert.IsFalse(session.TryApply(edit, out string? error), stage);
                StringAssert.Contains(error!, "Injected " + stage);
            }
            finally { RealizationDiagnostics.Current = null; }

            Assert.IsTrue(fired, stage);
            Assert.AreSame(before, session.Document, stage);
            Assert.AreEqual(0, session.DocumentRevision, stage);
            Assert.IsFalse(session.CanUndo, stage);
            CollectionAssert.AreEqual(selection.ToArray(), session.SelectedIds.ToArray(), stage);
            Assert.AreEqual("Original", ((TextBlock)session.Realization.Visuals[first.Id]).Text, stage);
            Require(session.TryApply(new DesignEdit.SetProperty(first.Id, "text", new DesignLiteral<string>("Recovered")),
                out string? recovery), recovery);
        }
    }

    [TestMethod]
    public void FailedRecoveryBlocksEditingUntilTheCommittedTreeCanBeRebuilt()
    {
        var first = Element("pd.text-block") with { Properties = Values.Add("text", new DesignLiteral<string>("Original")) };
        var root = Element("pd.canvas") with { Children = [Edge(first)] };
        using var session = Session(Document(root));
        var edit = new DesignEdit.SetProperty(first.Id, "text", new DesignLiteral<string>("Draft"));
        RealizationDiagnostics.Current = new()
        {
            Probe = stage =>
            {
                if (stage is "recording" or "recovery") { throw new InvalidOperationException("Injected " + stage); }
            }
        };
        try
        {
            Assert.IsFalse(session.TryApply(edit, out string? error));
            StringAssert.Contains(error!, "could not be prepared");
            Assert.AreEqual(0, session.DocumentRevision);
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = session.Realization);
        }
        finally { RealizationDiagnostics.Current = null; }

        Require(session.TryApply(edit, out string? retry), retry);
        Assert.AreEqual("Draft", ((TextBlock)session.Realization.Visuals[first.Id]).Text);
    }

    [TestMethod]
    public void IncrementalObserverFailureLeavesUndoAndRedoCoherent()
    {
        var child = Element("pd.text-block") with { Properties = Values.Add("text", new DesignLiteral<string>("Original")) };
        using var session = Session(Document(Element("pd.canvas") with { Children = [Edge(child)] }));
        EventHandler observer = (_, _) => throw new InvalidOperationException("Observer failed");
        session.Changed += observer;
        Assert.ThrowsExactly<InvalidOperationException>(() => session.TryApply(
            new DesignEdit.SetProperty(child.Id, "text", new DesignLiteral<string>("Committed")), out _));
        session.Changed -= observer;
        Assert.IsTrue(session.CanUndo);
        Assert.AreEqual("Committed", ((TextBlock)session.Realization.Visuals[child.Id]).Text);
        Require(session.TryUndo(out var error), error);
        Assert.AreEqual("Original", ((TextBlock)session.Realization.Visuals[child.Id]).Text);
        Require(session.TryRedo(out error), error);
        Assert.AreEqual("Committed", ((TextBlock)session.Realization.Visuals[child.Id]).Text);
    }

    [TestMethod]
    public void ImportedSvgProvenanceRetainsBytesWhileExportingEditedGeometry()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("""
            <svg xmlns="http://www.w3.org/2000/svg" width="20" height="20">
              <rect width="10" height="10" fill="#004488"/>
            </svg>
            """);
        var art = VectorAuthoring.FromAsset(SvgAssetCodec.Import(bytes));
        var shape = (DesignVectorShape)art.Root.Children[0];
        art = art with { Root = art.Root with { Children = [shape with
        {
            Geometry = new VectorGeometry.Rectangle(new(0, 0, 13, 10))
        }] } };
        var entry = new DesignResource(Guid.NewGuid(), "Imported shape", DesignResourceKind.VectorArtwork,
            new DesignLiteral<DesignVectorArtwork>(art), [.. bytes]);
        string hash = BinaryAssets.Hash(bytes);
        var document = Document(null) with
        {
            ResourceLibrary = ImmutableDictionary<Guid, DesignResource>.Empty.Add(entry.Id, entry),
            AssetLicenses = ImmutableDictionary<string, DesignAssetLicense>.Empty.Add(hash, new("Fixture permission", true))
        };
        using var stream = new MemoryStream();
        Codec.Write(stream, document);
        stream.Position = 0;
        var restored = Codec.Read(stream);
        CollectionAssert.AreEqual(bytes, restored.ResourceLibrary[entry.Id].OriginalSvg.ToArray());
        Assert.AreEqual(new DesignAssetLicense("Fixture permission", true), restored.AssetLicenses[hash]);
        var asset = (VectorAsset)new DesignResources(restored, Registry).Get(entry.Id);
        StringAssert.Contains(SvgAssetCodec.Export(asset).Svg, "width=\"13\"");
    }

    private static void ExportFixtures(DesignDocument document, string path)
    {
        var projectExporter = new ProjectExporter(Registry, new DocumentFiles(Codec));
        foreach (var style in Enum.GetValues<CSharpFormSourceStyle>())
        {
            string project = Path.Combine(path, style.ToString());
            Directory.CreateDirectory(project);
            projectExporter.CreateProject(project, document, "PhaseC.Application", createCodeBehind: false, style: style);
            string codeBehind = Path.Combine(project, "MainWindow.cs");
            FilePublication.WriteNew(codeBehind, Encoding.UTF8.GetBytes("""
                namespace PhaseC.Application;
                internal partial class MainWindow
                {
                    private void OnSubmit(object? sender, global::PD.Controls.ActivationEventArgs args)
                    {
                        this.@subtitle.Text = "Handwritten handler received activation";
                    }
                }
                """));
            byte[] before = File.ReadAllBytes(codeBehind);
            byte[] startup = File.ReadAllBytes(Path.Combine(project, "Program.cs"));
            var label = document.Window.Content!.Children[1];
            var updated = document.Window.Content with
            {
                Children = document.Window.Content.Children.SetItem(1, label with
                {
                    Element = label.Element with { Properties = label.Element.Properties.SetItem("text", new DesignLiteral<string>("Ready to verify")) }
                })
            };
            projectExporter.ExportForm(project, document with { Window = document.Window with { Content = updated } },
                "PhaseC.Application", style);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(codeBehind));
            CollectionAssert.AreEqual(startup, File.ReadAllBytes(Path.Combine(project, "Program.cs")));
        }
    }

    internal static DesignDocument Fixture()
    {
        var resources = ImmutableDictionary.CreateBuilder<Guid, DesignResource>();
        Guid Color(string name, ColorRgba32 color) => Add(name, DesignResourceKind.Color, new DesignLiteral<ColorRgba32>(color));
        Guid Add(string name, DesignResourceKind kind, DesignValue value)
        {
            Guid id = Guid.NewGuid();
            resources.Add(id, new(id, name, kind, value));
            return id;
        }
        var blue = Color("Ocean", new(41, 107, 158));
        var gold = Color("Gold", new(235, 169, 66));
        var ink = new DesignLiteral<DrawingBrush>(new SolidBrush(new(36, 54, 74)));
        var brush = Add("Linear wash", DesignResourceKind.Brush, new DesignLiteral<DesignLinearBrush>(new(new(0, 0), new(180, 110),
            [new(0, new DesignResourceIdReference(blue)), new(1, new DesignResourceIdReference(gold))])));
        var paint = new DesignVectorPaint(new DesignResourceIdReference(brush), Affine2D.Identity, 1, VectorGradientInterpolation.PremultipliedSrgb);
        var curve = new SplineCurve2D(SplineDefinition.Clamped(4, 3, [1, .4, 1.5, 1]),
            [new(-0d, 75), new(35, 8), new(121, 108), new(180, 30)]);
        var art = Add("Curve artwork", DesignResourceKind.VectorArtwork, new DesignLiteral<DesignVectorArtwork>(
            new(new(0, 0, 180, 110), new(Guid.NewGuid(), Affine2D.Identity, .9, null,
                [new DesignVectorShape(Guid.NewGuid(), Affine2D.Identity, 1, null, VectorAuthoring.CurvePath(curve),
                    null, paint, new(8, StrokeCap.Round, StrokeJoin.Round))]))));
        var chrome = Add("Button artwork", DesignResourceKind.VectorArtwork, new DesignLiteral<DesignVectorArtwork>(
            new(new(0, 0, 180, 110), new(Guid.NewGuid(), Affine2D.Identity, 1, null,
                [new DesignVectorShape(Guid.NewGuid(), Affine2D.Identity, 1, null,
                    new VectorGeometry.RoundedRectangle(new(new(2, 4, 176, 100), new(22, 22))), paint, null, null)]))));
        var layer = new DesignAppearanceLayer(AppearanceSlot.Background, new DesignResourceIdReference(chrome), AppearanceTarget.ControlBounds,
            AppearanceScale.Stretch, LayoutAlignment.Center, LayoutAlignment.Center);
        var template = Add("Curved button", DesignResourceKind.Appearance, new DesignLiteral<DesignAppearance>(
            new(new Thickness(2), [new(StyleStates.None, StyleStates.None, [layer]),
                new(StyleStates.Hovered, StyleStates.Disabled, [layer with { Scale = AppearanceScale.Proportional }]),
                new(StyleStates.Pressed, StyleStates.Disabled, [layer with { Target = AppearanceTarget.ContentBounds }]),
                new(StyleStates.Disabled, StyleStates.None, [])], true, false)));
        var style = Add("Button theme setters", DesignResourceKind.Style, new DesignLiteral<DesignStyle>(
            new("pd.button", null, StyleStates.None, StyleStates.None,
                [new("template", new DesignResourceIdReference(template)), new("background", new DesignResourceIdReference(brush))])));
        var typography = Add("Body typography", DesignResourceKind.Typography, new DesignLiteral<PD.Rendering.Text.TextFormat>(
            new(new PD.Rendering.Text.FontDescription("Noto Sans", 14))));
        var textStyle = Add("Text palette", DesignResourceKind.Style, new DesignLiteral<DesignStyle>(
            new("pd.text-block", null, StyleStates.None, StyleStates.None,
                [new("foreground", ink), new("text-format", new DesignResourceIdReference(typography))])));
        var theme = Add("Application palette", DesignResourceKind.Theme,
            new DesignLiteral<DesignTheme>(new([brush, blue, gold, template, typography], [style, textStyle])));
        var graphCurve = new SplineCurve2D(curve.Definition, [new(1, 1), new(2.5, 7), new(7.5, 2), new(9, 6)]);
        var graph = Add("Curves", DesignResourceKind.Graph, new DesignLiteral<DesignGraph>(new(PlotView(),
            [new DesignGraphSeries.Parametric("curve", new(new DesignResourceIdReference(brush), new(.075)), graphCurve),
             new DesignGraphSeries.Scalar("keys", new(new DesignLiteral<DrawingBrush>(new SolidBrush(new(39, 117, 101))), new(.085)),
                new DesignScalarFunction.Keyframes([new(0, 1, 0), new(4, 6, 0), new(10, 1, 0)], TimelineInterpolation.CubicHermite))])));
        var timeline = Add("Channels", DesignResourceKind.Timeline, new DesignLiteral<DesignTimeline>(new(PlotView(),
            [new("channel", "First channel", [new("first", new(0, 0, 0), TimelineInterpolation.CubicHermite),
                new("second", new(5, 8, 0), Easing: new(EasingKind.Cubic)), new("third", new(10, 1, 0))],
                [new("a", "First", new(0, 5)), new("b", "Second", new(5, 10))],
                new(new DesignLiteral<DrawingBrush>(new SolidBrush(new(41, 107, 158))), new(.10)))])));
        var button = At("pd.button", "submit", 20, 15, 186, 46) with
        {
            Children = [new("content", Element("pd.text-block") with { Properties = Values.Add("text", new DesignLiteral<string>("Activate form")) }, Values)],
            EventHandlers = Strings.Add("activated", "OnSubmit")
        };
        button = button with { Properties = button.Properties.Add("background", new DesignLiteral<DrawingBrush?>(null)) };
        var label = At("pd.text-block", "subtitle", 229, 22, 420, 42);
        label = label with { Properties = label.Properties.Add("text", new DesignLiteral<string>("Advanced ProjectPD form")) };
        var first = At("pd.vector-view", null, 28, 82, 270, 159);
        var second = At("pd.vector-view", null, 344, 82, 270, 159);
        first = first with { Properties = first.Properties.Add("source", new DesignResourceIdReference(art)) };
        second = second with { Properties = second.Properties.Add("source", new DesignResourceIdReference(art)) };
        var plot = At("pd.graph-editor", null, 18, 267, 336, 208) with { PlotResourceId = graph };
        plot = plot with { Properties = plot.Properties.Add("foreground", ink).Add("horizontal-unit", new DesignLiteral<string>("m")) };
        var editor = At("pd.timeline-editor", null, 374, 267, 336, 208) with { PlotResourceId = timeline };
        editor = editor with { Properties = editor.Properties.Add("foreground", ink).Add("horizontal-unit", new DesignLiteral<string>("s")) };
        return Document(Element("pd.canvas") with
        {
            Children = [Edge(button), Edge(label), Edge(first), Edge(second), Edge(plot), Edge(editor)]
        }) with { ThemeId = theme, ResourceLibrary = resources.ToImmutable() };
    }

    private static DesignPlotView PlotView() => new(new(new(0, 10), new(-2, 10)), null, null, null, 4.2);
    private static DesignChild Edge(DesignElement element) => new("children", element, Values);
    private static DesignDocument Document(DesignElement? root) => new(Guid.NewGuid(),
        new(Guid.NewGuid(), "MainWindow", new(740, 505), root, Values), Values);
    private static DesignElement Element(string kind, string? name = null) => new(Guid.NewGuid(), kind, name, [], Values, Strings, Strings);
    private static DesignElement At(string kind, string? name, double x, double y, double width, double height) =>
        Element(kind, name) with { Properties = Values.Add("layout.canvas.left", new DesignLiteral<double>(x))
            .Add("layout.canvas.top", new DesignLiteral<double>(y)).Add("width", new DesignLiteral<double?>(width))
            .Add("height", new DesignLiteral<double?>(height)) };
    private static DesignerSession Session(DesignDocument document) =>
        new(new RetainedVisualTests.TestDispatcher(), Registry, document, new(new DesignerAppearance().Text));
    private static void Require(bool condition, string? error) => Assert.IsTrue(condition, error);
}
