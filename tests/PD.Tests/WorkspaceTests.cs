using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Tests;

[TestClass]
public sealed class WorkspaceTests
{
    private static readonly SolidBrush Black = new(new(0, 0, 0));
    private static readonly ColorRgba32 White = new(255, 255, 255);

    [TestMethod]
    [DataRow(1d)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(2d)]
    public void NaturalTextBlockIncludesBothItalicBearingsAtFractionalPosition(double scale)
    {
        var services = Text("NotoSans-Italic", 25);
        var layout = services.Engine.Layout("f", services.Fonts, services.DefaultFormat);
        Assert.IsLessThan(0d, layout.Measurement.InkBounds.X);
        Assert.IsGreaterThan(layout.Measurement.AdvanceWidth, layout.Measurement.InkBounds.Right);
        var block = new TextBlock { Text = "f", Foreground = Black, HorizontalAlignment = LayoutAlignment.Start };
        Canvas.SetLeft(block, 20.25);
        Canvas.SetTop(block, 14.375);
        var canvas = new Canvas();
        canvas.AddChild(block);
        using var tree = new VisualTree(new RetainedVisualTests.TestDispatcher())
        {
            Root = new ControlRoot { Content = canvas, TextServices = services }
        };
        var snapshot = tree.Update(new(100, 64));
        Assert.IsTrue(snapshot.TryGetPlacement(block, out var placement));
        double left = -layout.Measurement.InkBounds.X;
        Assert.AreEqual(layout.Measurement.InkBounds.Width, placement.LocalBounds.Width, 1e-9);
        var draw = new DrawingContext();
        draw.DrawText(layout, new(20.25 + left, 14.375), Black);
        int width = (int)Math.Ceiling(scale * 100), height = (int)Math.Ceiling(scale * 64);
        var viewport = new RenderViewport(100, 64, width, height, scale);
        using var surface = new SkiaCpuRenderer().CreateSurface(width, height);
        surface.Draw(new(draw.Finish(), White), viewport);
        byte[] full = surface.GetPixels().ToArray();
        surface.Draw(new(snapshot.Commands, White), viewport);
        CollectionAssert.AreEqual(full, surface.GetPixels().ToArray());

        block.Width = 5;
        surface.Draw(new(tree.Update(new(100, 64)).Commands, White), viewport);
        int fullInk = CountInk(full);
        int clippedInk = CountInk(surface.GetPixels());
        Assert.IsGreaterThan(0, clippedInk);
        Assert.IsLessThan(fullInk, clippedInk);

        static int CountInk(ReadOnlySpan<byte> pixels)
        {
            int count = 0;
            for (int index = 0; index < pixels.Length; index += 4) { if (pixels[index] < 255) { count++; } }
            return count;
        }
    }

    [TestMethod]
    public void GridSpanUsesAllTracksAndDockKeepsLastChildInRemainder()
    {
        var dock = new DockPanel();
        var toolbar = new Button { Height = 20 };
        DockPanel.SetDock(toolbar, DockSide.Top);
        dock.AddChild(toolbar);
        var grid = new GridPanel { Columns = [new(GridUnit.Fixed, 40), new(GridUnit.Fixed, 60), new(GridUnit.Star, 1)],
            Rows = [new(GridUnit.Fixed, 30), new(GridUnit.Star, 1)] };
        var heading = new TextBlock { Text = "ProjectPD Control Gallery", TextServices = Text("NotoSans-Bold", 25) };
        GridPanel.SetColumnSpan(heading, 3);
        GridPanel.SetRowSpan(heading, 2);
        grid.AddChild(heading);
        dock.AddChild(grid);
        using var scene = new Scene(dock, new(350, 125));
        Assert.IsTrue(scene.Snapshot.TryGetPlacement(heading, out var placement));
        Assert.AreEqual(350, placement.LocalBounds.Width);
        Assert.AreEqual(105, placement.LocalBounds.Height);
        Assert.AreEqual(new Point2D(0, 20), placement.LocalToViewport.Transform(default(Point2D)));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => GridPanel.SetRowSpan(heading, 0));
    }

    [TestMethod]
    public void SplitterDragCommitsOnceAndCaptureLossRestoresAuthoredTracks()
    {
        var history = new EditHistory();
        var original = new GridTrack(GridUnit.Fixed, 55, 25, 100);
        var grid = new GridPanel { Columns = [original, new(GridUnit.Star, 1, 40)] };
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = LayoutAlignment.End, EditSink = history };
        grid.AddChild(splitter);
        using var scene = new Scene(grid, new(170, 100));
        scene.Press(53, 50);
        scene.Move(72, 50);
        Assert.AreEqual(74, grid.Columns[0].Value);
        scene.Input.CaptureLost(scene.Peer, InputFixture.Mouse);
        Assert.AreEqual(original, grid.Columns[0]);
        Assert.IsFalse(history.CanUndo);
        scene.Publish();
        scene.Press(53, 50);
        scene.Move(62, 50);
        scene.Move(73, 50);
        scene.Release(73, 50);
        Assert.AreEqual(75, grid.Columns[0].Value);
        Assert.IsTrue(history.Undo());
        Assert.AreEqual(original, grid.Columns[0]);
        Assert.IsFalse(history.CanUndo);
        Assert.IsTrue(history.Redo());
        Assert.AreEqual(75, grid.Columns[0].Value);
    }

    [TestMethod]
    public void HistorySeparatesRejectedReplayAndPostCommitObserverFailure()
    {
        var history = new EditHistory(2);
        int value = 0;
        using (var canceled = new EditTransaction<int>("Cancel", 0, next => value = next, history))
        {
            canceled.Update(3);
        }
        Assert.AreEqual(0, value);
        Assert.IsFalse(history.CanUndo);
        using (var noOp = new EditTransaction<int>("No change", 0, next => value = next, history))
        {
            Assert.IsFalse(noOp.Commit());
        }
        history.Record(new("Rejected", () => throw new InvalidOperationException("rejected"), () => Assert.Fail()));
        Assert.ThrowsExactly<InvalidOperationException>(() => history.Undo());
        Assert.IsTrue(history.CanUndo);
        Assert.IsFalse(history.CanRedo);
        history.Clear();

        var graph = new GraphEditor { EditSink = history, Series = [TestCurve()] };
        var original = graph.Series;
        Assert.IsTrue(graph.TryMovePoint(new("curve", 1), new(2, 3)));
        graph.SeriesChanged += (_, _) => throw new InvalidOperationException("post-commit");
        Assert.ThrowsExactly<InvalidOperationException>(() => history.Undo());
        Assert.AreEqual(original, graph.Series);
        Assert.IsFalse(history.CanUndo);
        Assert.IsTrue(history.CanRedo);
    }

    [TestMethod]
    public void MenuNavigationEscapeAndOutsideClickKeepActivationExclusive()
    {
        var nested = new TestCommand();
        var underlying = new TestCommand();
        var leaf = new MenuItem { Header = "Apply", Command = nested };
        var branch = new MenuItem { Header = "Submenu", Items = [leaf] };
        var menu = new MenuItem { Header = "File", Items = [branch] };
        var menuBar = new MenuBar { Height = 27, Items = [menu] };
        var button = new Button { Height = 27, Command = underlying };
        var panel = new StackPanel { Spacing = 50 };
        panel.AddChild(menuBar);
        panel.AddChild(button);
        using var scene = new Scene(panel, new(360, 150));
        Assert.IsTrue(menu.TryFocus());
        scene.Key(Key.Enter);
        scene.Publish();
        Assert.IsTrue(menuBar.IsMenuOpen);
        scene.Key(Key.Right);
        scene.Publish();
        Assert.IsTrue(branch.IsSubmenuOpen);
        scene.Key(Key.Escape);
        Assert.IsFalse(branch.IsSubmenuOpen);
        Assert.IsTrue(menuBar.IsMenuOpen);
        scene.Publish();
        scene.Press(291, 90);
        scene.Release(291, 90);
        Assert.AreEqual(0, underlying.Count);
        Assert.AreEqual(0, nested.Count);
        Assert.IsFalse(menuBar.IsMenuOpen);
        Assert.AreSame(menu, scene.Input.FocusedVisual);
    }

    [TestMethod]
    public void ExplicitShortcutTakesPrecedenceAndSystemKeyIsNotAnApplicationCommand()
    {
        var command = new TestCommand();
        var second = new TestCommand();
        using var scene = new Scene(new MenuBar { Items = [new() { Header = "First",
            Items = [new() { Header = "Action", Shortcut = new(Key.G, KeyModifiers.Control), Command = second }] }] },
            new(250, 100));
        scene.Root.CommandBindings = [new(new(Key.G, KeyModifiers.Control), command)];
        scene.Key(Key.G, KeyModifiers.Control, system: true);
        scene.Key(Key.G, KeyModifiers.Control | KeyModifiers.Alt);
        Assert.AreEqual(0, command.Count);
        scene.Key(Key.G, KeyModifiers.Control | KeyModifiers.NumLock);
        Assert.AreEqual(1, command.Count);
        Assert.AreEqual(0, second.Count);
        Assert.ThrowsExactly<ArgumentException>(() => scene.Root.CommandBindings =
            [new(new(Key.G, KeyModifiers.Control), command), new(new(Key.G, KeyModifiers.Control | KeyModifiers.CapsLock), second)]);
    }

    [TestMethod]
    public void ScopedShortcutsRespectFocusCancellationAndModalPolicy()
    {
        var host = new TestCommand();
        var window = new TestCommand();
        var focused = new TestCommand();
        var editor = new TextBox();
        var button = new Button();
        var content = new StackPanel();
        content.AddChild(editor);
        content.AddChild(button);
        using var scene = new Scene(content, new(250, 120));
        var gesture = new ShortcutGesture(Key.F6, KeyModifiers.None);
        scene.Root.ApplicationShortcut = candidate => candidate == gesture ? new(gesture, host) : null;
        using (scene.Root.RegisterShortcut(new(gesture, window)))
        {
            using var local = scene.Root.RegisterShortcut(new(gesture, focused), button);
            Assert.IsTrue(scene.Input.TryFocus(button));
            scene.Key(Key.F6);
            Assert.AreEqual(1, focused.Count);
            Assert.AreEqual(0, window.Count);
            Assert.IsTrue(scene.Input.TryFocus(editor));
            scene.Key(Key.F6);
            Assert.AreEqual(0, window.Count);
            Assert.IsTrue(scene.Input.TryFocus(button));
            void Cancel(object? sender, ShortcutActivatingEventArgs args) => args.Cancel = true;
            scene.Root.ShortcutActivating += Cancel;
            scene.Key(Key.F6);
            Assert.AreEqual(1, focused.Count);
            scene.Root.ShortcutActivating -= Cancel;
        }
        scene.Root.IsModalShortcutScope = true;
        scene.Key(Key.F6);
        Assert.AreEqual(0, host.Count);
        scene.Root.ApplicationShortcut = candidate => candidate == gesture
            ? new(gesture, host) { AllowInModal = true } : null;
        scene.Key(Key.F6);
        Assert.AreEqual(1, host.Count);
        Assert.ThrowsExactly<ArgumentException>(() =>
            scene.Root.RegisterShortcut(new(new(Key.A, KeyModifiers.Alt), host)));
    }

    [TestMethod]
    public void PopupOwnerDetachmentDismissesItsPresentedChain()
    {
        var anchor = new MenuItem { Header = "Branch", Items = [new() { Header = "Leaf" }] };
        var bar = new MenuBar { Height = 26, Items = [anchor] };
        var panel = new StackPanel();
        panel.AddChild(bar);
        using var scene = new Scene(panel, new(340, 210));
        Assert.IsTrue(anchor.TryFocus());
        Assert.IsTrue(bar.TryOpen());
        scene.Publish();
        Assert.IsTrue(anchor.IsSubmenuOpen);
        panel.RemoveChild(bar);
        scene.Publish();
        Assert.IsFalse(anchor.IsSubmenuOpen);
        Assert.IsNull(scene.Input.FocusedVisual);
    }

    [TestMethod]
    public void ShiftF10OpensAttachedContextMenuFromASystemKeyPacket()
    {
        var owner = new Button();
        var context = new ContextMenu { Items = [new MenuItem { Header = "Action" }] };
        ContextMenu.SetMenu(owner, context);
        using var scene = new Scene(owner, new(340, 210));
        Assert.IsTrue(owner.TryFocus());
        scene.Key(Key.F10, KeyModifiers.Shift, system: true);
        Assert.IsTrue(context.IsOpen);
        scene.Key(Key.Escape);
        Assert.IsFalse(context.IsOpen);
        Assert.AreSame(owner, scene.Input.FocusedVisual);
    }

    [TestMethod]
    public void DockingValidatesBeforeChangingOwnersAndUndoKeepsContent()
    {
        var content = new TextBox { Text = "Authored document" };
        var tab = new TabItem("doc", "Document", content);
        var tool = new TabItem("tool", "Tool", new Button());
        var host = new WorkspaceHost { EditSink = new EditHistory() };
        var track = new GridTrack(GridUnit.Star, 1);
        var definition = new SplitDefinition(Orientation.Horizontal, track, track);
        var layout = new WorkspaceLayout(new DockSplit("root", definition,
            new DockGroup("A", DockRole.Document, ["doc"], "doc"), new DockGroup("B", DockRole.Tool, ["tool"], "tool")), []);
        host.SetWorkspace([new(DockRole.Document, tab), new(DockRole.Tool, tool)], layout);
        using var scene = new Scene(host, new(420, 200));
        Visual? parent = content.Parent;
        Assert.IsFalse(host.TryDock("doc", new("B", DockDropPosition.Center)));
        Assert.AreSame(layout, host.Layout);
        Assert.AreSame(parent, content.Parent);
        Assert.IsTrue(host.TryDock("doc", new("B", DockDropPosition.Top), "new-group", "new-split"));
        scene.Publish();
        Assert.IsTrue(scene.Snapshot.TryGetPlacement(content, out _));
        Assert.IsTrue(((EditHistory)host.EditSink).Undo());
        Assert.AreSame(layout, host.Layout);
        Assert.AreSame(content, tab.Content);
        Assert.AreEqual("Authored document", content.Text);
        Assert.IsTrue(host.TrySetPaneVisible("doc", false));
        scene.Publish();
        Assert.IsFalse(scene.Snapshot.TryGetPlacement(content, out _));
    }

    [TestMethod]
    public void TreeSelectionRevealsAncestorsAndCollapseSelectsVisibleParent()
    {
        var tree = new TreeView { Items = [new("A", "Group", [new("a", "Child")]), new("B", "Group")] };
        using var scene = new Scene(tree, new(250, 160));
        tree.SelectedId = "a";
        scene.Publish();
        Assert.IsTrue(tree.IsExpanded("A"));
        Assert.IsTrue(tree.GetAccessibilityItems().Any(item => item.Id == "a" && item.ParentId == "A"));
        tree.TrySetExpanded("A", false);
        Assert.AreEqual("A", tree.SelectedId);
        Assert.IsFalse(tree.GetAccessibilityItems().Any(item => item.Id == "a"));
        Assert.ThrowsExactly<ArgumentException>(() => tree.Items = [new("A", ""), new("A", "")]);
        Assert.AreEqual("A", tree.SelectedId);
    }

    [TestMethod]
    public void InspectionReportsShadowedLayersAndPreservesExplicitNull()
    {
        var panel = new StackPanel();
        var block = new TextBlock { Foreground = null };
        panel.AddChild(block);
        var source = new PropertyObjectInspectionSource(block);
        int changes = 0;
        source.Changed += (_, _) => changes++;
        var style = new Style(new(typeof(TextBlock)), StyleSetter.Value(Control.ForegroundProperty, Black));
        Styling.SetStyleSheet(panel, new(style));
        var initial = block.InspectValue(Control.ForegroundProperty);
        Assert.AreEqual(PropertyValueSource.Local, initial.EffectiveSource);
        Assert.AreEqual(new PropertyValueLayer(true, null), initial.Local);
        Assert.AreEqual(new PropertyValueLayer(true, Black), initial.Style);
        var themeInk = new SolidBrush(new(4, 20, 50));
        Styling.SetTheme(panel, new(ResourceDictionary.Empty,
            new(new Style(new(typeof(TextBlock)), StyleSetter.Value(Control.ForegroundProperty, themeInk)))));
        Assert.IsGreaterThanOrEqualTo(2, changes);
        Assert.AreEqual(new PropertyValueLayer(true, themeInk), block.InspectValue(Control.ForegroundProperty).Theme);
        block.ClearLocalValue(Control.ForegroundProperty);
        Assert.AreSame(Black, block.Foreground);
        Assert.IsFalse(block.TrySetLocalValue(TextBlock.TextProperty, 99, out var error));
        Assert.IsNotNull(error);
    }

    [TestMethod]
    public void InspectorRejectsAnObsoleteEditorAndReplaysExplicitNull()
    {
        var first = new Button();
        var second = new Button();
        var history = new EditHistory();
        var registry = new PropertyEditorRegistry();
        PropertyEditorContext? current = null;
        registry.Register(Control.BackgroundProperty, editor =>
        {
            current = editor;
            return new TextBlock { Text = "Background editor" };
        });
        var inspector = new PropertyGrid { Editors = registry, EditSink = history,
            Source = new PropertyObjectInspectionSource(first) };
        using var scene = new Scene(inspector, new(390, 250));
        Assert.IsNotNull(current);
        var obsolete = current;
        inspector.Source = new PropertyObjectInspectionSource(second);
        Assert.IsFalse(obsolete.TryCommit(Black, out _));
        Assert.IsFalse(first.InspectValue(Control.BackgroundProperty).Local.HasValue);
        Assert.IsNotNull(current);
        Assert.IsTrue(current.TryCommit(null, out _));
        Assert.AreEqual(new PropertyValueLayer(true, null), second.InspectValue(Control.BackgroundProperty).Local);
        Assert.IsTrue(history.Undo());
        Assert.IsFalse(second.InspectValue(Control.BackgroundProperty).Local.HasValue);
        Assert.IsTrue(history.Redo());
        Assert.AreEqual(new PropertyValueLayer(true, null), second.InspectValue(Control.BackgroundProperty).Local);
    }

    [TestMethod]
    public void GraphAndTimelinePreserveDefinitionsAndSharedBoundaries()
    {
        var history = new EditHistory();
        var spline = TestCurve();
        var editor = new GraphEditor { Viewport = new(new(-2, 8), new(-3, 7)), Series = [spline], EditSink = history };
        using var scene = new Scene(editor, new(320, 180));
        Assert.IsTrue(editor.TryGraphToLocal(new(2, 3), out var position));
        Assert.IsTrue(editor.TryLocalToGraph(position, out var graph));
        Assert.AreEqual(2, graph.X, 1e-12);
        Assert.AreEqual(3, graph.Y, 1e-12);
        Assert.IsTrue(editor.TryMovePoint(new("curve", 1), new(2, 3)));
        var changed = (SplineCurve2D)((ParametricGraphSeries)editor.Series[0]).Curve;
        Assert.AreSame(((SplineCurve2D)spline.Curve).Definition, changed.Definition);
        Assert.AreEqual(new Point2D(2, 3), changed.ControlPoints[1]);
        editor.Series = [spline with { Id = "external" }];
        Assert.ThrowsExactly<InvalidOperationException>(() => history.Undo());
        Assert.AreEqual("external", editor.Series[0].Id);

        var channel = new TimelineChannel("channel", "Timeline", [new("left", new(0, 0)), new("middle", new(5, 1)),
            new("right", new(10, 2))], [new("before", "Before", new(0, 5)), new("after", "After", new(5, 10))],
            new(Black, new(0.02)));
        var timeline = new TimelineEditor { Channels = [channel], SnapInterval = 0.5, EditSink = new EditHistory() };
        Assert.IsTrue(timeline.TryMoveRegionBoundary("channel", "before", false, 5.7));
        Assert.AreEqual(5.5, timeline.Channels[0].Regions[0].Domain.Maximum);
        Assert.AreEqual(5.5, timeline.Channels[0].Regions[1].Domain.Minimum);
        Assert.IsTrue(((EditHistory)timeline.EditSink).Undo());
        Assert.AreSame(channel, timeline.Channels[0]);
    }

    [TestMethod]
    public void ScalarReplayLeavesGapAtBreakpointAndRejectsUnusableCertificate()
    {
        var function = new PiecewiseScalarFunction([new FunctionSegment(new(0, 32), new EasingFunction(), 0, 8),
            new FunctionSegment(new(32, 64), new EasingFunction(), 0, 48)], allowDiscontinuities: true);
        using var surface = new SkiaCpuRenderer().CreateSurface(64, 64);
        var viewport = new RenderViewport(64, 64, 64, 64, 1);
        var context = new DrawingContext();
        context.DrawScalarFunction(function, new(0, 64), Black, new(1));
        surface.Draw(new(context.Finish(), White), viewport);
        var pixels = surface.GetPixels();
        Assert.IsLessThan((byte)255, pixels[(8 * 64 + 10) * 4]);
        Assert.IsLessThan((byte)255, pixels[(48 * 64 + 50) * 4]);
        Assert.AreEqual((byte)255, pixels[(25 * 64 + 32) * 4]);
        surface.Draw(new(Completed(), White), viewport);
        Assert.AreEqual(1L, surface.GetReplayStatistics().ScalarPlots.Created);
        Assert.AreEqual(1L, surface.GetReplayStatistics().ScalarPlots.Hits);

        foreach (double? bad in new double?[] { null, -1, double.NaN, double.PositiveInfinity })
        {
            var invalid = new DrawingContext();
            invalid.DrawScalarFunction(function, new(0, 32), Black, new(1), _ => bad);
            var frame = new PortableFrame(invalid.Finish(), White);
            Assert.ThrowsExactly<DrawingConversionException>(() => surface.Draw(frame, viewport));
        }

        DrawingCommandList Completed()
        {
            var replay = new DrawingContext();
            replay.DrawScalarFunction(function, new(0, 64), Black, new(1));
            return replay.Finish();
        }
    }

    private static ParametricGraphSeries TestCurve() => new("curve", new SplineCurve2D(
        SplineDefinition.Clamped(4, 3, [1, 1.2, 0.8, 1]), [new(0, 0), new(1, 1), new(3, 2), new(4, 1)]),
        new(Black, new(0.02)));

    private static ControlTextServices Text(string resource, double size)
    {
        var assets = SkiaAssetServices.Create();
        using var font = typeof(WorkspaceTests).Assembly.GetManifestResourceStream($"ProjectPD.Fonts.{resource}.ttf")!;
        FontFace face = assets.Fonts.Load(font);
        return new(assets.Text, assets.CreateFontCollection([face]), new(new(face, size)));
    }

    private sealed class TestCommand : IControlCommand
    {
        internal int Count;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => Count++;
    }

    private sealed class Scene : IDisposable
    {
        private readonly Size2D _size;
        internal readonly InputFixture.TestPeer Peer = new();
        internal ControlRoot Root { get; }
        internal VisualTree Tree { get; }
        internal InputManager Input { get; }
        internal VisualSnapshot Snapshot => Input.PresentedSnapshot!;
        internal Scene(LayoutElement content, Size2D size)
        {
            _size = size;
            Root = new() { Content = content };
            Tree = new(new RetainedVisualTests.TestDispatcher()) { Root = Root };
            Input = new(Tree);
            Input.Bind(Peer);
            Input.SetKeyboardActive(Peer, true);
            Publish();
        }
        internal void Publish() => Input.SetPresented(Peer, Tree.Update(_size));
        internal void Key(Key key, KeyModifiers modifiers = KeyModifiers.None, bool system = false) =>
            Input.ReceiveKey(Peer, new(key, key, modifiers, 1, false), true, system);
        internal void Press(double x, double y) => Packet(PointerPacketKind.Press, x, y, PointerButtons.Primary, PointerButton.Primary);
        internal void Move(double x, double y) => Packet(PointerPacketKind.Move, x, y, PointerButtons.Primary, PointerButton.None);
        internal void Release(double x, double y) => Packet(PointerPacketKind.Release, x, y, PointerButtons.None, PointerButton.Primary);
        private void Packet(PointerPacketKind kind, double x, double y, PointerButtons buttons, PointerButton button) =>
            Input.ReceivePointer(Peer, new(new(InputFixture.Mouse, PointerDeviceKind.Mouse, x, y, buttons,
                KeyModifiers.None, true), kind, button));
        public void Dispose() { Input.Dispose(); Tree.Dispose(); }
    }
}

