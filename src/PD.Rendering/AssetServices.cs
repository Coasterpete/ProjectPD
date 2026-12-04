using PD.Rendering.Images;
using PD.Rendering.Text;

namespace PD.Rendering;

public enum AssetFailure
{
    InvalidData, UnsupportedFormat, UnsupportedFeature, ResourceLimit, UnavailableFont, ConversionOutOfBudget
}

public sealed class AssetException : IOException
{
    internal AssetException(AssetFailure failure, string message, int lineNumber = 0, int linePosition = 0,
        Exception? innerException = null) : base(message, innerException)
    {
        Failure = failure;
        LineNumber = lineNumber;
        LinePosition = linePosition;
    }

    public AssetFailure Failure { get; }
    public int LineNumber { get; }
    public int LinePosition { get; }
}

public sealed class AssetServices
{
    private readonly IFontProvider _fontProvider;

    internal AssetServices(IFontProvider fontProvider, IImageCodec imageCodec)
    {
        _fontProvider = fontProvider;
        Fonts = new(fontProvider);
        Text = new(fontProvider);
        Images = new(imageCodec);
    }

    public FontLoader Fonts { get; }
    public TextLayoutEngine Text { get; }
    public RasterImageDecoder Images { get; }

    public FontCollection CreateFontCollection(ReadOnlySpan<FontFace> applicationFaces = default,
        bool includeSystemFonts = false) => new(_fontProvider, applicationFaces, includeSystemFonts);

    /// <summary>Can expose installed families for explicit selection while leaving per-character system fallback disabled.</summary>
    public FontCollection CreateFontCollection(ReadOnlySpan<FontFace> applicationFaces,
        bool includeSystemFonts, bool automaticSystemFallback) =>
        new(_fontProvider, applicationFaces, includeSystemFonts, automaticSystemFallback);
}

internal static class AssetInput
{
    internal static byte[] Read(Stream source, int limit)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.CanSeek && source.Length - source.Position > limit)
        {
            throw Limit(limit);
        }

        using var result = new MemoryStream();
        Span<byte> chunk = stackalloc byte[8192];
        while (true)
        {
            int count = source.Read(chunk[..Math.Min(chunk.Length, limit - (int)result.Length + 1)]);
            if (count == 0) { return result.ToArray(); }
            if (count > limit - result.Length) { throw Limit(limit); }
            result.Write(chunk[..count]);
        }
    }

    internal static void CheckLength(int length, int limit)
    {
        if (length > limit) { throw Limit(limit); }
    }

    private static AssetException Limit(int limit) =>
        new(AssetFailure.ResourceLimit, $"Asset input exceeds {limit} bytes.");

    internal static double Opacity(double value, string name)
    {
        if (!double.IsFinite(value) || value < 0 || value > 1)
        {
            throw new ArgumentOutOfRangeException(name, "Opacity must be in [0, 1].");
        }
        return value;
    }
}
