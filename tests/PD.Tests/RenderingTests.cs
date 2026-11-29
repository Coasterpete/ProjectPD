using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Rendering;
using PD.Rendering.Skia;
using static PD.Rendering.PrototypeCommand;

namespace PD.Tests;

[TestClass]
public sealed class RenderingTests
{
    private static readonly ICpuRenderer Renderer = new SkiaCpuRenderer();
    private static readonly PrototypeColor Red = new(255, 0, 0);
    private static readonly PrototypeColor Blue = new(0, 0, 255);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void SceneCopiesAndPreservesItsCommandOrder()
    {
        PrototypeCommand[] source = [new FillRectangle(new(0, 0, 8, 8), Red), new FillRectangle(new(0, 0, 8, 8), Blue)];
        var scene = new PrototypeScene(default, source);
        source[1] = source[0];
        Assert.AreEqual(Blue, ((FillRectangle)scene.Commands[1]).Color);
        using ICpuRenderSurface surface = Renderer.CreateSurface(8, 8);
        surface.Draw(PrototypeDrawing.FrameFor(scene), new(8, 8, 8, 8, 1));
        Assert.AreEqual(0xFF0000FFu, Pixel(surface, 1, 1));
    }

    [TestMethod]
    public void SceneRejectsInvalidBoundsStrokesAndConics()
    {
        PrototypeCommand[] invalid =
        [
            new FillRectangle(new(float.NaN, 0, 1, 1), Red),
            new FillEllipse(new(0, 0, 1, -1), Red),
            new FillRectangle(new(float.MaxValue, 0, float.MaxValue, 1), Red),
            new FillRoundedRectangle(new(0, 0, 5, 5), float.NaN, Red),
            new FillRoundedRectangle(new(0, 0, 5, 5), 3, Red),
            new FillRoundedRectangle(new(0, 0, 5, 5), -1, Red),
            new StrokeLine(new(0, float.PositiveInfinity), new(1, 1), 1, Red),
            new StrokeQuadratic(new(0, 0), new(1, 1), new(2, 0), 0, Red),
            new StrokeCubic(new(0, 0), new(1, 1), new(2, 0), new(3, 1), float.NaN, Red),
            new StrokeConic(new(0, 0), new(1, 1), new(2, 0), 0, 1, Red),
            new StrokeConic(new(0, 0), new(1, 1), new(2, 0), float.PositiveInfinity, 1, Red)
        ];
        foreach (PrototypeCommand command in invalid)
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new PrototypeScene(default, [command]));
        }
        Assert.ThrowsExactly<ArgumentException>(() => new PrototypeScene(default, [null!]));
    }

    [TestMethod]
    public void SurfaceRejectsInvalidAllocationAndViewportBeforeDrawing()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Renderer.CreateSurface(0, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Renderer.CreateSurface(1, -1));
        Assert.ThrowsExactly<OverflowException>(() => Renderer.CreateSurface(int.MaxValue, 1));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Renderer.CreateSurface(8192, 4097));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Renderer.CreateSurface(int.MaxValue / 4, int.MaxValue));
        using ICpuRenderSurface surface = Renderer.CreateSurface(9, 6);
        PrototypeScene scene = new(default, []);
        Assert.ThrowsExactly<InvalidOperationException>(() => surface.GetPixels());
        RenderViewport valid = new(6, 4, 9, 6, 1.5);
        RenderViewport[] invalid =
        [
            valid with { LogicalWidth = double.NaN },
            valid with { LogicalHeight = -1 },
            valid with { ScaleFactor = 0 },
            valid with { ScaleFactor = double.PositiveInfinity },
            valid with { ScaleFactor = double.Epsilon },
            valid with { ScaleFactor = double.MaxValue },
            valid with { PixelWidth = 8 },
            valid with { PixelHeight = 7 }
        ];
        foreach (RenderViewport viewport in invalid)
        {
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => surface.Draw(PrototypeDrawing.FrameFor(scene), viewport));
        }
        surface.Draw(PrototypeDrawing.FrameFor(scene), valid);
        Assert.HasCount(216, surface.GetPixels().ToArray());
        surface.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(() => surface.GetPixels());
        Assert.ThrowsExactly<ObjectDisposedException>(() => surface.Draw(PrototypeDrawing.FrameFor(scene), valid));
        Assert.ThrowsExactly<ObjectDisposedException>(() => surface.Stride);
    }

    [TestMethod]
    public void LoadedNativeModuleMatchesProcessArchitecture()
    {
        if (!OperatingSystem.IsWindows() ||
            RuntimeInformation.ProcessArchitecture is not (Architecture.X86 or Architecture.X64))
        {
            Assert.Inconclusive("The prototype verifies Windows x64 and x86 native assets.");
        }

        using ICpuRenderSurface surface = Renderer.CreateSurface(3, 3);
        surface.Draw(PrototypeDrawing.FrameFor(new(Red, [])), new(3, 3, 3, 3, 1));
        using Process process = Process.GetCurrentProcess();
        ProcessModule module = process.Modules.Cast<ProcessModule>()
            .Single(module => module.ModuleName.Equals("libSkiaSharp.dll", StringComparison.OrdinalIgnoreCase));
        using var file = File.OpenRead(module.FileName);
        using var reader = new BinaryReader(file);
        file.Position = 0x3c;
        file.Position = reader.ReadInt32();
        Assert.AreEqual(0x4550, reader.ReadInt32());
        ushort machine = reader.ReadUInt16();
        Assert.AreEqual(RuntimeInformation.ProcessArchitecture == Architecture.X64 ? (ushort)0x8664 : (ushort)0x14c, machine);
        TestContext.WriteLine($"{RuntimeInformation.ProcessArchitecture} loaded {module.FileName} (PE machine 0x{machine:x4}).");
    }

    [TestMethod]
    public void PixelsAreTopDownPackedBgraAndPremultiplied()
    {
        using ICpuRenderSurface surface = Renderer.CreateSurface(7, 5);
        var scene = new PrototypeScene(default,
        [
            new FillRectangle(new(0, 0, 7, 1), Red),
            new FillRectangle(new(0, 4, 7, 1), Blue),
            new FillRectangle(new(0, 2, 4, 1), new(255, 0, 0, 128)),
            new FillRectangle(new(2, 2, 4, 1), new(0, 0, 255, 128)),
            new FillRectangle(new(0, 0, 0, 4), Blue),
            new StrokeLine(new(0, 1), new(0, 1), 1, Blue)
        ]);
        surface.Draw(PrototypeDrawing.FrameFor(scene), new(7, 5, 7, 5, 1));
        Assert.AreEqual(28, surface.Stride);
        Assert.AreEqual(0xFFFF0000u, Pixel(surface, 0, 0));
        Assert.AreEqual(0xFF0000FFu, Pixel(surface, 6, 4));
        Assert.AreEqual(0u, Pixel(surface, 6, 2));
        Assert.AreEqual(0x80800000u, Pixel(surface, 0, 2));
        Assert.AreEqual(0x80000080u, Pixel(surface, 5, 2));
        uint overlap = Pixel(surface, 2, 2);
        Assert.IsTrue(Math.Abs((int)(overlap >> 24) - 192) <= 1);
        Assert.IsTrue(Math.Abs((int)((overlap >> 16) & 255) - 64) <= 1);
        Assert.AreEqual(128u, overlap & 255);
        surface.Draw(PrototypeDrawing.FrameFor(new(Blue, [])), new(7, 5, 7, 5, 1));
        Assert.AreEqual(0xFF0000FFu, Pixel(surface, 6, 2));
    }

    [TestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void DiagnosticRendersInLogicalCoordinatesAtEachScale(double scale)
    {
        int width = (int)(800 * scale);
        int height = (int)(420 * scale);
        using ICpuRenderSurface surface = Renderer.CreateSurface(width, height);
        surface.Draw(PrototypeDrawing.FrameFor(PrototypeDiagnosticScene.Create()), new(800, 420, width, height, scale));
        uint At(int x, int y) => Pixel(surface, (int)(x * scale), (int)(y * scale));

        const uint clear = 0xFFF2F5F8;
        Assert.AreEqual(clear, At(20, 20));
        Assert.AreEqual(clear, At(286, 40));
        Assert.AreEqual(0xFF265887u, At(55, 55));
        Assert.AreEqual(0xFF16766Au, At(375, 90));
        Assert.AreEqual(0xFFA14C37u, At(630, 90));
        Assert.AreNotEqual(clear, At(95, 345));

        // The diagonal is narrower than two logical units and must have samples of partial coverage.
        Assert.IsTrue(CountWhere(surface, scale, 85, 163, 103, 173, color =>
            color != clear && color != 0xFF202A38) > 0);

        // The midpoint of the quarter circle lies on radius (78 / sqrt(2), 78 / sqrt(2)).
        Assert.IsTrue(CountWhere(surface, scale, 621, 210, 625, 215, color => color != clear) > 0);
        Assert.AreEqual(0, CountWhere(surface, scale, 635, 225, 640, 230, color => color != clear));
        Assert.IsTrue(CountWhere(surface, scale, 117, 206, 122, 219, color => color != clear) > 0);
        Assert.IsTrue(CountWhere(surface, scale, 372, 225, 382, 240, color => color != clear) > 0);
    }

    private static uint Pixel(ICpuRenderSurface surface, int x, int y) =>
        BinaryPrimitives.ReadUInt32LittleEndian(surface.GetPixels().Slice(y * surface.Stride + x * 4, 4));

    private static int CountWhere(ICpuRenderSurface surface, double scale, int left, int top, int right, int bottom,
        Func<uint, bool> predicate)
    {
        ReadOnlySpan<byte> pixels = surface.GetPixels();
        int stride = surface.Stride;
        int count = 0;
        for (int y = (int)(top * scale); y < (int)(bottom * scale); y++)
        {
            for (int x = (int)(left * scale); x < (int)(right * scale); x++)
            {
                if (predicate(BinaryPrimitives.ReadUInt32LittleEndian(pixels.Slice(y * stride + 4 * x, 4))))
                {
                    count++;
                }
            }
        }
        return count;
    }
}
