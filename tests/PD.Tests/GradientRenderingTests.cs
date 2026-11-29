using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;

namespace PD.Tests;

[TestClass]
public sealed class GradientRenderingTests
{
    private static readonly ICpuRenderer Renderer = new SkiaCpuRenderer();
    private static readonly GradientStop[] Stops =
    [
        new(0.13, new(255, 10, 110, 0)),
        new(0.43, new(36, 215, 75, 190)),
        new(0.88, new(183, 21, 244, 78))
    ];

    [TestMethod]
    public void GradientDescriptorsValidateAndSnapshotStops()
    {
        foreach (double offset in new[] { -double.Epsilon, double.BitIncrement(1), double.NaN, double.NegativeInfinity })
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new GradientStop(offset, default));
        }
        foreach (double radius in new[] { 0, -1, double.NaN, double.PositiveInfinity })
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new RadialGradientBrush(default, radius, Stops));
        }
        foreach (GradientStop[] stops in new GradientStop[][] { [], [Stops[0]], [Stops[2], Stops[0]], [Stops[1], Stops[1]] })
        {
            Assert.ThrowsExactly<ArgumentException>(() => new LinearGradientBrush(default, new(10, 0), stops));
            Assert.ThrowsExactly<ArgumentException>(() => new RadialGradientBrush(default, 1, stops));
        }
        Assert.ThrowsExactly<ArgumentException>(() => new LinearGradientBrush(new(2, 3), new(2, 3), Stops));

        GradientStop[] source = [default, .. Stops, new(1, new(0, 0, 0))];
        var line = new LinearGradientBrush(new(1, 2), new(10, 0), source);
        var circle = new RadialGradientBrush(new(3, 4), 5.25, source);
        source[1] = new(0.1, default);
        Assert.AreEqual(Stops[0], line.Stops[1]);
        Assert.AreEqual(Stops[0], circle.Stops[1]);
        Assert.AreEqual(new Point2D(1, 2), line.Start);
        Assert.AreEqual(new Point2D(10, 0), line.End);
        Assert.AreEqual(new Point2D(3, 4), circle.Center);
        Assert.AreEqual(5.25, circle.Radius);
        Assert.IsFalse(line.Stops is GradientStop[] || circle.Stops is GradientStop[]);
        Assert.ThrowsExactly<NotSupportedException>(() => ((IList<GradientStop>)line.Stops)[0] = Stops[2]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LinearFillInterpolatesPremultipliedChannelsAndClampsBothEnds(bool composite)
    {
        var clear = composite ? new ColorRgba32(114, 48, 160, 151) : default;
        var context = new DrawingContext();
        var start = new Point2D(14.25, composite ? -8 : 0);
        var end = new Point2D(113.75, composite ? 20 : 0);
        context.FillRectangle(new(0, 0, 128, 8), new LinearGradientBrush(start, end, Stops));
        using ICpuRenderSurface surface = Renderer.CreateSurface(128, 8);
        surface.Draw(new(context.Finish(), clear), new(128, 8, 128, 8, 1));
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;
        for (int x = 0; x < 128; x++)
        {
            double parameter = ((x + 0.5 - start.X) * dx + (4.5 - start.Y) * dy) / (dx * dx + dy * dy);
            CheckPixel(surface, x, 4, parameter, clear);
        }
    }

    [TestMethod]
    public void RadialPathFillFollowsLocalCoordinatesThroughNestedTransformsAndClips()
    {
        const int size = 96;
        const double scale = 1.5;
        var local = new Affine2D(1, 0.5, 0, 0.75, 11, 6);
        var view = new Affine2D(-1.25, 0, 0, 1.25, 63, 3);
        Assert.IsTrue(local.TryInvert(out Affine2D toLocal));
        Assert.IsTrue(view.TryInvert(out Affine2D toScene));
        var outer = new Rect2D(15, 8, 30, 24);
        var hole = new Rect2D(12, 8, 10, 11);
        var context = new DrawingContext();
        context.PushClip(outer);
        context.PushTransform(local);
        context.PushClip(new Path2D([Box(new(-4, -4, 48, 44)), Box(hole)], FillRule.EvenOdd));
        context.FillPath(new Path2D([Box(new(-8, -8, 56, 56))]),
            new RadialGradientBrush(new(16.25, 12.5), 23.5, Stops));
        context.Pop();
        context.Pop();
        context.Pop();
        context.FillRectangle(new(42, 0, 6, 4), new SolidBrush(new(201, 65, 36)));

        using ICpuRenderSurface surface = Renderer.CreateSurface(size, size);
        surface.Draw(new(context.Finish(), default, view), new(size / scale, size / scale, size, size, scale));
        int checkedInside = 0;
        int checkedHole = 0;
        int checkedOuterClip = 0;
        for (int y = 12; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Point2D scene = toScene.Transform(new Point2D((x + 0.5) / scale, (y + 0.5) / scale));
            Point2D p = toLocal.Transform(scene);
            if (Outside(outer, scene) && Inside(new(0, 0, 40, 36), p) && Outside(hole, p))
            {
                Assert.IsTrue(At(surface, x, y).SequenceEqual(new byte[4]));
                checkedOuterClip++;
            }
            else if (Inside(outer, scene) && Inside(hole, p))
            {
                Assert.IsTrue(At(surface, x, y).SequenceEqual(new byte[4]));
                checkedHole++;
            }
            else if (Inside(outer, scene) && Inside(new(0, 0, 40, 36), p) && Outside(hole, p))
            {
                CheckPixel(surface, x, y, double.Hypot(p.X - 16.25, p.Y - 12.5) / 23.5, default);
                checkedInside++;
            }
        }
        Assert.IsGreaterThan(500, checkedInside);
        Assert.IsGreaterThan(100, checkedHole);
        Assert.IsGreaterThan(100, checkedOuterClip);
        Assert.IsTrue(At(surface, 12, 8).SequenceEqual(new byte[] { 36, 65, 201, 255 }));

        static bool Inside(Rect2D r, Point2D p) =>
            p.X > r.X + 1 && p.X < r.Right - 1 && p.Y > r.Y + 1 && p.Y < r.Bottom - 1;
        static bool Outside(Rect2D r, Point2D p) =>
            p.X < r.X - 1 || p.X > r.Right + 1 || p.Y < r.Y - 1 || p.Y > r.Bottom + 1;
    }

    [TestMethod]
    public void GradientStrokesAndFollowingSolidPaintKeepIndependentResources()
    {
        var gradient = new LinearGradientBrush(new(0, 0), new(40, 0), Stops);
        var stroke = new StrokeStyle(6);
        var context = new DrawingContext();
        context.StrokeRectangle(new(4, 6, 32, 8), gradient, stroke);
        context.StrokeRoundedRectangle(new(new(4, 24, 32, 8), new(4, 4)), gradient, stroke);
        context.StrokeEllipse(new(new(4, 40, 32, 16)), gradient, stroke);
        context.DrawLine(new(new(4, 64), new(36, 64)), gradient, stroke);
        context.StrokePath(new([new(new(4, 73), [new LinePathSegment2D(new(36, 73))])]), gradient, stroke);
        context.FillRectangle(new(14, 81, 12, 6), new SolidBrush(new(113, 165, 217)));

        var frame = new PortableFrame(context.Finish(), default);
        var viewport = new RenderViewport(40, 88, 40, 88, 1);
        byte[] first;
        using (ICpuRenderSurface surface = Renderer.CreateSurface(40, 88))
        {
            surface.Draw(frame, viewport);
            foreach (int y in new[] { 6, 24, 40, 64, 73 })
            {
                CheckPixel(surface, 20, y, 20.5 / 40, default);
            }
            Assert.IsTrue(At(surface, 20, 83).SequenceEqual(new byte[] { 217, 165, 113, 255 }));
            first = surface.GetPixels().ToArray();
        }

        byte[] second = Task.Run(() =>
        {
            using ICpuRenderSurface surface = Renderer.CreateSurface(40, 88);
            surface.Draw(frame, viewport);
            return surface.GetPixels().ToArray();
        }).GetAwaiter().GetResult();
        Assert.IsTrue(first.AsSpan().SequenceEqual(second));
    }

    [TestMethod]
    public void GradientAndGeometryRebaseTogetherAtLargeCoordinates()
    {
        const double origin = 1L << 40;
        var viewport = new RenderViewport(32, 16, 64, 32, 2);
        using ICpuRenderSurface surface = Renderer.CreateSurface(64, 32);
        surface.Draw(Frame(0), viewport);
        byte[] reference = surface.GetPixels().ToArray();
        surface.Draw(Frame(origin), viewport);
        Assert.IsTrue(surface.GetPixels().SequenceEqual(reference));

        static PortableFrame Frame(double origin)
        {
            var context = new DrawingContext();
            context.FillRectangle(new(origin + 1.25, origin + 2.5, 28, 12),
                new LinearGradientBrush(new(origin + 3.25, origin + 4.5), new(origin + 28.5, origin + 12), Stops));
            context.FillEllipse(new(new(origin + 5, origin + 5, 13, 8)),
                new RadialGradientBrush(new(origin + 10.25, origin + 8.5), 6.25, Stops));
            return new(context.Finish(), default, Affine2D.CreateTranslation(-origin, -origin));
        }
    }

    [TestMethod]
    public void UnsupportedGradientConversionRevokesPixelBorrowAndAllowsRecovery()
    {
        using ICpuRenderSurface surface = Renderer.CreateSurface(32, 16);
        var viewport = new RenderViewport(32, 16, 32, 16, 1);
        var context = new DrawingContext();
        context.FillRectangle(new(0, 0, 32, 16), new LinearGradientBrush(default, new(32, 0), Stops));
        var good = new PortableFrame(context.Finish(), default);
        surface.Draw(good, viewport);
        byte[] reference = surface.GetPixels().ToArray();
        foreach ((DrawingBrush brush, string stage) in new (DrawingBrush, string)[]
        {
            (new LinearGradientBrush(default, new(32, 0),
                [new(0.5, default), new(double.BitIncrement(0.5), new(200, 100, 90))]), "gradient offsets"),
            (new LinearGradientBrush(default, new(32, 0),
                [new(0, default), new(float.Epsilon, new(200, 100, 90)), Stops[2]]), "gradient offsets"),
            (new RadialGradientBrush(default, double.Epsilon, Stops), "gradient radius"),
            (new RadialGradientBrush(default, 16_777_216.5, Stops), "gradient radius"),
            (new LinearGradientBrush(default, new(double.Epsilon, 0), Stops), "gradient axis")
        })
        {
            var failing = new DrawingContext();
            failing.PushClip(new Rect2D(1, 1, 20, 10));
            failing.FillRectangle(new(0, 0, 32, 16), brush);
            failing.Pop();
            var bad = new PortableFrame(failing.Finish(), default);
            var error = Assert.ThrowsExactly<DrawingConversionException>(() => surface.Draw(bad, viewport));
            StringAssert.Contains(error.Message, stage);
            Assert.ThrowsExactly<InvalidOperationException>(() => surface.GetPixels());
            surface.Draw(good, viewport);
            Assert.IsTrue(surface.GetPixels().SequenceEqual(reference));
        }

        Assert.ThrowsExactly<ArgumentNullException>(() => new PortableFrame(null!, default));
        Assert.ThrowsExactly<ArgumentNullException>(() => surface.Draw(null!, viewport));
        Assert.ThrowsExactly<InvalidOperationException>(() => surface.GetPixels());
        var singularView = new PortableFrame(good.Commands, default, default(Affine2D));
        surface.Draw(singularView, viewport);
        Assert.IsTrue(surface.GetPixels().IndexOfAnyExcept((byte)0) < 0);
    }

    [TestMethod]
    [DataRow(false, 1.0, "05C62E23BDA41B54F989B1F68BDEB28FC96800B661AC5C1ED2E0DFC54B879050")]
    [DataRow(false, 1.25, "E7C655C51AB02CF75A16A74C1053FE05502FED6AE546CDBFCD89D299D4BDC3AB")]
    [DataRow(false, 1.5, "E84A64CCBA6BF1491A2296833A2426BE1B079B583EF0B4F96B61CF3627A15703")]
    [DataRow(false, 2.0, "0DBA6F9463606C46751A64D65F3DDF22F8A3575F1B92EDDA5A5C6CA599087C67")]
    [DataRow(true, 1.0, "63F106CFE828A77F7F7DD015FEDA9BC934F9D0E09F80124B8DE014B9A9A99B79")]
    [DataRow(true, 1.25, "3ACCB4BA0632CE2F6E76E94DC0828EA7C89BED45A63D4D049EC3711EECBAF4D8")]
    [DataRow(true, 1.5, "CF4A5E1FBBA24BD0BFA2D05C8AF94894A7F8F33FDC90949033BD26DEBC3EC72D")]
    [DataRow(true, 2.0, "550E0910EEF4FB01DDF206EFF985FA1C725F7D6AC17EA267E31D557569699C8C")]
    public void DiagnosticFramesMatchPreMigrationBytes(bool alternate, double scale, string hash)
    {
        if (!OperatingSystem.IsWindows() ||
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture is not
                (System.Runtime.InteropServices.Architecture.X64 or System.Runtime.InteropServices.Architecture.X86))
        {
            Assert.Inconclusive("The reference byte comparison is scoped to Windows x64 and x86 CPU rendering.");
        }

        int width = (int)(800 * scale);
        int height = (int)(420 * scale);
        using ICpuRenderSurface surface = Renderer.CreateSurface(width, height);
        var fixture = PrototypeDiagnosticScene.Create(alternate);
        PortableFrame frame = PrototypeDrawing.FrameFor(fixture);
        Assert.AreSame(frame, PrototypeDrawing.FrameFor(fixture));
        surface.Draw(frame, new(800, 420, width, height, scale));
        Assert.AreEqual(hash, Convert.ToHexString(SHA256.HashData(surface.GetPixels())));
    }

    private static PathContour2D Box(Rect2D bounds) =>
        new(new(bounds.X, bounds.Y),
            [new LinePathSegment2D(new(bounds.Right, bounds.Y)), new LinePathSegment2D(new(bounds.Right, bounds.Bottom)),
             new LinePathSegment2D(new(bounds.X, bounds.Bottom))], isClosed: true);

    private static ReadOnlySpan<byte> At(ICpuRenderSurface surface, int x, int y) =>
        surface.GetPixels().Slice(y * surface.Stride + x * 4, 4);

    private static void CheckPixel(ICpuRenderSurface surface, int x, int y, double parameter, ColorRgba32 clear)
    {
        GradientStop first = parameter <= Stops[1].Offset ? Stops[0] : Stops[1];
        GradientStop last = parameter <= Stops[1].Offset ? Stops[1] : Stops[2];
        double t = Math.Clamp((parameter - first.Offset) / (last.Offset - first.Offset), 0, 1);
        double alpha = (1 - t) * first.Color.Alpha + t * last.Color.Alpha;
        double remaining = 1 - alpha / 255;
        Span<double> expected =
        [
            Channel(first.Color.Blue, last.Color.Blue, clear.Blue),
            Channel(first.Color.Green, last.Color.Green, clear.Green),
            Channel(first.Color.Red, last.Color.Red, clear.Red),
            alpha + remaining * clear.Alpha
        ];
        ReadOnlySpan<byte> actual = At(surface, x, y);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.AreEqual(expected[i], actual[i], 3, $"Pixel ({x}, {y}), parameter {parameter:F5}, BGRA channel {i}.");
        }

        double Channel(byte a, byte b, byte background) =>
            ((1 - t) * a * first.Color.Alpha + t * b * last.Color.Alpha + remaining * background * clear.Alpha) / 255;
    }
}
