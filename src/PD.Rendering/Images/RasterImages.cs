using System.Buffers.Binary;
using System.Security.Cryptography;
using PD.Geometry;

namespace PD.Rendering.Images;

public enum RasterImageFormat { Png, Jpeg }
public enum ImageFilter { Nearest, Linear }

public readonly record struct ImagePixelRect
{
    public ImagePixelRect(int x, int y, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }
}

public sealed class RasterImage
{
    private readonly byte[] _pixels;
    private readonly byte[]? _encodedSource;

    internal RasterImage(int width, int height, RasterImageFormat format, byte[] ownedPixels)
    {
        PixelWidth = width;
        PixelHeight = height;
        Stride = checked(width * 4);
        Format = format;
        _pixels = ownedPixels;
        Span<byte> dimensions = stackalloc byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(dimensions, width);
        BinaryPrimitives.WriteInt32LittleEndian(dimensions[4..], height);
        using var identity = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        identity.AppendData(dimensions);
        identity.AppendData(ownedPixels);
        Sha256 = Convert.ToHexString(identity.GetHashAndReset());
    }

    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public int Stride { get; }
    public RasterImageFormat Format { get; }
    public string Sha256 { get; }
    public ReadOnlySpan<byte> EncodedSource => _encodedSource;

    internal RasterImage(RasterImage decoded, byte[] encodedSource)
    {
        PixelWidth = decoded.PixelWidth;
        PixelHeight = decoded.PixelHeight;
        Stride = decoded.Stride;
        Format = decoded.Format;
        Sha256 = decoded.Sha256;
        _pixels = decoded._pixels;
        _encodedSource = encodedSource;
    }

    public Rect2D FitWithin(Rect2D bounds) => AssetPlacement.Contain(PixelWidth, PixelHeight, bounds);

    public void CopyPixelsTo(Span<byte> destination) => _pixels.AsSpan().CopyTo(destination);

    internal ReadOnlySpan<byte> Pixels => _pixels;
}

public sealed class RasterImageDecoder
{
    internal const int EncodedLimit = 64 * 1024 * 1024;
    internal const int DecodedLimit = 64 * 1024 * 1024;
    internal const int AxisLimit = 8192;
    private readonly IImageCodec _codec;

    internal RasterImageDecoder(IImageCodec codec) => _codec = codec;

    public RasterImage LoadFile(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return Decode(stream);
    }

    public RasterImage Decode(Stream source) => Decode(AssetInput.Read(source, EncodedLimit));

    public RasterImage DecodeForAuthoring(ReadOnlySpan<byte> source)
    {
        AssetInput.CheckLength(source.Length, EncodedLimit);
        byte[] owned = source.ToArray();
        return new(Decode(owned), owned);
    }

    public RasterImage Decode(ReadOnlySpan<byte> source)
    {
        AssetInput.CheckLength(source.Length, EncodedLimit);
        ImageHeader header = ImageHeader.Read(source);
        return _codec.Decode(source, header);
    }

    internal static int PixelBytes(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new AssetException(AssetFailure.InvalidData, "Image dimensions must be positive.");
        }
        if (width > AxisLimit || height > AxisLimit || (long)width * height * 4 > DecodedLimit)
        {
            throw new AssetException(AssetFailure.ResourceLimit, "Image dimensions exceed the decoded resource limit.");
        }
        return checked(width * height * 4);
    }
}

internal interface IImageCodec
{
    RasterImage Decode(ReadOnlySpan<byte> source, ImageHeader header);
}

internal static class AssetPlacement
{
    internal static Rect2D Contain(double width, double height, Rect2D bounds)
    {
        double ratio = Math.Min(bounds.Width / width, bounds.Height / height);
        double fittedWidth = Math.Min(bounds.Width, width * ratio);
        double fittedHeight = Math.Min(bounds.Height, height * ratio);
        return new(bounds.X + (bounds.Width - fittedWidth) / 2, bounds.Y + (bounds.Height - fittedHeight) / 2,
            fittedWidth, fittedHeight);
    }
}
