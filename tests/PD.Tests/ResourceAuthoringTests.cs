using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json.Nodes;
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

namespace PD.Tests;

[TestClass]
public sealed class ResourceAuthoringTests
{
    [TestMethod]
    public void DoubleClickingAnEmptyGraphEditorCreatesConnectsAndDocksItsEditorAsOneUndoStep()
    {
        using var scene = new Scene();
        Guid graph = scene.Place("pd.graph-editor", 40, 40, 320, 200);
        var before = scene.Session.Document;

        scene.DoubleClick(scene.Center(graph));

        var resource = scene.Session.Document.ResourceLibrary.Values.Single();
        Assert.AreEqual(DesignResourceKind.Graph, resource.Kind);
        Assert.AreEqual(resource.Id, scene.Session.Realization.Model.Get(graph).Element.PlotResourceId);
        Assert.AreEqual(resource.Id, scene.Field<Guid?>("_editorResource"));
        CollectionAssert.DoesNotContain(scene.Field<WorkspaceHost>("_workspace").Layout!.HiddenPaneIds.ToArray(), "resource-editor");
        Assert.AreEqual("Graph — " + resource.Name, scene.Field<TabItem>("_editorTab").Header);
        Assert.IsTrue(Descendants(scene.Field<Border>("_editorHost")).OfType<GraphEditor>().Any());

        // A second double-click edits the connected resource instead of creating another one.
        scene.DoubleClick(scene.Center(graph));
        Assert.HasCount(1, scene.Session.Document.ResourceLibrary);

        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        scene.Publish();
        Assert.AreSame(before.ResourceLibrary, scene.Session.Document.ResourceLibrary);
        Assert.IsNull(scene.Session.Realization.Model.Get(graph).Element.PlotResourceId);
        Assert.IsNull(scene.Field<Guid?>("_editorResource"));
        CollectionAssert.Contains(scene.Field<WorkspaceHost>("_workspace").Layout!.HiddenPaneIds.ToArray(), "resource-editor");
    }

    [TestMethod]
    public void ResourcePlaceholderShowsHandCursorAndClickOpensAssignmentWhileDragStillMoves()
    {
        using var scene = new Scene();
        var art = scene.AddResource("Logo", DesignResourceKind.VectorArtwork, new DesignLiteral<DesignVectorArtwork>(
            new(new(0, 0, 480, 340), new(Guid.NewGuid(), Affine2D.Identity, 1, null, []))));
        Guid view = scene.Place("pd.vector-view", 40, 40, 300, 180);
        var center = scene.Center(view);

        scene.Pointer(PointerPacketKind.Move, center, PointerButtons.None);
        Assert.AreEqual(CursorShape.Hand, scene.Peer.Cursor);

        scene.Click(center);
        var menu = scene.Field<ContextMenu>("_resourceMenu");
        Assert.IsTrue(menu.IsOpen);
        CollectionAssert.IsSubsetOf(new[] { "New vector artwork", "Import SVG…", "Assign vector artwork", "Resource browser" },
            menu.Items.Select(item => item.Header).ToArray());
        var assign = menu.Items.Single(item => item.Header == "Assign vector artwork").Items.Single(item => item.Header == "Logo");
        menu.Close();
        assign.Command!.Execute(null);
        Assert.AreEqual(new DesignResourceIdReference(art), scene.Session.Realization.Model.Get(view).Element.Properties["source"]);
        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        scene.Publish();

        double left = Read(scene.Session.Realization.Model.Get(view).Element, BuiltInDesignControls.Left);
        scene.Pointer(PointerPacketKind.Press, center, PointerButtons.Primary, PointerButton.Primary, 1);
        scene.Pointer(PointerPacketKind.Move, center + new Vector2D(48, 0), PointerButtons.Primary);
        scene.Pointer(PointerPacketKind.Release, center + new Vector2D(48, 0), PointerButtons.None, PointerButton.Primary, 1);
        scene.Publish();
        Assert.IsGreaterThan(left, Read(scene.Session.Realization.Model.Get(view).Element, BuiltInDesignControls.Left));
        Assert.IsFalse(menu.IsOpen);
        Assert.IsFalse(scene.Session.Realization.Model.Get(view).Element.Properties.ContainsKey("source"));
    }

    [TestMethod]
    public void DoubleClickOnControlsWithoutResourcesKeepsOrdinarySelection()
    {
        using var scene = new Scene();
        Guid button = scene.Place("pd.button", 40, 40, 140, 40);
        var library = scene.Session.Document.ResourceLibrary;
        scene.DoubleClick(scene.Center(button));
        Assert.AreSame(library, scene.Session.Document.ResourceLibrary);
        Assert.IsFalse(scene.Field<ContextMenu>("_resourceMenu").IsOpen);
        CollectionAssert.AreEqual(new[] { button }, scene.Session.SelectedIds.ToArray());
    }

    [TestMethod]
    public void DockedPlotEditorFollowsUndoAndKeepsRenamesMadeWhileOpen()
    {
        using var scene = new Scene();
        scene.Call("CreateResource", DesignResourceKind.Graph, null);
        scene.Publish();
        var entry = scene.Session.Document.ResourceLibrary.Values.Single();
        var host = scene.Field<Border>("_editorHost");
        var plot = Descendants(host).OfType<GraphEditor>().Single();

        scene.Press(host, "Add series");
        Assert.HasCount(1, Graph(scene).Series);
        Assert.IsTrue(scene.Session.TryApply(new DesignEdit.SetResourceEntry(scene.Session.Document.ResourceLibrary[entry.Id] with
            { Name = "Speed" }), out var error), error);
        scene.Publish();
        Assert.AreEqual("Graph — Speed", scene.Field<TabItem>("_editorTab").Header);

        scene.Press(host, "Remove selected series");
        Assert.AreEqual("Speed", scene.Session.Document.ResourceLibrary[entry.Id].Name);
        Assert.IsEmpty(Graph(scene).Series);
        Assert.IsEmpty(plot.Series);

        Assert.IsTrue(scene.Session.TryUndo(out error), error);
        scene.Publish();
        Assert.HasCount(1, Graph(scene).Series);
        Assert.HasCount(1, plot.Series);
        Assert.IsTrue(scene.Session.TryUndo(out error), error);
        scene.Publish();
        Assert.AreEqual("Graph — " + entry.Name, scene.Field<TabItem>("_editorTab").Header);

        static DesignGraph Graph(Scene scene) =>
            (DesignGraph)scene.Session.Document.ResourceLibrary.Values.Single().Value.LiteralValue!;
    }

    [TestMethod]
    public void InspectorPlotStripCreatesAndConnectsAndBrushRowsShowSwatchesInsteadOfKeyRows()
    {
        using var scene = new Scene();
        Guid timeline = scene.Place("pd.timeline-editor", 40, 40, 320, 200);
        var strip = scene.Field<Border>("_resourceStrip");
        Assert.AreEqual(Visibility.Visible, strip.Visibility);
        var choices = Descendants(strip).OfType<ComboBox>().Single();
        Assert.AreEqual("Not connected", choices.Items[0].Text);
        var before = scene.Session.Document;

        scene.Press(strip, "New");
        var resource = scene.Session.Document.ResourceLibrary.Values.Single();
        Assert.AreEqual(DesignResourceKind.Timeline, resource.Kind);
        Assert.AreEqual(resource.Id, scene.Session.Realization.Model.Get(timeline).Element.PlotResourceId);
        Assert.IsTrue(Descendants(scene.Field<Border>("_resourceStrip")).OfType<Button>().Any(button => Text(button) == "Edit"));
        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        Assert.AreSame(before.ResourceLibrary, scene.Session.Document.ResourceLibrary);

        Guid label = scene.Place("pd.button", 40, 300, 160, 34);
        var brush = scene.AddResource("Ink", DesignResourceKind.Brush,
            new DesignLiteral<DesignSolidBrush>(new(new DesignLiteral<ColorRgba32>(new(10, 20, 30)))));
        Assert.IsTrue(scene.Session.TryApply(new DesignEdit.SetProperty(label, "background", new DesignResourceIdReference(brush)), out error), error);
        scene.Session.TrySelect([label]);
        scene.Publish();
        var row = scene.Session.Inspect(label).GetProperties().Single(item => item.Descriptor.Id == "resource/background");
        Assert.AreEqual("Ink", row.Value.EffectiveValue);
        var inspector = scene.Field<PropertyGrid>("_inspector");
        var chip = Descendants(inspector).OfType<Button>().Single(button => button.AccessibleName == "Edit brush Background");
        Assert.IsTrue(Descendants(chip).OfType<TextBlock>().Any(text => text.Text == "Ink · shared brush"));
        Assert.IsFalse(Descendants(inspector).OfType<TextBlock>().Any(text => text.Text == "Background key"));
    }

    [TestMethod]
    public void ResourceCatalogSearchesCategoriesUsageAndSelection()
    {
        using var scene = new Scene();
        Guid graph = scene.Place("pd.graph-editor", 40, 40, 320, 200);
        scene.AddResource("Accent", DesignResourceKind.Color, new DesignLiteral<ColorRgba32>(new(1, 2, 3)));
        var speed = scene.AddResource("Speed", DesignResourceKind.Graph, new DesignLiteral<DesignGraph>(new(
            new(new(new(0, 10), new(-2, 10)), null, null, null, null), [])));
        Assert.IsTrue(scene.Session.TryApply(new DesignEdit.SetPlotResource(graph, speed), out var error), error);
        var document = scene.Session.Document;

        // New forms carry the reference appearance as legacy keyed resources. They are listed after library resources.
        string[] Query(string search, string filter, params Guid[] selection) =>
            [.. ResourceCatalog.Query(document, scene.Session.GetResourceUses, search, filter, selection)
                .Where(row => row.LegacyKey is null).Select(row => row.Text)];

        CollectionAssert.AreEqual(new[] { "Color · Accent · unused", "Graph · Speed · 1 use" }, Query("", ResourceCatalog.AllFilter));
        CollectionAssert.AreEqual(new[] { "Graph · Speed · 1 use" }, Query("SPE", ResourceCatalog.AllFilter));
        CollectionAssert.AreEqual(new[] { "Graph · Speed · 1 use" }, Query("plots", ResourceCatalog.AllFilter));
        CollectionAssert.AreEqual(new[] { "Color · Accent · unused" }, Query("", "Paint"));
        CollectionAssert.AreEqual(new[] { "Color · Accent · unused" }, Query("", ResourceCatalog.UnusedFilter));
        CollectionAssert.AreEqual(new[] { "Graph · Speed · 1 use" }, Query("", ResourceCatalog.SelectionFilter, graph));
        Assert.IsEmpty(Query("", ResourceCatalog.SelectionFilter));
        var legacy = ResourceCatalog.Query(document, scene.Session.GetResourceUses, "", ResourceCatalog.LegacyFilter, []);
        Assert.HasCount(document.Resources.Count, legacy);
        Assert.IsTrue(legacy.All(row => row.Resource is null && row.Text == "Legacy · " + row.LegacyKey));

        var filter = scene.Field<ComboBox>("_resourceFilter");
        filter.SelectedIndex = ResourceCatalog.Filters.IndexOf(ResourceCatalog.UnusedFilter);
        scene.Call("RefreshResourceBrowser", true);
        CollectionAssert.AreEqual(new[] { "Color · Accent · unused" },
            scene.Field<ListBox>("_resourceList").Items.Select(item => item.Text).ToArray());
    }

    [TestMethod]
    public void AssignedEmptyPlotHintPointsToItsEditor()
    {
        using var scene = new Scene();
        Guid graph = scene.Place("pd.graph-editor", 40, 40, 320, 200);
        Assert.IsTrue(HasText(scene, "Assign a graph resource"));
        var speed = scene.AddResource("Speed", DesignResourceKind.Graph, new DesignLiteral<DesignGraph>(new(
            new(new(new(0, 10), new(-2, 10)), null, null, null, null), [])));
        Assert.IsTrue(scene.Session.TryApply(new DesignEdit.SetPlotResource(graph, speed), out var error), error);
        scene.Publish();
        Assert.IsFalse(HasText(scene, "Assign a graph resource"));
        Assert.IsTrue(HasText(scene, "Double-click to add graph series"));

        static bool HasText(Scene scene, string text) => scene.Input.PresentedSnapshot!.Commands.Commands.ToArray()
            .OfType<DrawingCommand.TextDraw>().Any(command => command.Layout.Text == text);
    }

    [TestMethod]
    public void SavedArrangementsGainResourcePanesAndPlacementSettingIsValidated()
    {
        using var scene = new Scene();
        var legacy = new WorkspaceLayout(new DockSplit("outer", new(Orientation.Horizontal, new(GridUnit.Fixed, 240, 135), new(GridUnit.Star, 1, 330)),
            new DockSplit("left", new(Orientation.Vertical, new(GridUnit.Star, 3, 110), new(GridUnit.Star, 2, 100)),
                new DockGroup("tools", DockRole.Tool, ["toolbox"], "toolbox"), new DockGroup("objects", DockRole.Tool, ["hierarchy"], "hierarchy")),
            new DockSplit("right", new(Orientation.Horizontal, new(GridUnit.Star, 1, 150), new(GridUnit.Fixed, 330, 175)),
                new DockGroup("document", DockRole.Document, ["design"], "design"), new DockGroup("properties", DockRole.Tool, ["inspector"]))),
            ["inspector"]);
        var migrated = (WorkspaceLayout)typeof(DesignerWorkspace).GetMethod("WithAuxiliaryPanes", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [legacy])!;
        var groups = Nodes(migrated.Root).OfType<DockGroup>().ToArray();
        CollectionAssert.AreEqual(new[] { "hierarchy", "resources" }, groups.Single(group => group.Id == "objects").PaneIds.ToArray());
        Assert.AreEqual("hierarchy", groups.Single(group => group.Id == "objects").SelectedPaneId);
        var editors = groups.Single(group => group.PaneIds.Contains("resource-editor"));
        Assert.AreEqual(DockRole.Document, editors.Role);
        Assert.IsTrue(Nodes(migrated.Root).OfType<DockSplit>().Any(split =>
            split.First is DockGroup { Id: "document" } && split.Second == editors));
        CollectionAssert.AreEquivalent(new[] { "inspector", "resource-editor", "output", "source" }, migrated.HiddenPaneIds.ToArray());
        var host = scene.Field<WorkspaceHost>("_workspace");
        host.SetWorkspace(host.Panes, migrated);
        var saved = new WorkspacePreferences(Layout: WorkspacePreferences.Pane.From(migrated.Root), Hidden: [.. migrated.HiddenPaneIds]);
        Assert.AreEqual(migrated.HiddenPaneIds.Length, saved.RestoreLayout().HiddenPaneIds.Length);

        var diagnostics = new List<string>();
        var values = DesignerSettings.Decode(new JsonObject { ["ResourceEditorPlacement"] = "Sideways" }, diagnostics);
        Assert.AreEqual("Docked", values.ResourceEditorPlacement);
        CollectionAssert.Contains(diagnostics, "Invalid Designer setting: ResourceEditorPlacement.");
        Assert.AreEqual("Window", DesignerSettings.Decode(new JsonObject { ["ResourceEditorPlacement"] = "Window" }, []).ResourceEditorPlacement);
    }

    [TestMethod]
    public void ResourcePanesAndEditorPlacementPersistThroughTheSettingsStore()
    {
        string directory = Directory.CreateTempSubdirectory("ProjectPD-Resources-").FullName;
        try
        {
            string path = Path.Combine(directory, "settings.json");
            var queue = new M6AuthoringTests.QueueDispatcher();
            using (var workspace = new DesignerWorkspace(queue, new DesignerAppearance(), path))
            {
                var registry = typeof(DesignerWorkspace).GetField("_commandRegistry", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .GetValue(workspace)!;
                Execute("resources.editor.window");
                Execute("resources.browser");
                queue.Flush();
                var layout = ((WorkspaceHost)Get(workspace, "_workspace")).Layout!;
                CollectionAssert.DoesNotContain(layout.HiddenPaneIds.ToArray(), "resources");
                Assert.IsTrue(Nodes(layout.Root).OfType<DockGroup>().Single(group => group.PaneIds.Contains("resources"))
                    .SelectedPaneId == "resources");

                void Execute(string id)
                {
                    var entry = registry.GetType().GetProperty("Item")!.GetValue(registry, [id])!;
                    var command = (IControlCommand)entry.GetType().GetProperty("Command")!.GetValue(entry)!;
                    Assert.IsTrue(command.CanExecute(null));
                    command.Execute(null);
                }
            }
            using (var reopened = new DesignerWorkspace(new M6AuthoringTests.QueueDispatcher(), new DesignerAppearance(), path))
            {
                Assert.AreEqual("Window", ((WorkspacePreferences)Get(reopened, "_preferences")).ResourceEditorPlacement);
                var layout = ((WorkspaceHost)Get(reopened, "_workspace")).Layout!;
                CollectionAssert.DoesNotContain(layout.HiddenPaneIds.ToArray(), "resources");
                CollectionAssert.Contains(layout.HiddenPaneIds.ToArray(), "resource-editor");
                var output = ((Queue<string>)Get(reopened, "_output")).ToArray();
                Assert.IsFalse(output.Any(line => line.Contains("reset", StringComparison.OrdinalIgnoreCase)), string.Join("; ", output));
            }
        }
        finally { Directory.Delete(directory, recursive: true); }

        static object Get(DesignerWorkspace workspace, string name) =>
            typeof(DesignerWorkspace).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(workspace)!;
    }

    private static double Read(DesignElement element, string property) => ((DesignLiteral<double>)element.Properties[property]).Value;

    internal static string? Text(Button button) => button.Content as TextBlock is { } text ? text.Text : null;

    internal static IEnumerable<Visual> Descendants(Visual visual)
    {
        foreach (Visual child in visual.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) { yield return descendant; }
        }
    }

    private static IEnumerable<DockNode> Nodes(DockNode node) =>
        node is DockSplit split ? [split, .. Nodes(split.First), .. Nodes(split.Second)] : [node];

    internal sealed class Scene : IDisposable
    {
        private readonly Size2D _viewport;
        internal readonly M6AuthoringTests.QueueDispatcher Queue = new();
        internal readonly DesignerWorkspace Workspace;
        internal readonly VisualTree Tree;
        internal readonly InputManager Input;
        internal readonly InputFixture.TestPeer Peer = new();

        internal Scene(Size2D? viewport = null)
        {
            _viewport = viewport ?? new(1440, 900);
            Workspace = new(Queue, new DesignerAppearance());
            Tree = new(Queue) { Root = Workspace.Root };
            Input = new(Tree);
            Input.Bind(Peer);
            Input.SetKeyboardActive(Peer, true);
            Publish();
        }

        internal DesignerSession Session => Workspace.Session;

        internal void Publish()
        {
            for (int pass = 0; pass < 2; pass++)
            {
                Queue.Flush();
                Input.SetPresented(Peer, Tree.Update(_viewport));
            }
            Queue.Flush();
        }

        internal Guid Place(string type, double left, double top, double width, double height)
        {
            var canvas = Session.Document.Window.Content!;
            var properties = BuiltInDesignControls.Values((BuiltInDesignControls.Left, new DesignLiteral<double>(left)),
                (BuiltInDesignControls.Top, new DesignLiteral<double>(top)),
                ("width", new DesignLiteral<double?>(width)), ("height", new DesignLiteral<double?>(height)));
            Assert.IsTrue(Session.TryApply(new DesignEdit.Place(type, new(canvas.Id, "children", canvas.Children.Length), properties),
                out var error), error);
            Publish();
            return Session.SelectedIds.Single();
        }

        internal Guid AddResource(string name, DesignResourceKind kind, DesignValue value)
        {
            var id = Guid.NewGuid();
            Assert.IsTrue(Session.TryApply(new DesignEdit.SetResourceEntry(new(id, name, kind, value)), out var error), error);
            Publish();
            return id;
        }

        internal Point2D Center(Guid id)
        {
            var design = Session.Realization;
            var visual = design.Visuals[id];
            Assert.IsTrue(design.Snapshot.TryGetPlacement(visual, out var placement));
            Assert.IsTrue(design.Snapshot.TryConvertPoint(visual, null,
                new(placement.LocalBounds.Width / 2, placement.LocalBounds.Height / 2), out var document));
            Assert.IsTrue(Workspace.Surface.TryDocumentToViewport(document, out var viewport));
            return viewport;
        }

        internal void Pointer(PointerPacketKind kind, Point2D point, PointerButtons buttons,
            PointerButton button = PointerButton.None, int clicks = 0) =>
            Input.ReceivePointer(Peer, new(new(InputFixture.Mouse, PointerDeviceKind.Mouse, point.X, point.Y, buttons,
                KeyModifiers.None, true), kind, button, clicks));

        internal void Click(Point2D point, int clicks = 1)
        {
            Pointer(PointerPacketKind.Press, point, PointerButtons.Primary, PointerButton.Primary, clicks);
            Pointer(PointerPacketKind.Release, point, PointerButtons.None, PointerButton.Primary, clicks);
            Publish();
        }

        internal void DoubleClick(Point2D point)
        {
            Click(point, 1);
            Click(point, 2);
        }

        internal void Press(Visual within, string label)
        {
            var button = Descendants(within).OfType<Button>().First(item => Text(item) == label);
            button.Command!.Execute(null);
            Publish();
        }

        internal T Field<T>(string name) =>
            (T)typeof(DesignerWorkspace).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Workspace)!;

        internal object? Call(string name, params object?[] args) => typeof(DesignerWorkspace)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(Workspace, args);

        public void Dispose()
        {
            Input.Dispose();
            Tree.Dispose();
            Workspace.Dispose();
        }
    }
}
