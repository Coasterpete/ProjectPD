using System.Collections.Immutable;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Designer;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Themes;

namespace PD.Tests;

[TestClass]
public sealed class DesignerTests
{
    private static readonly ImmutableDictionary<string, DesignValue> Empty = ImmutableDictionary<string, DesignValue>.Empty;
    private static readonly ImmutableDictionary<string, string> EmptyNames = ImmutableDictionary<string, string>.Empty;
    private static readonly WindowSize Size = new(390, 310);
    private static readonly DesignControlRegistry Registry = DesignControlRegistry.CreateBuiltIn();

    [TestMethod]
    public void BuiltInCatalogIsExplicitSearchableAndCanRealizeEachControl()
    {
        var descriptors = Registry.Search();
        Assert.HasCount(27, descriptors);
        Assert.AreEqual("pd.numeric-up-down", Registry.Search("numeric", "input").Single().TypeId);
        CollectionAssert.AreEqual(descriptors.ToArray(), Registry.Search().ToArray());
        Assert.ThrowsExactly<ArgumentException>(() => Registry.With(descriptors[0]));
        foreach (var descriptor in descriptors)
        {
            using var session = Create();
            var id = Place(session, descriptor.TypeId);
            Assert.IsTrue(descriptor.RuntimeType.IsInstanceOfType(session.Realization.Visuals[id]), descriptor.TypeId);
        }

        using var buttonSession = Create();
        Guid button = Place(buttonSession, "pd.button");
        var label = buttonSession.Document.Window.Content!.Children.Single();
        Assert.AreEqual("content", label.SlotId);
        Assert.AreEqual("Button", Read<string>(label.Element, "text"));
        Assert.AreSame(buttonSession.Realization.Visuals[label.Element.Id],
            ((Button)buttonSession.Realization.Visuals[button]).Content);
    }

    [TestMethod]
    public void ExplicitDefaultNullAndResourceLayersSurviveClearUndoAndRedo()
    {
        using var session = Create();
        var id = Place(session, "pd.text-block");
        Apply(session, new DesignEdit.SetProperty(id, "width", new DesignLiteral<double?>(null)));
        Apply(session, new DesignEdit.SetProperty(id, "is-enabled", new DesignLiteral<bool>(true)));
        Apply(session, new DesignEdit.SetResource("headline", new DesignLiteral<string>("Resolved")));
        Apply(session, new DesignEdit.SetProperty(id, "text", new DesignResourceReference("headline")));

        var inspector = session.Inspect(id);
        var width = ReadRow(inspector, "width");
        Assert.IsTrue(width.Value.Local.HasValue);
        Assert.IsNull(width.Value.Local.Value);
        Assert.IsTrue(ReadRow(inspector, "is-enabled").Value.Local.HasValue);
        Assert.AreEqual("Resolved", ReadRow(inspector, "text").Value.EffectiveValue);
        Assert.AreEqual("headline", ReadRow(inspector, "resource/text").Value.Local.Value);

        Assert.IsTrue(inspector.TryClearLocalValue("width", out var error), error);
        Assert.IsFalse(inspector.TrySetLocalValue("text", "stale", out _));
        Assert.IsFalse(ReadRow(session.Inspect(id), "width").Value.Local.HasValue);
        Assert.IsTrue(session.TryUndo(out error), error);
        Assert.IsTrue(ReadRow(session.Inspect(id), "width").Value.Local.HasValue);
        Assert.IsTrue(session.TryRedo(out error), error);
        Assert.IsFalse(ReadRow(session.Inspect(id), "width").Value.Local.HasValue);
    }

    [TestMethod]
    public void InheritedStyleAndThemeRemainOutsideAuthoredState()
    {
        var styleBrush = new SolidBrush(new(60, 70, 80));
        var themeBrush = new SolidBrush(new(20, 30, 40));
        var theme = new ControlTheme(ResourceDictionary.Empty, new StyleSheet(
            new Style(new(typeof(TextBlock)), StyleSetter.Value(Control.ForegroundProperty, themeBrush))));
        var registry = Registry.With(new("custom.styled", "Styled", "Custom", typeof(TextBlock),
            () =>
            {
                var block = new TextBlock();
                Styling.SetStyleSheet(block, new(new Style(new(typeof(TextBlock)),
                    StyleSetter.Value(Control.ForegroundProperty, styleBrush))));
                return block;
            }, [new("foreground", "Foreground", Control.ForegroundProperty)], [], []));
        using var session = Create(registry: registry, theme: theme);
        Guid id = Place(session, "custom.styled");
        var row = ReadRow(session.Inspect(id), "foreground");
        Assert.AreEqual(PropertyValueSource.Style, row.Value.EffectiveSource);
        Assert.AreSame(styleBrush, row.Value.Style.Value);
        Assert.AreSame(themeBrush, row.Value.Theme.Value);
        Assert.IsFalse(row.Value.Local.HasValue);
        Assert.IsEmpty(session.Document.Window.Content!.Properties);
    }

    [TestMethod]
    public void InvalidIdentityNamesSlotsAndMutableLiteralsAreRejectedAtomically()
    {
        using var session = Create();
        Guid root = Place(session, "pd.canvas");
        Guid child = Place(session, "pd.button", root, "children");
        Apply(session, new DesignEdit.Rename(child, "ConfirmButton"));
        var before = session.Document;
        long revision = session.DocumentRevision;
        Reject(session, new DesignEdit.Rename(root, "class"));
        Reject(session, new DesignEdit.Rename(root, "InitializeComponent"));
        Reject(session, new DesignEdit.Rename(root, "ConfirmButton"));
        Reject(session, new DesignEdit.SetEventHandler(child, "activated", "ConfirmButton"));
        Reject(session, new DesignEdit.SetResource("bad", new DesignLiteral<List<string>>([])));
        Reject(session, new DesignEdit.SetResource("bad", new DesignResourceReference("other")));
        Reject(session, new DesignEdit.SetProperty(child, "width", new DesignLiteral<double?>(double.NaN)));
        Reject(session, new DesignEdit.SetProperty(child, "background", new DesignResourceReference("missing")));
        Reject(session, new DesignEdit.MoveTo(root, new(child, "content", 0), true));
        Reject(session, new DesignEdit.Place("pd.button", new(child, "content", 0), Empty));
        Assert.AreSame(before, session.Document);
        Assert.AreEqual(revision, session.DocumentRevision);
        var element = before.Window.Content!;
        var duplicated = element with { Children = [element.Children[0], element.Children[0]] };
        Assert.ThrowsExactly<ArgumentException>(() => Create(before with { Window = before.Window with { Content = duplicated } }));
    }

    [TestMethod]
    public void DuplicateCopiesNestedIdentitiesNamesAndDeclarationsAndHistoryKeepsThem()
    {
        using var session = Create();
        Guid canvas = Place(session, "pd.canvas");
        Guid button = Place(session, "pd.button", canvas, "children");
        var label = session.Document.Window.Content!.Children[0].Element.Children[0].Element;
        Apply(session, new DesignEdit.Batch("Configure button",
            [new DesignEdit.Rename(button, "Approve"), new DesignEdit.Rename(label.Id, "Label"),
             new DesignEdit.SetEventHandler(button, "activated", "OnApprove"),
             new DesignEdit.SetResource("label", new DesignLiteral<string>("Resource")),
             new DesignEdit.SetProperty(label.Id, "text", new DesignResourceReference("label"))]));
        Apply(session, new DesignEdit.Duplicate([button]));
        var children = session.Document.Window.Content!.Children;
        Assert.HasCount(2, children);
        var copy = children[1].Element;
        Assert.AreNotEqual(button, copy.Id);
        Assert.AreNotEqual(label.Id, copy.Children[0].Element.Id);
        Assert.AreEqual("Approve_Copy", copy.Name);
        Assert.AreEqual("Label_Copy", copy.Children[0].Element.Name);
        Assert.AreEqual("OnApprove", copy.EventHandlers["activated"]);
        Assert.AreEqual(new DesignResourceReference("label"), copy.Children[0].Element.Properties["text"]);
        Assert.IsTrue(session.TryUndo(out var error), error);
        Assert.IsTrue(session.TryRedo(out error), error);
        Assert.AreSame(copy, session.Document.Window.Content!.Children[1].Element);
        Assert.AreEqual(copy.Id, session.SelectedIds[0]);
    }

    [TestMethod]
    public void ManagedGridUsesEmptyTracksAndValidatesSpansBeforePublication()
    {
        using var session = Create();
        Guid gridId = Place(session, "pd.grid");
        var drop = DesignPlacement.Find(session, new(250, 220), "pd.text-block", null, new(new(255, 255, 255)), false, 1, 1)!;
        Assert.AreEqual(gridId, drop.Site.ParentId);
        Assert.AreEqual(1, ((DesignLiteral<int>)drop.Properties["layout.grid.row"]).Value);
        Assert.AreEqual(1, ((DesignLiteral<int>)drop.Properties["layout.grid.column"]).Value);
        var id = Place(session, "pd.text-block", gridId, "children", properties: drop.Properties);
        var grid = (GridPanel)session.Realization.Visuals[gridId];
        Assert.IsTrue(grid.TryGetTrackLayout(session.Realization.Snapshot, out var frame));
        Assert.HasCount(2, frame.RowHeights);
        Assert.HasCount(2, frame.ColumnWidths);
        Reject(session, new DesignEdit.SetProperty(id, "layout.grid.column-span", new DesignLiteral<int>(2)));
        Reject(session, new DesignEdit.SetProperty(gridId, "rows", new DesignLiteral<ImmutableArray<GridTrack>>([])));
        Apply(session, new DesignEdit.Batch("Adjust tracks and child",
            [new DesignEdit.SetProperty(gridId, "rows", new DesignLiteral<ImmutableArray<GridTrack>>([new(GridUnit.Auto, 0)])),
             new DesignEdit.SetProperty(id, "layout.grid.row", new DesignLiteral<int>(0))]));
        Assert.IsFalse(session.Document.Window.Content!.Children[0].Element.Properties.ContainsKey("layout.canvas.left"));
        Assert.IsTrue(session.TryUndo(out var error), error);
        Assert.AreEqual(1, Read<int>(session.Document.Window.Content!.Children[0].Element, "layout.grid.row"));
    }

    [TestMethod]
    public void StackDockAndTabOrderRemainAuthoredAndSingleSlotsRequireExplicitReplacement()
    {
        using var session = Create();
        Guid canvas = Place(session, "pd.canvas");
        Guid stack = Place(session, "pd.stack-panel", canvas, "children");
        Guid first = Place(session, "pd.button", stack, "children");
        Guid second = Place(session, "pd.text-block", stack, "children", 1);
        Apply(session, new DesignEdit.MoveTo(second, new(stack, "children", 0)));
        Assert.AreEqual(second, session.Realization.Model.Get(stack).Element.Children[0].Element.Id);
        Guid dock = Place(session, "pd.dock-panel", canvas, "children", 1);
        Apply(session, new DesignEdit.MoveTo(first, new(dock, "children", 0)));
        Apply(session, new DesignEdit.SetProperty(first, "layout.dock.side", new DesignLiteral<DockSide>(DockSide.Bottom)));
        Guid tabs = Place(session, "pd.tab-control", canvas, "children", 2);
        Apply(session, new DesignEdit.MoveTo(first, new(tabs, "tabs", 0)));
        Assert.IsFalse(session.Realization.Model.Get(first).Element.Properties.ContainsKey("layout.dock.side"));
        Apply(session, new DesignEdit.SetSlotProperty(first, "header", new DesignLiteral<string>("Overview")));
        Guid tabTwo = Place(session, "pd.border", tabs, "tabs", 1);
        Apply(session, new DesignEdit.MoveTo(first, new(tabs, "tabs", 1)));
        Assert.AreEqual("Overview", ((TabControl)session.Realization.Visuals[tabs]).Items[1].Header);
        Guid label = Place(session, "pd.text-block", tabTwo, "content");
        var before = session.Document;
        Reject(session, new DesignEdit.MoveTo(second, new(tabTwo, "content", 0)));
        Apply(session, new DesignEdit.MoveTo(second, new(tabTwo, "content", 0), true));
        Assert.IsFalse(session.Realization.Model.Nodes.ContainsKey(label));
        Assert.IsTrue(session.TryUndo(out var error), error);
        Assert.AreSame(before, session.Document);
        Assert.IsTrue(session.Realization.Model.Nodes.ContainsKey(label));
    }

    [TestMethod]
    public void ReparentRestoresAttachedPresenceAndSupportsSelectingCollapsedChildren()
    {
        using var session = Create();
        Guid root = Place(session, "pd.canvas");
        Guid stack = Place(session, "pd.stack-panel", root, "children");
        Guid child = Place(session, "pd.text-block", root, "children", 1, BuiltInDesignControls.Values(
            ("layout.canvas.left", new DesignLiteral<double>(0)),
            ("visibility", new DesignLiteral<Visibility>(Visibility.Collapsed))));
        Apply(session, new DesignEdit.MoveTo(child, new(stack, "children", 0)));
        Assert.IsFalse(session.Realization.Model.Get(child).Element.Properties.ContainsKey("layout.canvas.left"));
        Assert.IsTrue(session.TrySelect([child]));
        Assert.AreEqual(Visibility.Collapsed, ReadRow(session.Inspect(child), "visibility").Value.EffectiveValue);
        Assert.IsFalse(session.Realization.Snapshot.TryGetPlacement(session.Realization.Visuals[child], out _));
        Assert.IsTrue(session.TryUndo(out var error), error);
        var original = session.Realization.Model.Get(child);
        Assert.AreEqual(root, original.ParentId);
        Assert.AreEqual(0, Read<double>(original.Element, "layout.canvas.left"));
    }

    [TestMethod]
    public void RejectedFactoriesAndReplayDisposeCandidatesAndKeepHistoryCursor()
    {
        bool throwOnDraw = false;
        var elements = new List<ProbeVisual>();
        var registry = Registry.With(new("custom.probe", "Probe", "Test", typeof(ProbeVisual),
            () =>
            {
                var visual = new ProbeVisual(throwOnDraw);
                elements.Add(visual);
                return visual;
            }, [], [], []));
        using var session = Create(registry: registry);
        Place(session, "custom.probe");
        var before = session.Document;
        var live = session.Realization;
        throwOnDraw = true;
        Reject(session, new DesignEdit.SetWindowSize(new(400, 320)));
        Assert.AreSame(live, session.Realization);
        Assert.IsFalse(elements[0].Disposed);
        Assert.IsTrue(elements[1].Disposed);
        Assert.IsNull(elements[1].Tree);
        Assert.AreSame(before, session.Document);
        Assert.IsTrue(session.TryUndo(out var error), error);
        Assert.IsTrue(elements[0].Disposed);
        Assert.IsFalse(session.TryRedo(out error));
        Assert.IsNotNull(error);
        Assert.IsTrue(session.CanRedo);
        Assert.IsNull(session.Document.Window.Content);
        throwOnDraw = false;
        Assert.IsTrue(session.TryRedo(out error), error);
        Assert.AreSame(before, session.Document);
    }

    [TestMethod]
    public void ReusedFactoryAndFailedPreviewPreserveDesignAndSelection()
    {
        var visual = new ProbeVisual(false);
        var registry = Registry.With(new("custom.once", "One instance", "Test", typeof(ProbeVisual),
            () => visual, [], [], []));
        using var scene = new DesignerScene(registry);
        Guid id = Place(scene.Session, "custom.once");
        scene.Publish();
        Assert.IsFalse(scene.Surface.TrySetMode(DesignerMode.Preview, out var error));
        StringAssert.Contains(error!, "fresh, detached");
        Assert.AreEqual(DesignerMode.Design, scene.Surface.Mode);
        Assert.AreEqual(id, scene.Session.SelectedIds[0]);
        Assert.IsFalse(visual.Disposed);
    }

    [TestMethod]
    public void PublicationObserverCannotCorruptHistoryAndEqualBatchIsNoOp()
    {
        using var session = Create();
        Guid id = Place(session, "pd.text-block");
        long revision = session.DocumentRevision;
        Apply(session, new DesignEdit.Batch("Same text",
            [new DesignEdit.SetProperty(id, "text", new DesignLiteral<string>("Temporary")),
             new DesignEdit.SetProperty(id, "text", new DesignLiteral<string>("Text block"))]));
        Assert.AreEqual(revision, session.DocumentRevision);
        EventHandler observer = (_, _) => throw new ApplicationException("observer");
        session.Changed += observer;
        Assert.ThrowsExactly<ApplicationException>(() => session.TryApply(new DesignEdit.Rename(id, "Label"), out _));
        session.Changed -= observer;
        Assert.AreEqual("Label", session.Document.Window.Content!.Name);
        Assert.IsTrue(session.TryUndo(out var error), error);
        Assert.IsNull(session.Document.Window.Content!.Name);
        Assert.IsTrue(session.TryRedo(out error), error);
        Assert.AreEqual("Label", session.Document.Window.Content!.Name);
    }

    [TestMethod]
    public void ToolbarCapturePlacesControlsAndCancellationAndStaleFramesCannotEdit()
    {
        using var scene = new DesignerScene();
        scene.Tool = "pd.canvas";
        scene.ToolDrag(new(60, 70));
        Guid canvas = scene.Session.Document.Window.Content!.Id;
        scene.Tool = "pd.button";
        scene.ToolDrag(new(43.2, 68.7));
        var button = scene.Session.Document.Window.Content!.Children.Single().Element;
        Assert.AreEqual(40, Read<double>(button, "layout.canvas.left"));
        Assert.AreEqual(72, Read<double>(button, "layout.canvas.top"));
        Assert.AreEqual(button.Id, scene.Session.SelectedIds[0]);

        long revision = scene.Session.DocumentRevision;
        scene.Press(scene.ToolPoint);
        scene.Move(scene.ToViewport(new(146, 167)));
        scene.Key(Key.Escape);
        scene.Release(scene.ToViewport(new(146, 167)));
        Assert.AreEqual(revision, scene.Session.DocumentRevision);
        Assert.IsFalse(scene.Peer.Captured);

        Apply(scene.Session, new DesignEdit.Rename(canvas, "CanvasRoot"));
        scene.Press(scene.ToolPoint);
        Assert.IsFalse(scene.Peer.Captured);
        Assert.IsFalse(scene.Surface.TryViewportToDocument(new(220, 130), out _));
        scene.Publish();
        Assert.IsTrue(scene.Surface.TryViewportToDocument(new(220, 130), out _));
    }

    [TestMethod]
    public void TransformedCanvasMovementAndResizeUseStartingCoordinatesAndOneUndoEach()
    {
        using var scene = new DesignerScene();
        Guid canvas = Place(scene.Session, "pd.canvas");
        var transform = new Affine2D(1.2, 0.16, 0.08, 0.9, 21, 11);
        Apply(scene.Session, new DesignEdit.SetProperty(canvas, "local-transform", new DesignLiteral<Affine2D>(transform)));
        Guid id = Place(scene.Session, "pd.button", canvas, "children", properties: BuiltInDesignControls.Values(
            ("layout.canvas.left", new DesignLiteral<double>(24.25)), ("layout.canvas.top", new DesignLiteral<double>(32.5))));
        scene.Surface.View = new(0.84, new(14, 20));
        scene.Surface.DisplayScale = 1.5;
        scene.Publish();
        var initial = scene.Session.Document;

        Point2D start = scene.AuthoredPoint(id, new(29, 16)), end = scene.ToViewport(transform.Transform(new Point2D(24.25 + 29 + 30.5, 32.5 + 16 + 11.25)));
        long version = scene.Session.DocumentRevision;
        scene.Press(start);
        scene.Move(end, KeyModifiers.Shift);
        scene.Release(end, KeyModifiers.Shift);
        Assert.AreEqual(version + 1, scene.Session.DocumentRevision);
        var moved = scene.Session.Realization.Model.Get(id).Element;
        Assert.AreEqual(54.75, Read<double>(moved, "layout.canvas.left"), 1e-9);
        Assert.AreEqual(43.75, Read<double>(moved, "layout.canvas.top"), 1e-9);
        scene.Publish();

        Point2D corner = scene.AuthoredPoint(id, new(112, 34));
        Point2D larger = scene.AuthoredPoint(id, new(130.5, 49.25));
        scene.Press(corner);
        scene.Move(larger, KeyModifiers.Shift);
        scene.Release(larger, KeyModifiers.Shift);
        var resized = scene.Session.Realization.Model.Get(id).Element;
        Assert.AreEqual(130.5, Read<double?>(resized, "width")!.Value, 1e-9);
        Assert.AreEqual(49.25, Read<double?>(resized, "height")!.Value, 1e-9);
        Assert.IsTrue(scene.Session.TryUndo(out var error), error);
        Assert.AreSame(moved, scene.Session.Realization.Model.Get(id).Element);
        Assert.IsTrue(scene.Session.TryUndo(out error), error);
        Assert.AreSame(initial, scene.Session.Document);
    }

    [TestMethod]
    public void PreviewReceivesInputAndRestoresFocusAndAuthoredSelection()
    {
        using var scene = new DesignerScene();
        Guid canvas = Place(scene.Session, "pd.canvas");
        Guid text = Place(scene.Session, "pd.text-box", canvas, "children", properties: BuiltInDesignControls.Values(
            ("layout.canvas.left", new DesignLiteral<double>(12)), ("layout.canvas.top", new DesignLiteral<double>(14))));
        Guid button = Place(scene.Session, "pd.button", canvas, "children", 1, BuiltInDesignControls.Values(
            ("layout.canvas.left", new DesignLiteral<double>(16)), ("layout.canvas.top", new DesignLiteral<double>(83))));
        scene.Publish();
        var document = scene.Session.Document;
        long revision = scene.Session.DocumentRevision;

        scene.Click(scene.AuthoredPoint(button, new(40, 17)));
        Assert.AreEqual(button, scene.Session.SelectedIds[0]);
        Assert.AreSame(scene.Surface, scene.Input.FocusedVisual);
        Assert.IsTrue(scene.Surface.TrySetMode(DesignerMode.Preview, out var error), error);
        scene.Publish();
        var preview = (ContentControl)scene.Surface.Children[0];
        var canvasVisual = (Canvas)preview.Content!;
        var box = (TextBox)canvasVisual.Children[0];
        var runtimeButton = (Button)canvasVisual.Children[1];
        int activated = 0;
        runtimeButton.AddHandler(ButtonBase.ActivatedEvent, (_, _) => activated++);
        scene.Click(scene.ShellPoint(runtimeButton, new(40, 17)));
        Assert.AreEqual(1, activated);
        scene.Click(scene.ShellPoint(box, new(50, 15)));
        Assert.AreSame(box, scene.Input.FocusedVisual);
        scene.Input.ReceiveText(scene.Peer, "Preview only", 1);
        Assert.AreEqual("Preview only", box.Text);
        Assert.IsTrue(scene.Surface.TrySetMode(DesignerMode.Design, out error), error);
        Assert.AreSame(scene.Surface, scene.Input.FocusedVisual);
        Assert.AreEqual(button, scene.Session.SelectedIds[0]);
        Assert.AreSame(document, scene.Session.Document);
        Assert.AreEqual(revision, scene.Session.DocumentRevision);
        Assert.AreEqual("", ((TextBox)scene.Session.Realization.Visuals[text]).Text);
    }

    [TestMethod]
    public void SplitAndDockDropPreviewsUsePresentedRegions()
    {
        using var split = Create();
        Guid splitId = Place(split, "pd.split-view");
        Apply(split, new DesignEdit.SetProperty(splitId, "definition", new DesignLiteral<SplitDefinition>(
            new(Orientation.Horizontal, new(GridUnit.Fixed, 80), new(GridUnit.Star, 1)))));
        var options = new DesignerSurfaceOptions(new(255, 255, 255));
        var first = DesignPlacement.Find(split, new(30, 135), "pd.text-block", null, options, false, 1, 1);
        var second = DesignPlacement.Find(split, new(120, 135), "pd.text-block", null, options, false, 1, 1);
        Assert.AreEqual("first", first!.Site.SlotId);
        Assert.AreEqual(80, first.Preview.Width);
        Assert.AreEqual("second", second!.Site.SlotId);
        Assert.AreEqual(86, second.Preview.X);

        using var dock = Create();
        Guid dockId = Place(dock, "pd.dock-panel");
        var edge = DesignPlacement.Find(dock, new(365, 145), "pd.button", null, options, false, 1, 1);
        Assert.AreEqual(dockId, edge!.Site.ParentId);
        Assert.AreEqual(new DesignLiteral<DockSide>(DockSide.Right), edge.Properties["layout.dock.side"]);
        var center = DesignPlacement.Find(dock, new(195, 145), "pd.button", null, options, false, 1, 1);
        Assert.IsEmpty(center!.Properties);
    }

    [TestMethod]
    public void CanvasMultiSelectionMovesTogetherAndCaptureLossDropsTheDraft()
    {
        using var scene = new DesignerScene();
        Guid canvas = Place(scene.Session, "pd.canvas");
        Guid one = Place(scene.Session, "pd.button", canvas, "children", properties: BuiltInDesignControls.Values(
            ("layout.canvas.left", new DesignLiteral<double>(24)), ("layout.canvas.top", new DesignLiteral<double>(28))));
        Guid two = Place(scene.Session, "pd.button", canvas, "children", 1, BuiltInDesignControls.Values(
            ("layout.canvas.left", new DesignLiteral<double>(170)), ("layout.canvas.top", new DesignLiteral<double>(120))));
        scene.Publish();
        var first = scene.AuthoredPoint(one, new(40, 14));
        var second = scene.AuthoredPoint(two, new(40, 14));
        scene.Click(first);
        scene.Press(second, KeyModifiers.Control);
        scene.Release(second);
        CollectionAssert.AreEqual(new[] { one, two }, scene.Session.SelectedIds.ToArray());
        var target = first + new Vector2D(20.5, 13.25);
        scene.Press(first);
        scene.Move(target, KeyModifiers.Shift);
        scene.Release(target, KeyModifiers.Shift);
        Assert.AreEqual(44.5, Read<double>(scene.Session.Realization.Model.Get(one).Element, "layout.canvas.left"), 1e-9);
        Assert.AreEqual(190.5, Read<double>(scene.Session.Realization.Model.Get(two).Element, "layout.canvas.left"), 1e-9);

        scene.Publish();
        var current = scene.Session.Document;
        first = scene.AuthoredPoint(one, new(40, 14));
        scene.Press(first);
        scene.Move(first + new Vector2D(18, 15));
        scene.Input.CaptureLost(scene.Peer, InputFixture.Mouse);
        scene.Release(first + new Vector2D(18, 15));
        Assert.AreSame(current, scene.Session.Document);
    }

    [TestMethod]
    public void PreviewAttachmentCallbackFailureRestoresPresentedDesignAndDisposesOnce()
    {
        var created = new List<ProbeVisual>();
        var registry = Registry.With(new("custom.live-failure", "Live failure", "Test", typeof(ProbeVisual),
            () =>
            {
                var visual = new ProbeVisual(false, failOnLiveAttach: true);
                created.Add(visual);
                return visual;
            }, [], [], []));
        using var scene = new DesignerScene(registry);
        Guid id = Place(scene.Session, "custom.live-failure");
        scene.Publish();
        var original = scene.Session.Document;
        Assert.IsFalse(scene.Surface.TrySetMode(DesignerMode.Preview, out var error));
        StringAssert.Contains(error!, "Live attachment failed");
        scene.Publish();
        Assert.AreEqual(DesignerMode.Design, scene.Surface.Mode);
        Assert.AreSame(original, scene.Session.Document);
        Assert.AreEqual(id, scene.Session.SelectedIds[0]);
        Assert.AreEqual(0, created[0].DisposeCount);
        Assert.AreEqual(1, created[1].DisposeCount);
        Assert.IsTrue(scene.Surface.TryDocumentToViewport(new(10, 10), out _));
    }

    [TestMethod]
    public void SessionEnforcesDispatcherOwnership()
    {
        using var session = Create();
        Exception? result = null;
        var thread = new Thread(() =>
        {
            try { _ = session.Document; }
            catch (Exception error) { result = error; }
        });
        thread.Start();
        thread.Join();
        Assert.IsInstanceOfType<InvalidOperationException>(result);
    }

    private static DesignerSession Create(DesignDocument? document = null, DesignControlRegistry? registry = null,
        ControlTheme? theme = null, IPlatformDispatcher? dispatcher = null)
    {
        var assets = SkiaAssetServices.Create();
        using var font = typeof(DesignerTests).Assembly.GetManifestResourceStream("ProjectPD.Fonts.NotoSans-Regular.ttf")!;
        var face = assets.Fonts.Load(font);
        return new(dispatcher ?? new RetainedVisualTests.TestDispatcher(), registry ?? Registry,
            document ?? new(Guid.NewGuid(), new(Guid.NewGuid(), "MainWindow", Size, null, Empty), Empty),
            new(new(assets.Text, assets.CreateFontCollection([face]), new(new(face, 13))), theme));
    }

    private static Guid Place(DesignerSession session, string type, Guid? parent = null, string slot = "content",
        int index = 0, ImmutableDictionary<string, DesignValue>? properties = null)
    {
        Apply(session, new DesignEdit.Place(type, new(parent ?? session.Document.Window.Id, slot, index), properties ?? Empty));
        return session.SelectedIds.Single();
    }

    private static void Apply(DesignerSession session, DesignEdit edit) =>
        Assert.IsTrue(session.TryApply(edit, out var error), error);

    private static void Reject(DesignerSession session, DesignEdit edit) =>
        Assert.IsFalse(session.TryApply(edit, out _));

    private static T Read<T>(DesignElement element, string property) => ((DesignLiteral<T>)element.Properties[property]).Value;

    private static PropertyRow ReadRow(IPropertyInspectionSource source, string id) =>
        source.GetProperties().Single(row => row.Descriptor.Id == id);

    private sealed class ProbeVisual(bool fail, bool failOnLiveAttach = false) : LayoutElement, IDisposable
    {
        internal int DisposeCount { get; private set; }
        internal bool Disposed => DisposeCount > 0;

        protected override void OnAttachedToTree(VisualTree tree)
        {
            if (failOnLiveAttach && tree.Root is ControlRoot { Content: DockPanel })
            {
                throw new ApplicationException("Live attachment failed.");
            }
        }
        protected override void OnRender(DrawingContext context, Rect2D localBounds)
        {
            if (fail) { throw new InvalidOperationException("Probe drawing failed."); }
        }
        public void Dispose() => DisposeCount++;
    }

    private sealed class DesignerScene : IDisposable
    {
        internal readonly DesignerSession Session;
        internal readonly DesignerSurface Surface;
        internal readonly InputFixture.TestPeer Peer = new();
        internal readonly InputManager Input;
        private readonly VisualTree _tree;
        internal string Tool { get; set; } = "pd.canvas";
        internal Point2D ToolPoint => new(46, 23);

        internal DesignerScene(DesignControlRegistry? registry = null)
        {
            var dispatcher = new RetainedVisualTests.TestDispatcher();
            Session = Create(registry: registry, dispatcher: dispatcher);
            Surface = new(Session);
            var pane = new DockPanel();
            var toolbox = new Button { Width = 96, Height = 40, VerticalAlignment = LayoutAlignment.Start };
            DockPanel.SetDock(toolbox, DockSide.Left);
            pane.AddChild(toolbox);
            pane.AddChild(Surface);
            toolbox.AddHandler(InputEvents.PointerPressed, (_, args) =>
            {
                Surface.TryBeginToolboxDrag(Tool, args);
                args.Handled = true;
            }, RoutingPhase.Tunnel);
            _tree = new(dispatcher) { Root = new ControlRoot { Content = pane } };
            Input = new(_tree);
            Input.Bind(Peer);
            Input.SetKeyboardActive(Peer, true);
            Publish();
        }

        internal void Publish() => Input.SetPresented(Peer, _tree.Update(new(640, 450)));
        internal void Press(Point2D point, KeyModifiers mods = KeyModifiers.None) =>
            Send(PointerPacketKind.Press, point, PointerButtons.Primary, PointerButton.Primary, mods);
        internal void Move(Point2D point, KeyModifiers mods = KeyModifiers.None) =>
            Send(PointerPacketKind.Move, point, PointerButtons.Primary, PointerButton.None, mods);
        internal void Release(Point2D point, KeyModifiers mods = KeyModifiers.None) =>
            Send(PointerPacketKind.Release, point, PointerButtons.None, PointerButton.Primary, mods);
        internal void Click(Point2D point) { Press(point); Release(point); }
        internal void Key(Key key) => Input.ReceiveKey(Peer, new(key, key, KeyModifiers.None, 1, false), true);
        internal void ToolDrag(Point2D document)
        {
            var pointer = ToViewport(document);
            Press(ToolPoint);
            Assert.IsTrue(Peer.Captured);
            Move(pointer);
            Release(pointer);
            Publish();
        }
        internal Point2D ToViewport(Point2D document)
        {
            Assert.IsTrue(Surface.TryDocumentToViewport(document, out var point));
            return point;
        }
        internal Point2D AuthoredPoint(Guid id, Point2D local)
        {
            Assert.IsTrue(Session.Realization.Snapshot.TryConvertPoint(Session.Realization.Visuals[id], null, local, out var doc));
            return ToViewport(doc);
        }
        internal Point2D ShellPoint(Visual visual, Point2D local)
        {
            Assert.IsTrue(Input.PresentedSnapshot!.TryConvertPoint(visual, null, local, out var point));
            return point;
        }
        private void Send(PointerPacketKind kind, Point2D point, PointerButtons buttons, PointerButton button,
            KeyModifiers modifiers = KeyModifiers.None)
        {
            Input.ReceivePointer(Peer, new(new(InputFixture.Mouse, PointerDeviceKind.Mouse, point.X, point.Y,
                buttons, modifiers, true), kind, button));
        }
        public void Dispose()
        {
            Surface.TrySetMode(DesignerMode.Design, out _);
            Input.Dispose();
            _tree.Dispose();
            Session.Dispose();
        }
    }
}
