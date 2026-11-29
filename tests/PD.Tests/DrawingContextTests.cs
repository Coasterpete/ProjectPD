using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;

namespace PD.Tests;

[TestClass]
public sealed class DrawingContextTests
{
    private static readonly SolidBrush Ink = new(new(1, 2, 3));

    [TestMethod]
    public void FailedOperationsLeaveAnOpenRecorderAndItsStackIntact()
    {
        var context = new DrawingContext();
        Assert.ThrowsExactly<InvalidOperationException>(context.Pop);
        Assert.ThrowsExactly<ArgumentNullException>(() => context.FillRectangle(default, null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => context.StrokeRectangle(default, Ink, null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => context.FillPath(null!, Ink));
        context.PushTransform(Affine2D.CreateScale(double.MaxValue, 1));
        context.PushClip(default(Rect2D));
        Assert.ThrowsExactly<ArgumentNullException>(() => context.PushClip(null!));
        Assert.ThrowsExactly<OverflowException>(() => context.PushTransform(Affine2D.CreateScale(2, 1)));
        Assert.ThrowsExactly<InvalidOperationException>(() => context.Finish());
        context.Pop();
        context.Pop();
        context.FillRectangle(default, Ink);
        DrawingCommandList list = context.Finish();
        Assert.AreEqual(5, list.Count);
        Assert.IsInstanceOfType<DrawingCommand.Transform>(list.Commands[0]);
        Assert.IsInstanceOfType<DrawingCommand.ClipRectangle>(list.Commands[1]);
        Assert.IsInstanceOfType<DrawingCommand.Restore>(list.Commands[2]);
        Assert.IsInstanceOfType<DrawingCommand.Restore>(list.Commands[3]);
        Assert.IsInstanceOfType<DrawingCommand.Rectangle>(list.Commands[4]);
        Assert.ThrowsExactly<InvalidOperationException>(() => context.Finish());
        Assert.ThrowsExactly<InvalidOperationException>(() => context.FillEllipse(default, Ink));
        Assert.AreEqual(0, new DrawingContext().Finish().Count);
    }

    [TestMethod]
    public void RecorderRejectsOtherThreadsAndFinishedListCanBeReadAcrossThreads()
    {
        var context = new DrawingContext();
        context.PushClip(new Rect2D(0, 0, 64, 64));
        Exception? draw = null;
        Exception? pop = null;
        Exception? finish = null;
        var foreign = new Thread(() =>
        {
            draw = Capture(() => context.FillRectangle(default, Ink));
            pop = Capture(context.Pop);
            finish = Capture(() => context.Finish());
        });
        foreign.Start();
        foreign.Join();
        Assert.IsInstanceOfType<InvalidOperationException>(draw);
        Assert.IsInstanceOfType<InvalidOperationException>(pop);
        Assert.IsInstanceOfType<InvalidOperationException>(finish);
        context.Pop();
        DrawingCommandList list = context.Finish();
        Assert.AreEqual(2, Task.Run(() => list.Count).GetAwaiter().GetResult());
    }

    [TestMethod]
    public void CommandListCopiesStorageAndRetainsImmutableAuthoredValues()
    {
        var rgba = new ColorRgba32(12, 34, 56);
        Assert.AreEqual((byte)255, rgba.Alpha);
        Assert.AreEqual((byte)0, default(ColorRgba32).Alpha);
        var style = new StrokeStyle(0.75, StrokeCap.Square, StrokeJoin.Bevel, 2);
        Assert.AreEqual(0.75, style.Width);
        Assert.AreEqual(StrokeCap.Square, style.Cap);
        Assert.AreEqual(StrokeJoin.Bevel, style.Join);
        Assert.AreEqual(2d, style.MiterLimit);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new StrokeStyle(double.PositiveInfinity));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new StrokeStyle(0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new StrokeStyle(1, (StrokeCap)3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new StrokeStyle(1, join: (StrokeJoin)3));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new StrokeStyle(1, miterLimit: 0.99));
        var segment = new LinePathSegment2D(new(3, 5));
        PathSegment2D[] segments = [segment];
        PathContour2D[] contours = [new(new(1, 2), segments)];
        var path = new Path2D(contours);
        var context = new DrawingContext();
        context.StrokePath(path, Ink, style);
        DrawingCommandList list = context.Finish();
        DrawingCommand[] storage = list.Commands.ToArray();
        var copied = new DrawingCommandList(storage);
        storage[0] = new DrawingCommand.ClipPath(path);
        contours[0] = new(default, []);
        segments[0] = new LinePathSegment2D(default);
        var draw = (DrawingCommand.PathDraw)copied.Commands[0];
        Assert.AreSame(Ink, draw.Brush);
        Assert.AreSame(style, draw.Style);
        Assert.AreSame(path, draw.Shape);
        Assert.AreSame(segment, draw.Shape.Contours[0].Segments[0]);
    }

    private static Exception? Capture(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception error)
        {
            return error;
        }
    }
}
