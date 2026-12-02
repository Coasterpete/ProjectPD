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
using PD.Rendering.Skia;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Tests;

[TestClass]
public sealed class M6AuthoringTests
{
    [TestMethod]
    public void InspectorKeepsCompatibleEditorAcrossAnotherPropertyChange()
    {
        var target = new Button();
        var editors = new PropertyEditorRegistry();
        TextBox? background = null;
        editors.Register(Control.BackgroundProperty, row => background = new TextBox { Text = "Original" });
        var grid = new PropertyGrid { Source = new PropertyObjectInspectionSource(target), Editors = editors };
        using var tree = new VisualTree(new RetainedVisualTests.TestDispatcher()) { Root = grid };
        tree.Update(new(320, 300));
        var editor = background!;
        editor.Text = "Uncommitted draft";
        target.Height = 85;
        Assert.AreSame(editor, background);
        Assert.AreEqual("Uncommitted draft", editor.Text);
        Assert.AreSame(tree, editor.Tree);
    }

    [TestMethod]
    public void SharedInspectorEditsCommitOnceAndRejectEveryTargetAtomically()
    {
        var dispatcher = new QueueDispatcher();
        using var workspace = new DesignerWorkspace(dispatcher, new DesignerAppearance());
        var session = workspace.Session;
        var rootId = session.Document.Window.Id;
        Assert.IsTrue(session.TryApply(new DesignEdit.Place("pd.canvas", new(rootId, "content", 0),
            BuiltInDesignControls.EmptyValues), out var error), error);
        Guid canvas = session.SelectedIds[0];
        Assert.IsTrue(session.TryApply(new DesignEdit.Place("pd.button", new(canvas, "children", 0),
            BuiltInDesignControls.EmptyValues), out error), error);
        Guid first = session.SelectedIds[0];
        Assert.IsTrue(session.TryApply(new DesignEdit.Place("pd.button", new(canvas, "children", 1),
            BuiltInDesignControls.EmptyValues), out error), error);
        Guid second = session.SelectedIds[0];
        Assert.IsTrue(session.TrySelect([first, second]));
        dispatcher.Flush();
        var source = (IDocumentPropertyInspection)Find<PropertyGrid>(workspace.Root).Source!;
        long revision = session.DocumentRevision;
        Assert.IsTrue(source.TryEdit("width", new(true, 86d), out bool changed, out error), error);
        Assert.IsTrue(changed);
        Assert.AreEqual(revision + 1, session.DocumentRevision);
        Assert.AreEqual(86d, session.Realization.Visuals[first].Width);
        Assert.AreEqual(86d, session.Realization.Visuals[second].Width);
        Assert.IsFalse(source.TryEdit("width", new(true, -1d), out changed, out error));
        Assert.IsFalse(changed);
        Assert.AreEqual(86d, session.Realization.Visuals[first].Width);
        Assert.AreEqual(86d, session.Realization.Visuals[second].Width);
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.AreNotEqual(86d, session.Realization.Visuals[first].Width);
        Assert.AreNotEqual(86d, session.Realization.Visuals[second].Width);
        double signedZero = BitConverter.Int64BitsToDouble(long.MinValue);
        Assert.IsTrue(session.TryApply(new DesignEdit.Batch("Seed exact values",
            [new DesignEdit.SetProperty(first, "margin", new DesignLiteral<Thickness>(new(signedZero, 0, 0, 0))),
             new DesignEdit.SetProperty(second, "margin", new DesignLiteral<Thickness>(new(double.Epsilon, 0, 0, 0)))]),
            out error), error);
        Assert.IsTrue(source.TryEdit("margin", new(true, new PropertyValueTransform(value =>
        {
            var margin = (Thickness)value!;
            return new Thickness(margin.Left, 2, margin.Right, margin.Bottom);
        })), out changed, out error), error);
        Assert.IsTrue(changed);
        var elements = session.Document.Window.Content!.Children;
        double[] left = [.. elements.Select(child => ((DesignLiteral<Thickness>)child.Element.Properties["margin"]).Value.Left)];
        Assert.AreEqual(long.MinValue, BitConverter.DoubleToInt64Bits(left[0]));
        Assert.AreEqual(BitConverter.DoubleToInt64Bits(double.Epsilon), BitConverter.DoubleToInt64Bits(left[1]));
    }

    [TestMethod]
    public void SyntheticCompositionKeepsPreeditTransientAndCommitsOnceWithUndo()
    {
        var editor = new TextBox { Text = "A😀B" };
        using var tree = new VisualTree(new RetainedVisualTests.TestDispatcher()) { Root = new ControlRoot { Content = editor } };
        using var input = new InputManager(tree);
        var peer = new InputFixture.TestPeer();
        input.Bind(peer);
        input.SetKeyboardActive(peer, true);
        input.SetPresented(peer, tree.Update(new(220, 70)));
        Assert.IsTrue(editor.TryFocus());
        editor.Select(1, 3);
        Assert.IsTrue(input.BeginTextComposition(peer));
        input.UpdateTextComposition(peer, new("かな", 1, [new(0, 2, true)]));
        Assert.AreEqual("A😀B", editor.Text);
        Assert.IsFalse(editor.CanUndo);
        input.EndTextComposition(peer, "漢字");
        input.EndTextComposition(peer, "漢字");
        Assert.AreEqual("A漢字B", editor.Text);
        Assert.IsTrue(editor.Undo());
        Assert.AreEqual("A😀B", editor.Text);
        Assert.IsTrue(editor.Redo());
        Assert.AreEqual("A漢字B", editor.Text);
        Assert.IsTrue(input.BeginTextComposition(peer));
        input.UpdateTextComposition(peer, new("cancel", 6, []));
        Assert.IsTrue(input.TryFocus(null));
        input.EndTextComposition(peer, "cancel");
        Assert.AreEqual("A漢字B", editor.Text);
    }

    [TestMethod]
    public void ClosingPreviewReleasesItsTreeWithoutPostingToTheDispatcher()
    {
        var dispatcher = new RetainedVisualTests.TestDispatcher();
        var appearance = new DesignerAppearance();
        var doc = new DesignDocument(Guid.NewGuid(), new(Guid.NewGuid(), "PreviewForm", new(250, 175), null,
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues);
        using var session = new DesignerSession(dispatcher, DesignControlRegistry.CreateBuiltIn(), doc,
            new(appearance.Text, appearance.Theme));
        var surface = new DesignerSurface(session);
        using var tree = new VisualTree(dispatcher) { Root = new ControlRoot { Content = surface } };
        using var input = new InputManager(tree);
        var peer = new InputFixture.TestPeer();
        input.Bind(peer);
        input.SetPresented(peer, tree.Update(new(270, 190)));
        Assert.IsTrue(surface.TrySetMode(DesignerMode.Preview, out var error), error);
        tree.Dispose();
        Assert.AreEqual(DesignerMode.Design, surface.Mode);
    }

    [TestMethod]
    public void GraphicalAlphaDragCommitsOnceAndLeavesOriginalColorChannelsIntact()
    {
        var color = new ColorEditor { Color = new(17, 34, 91, 0), ShowPicker = true };
        var picker = color.Children[0].Children[1];
        using var tree = new VisualTree(new RetainedVisualTests.TestDispatcher()) { Root = new ControlRoot { Content = color } };
        using var input = new InputManager(tree);
        var peer = new InputFixture.TestPeer();
        input.Bind(peer);
        input.SetKeyboardActive(peer, true);
        var snapshot = tree.Update(new(240, 360));
        input.SetPresented(peer, snapshot);
        Assert.IsTrue(snapshot.TryGetPlacement(picker, out var placement));
        int commits = 0;
        color.EditCommitted += (_, _) => commits++;
        Pointer(PointerPacketKind.Press, .1, PointerButtons.Primary, PointerButton.Primary);
        Pointer(PointerPacketKind.Move, .5, PointerButtons.Primary);
        Assert.AreEqual(new ColorRgba32(17, 34, 91, 0), color.Color);
        Pointer(PointerPacketKind.Release, .5, PointerButtons.None, PointerButton.Primary);
        Assert.AreEqual(new ColorRgba32(17, 34, 91, 128), color.Color);
        Assert.AreEqual(1, commits);

        void Pointer(PointerPacketKind kind, double fraction, PointerButtons buttons, PointerButton button = default)
        {
            var local = new Point2D(placement.LocalBounds.Width * fraction, placement.LocalBounds.Height - 8);
            var world = placement.LocalToViewport.Transform(local);
            input.ReceivePointer(peer, new(new(InputFixture.Mouse, PointerDeviceKind.Mouse,
                world.X, world.Y, buttons, KeyModifiers.None, true), kind, button));
        }
    }

    [TestMethod]
    public void WorkspacePreferencesRoundTripAndRejectInvalidValues()
    {
        using var directory = new ExportDirectory(null);
        string path = Path.Combine(directory.Path, "workspace.json");
        var node = new DockSplit("main", new(Orientation.Horizontal, new(GridUnit.Star, 2), new(GridUnit.Fixed, 290, 200)),
            new DockGroup("document", DockRole.Document, ["design"], "design"),
            new DockGroup("tools", DockRole.Tool, ["inspector", "toolbox"], "toolbox"));
        var original = new WorkspacePreferences(Layout: WorkspacePreferences.Pane.From(node), Hidden: ["inspector"],
            Toolbar: ["Preview", "Zoom"], Dark: true, NumberFormat: "E4", NumberCulture: "de-DE");
        original.Write(path);
        var read = WorkspacePreferences.Read(path, out var error);
        Assert.IsNull(error);
        Assert.AreEqual("de-DE", read.NumberCulture);
        CollectionAssert.AreEqual(new[] { "inspector" }, read.RestoreLayout().HiddenPaneIds.ToArray());
        Assert.AreEqual(((DockSplit)read.RestoreLayout().Root).Definition, node.Definition);
        File.WriteAllText(path, """{"Version":1,"NumberFormat":"BAD"}""");
        Assert.AreEqual(new WorkspacePreferences(), WorkspacePreferences.Read(path, out error));
        Assert.IsNotNull(error);
    }

    [TestMethod]
    public void AdaptiveTicksRemainBoundedAtSmallAndLargeRepresentableDomains()
    {
        ParameterInterval[] domains = [new(-123, 456), new(-double.Epsilon, double.Epsilon),
            new(1e308, Math.BitIncrement(1e308)), new(-1e307, 8e307)];
        foreach (ParameterInterval domain in domains)
        {
            var ticks = PlotTicks.Create(domain, 970);
            Assert.IsGreaterThanOrEqualTo(2, ticks.Major.Length);
            Assert.IsLessThanOrEqualTo(72, ticks.Major.Length);
            Assert.IsLessThanOrEqualTo(72, ticks.Minor.Length);
            Assert.IsTrue(ticks.Major.Concat(ticks.Minor).All(value =>
                double.IsFinite(value) && value >= domain.Minimum && value <= domain.Maximum));
            CollectionAssert.AreEqual(ticks.Major.Distinct().Order().ToArray(), ticks.Major.ToArray());
        }
    }

    [TestMethod]
    public void AuthoredCurveReviewGeneratesBothStylesWithoutChangingHandwrittenSource()
    {
        var parent = new DirectoryInfo(AppContext.BaseDirectory);
        while (parent is not null && !File.Exists(Path.Combine(parent.FullName, "ProjectPD.slnx"))) { parent = parent.Parent; }
        Assert.IsNotNull(parent);
        string sample = Path.Combine(parent.FullName, "samples", "PD.Samples.CurveReview");
        var registry = DesignControlRegistry.CreateBuiltIn();
        var files = new DocumentFiles(new DesignDocumentCodec(registry, SkiaAssetServices.Create()));
        var exporter = new ProjectExporter(registry, files);
        var document = files.Open(Path.Combine(sample, "CurveReview.pdform")).Document;
        Assert.IsTrue(document.Window.Content!.Children.Any(child => child.Element.TypeId == "pd.stack-panel" &&
            child.Element.Children.Any(section => section.Element.TypeId == "pd.numeric-up-down") &&
            child.Element.Children.Any(section => section.Element.TypeId == "pd.text-box")));

        string? evidence = Environment.GetEnvironmentVariable("PD_M6_CURVE_REVIEW_EVIDENCE");
        using var temporary = new ExportDirectory(evidence);
        foreach (CSharpFormSourceStyle style in Enum.GetValues<CSharpFormSourceStyle>())
        {
            const string space = "ProjectPD.CurveReview";
            string folder = Directory.CreateDirectory(Path.Combine(temporary.Path, style.ToString())).FullName;
            exporter.CreateProject(folder, document, space, createCodeBehind: true, style);
            string[] handwritten = ["Program.cs", "MainWindow.cs"];
            foreach (string name in handwritten)
            {
                File.Copy(Path.Combine(sample, name), Path.Combine(folder, name), overwrite: true);
            }
            byte[][] original = handwritten.Select(name => File.ReadAllBytes(Path.Combine(folder, name))).ToArray();
            byte[] generated = File.ReadAllBytes(Path.Combine(folder, "MainWindow.g.cs"));
            exporter.ExportForm(folder, document, space, style);
            CollectionAssert.AreEqual(generated, File.ReadAllBytes(Path.Combine(folder, "MainWindow.g.cs")));
            for (int index = 0; index < handwritten.Length; index++)
            {
                CollectionAssert.AreEqual(original[index], File.ReadAllBytes(Path.Combine(folder, handwritten[index])));
            }
        }
    }

    private static T Find<T>(Visual root) where T : Visual
    {
        var pending = new Stack<Visual>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            Visual next = pending.Pop();
            if (next is T result) { return result; }
            foreach (Visual child in next.Children) { pending.Push(child); }
        }
        throw new AssertFailedException($"Could not find {typeof(T).Name}.");
    }

    private sealed class QueueDispatcher : IPlatformDispatcher
    {
        private readonly Queue<Action> _queue = new();
        public bool CheckAccess() => true;
        public void Post(Action callback) => _queue.Enqueue(callback);
        public void Run() => Flush();
        public void RequestStop() { }
        internal void Flush() { while (_queue.TryDequeue(out var action)) { action(); } }
    }

    private sealed class ExportDirectory(string? destination) : IDisposable
    {
        internal string Path { get; } = destination is null ? Directory.CreateTempSubdirectory("pd-curve-review-").FullName
            : Directory.CreateDirectory(destination).FullName;
        public void Dispose() { if (destination is null) { Directory.Delete(Path, recursive: true); } }
    }
}
