using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using static PD.Tests.RetainedVisualTests;

namespace PD.Tests;

[TestClass]
public sealed class RetainedLayoutTests
{
    [TestMethod]
    public void OverlayAppliesMarginsPaddingAlignmentAndMinimumMaximumToLogicalBounds()
    {
        var root = new OverlayPanel { Padding = new(10, 12, 14, 16) };
        var leaf = new Item(20, 15)
        {
            Width = 200,
            MinHeight = 22,
            MaxWidth = 110,
            Margin = new(2, 3, 4, 5),
            HorizontalAlignment = LayoutAlignment.End,
            VerticalAlignment = LayoutAlignment.Center,
            LocalTransform = Affine2D.CreateScale(2, 1)
        };
        root.AddChild(leaf);
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        VisualSnapshot result = tree.Update(new(100, 70));
        AssertPlacement(result, leaf, new(-28, 21, 110, 22), new(116, 30));
        Assert.AreEqual(new LayoutConstraint(110, 34), leaf.Constraints.Single());
        Assert.IsTrue(result.TryGetPlacement(leaf, out var placement));
        Assert.AreEqual(new Rect2D(0, 0, 110, 22), placement.LocalBounds);
        Assert.AreEqual(Affine2D.CreateScale(2, 1).Then(Affine2D.CreateTranslation(-28, 21)),
            placement.LocalToViewport);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => leaf.MaxHeight = 21);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new LayoutConstraint(double.PositiveInfinity, null));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => _ = new Thickness(0, 0, double.NaN, 0));
    }

    [TestMethod]
    public void StackIsUnboundedAlongItsAxisAndRetainsHiddenSlots()
    {
        var root = new StackPanel { Spacing = 3, Orientation = Orientation.Horizontal, Padding = new(2) };
        var first = new Item(12, 6);
        var hidden = new Item(20, 5) { Visibility = Visibility.Hidden };
        var last = new Item(13, 6);
        root.AddChild(first);
        root.AddChild(hidden);
        root.AddChild(last);
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        VisualSnapshot before = tree.Update(new(90, 30));

        AssertPlacement(before, last, new(40, 2, 13, 26), new(13, 6));
        Assert.AreEqual(new LayoutConstraint(null, 26), first.Constraints.Single());
        Assert.IsTrue(before.TryGetPlacement(hidden, out VisualPlacement hiddenPlacement));
        Assert.IsFalse(hiddenPlacement.IsVisible);

        hidden.Visibility = Visibility.Collapsed;
        VisualSnapshot after = tree.Update(new(90, 30));
        AssertPlacement(after, last, new(17, 2, 13, 26), new(13, 6));
        Assert.IsFalse(after.TryGetPlacement(hidden, out _));
        Assert.AreEqual(1, first.Constraints.Count);
        Assert.AreEqual(1, last.Constraints.Count);
        Assert.IsTrue(root.RemoveChild(first));
        AssertPlacement(tree.Update(new(90, 30)), last, new(2, 2, 13, 26), new(13, 6));
        AssertPlacement(before, first, new(2, 2, 12, 26), new(12, 6));
    }

    [TestMethod]
    public void CanvasAttachedCoordinatesInvalidateParentLayoutAndPreserveNegativeOffsets()
    {
        var root = new Canvas { Padding = new(5, 7, 3, 1) };
        var child = new Item(16, 12) { Margin = new(1, 2, 3, 4) };
        root.AddChild(child);
        Canvas.SetLeft(child, -4.5);
        Canvas.SetTop(child, 11.25);
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        VisualSnapshot first = tree.Update(new(60, 60));
        Assert.AreEqual(default, child.Constraints.Single());
        AssertPlacement(first, child, new(1.5, 20.25, 16, 12), new(20, 18));
        AssertPlacement(first, root, new(0, 0, 60, 60), new(23.5, 37.25));

        Canvas.SetLeft(child, 8.25);
        VisualSnapshot second = tree.Update(new(60, 60));
        AssertPlacement(second, child, new(14.25, 20.25, 16, 12), new(20, 18));
        AssertPlacement(second, root, new(0, 0, 60, 60), new(36.25, 37.25));
    }

    [TestMethod]
    public void GridAllocatesFixedAutoAndWeightedTracksAndRemeasuresAcrossAxes()
    {
        var grid = new GridPanel
        {
            Columns = [new(GridUnit.Fixed, 30), new(GridUnit.Auto, 0), new(GridUnit.Star, 1, max: 50),
                new(GridUnit.Star, 2)],
            Rows = [new(GridUnit.Auto, 0), new(GridUnit.Star, 1)]
        };
        var fixedCell = AddCell(grid, new Item(80, 16), 0, 0);
        var autoCell = AddCell(grid, new Item(40, 17), 1, 0);
        var limitedStar = AddCell(grid, new Item(10, 10)
        {
            Natural = constraint => new(10, constraint.Width >= 45 ? 24 : 38)
        }, 2, 0);
        var regularStar = AddCell(grid, new Item(90, 10), 999, 1);
        using var tree = new VisualTree(new TestDispatcher()) { Root = grid };
        VisualSnapshot first = tree.Update(new(250, 100));
        AssertPlacement(first, fixedCell, new(0, 0, 30, 24), new(80, 16));
        AssertPlacement(first, autoCell, new(30, 0, 40, 24), new(40, 17));
        AssertPlacement(first, limitedStar, new(70, 0, 50, 24), new(10, 24));
        AssertPlacement(first, regularStar, new(120, 24, 130, 76), new(90, 10));
        Assert.AreEqual(new LayoutConstraint(50, null), limitedStar.Constraints[^1]);

        VisualSnapshot second = tree.Update(new(160, 100));
        AssertPlacement(second, limitedStar, new(70, 0, 30, 38), new(10, 38));
        AssertPlacement(second, regularStar, new(100, 38, 60, 62), new(90, 10));
    }

    [TestMethod]
    public void GridRedistributesRemainingSpaceAfterClampingAndSupportsAnUnboundedAxis()
    {
        var grid = new GridPanel
        {
            Columns = [new(GridUnit.Star, 1, min: 40), new(GridUnit.Star, 3, max: 30)]
        };
        var first = AddCell(grid, new Item(15, 10), 0, 0);
        var second = AddCell(grid, new Item(23, 10), 1, 0);
        using var tree = new VisualTree(new TestDispatcher()) { Root = grid };
        VisualSnapshot finite = tree.Update(new(100, 40));
        AssertPlacement(finite, first, new(0, 0, 70, 40), new(15, 10));
        AssertPlacement(finite, second, new(70, 0, 30, 40), new(23, 10));

        tree.Root = null;
        tree.Root = new StackPanel { Orientation = Orientation.Horizontal };
        tree.Root.AddChild(grid);
        var unbounded = tree.Update(new(100, 40));
        AssertPlacement(unbounded, grid, new(0, 0, 63, 40), new(63, 10));
        Assert.AreEqual(null, first.Constraints[^1].Width);
    }

    [TestMethod]
    public void NonconvergingGridAndArithmeticOverflowKeepThePreviousSnapshot()
    {
        var grid = new GridPanel
        {
            Columns = [new(GridUnit.Auto, 0), new(GridUnit.Star, 1)],
            Rows = [new(GridUnit.Star, 1), new(GridUnit.Auto, 0)]
        };
        var item = AddCell(grid, new Item(20, 10), 0, 0);
        var dependent = AddCell(grid, new Item(10, 20), 1, 1);
        using var tree = new VisualTree(new TestDispatcher()) { Root = grid };
        VisualSnapshot initial = tree.Update(new(100, 100));
        item.Natural = constraint => new(constraint.Height >= 50 ? 80 : 20, 10);
        dependent.Natural = constraint => new(10, constraint.Width >= 50 ? 80 : 20);
        item.InvalidateMeasure();
        dependent.InvalidateMeasure();
        Assert.ThrowsExactly<InvalidOperationException>(() => tree.Update(new(100, 100)));
        Assert.AreSame(initial, tree.Snapshot);

        dependent.Margin = new(double.MaxValue);
        Assert.ThrowsExactly<OverflowException>(() => tree.Update(new(100, 100)));
        Assert.AreSame(initial, tree.Snapshot);
        dependent.Margin = default;
        item.Natural = null;
        item.InvalidateMeasure();
        Assert.AreEqual(initial.Version + 1, tree.Update(new(100, 100)).Version);
    }

    [TestMethod]
    public void ArrangeOnlyChangesReuseMeasurementsAndReentrantMeasureRestarts()
    {
        var root = new OverlayPanel();
        var first = new Item(13, 12);
        var second = new Item(14, 13);
        root.AddChild(first);
        root.AddChild(second);
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        VisualSnapshot initial = tree.Update(new(80, 60));
        second.HorizontalAlignment = LayoutAlignment.End;
        VisualSnapshot aligned = tree.Update(new(80, 60));
        Assert.AreEqual(1, first.Constraints.Count);
        Assert.AreEqual(1, second.Constraints.Count);
        AssertPlacement(aligned, second, new(66, 0, 14, 60), new(14, 13));

        first.Natural = _ =>
        {
            Assert.AreSame(aligned, tree.Snapshot);
            first.Width = 28;
            return new(1, 12);
        };
        first.InvalidateMeasure();
        VisualSnapshot next = tree.Update(new(80, 60));
        AssertPlacement(next, first, new(0, 0, 28, 60), new(28, 12));
        Assert.AreEqual(3, first.Constraints.Count);
        Assert.AreEqual(1, second.Constraints.Count);
        Assert.AreEqual(initial.Version + 2, next.Version);
    }

    [TestMethod]
    public void BorderEnforcesSingleLayoutChildThroughEveryAttachmentPath()
    {
        var original = new Item(10, 12);
        var replacement = new Item(9, 7);
        var border = new Border { Padding = new(2), BorderThickness = 3, Child = original };
        var root = new OverlayPanel();
        root.AddChild(border);
        root.AddChild(replacement);
        using var tree = new VisualTree(new TestDispatcher()) { Root = root };
        Assert.ThrowsExactly<InvalidOperationException>(() => border.AddChild(new Item(1, 1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => border.InsertChild(0, new Visual()));
        Assert.ThrowsExactly<InvalidOperationException>(() => replacement.Reparent(border, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => border.Child = replacement);
        Assert.AreSame(original, border.Child);
        Assert.IsTrue(root.RemoveChild(replacement));
        border.Child = replacement;
        Assert.IsNull(original.Tree);
        Assert.IsNull(original.Parent);
        Assert.AreSame(tree, replacement.Tree);
        AssertPlacement(tree.Update(new(50, 50)), replacement, new(5, 5, 40, 40), new(9, 7));
    }

    private static Item AddCell(GridPanel grid, Item item, int column, int row)
    {
        GridPanel.SetColumn(item, column);
        GridPanel.SetRow(item, row);
        grid.AddChild(item);
        return item;
    }

    private static void AssertPlacement(VisualSnapshot snapshot, Visual visual, Rect2D expected, Size2D desired)
    {
        Assert.IsTrue(snapshot.TryGetPlacement(visual, out VisualPlacement placement));
        Assert.AreEqual(expected, placement.ArrangedBounds);
        Assert.AreEqual(desired, placement.DesiredSize);
    }

    private sealed class Item(double width, double height) : LayoutElement
    {
        internal List<LayoutConstraint> Constraints { get; } = [];
        internal Func<LayoutConstraint, Size2D>? Natural { get; set; }

        protected override Size2D MeasureOverride(LayoutConstraint available)
        {
            Constraints.Add(available);
            return Natural?.Invoke(available) ?? new(width, height);
        }
    }
}
