using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Skia;

namespace PD.Tests;

[TestClass]
public sealed class RetainedVisualTests
{
    [TestMethod]
    public void ReparentingPreservesOwnershipAndRejectsCyclesAndCrossTreeMoves()
    {
        using var tree = new VisualTree(new TestDispatcher());
        using var other = new VisualTree(new TestDispatcher()) { Root = new Visual() };
        var root = new Visual();
        var left = new Visual();
        var right = new Visual();
        var item = new Probe();
        root.AddChild(left);
        root.AddChild(right);
        left.AddChild(item);
        tree.Root = root;
        Assert.AreSame(left, item.Parent);
        Assert.AreSame(tree, item.Tree);
        Assert.AreEqual(1, item.Attaches);

        Assert.ThrowsExactly<InvalidOperationException>(() => root.Reparent(item, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => left.Reparent(item, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => item.Reparent(other.Root!, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => item.Reparent(right, 1));
        Assert.ThrowsExactly<InvalidOperationException>(() => tree.Root = left);
        Assert.AreSame(left, item.Parent);
        Assert.AreEqual(1, left.Children.Count);

        item.Reparent(right, 0);
        Assert.AreSame(item, right.Children[0]);
        Assert.AreEqual(0, left.Children.Count);
        Assert.AreEqual(1, item.Attaches);
        Assert.AreEqual(0, item.Detaches);
        Assert.IsFalse(left.RemoveChild(item));
        Assert.IsTrue(right.RemoveChild(item));
        Assert.IsNull(item.Parent);
        Assert.IsNull(item.Tree);
        Assert.AreEqual(1, item.Detaches);
        other.Root!.AddChild(item);
        Assert.AreSame(other, item.Tree);
        Assert.AreEqual(2, item.Attaches);
    }

    [TestMethod]
    public void LifecycleFailuresKeepWholeSubtreesCommittedAndDeliverTheRemainingHooks()
    {
        using var tree = new VisualTree(new TestDispatcher());
        var failure = new ApplicationException("lifecycle");
        List<string> order = [];
        var parent = new Probe();
        var child = new Probe();
        parent.AddChild(child);
        parent.Attached = () =>
        {
            order.Add("attached parent");
            Assert.AreSame(tree, child.Tree);
            Assert.AreSame(parent, child.Parent);
            Assert.ThrowsExactly<InvalidOperationException>(() => parent.RemoveChild(child));
            throw failure;
        };
        child.Attached = () => order.Add("attached child");
        child.Detached = () =>
        {
            order.Add("detached child");
            Assert.IsNull(parent.Tree);
            Assert.IsNull(child.Tree);
            throw failure;
        };
        parent.Detached = () => order.Add("detached parent");

        Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(() => tree.Root = parent));
        Assert.AreSame(parent, tree.Root);
        tree.Update(new(30, 30));
        Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(() => tree.Root = null));
        Assert.IsNull(tree.Root);
        Assert.AreSame(parent, child.Parent);
        CollectionAssert.AreEqual(new[] { "attached parent", "attached child", "detached child", "detached parent" }, order);
        Assert.IsFalse(tree.Update(new(30, 30)).TryGetPlacement(child, out _));
    }

    [TestMethod]
    public void LiveObjectsAreThreadOwnedAndSnapshotsCanBeQueriedElsewhere()
    {
        using var tree = new VisualTree(new TestDispatcher());
        var root = new Probe();
        tree.Root = root;
        VisualSnapshot snapshot = tree.Update(new(30, 30));
        IReadOnlyList<Visual> children = root.Children;
        Task.Run(() =>
        {
            Assert.IsFalse(root.CheckAccess());
            Assert.ThrowsExactly<InvalidOperationException>(() => root.ZIndex = 1);
            Assert.ThrowsExactly<InvalidOperationException>(() => root.AddChild(new Visual()));
            Assert.ThrowsExactly<InvalidOperationException>(() => _ = children.Count);
            Assert.ThrowsExactly<InvalidOperationException>(() => tree.Update(new(30, 30)));
            Assert.AreSame(root, snapshot.HitTest(new(10, 10))!.Value.Visual);
        }).GetAwaiter().GetResult();
    }

    [TestMethod]
    public void DrawOrderTransformClipAndHitOrderUseTheSameSnapshot()
    {
        using var tree = new VisualTree(new TestDispatcher());
        var root = new Probe { ClipToBounds = true, HitTestMode = HitTestMode.ChildrenOnly };
        var red = new Probe { Brush = new(new(255, 0, 0)), LocalTransform = Affine2D.CreateTranslation(8, 4) };
        var blue = new Probe { Brush = new(new(0, 0, 255)), LocalTransform = Affine2D.CreateScale(2, 1) };
        root.AddChild(red);
        root.AddChild(blue);
        tree.Root = root;
        var first = tree.Update(new(50, 50));
        Assert.AreSame(blue, first.HitTest(new(12, 14))!.Value.Visual);
        Assert.IsNull(first.HitTest(new(32, 14)));
        Assert.IsTrue(first.TryConvertPoint(red, blue, new(4, 10), out Point2D mapped));
        Assert.AreEqual(new Point2D(6, 14), mapped);
        Assert.AreEqual(new ColorRgba32(0, 0, 255), Pixel(first, 12, 14));

        red.ZIndex = 2;
        var second = tree.Update(new(50, 50));
        Assert.AreSame(red, second.HitTest(new(12, 14))!.Value.Visual);
        Assert.AreEqual(new ColorRgba32(255, 0, 0), Pixel(second, 12, 14));
        Assert.AreSame(blue, first.HitTest(new(12, 14))!.Value.Visual);
        Assert.AreEqual(1, red.Recordings);
        Assert.AreEqual(1, blue.Recordings);

        red.ZIndex = 0;
        root.MoveChild(0, 1);
        Assert.AreSame(red, tree.Update(new(50, 50)).HitTest(new(12, 14))!.Value.Visual);
        red.Visibility = Visibility.Hidden;
        var hidden = tree.Update(new(50, 50));
        Assert.IsTrue(hidden.TryGetPlacement(red, out VisualPlacement placement));
        Assert.IsFalse(placement.IsVisible);
        Assert.AreSame(blue, hidden.HitTest(new(12, 14))!.Value.Visual);
        red.Visibility = Visibility.Collapsed;
        Assert.IsFalse(tree.Update(new(50, 50)).TryGetPlacement(red, out _));
    }

    [TestMethod]
    public void GeometryBoundaryAndSingularTransformsDoNotCreateHits()
    {
        Path2D square = BoxPath(20);
        var root = new Probe { Clip = square, HitTestMode = HitTestMode.ChildrenOnly };
        var child = new Probe { HitTestMode = HitTestMode.Geometry, HitGeometry = BoxPath(24) };
        root.AddChild(child);
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        VisualSnapshot first = tree.Update(new(40, 40));
        Assert.AreSame(child, first.HitTest(new(12, 10))!.Value.Visual);
        Assert.IsNull(first.HitTest(new(20, 10)));
        Assert.IsNull(first.HitTest(new(19.9999999, 10)));
        Assert.IsNull(first.HitTest(new(21, 10)));

        root.HitTestMode = HitTestMode.None;
        VisualSnapshot noHits = tree.Update(new(40, 40));
        Assert.IsNull(noHits.HitTest(new(12, 10)));
        Assert.AreSame(first.Commands, noHits.Commands);
        root.HitTestMode = HitTestMode.ChildrenOnly;
        child.LocalTransform = Affine2D.CreateScale(0, 1);
        VisualSnapshot singular = tree.Update(new(40, 40));
        Assert.IsNull(singular.HitTest(new(0, 10)));
        Assert.IsFalse(singular.TryConvertPoint(null, child, new(2, 10), out _));
        Assert.IsTrue(singular.TryConvertPoint(child, null, new(2, 10), out Point2D forward));
        Assert.AreEqual(new Point2D(0, 10), forward);
    }

    [TestMethod]
    public void FailedAndNonconvergingRecordingsNeverReplaceThePublishedSnapshot()
    {
        var visual = new Probe();
        using var tree = new VisualTree(new TestDispatcher()) { Root = visual };
        VisualSnapshot initial = tree.Update(new(50, 50));
        var failure = new ApplicationException("record");
        visual.Rendering = () => throw failure;
        visual.InvalidateRender();
        Assert.AreSame(failure, Assert.ThrowsExactly<ApplicationException>(() => tree.Update(new(50, 50))));
        Assert.AreSame(initial, tree.Snapshot);
        visual.Rendering = visual.InvalidateRender;
        Assert.ThrowsExactly<InvalidOperationException>(() => tree.Update(new(50, 50)));
        Assert.AreSame(initial, tree.Snapshot);
        Assert.AreEqual(10, visual.Recordings);

        visual.Rendering = () =>
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => tree.Update(new(50, 50)));
            Assert.ThrowsExactly<InvalidOperationException>(() => visual.AddChild(new Visual()));
        };
        VisualSnapshot recovered = tree.Update(new(50, 50));
        Assert.AreEqual(initial.Version + 1, recovered.Version);
        Assert.AreSame(recovered, tree.Update(new(50, 50)));
    }

    [TestMethod]
    public void UnchangedRecordingsReuseTheOriginalResourcesInPhaseDCaches()
    {
        var root = new Visual();
        var stable = new Probe { Path = BoxPath(20), Brush = new(new(255, 0, 0)) };
        var changing = new Probe { LocalTransform = Affine2D.CreateTranslation(26, 0) };
        root.AddChild(stable);
        root.AddChild(changing);
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        using SkiaCpuRenderer.Surface surface = new SkiaCpuRenderer().CreateSurface(60, 40);
        var viewport = new RenderViewport(60, 40, 60, 40, 1);
        for (int iteration = 0; iteration < 5; iteration++)
        {
            changing.InvalidateRender();
            VisualSnapshot snapshot = tree.Update(new(60, 40));
            surface.Draw(new(snapshot.Commands, new(255, 255, 255)), viewport);
        }
        Assert.AreEqual(1, stable.Recordings);
        Assert.AreEqual(5, changing.Recordings);
        Assert.AreEqual(1L, surface.GetReplayStatistics().Paths.Created);
        Assert.AreEqual(4L, surface.GetReplayStatistics().Paths.Hits);
    }

    [TestMethod]
    public void TranslationFastPathMatchesAffineRoundingAndRejectsOverflow()
    {
        Affine2D first = Affine2D.CreateTranslation(Math.ScaleB(1, 45), -0.75);
        Affine2D second = Affine2D.CreateTranslation(-Math.ScaleB(1, 45) + 0.125, 4);
        var point = new Point2D(0.03125, 2.125);
        Affine2D combined = first.Then(second);
        Assert.AreEqual(combined, SnapshotTransform.Compose(first, second));
        Assert.AreEqual(combined.Transform(point), SnapshotTransform.Map(combined, point));
        Assert.IsTrue(combined.TryInvert(out Affine2D inverse));
        Assert.AreEqual(inverse, SnapshotTransform.Invert(combined));

        var root = new Probe { LocalTransform = Affine2D.CreateTranslation(double.MaxValue, 0) };
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        VisualSnapshot snapshot = tree.Update(new(20, 20));
        Assert.IsFalse(snapshot.TryConvertPoint(root, null, new(double.MaxValue, 0), out _));
    }

    internal static Path2D BoxPath(double size) => new([new(new(0, 0),
        [new LinePathSegment2D(new(size, 0)), new LinePathSegment2D(new(size, size)),
            new LinePathSegment2D(new(0, size))], isClosed: true)]);

    private static ColorRgba32 Pixel(VisualSnapshot snapshot, int x, int y)
    {
        int width = (int)snapshot.ViewportSize.Width;
        int height = (int)snapshot.ViewportSize.Height;
        using var surface = new SkiaCpuRenderer().CreateSurface(width, height);
        surface.Draw(new(snapshot.Commands, new(255, 255, 255)), new(width, height, width, height, 1));
        ReadOnlySpan<byte> pixel = surface.GetPixels().Slice(y * surface.Stride + x * 4, 4);
        return new(pixel[2], pixel[1], pixel[0], pixel[3]);
    }

    internal sealed class TestDispatcher : IPlatformDispatcher
    {
        private readonly Thread _owner = Thread.CurrentThread;
        public bool CheckAccess() => Thread.CurrentThread == _owner;
        public void Post(Action callback) => throw new NotSupportedException();
        public void Run() => throw new NotSupportedException();
        public void RequestStop() => throw new NotSupportedException();
    }

    private sealed class Probe : Visual
    {
        internal int Attaches { get; private set; }
        internal int Detaches { get; private set; }
        internal int Recordings { get; private set; }
        internal Action? Attached { get; set; }
        internal Action? Detached { get; set; }
        internal Action? Rendering { get; set; }
        internal Path2D? Path { get; init; }
        internal SolidBrush? Brush { get; init; }

        protected override Rect2D GetLocalBounds() => new(0, 0, 26, 26);

        protected override void OnAttachedToTree(VisualTree tree) { Attaches++; Attached?.Invoke(); }
        protected override void OnDetachedFromTree(VisualTree tree) { Detaches++; Detached?.Invoke(); }

        protected override void OnRender(DrawingContext context, Rect2D localBounds)
        {
            Recordings++;
            Rendering?.Invoke();
            if (Brush is null) { return; }

            if (Path is null) { context.FillRectangle(localBounds, Brush); }
            else { context.FillPath(Path, Brush); }
        }
    }
}
