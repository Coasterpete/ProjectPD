using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using PD.Designer;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer.App;
using PD.Geometry;
using PD.Rendering;

namespace PD.Tests;

[TestClass]
public sealed class WorkspaceGridTests
{
    [TestMethod]
    public void SnapUsesPhysicalDistanceOriginalCoordinatesAndExplicitFrames()
    {
        var p = new GridPreferences { Snap = true, Visible = false, SnapX = .125, SnapY = .5, Radius = 4 };
        var policy = p.Policy();
        var origin = new Point2D(.0625, -.25);
        var value = new Point2D(-.2, .28);
        var anchor = new Point2D(Math.PI, Math.E);
        Assert.AreEqual(new Point2D(-.1875, .28), policy.Adjust(value, anchor, origin, 100, 200, false, null));
        Assert.AreEqual(value, policy.Adjust(value, anchor, origin, 400, 200, false, null));
        Assert.AreEqual(value, policy.Adjust(value, anchor, origin, 100, 200, true, null));
        var targets = new SnapTargets([new(-.201, .279), new(2, 5)]);
        Assert.AreEqual(new Point2D(-.201, .279), policy.Adjust(value, anchor, origin, 100, 200, false, targets));
        Assert.AreEqual(new Point2D(-.201, Math.E), (policy with { Direction = DragDirection.Horizontal })
            .Adjust(value, anchor, origin, 100, 200, false, targets));
        Assert.AreEqual(new Point2D(Math.PI, .28), (policy with { Direction = DragDirection.Vertical })
            .Adjust(value, anchor, origin, 100, 200, true, targets));
        Assert.AreEqual(13d / 30, WorkspaceGrid.Attract(.434, 0, 1, 500, 4, fps: 30));
        Assert.AreEqual(-.5, WorkspaceGrid.Attract(-.25, 0, .5, 8, 2));
        Assert.AreEqual(double.MaxValue, WorkspaceGrid.Attract(double.MaxValue, 0, double.Epsilon, 1, 4));
    }

    [TestMethod]
    public void LocalAndSharedSettingsRoundTripSeparately()
    {
        var directory = Directory.CreateTempSubdirectory();
        string path = Path.Combine(directory.FullName, "settings.json");
        try
        {
            var store = new SettingsStore(path);
            var graph = GridPreferences.Setting(GridSpace.Graph);
            var vector = GridPreferences.Setting(GridSpace.Vector);
            var preset = GridPreferences.Setting(GridSpace.Artboard);
            var v = graph.Default with { X = Math.BitIncrement(.1), OriginY = -Math.PI, Shared = true, Snap = true, Visible = false };
            store.Set(graph, v);
            store.Set(preset, preset.Default with { Pattern = GridPattern.Crosses, ColorHex = "#1278AB" });
            store.Save();
            store = new SettingsStore(path);
            Assert.AreEqual(v, store.Get(graph));
            Assert.AreEqual(vector.Default, store.Get(vector));
            var grid = v.Appearance(true, store.Get(preset));
            Assert.AreEqual(GridPattern.Crosses, grid.Pattern);
            Assert.AreEqual(v.X, grid.HorizontalSpacing);
            Assert.AreEqual(-Math.PI, grid.Origin.Y);
            Assert.IsFalse((v with { Radius = double.NaN }).Valid);
            Assert.IsFalse((v with { MinorY = 0 }).Valid);
            Assert.IsFalse((v with { PrecisionX = 18 }).Valid);
            store.Set(graph, graph.Default);
            store.Save();
            Assert.AreEqual(GridPattern.Crosses, new SettingsStore(path).Get(preset).Pattern);
        }
        finally { directory.Delete(true); }
    }

    [TestMethod]
    public Task PlotZoomPanDpiAndHiddenGridDragPreserveTheDraft() => AvaloniaDesignerTests.Ui(() =>
    {
        var p = GridPreferences.Setting(GridSpace.Graph).Default with { Snap = true, SnapX = .5, SnapY = .25, Radius = 5 };
        var curve = new SegmentCurve2D(new(2, 1), new QuadraticBezierSegment2D(new(5, -3), new(7, 3)));
        var graph = new GraphEditor
        {
            Background = Brushes.White, Foreground = Brushes.Black,
            Viewport = new(new(0, 10), new(-5, 5)), PlotAppearance = p.Presentation,
            Navigation = new(AxisModifiers: true, Workspace: p.Policy()), GridAppearance = p.Appearance(false, p),
            Series = [new ParametricGraphSeries("curve", curve, new(new PD.Rendering.SolidBrush(new(5, 5, 5)), new(1)))]
        };
        var window = new Window { Width = 640, Height = 400, Content = graph };
        try
        {
            window.Show();
            using var image = window.CaptureRenderedFrame();
            var anchor = new Point2D(2, 1);
            Assert.IsTrue(graph.TryGraphToLocal(anchor, out var at));
            window.MouseWheel(new(at.X, at.Y), new(0, 1), RawInputModifiers.Control);
            Assert.IsTrue(graph.Viewport.Horizontal.Maximum - graph.Viewport.Horizontal.Minimum < 10);
            Assert.AreEqual(10d, graph.Viewport.Vertical.Maximum - graph.Viewport.Vertical.Minimum);
            window.MouseWheel(new(at.X, at.Y), new(0, 1), RawInputModifiers.Control | RawInputModifiers.Shift);
            Assert.IsTrue(graph.Viewport.Vertical.Maximum - graph.Viewport.Vertical.Minimum < 10);
            Assert.IsTrue(graph.TryLocalToGraph(at, out var held));
            Assert.AreEqual(anchor.X, held.X, 1e-12);
            Assert.AreEqual(anchor.Y, held.Y, 1e-12);
            var before = graph.Viewport;
            window.MouseDown(new(300, 150), MouseButton.Middle);
            window.MouseMove(new(320, 160), RawInputModifiers.MiddleMouseButton);
            window.MouseUp(new(320, 160), MouseButton.Middle);
            Assert.AreNotEqual(before.Horizontal.Minimum, graph.Viewport.Horizontal.Minimum);
            Assert.AreNotEqual(before.Vertical.Minimum, graph.Viewport.Vertical.Minimum);
            Assert.AreSame(curve, ((ParametricGraphSeries)graph.Series[0]).Curve);
            graph.ShowGrid = false;
            window.SetRenderScaling(2);
            using var scaled = window.CaptureRenderedFrame();
            Assert.AreEqual(2d, WorkspaceGrid.DeviceScale(graph));
            Assert.IsTrue(graph.TryGraphToLocal(anchor, out at));
            Assert.IsTrue(graph.TryGraphToLocal(new(3.01, 2.01), out var to));
            window.MouseDown(new(at.X, at.Y), MouseButton.Left);
            window.MouseMove(new(to.X, to.Y), RawInputModifiers.LeftMouseButton);
            window.MouseUp(new(to.X, to.Y), MouseButton.Left);
            Assert.IsTrue(graph.TryGetPoint(new("curve", 0), out var moved, out _));
            Assert.AreEqual(new Point2D(3, 2), moved);
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public Task TimelinePreferencesPreviewAndExactEditsStayOutOfTheDocumentUntilApply() => AvaloniaDesignerTests.Ui(() =>
    {
        var directory = Directory.CreateTempSubdirectory();
        var window = new DesignerWindow(settingsDirectory: directory.FullName);
        window.Show();
        try
        {
            var ink = new DesignPlotStroke(new DesignLiteral<PD.Rendering.DrawingBrush>(new PD.Rendering.SolidBrush(new(30, 50, 70))), new(1));
            var timeline = new DesignTimeline(new(new(new(0, 10), new(0, 5)), null, null, null, null),
                [new DesignTimelineChannel("t", "Track", [new("first", new(0, 0)), new("last", new(10, Math.PI))], [], ink)]);
            var id = Guid.NewGuid();
            var resource = new DesignResource(id, "Frames", DesignResourceKind.Timeline, new DesignLiteral<DesignTimeline>(timeline));
            Assert.IsTrue(window.Session.TryApply(new DesignEdit.SetResourceEntry(resource), out var error), error);
            long revision = window.Session.DocumentRevision;
            _ = window.EditResource(id);
            using var rendered = window.CaptureRenderedFrame();
            var editor = window.GetVisualDescendants().OfType<TimelineEditor>().Single();
            Press(window, "Grid settings…");
            var dialog = window.OwnedWindows.Single();
            using var preview = dialog.CaptureRenderedFrame();
            var visible = dialog.GetVisualDescendants().OfType<CheckBox>().Single(c => Equals(c.Content, "Show grid"));
            visible.IsChecked = false;
            Assert.IsFalse(editor.ShowGrid);
            Press(dialog, "Restore defaults");
            Assert.IsTrue(editor.ShowGrid);
            Press(dialog, "Apply");
            Press(window, "Snap", "timeline.snap");
            Assert.IsTrue(editor.Navigation.Workspace!.Snap);
            editor.Selection = new("t", TimelineSelectionKind.Keyframe, "last");
            Press(window, "Edit coordinates…");
            dialog = window.OwnedWindows.Single();
            using var edit = dialog.CaptureRenderedFrame();
            Press(dialog, "Set coordinates");
            Assert.AreEqual(Math.PI, editor.Channels[0].Keys[1].Keyframe.Value);
            editor.Selection = new("t", TimelineSelectionKind.Keyframe, "last");
            Press(window, "Edit coordinates…");
            dialog = window.OwnedWindows.Single();
            using var editAgain = dialog.CaptureRenderedFrame();
            var fields = dialog.GetVisualDescendants().OfType<TextBox>().ToArray();
            fields[0].Text = "-2";
            Press(dialog, "Set coordinates");
            Assert.IsTrue(dialog.IsVisible);
            fields[0].Text = "9.000000000000002";
            Press(dialog, "Set coordinates");
            Assert.AreEqual(Math.BitIncrement(9d), editor.Channels[0].Keys[1].Keyframe.Coordinate);
            Assert.AreEqual(Math.PI, editor.Channels[0].Keys[1].Keyframe.Value);
            Assert.AreEqual(revision, window.Session.DocumentRevision);
            Press(window, "Cancel", "resource.cancelDraft");
        }
        finally
        {
            foreach (var dialog in window.OwnedWindows.ToArray()) { dialog.Close(); }
            while (window.Session.CanUndo && window.Session.TryUndo(out _)) { }
            window.Close();
            directory.Delete(true);
        }

        static void Press(Window owner, string text, string? tag = null) => owner.GetVisualDescendants().OfType<Button>()
            .Single(b => Equals(b.Content, text) && (tag == null || Equals(b.Tag, tag))).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    });

    [TestMethod]
    public Task DenseGridRecordsOneCommandAndLookupStaysAllocationFree() => AvaloniaDesignerTests.Ui(() =>
    {
        var layer = new GridLayer { GridAppearance = new(GridPattern.Crosses, 1e-9, 1e-10) };
        Assert.AreEqual(1, layer.RecordContent(new Size(3840, 2160)).Count);
        var targets = new SnapTargets(Enumerable.Range(0, 10000).Select(i => new Point2D(i, -i)));
        var policy = new GridPreferences { Snap = true }.Policy();
        Point2D last = default;
        for (int i = 0; i < 1000; i++) { _ = policy.Adjust(new(i + .01, -i), default, default, 100, 100, false, targets); }
        var timer = Stopwatch.StartNew();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100000; i++)
        {
            last = policy.Adjust(new(i % 10000 + .01, -(i % 10000)), default, default, 100, 100, false, targets);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        timer.Stop();
        Console.WriteLine($"100,000 two-axis lookups, 10,000 landmarks: {timer.Elapsed.TotalMilliseconds:F2} ms, {allocated} bytes");
        Assert.AreEqual(new Point2D(9999, -9999), last);
        Assert.AreEqual(0L, allocated);
    });
}
