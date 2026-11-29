using System.Buffers.Binary;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using SkiaSharp;

namespace PD.Tests;

[TestClass]
public sealed class PhaseCImageTests
{
    private static readonly RasterImageDecoder Decoder = SkiaAssetServices.Create().Images;

    [TestMethod]
    public void PngCopiesPixelsAndPremultipliesAlpha()
    {
        byte[] png = Encode(SKEncodedImageFormat.Png, 2, 1, [new(248, 80, 16, 128), new(255, 0, 255, 0)]);
        using var stream = new MemoryStream(png);
        RasterImage image = Decoder.Decode(stream);
        Assert.IsTrue(stream.CanRead);
        Assert.AreEqual(RasterImageFormat.Png, image.Format);
        string identity = image.Sha256;
        png.AsSpan().Clear();
        byte[] pixels = new byte[8];
        image.CopyPixelsTo(pixels);
        CollectionAssert.AreEqual(new byte[] { 8, 40, 124, 128, 0, 0, 0, 0 }, pixels);
        pixels.AsSpan().Clear();
        Assert.AreEqual(identity, image.Sha256);
        image.CopyPixelsTo(pixels);
        Assert.AreEqual(124, pixels[2]);
        Assert.AreEqual(new Rect2D(0, 2.5, 10, 5), image.FitWithin(new(0, 0, 10, 10)));
    }

    [TestMethod]
    public void TaggedLinearPngConvertsToCanonicalSrgb()
    {
        using SKColorSpace color = SKColorSpace.CreateSrgbLinear();
        var info = new SKImageInfo(1, 1, SKColorType.Bgra8888, SKAlphaType.Opaque, color);
        using SKImage native = SKImage.FromPixelCopy(info, new byte[] { 128, 128, 128, 255 });
        using SKData encoded = native.Encode(SKEncodedImageFormat.Png, 100);
        RasterImage image = Decoder.Decode(encoded.ToArray());
        Span<byte> pixels = stackalloc byte[4];
        image.CopyPixelsTo(pixels);
        // IEC sRGB transfer function maps a linear channel of 128/255 to 188/255.
        Assert.IsTrue(Math.Abs(188 - pixels[0]) <= 1 && pixels[0] == pixels[1] && pixels[1] == pixels[2]);
        Assert.AreEqual(255, pixels[3]);
    }

    [TestMethod]
    public void CorruptTruncatedUnsupportedAndOversizedInputsFail()
    {
        byte[] png = Encode(SKEncodedImageFormat.Png, 1, 1, [SKColors.Red]);
        Assert.AreEqual(AssetFailure.InvalidData, Assert.ThrowsExactly<AssetException>(() => Decoder.Decode(png[..^1])).Failure);
        png[^1] ^= 1;
        Assert.AreEqual(AssetFailure.InvalidData, Assert.ThrowsExactly<AssetException>(() => Decoder.Decode(png)).Failure);
        BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), 8193);
        Assert.AreEqual(AssetFailure.ResourceLimit, Assert.ThrowsExactly<AssetException>(() => Decoder.Decode(png)).Failure);
        Assert.AreEqual(AssetFailure.UnsupportedFormat, Assert.ThrowsExactly<AssetException>(() => Decoder.Decode("GIF89a"u8)).Failure);
        byte[] jpeg = Encode(SKEncodedImageFormat.Jpeg, 1, 1, [SKColors.White]);
        Assert.AreEqual(AssetFailure.InvalidData, Assert.ThrowsExactly<AssetException>(() => Decoder.Decode(jpeg[..^2])).Failure);
    }

    [TestMethod]
    [DataRow(2)]
    [DataRow(5)]
    [DataRow(6)]
    [DataRow(7)]
    [DataRow(8)]
    public void JpegOrientationMatchesExplicitCoordinateReference(int orientation)
    {
        SKColor[] colors = [SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.White, SKColors.Black, SKColors.Yellow];
        byte[] jpeg = Encode(SKEncodedImageFormat.Jpeg, 3, 2, colors);
        byte[] app1 = [
            255, 225, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
            73, 73, 42, 0, 8, 0, 0, 0, 1, 0, 18, 1, 3, 0, 1, 0, 0, 0, (byte)orientation, 0, 0, 0, 0, 0, 0, 0
        ];
        RasterImage reference = Decoder.Decode(jpeg);
        RasterImage actual = Decoder.Decode([.. jpeg[..2], .. app1, .. jpeg[2..]]);
        Assert.AreEqual(RasterImageFormat.Jpeg, actual.Format);
        Assert.AreEqual(orientation >= 5 ? 2 : 3, actual.PixelWidth);
        byte[] original = new byte[24], oriented = new byte[24];
        reference.CopyPixelsTo(original);
        actual.CopyPixelsTo(oriented);
        int[] expected = orientation switch
        {
            2 => [2, 1, 0, 5, 4, 3],
            5 => [0, 3, 1, 4, 2, 5],
            6 => [3, 0, 4, 1, 5, 2],
            7 => [5, 2, 4, 1, 3, 0],
            _ => [2, 5, 1, 4, 0, 3]
        };
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.IsTrue(original.AsSpan(expected[i] * 4, 4).SequenceEqual(oriented.AsSpan(i * 4, 4)));
        }
    }

    [TestMethod]
    public void ImageFilteringClampsCropsAndCompositesPremultipliedColors()
    {
        RasterImage image = Decoder.Decode(Encode(SKEncodedImageFormat.Png, 3, 1,
            [SKColors.Blue, SKColors.Red, new(0, 255, 0, 0)]));
        var draw = new DrawingContext();
        draw.PushTransform(Affine2D.CreateTranslation(1.25, 0));
        draw.PushClip(new Rect2D(0, 0, 16, 12));
        draw.DrawImage(image, new(1, 0, 2, 1), new(0, 0, 16, 4), ImageFilter.Linear);
        draw.DrawImage(image, new(1, 0, 2, 1), new(0, 4, 16, 4), ImageFilter.Nearest);
        draw.DrawImage(image, new(1, 0, 1, 1), new(0, 8, 16, 4), ImageFilter.Linear, 0.5);
        draw.Pop();
        draw.Pop();
        using var surface = new SkiaCpuRenderer().CreateSurface(40, 30);
        var viewport = new RenderViewport(20, 15, 40, 30, 2);
        var frame = new PortableFrame(draw.Finish(), default);
        surface.Draw(frame, viewport);
        AssertPixel(surface, 4, 3, 0, 0, 255, 255);
        AssertPixel(surface, 18, 3, 0, 0, 128, 128, 10);
        AssertPixel(surface, 10, 12, 0, 0, 255, 255);
        AssertPixel(surface, 28, 12, 0, 0, 0, 0);
        AssertPixel(surface, 17, 19, 0, 0, 128, 128, 1);
        AssertPixel(surface, 37, 19, 0, 0, 0, 0);
        byte[] first = surface.GetPixels().ToArray();
        surface.Draw(frame, viewport);
        Assert.IsTrue(surface.GetPixels().SequenceEqual(first));
        surface.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(() => { surface.GetPixels(); });
    }

    internal static byte[] Encode(SKEncodedImageFormat format, int width, int height, SKColor[] pixels)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        bitmap.Pixels = pixels;
        using SKData encoded = bitmap.Encode(format, 100);
        return encoded.ToArray();
    }

    internal static void AssertPixel(ICpuRenderSurface surface, int x, int y, int b, int g, int r, int a, int tolerance = 0)
    {
        ReadOnlySpan<byte> pixel = surface.GetPixels().Slice(y * surface.Stride + x * 4, 4);
        int[] expected = [b, g, r, a];
        for (int i = 0; i < 4; i++)
        {
            Assert.IsTrue(Math.Abs(expected[i] - pixel[i]) <= tolerance,
                $"Pixel at ({x},{y}) is [{string.Join(", ", pixel.ToArray())}]. Expected [{string.Join(", ", expected)}].");
        }
    }
}
