using System.Text;
using PD.Geometry;
using PD.Rendering.Images;
using PD.Rendering.Text;
using SkiaSharp;
using HB = HarfBuzzSharp;

namespace PD.Rendering.Skia;

public static partial class SkiaAssetServices
{
    public static AssetServices Create() => new(new SkiaFontProvider(), new SkiaImageCodec());
}

internal sealed class SkiaFontProvider : IFontProvider
{
    public FontFace Load(byte[] ownedData, int index, FontStyle? authoredStyle)
    {
        using SKData data = SKData.CreateCopy(ownedData);
        using SKTypeface? typeface = SKTypeface.FromData(data, index);
        if (typeface is null || typeface.GlyphCount is < 1 or > ushort.MaxValue)
        {
            throw new AssetException(AssetFailure.InvalidData, "The native font loader rejected the face.");
        }

        using HB.Face shaping = MakeFace(ownedData, index);
        if (shaping.UnitsPerEm is < 16 or > 16_384 || shaping.GlyphCount != typeface.GlyphCount)
        {
            throw new AssetException(AssetFailure.InvalidData, "The shaping face and drawing face disagree.");
        }

        using SKFontStyle style = typeface.FontStyle;
        var axes = typeface.VariationDesignParameters.ToDictionary(axis => axis.Tag);
        return new(ownedData, index, typeface.FamilyName, authoredStyle ?? PortableStyle(style),
            [.. shaping.VariationAxisInfos.Where(axis => axes.TryGetValue(axis.Tag, out var native) &&
                axis.MinValue == native.Min && axis.DefaultValue == native.Default && axis.MaxValue == native.Max)
                .Select(axis => new FontVariationAxis(new SKFourByteTag((uint)axis.Tag).ToString(),
                    axis.MinValue, axis.DefaultValue, axis.MaxValue))]);
    }

    public IEnumerable<string> GetFamilies() => SKFontManager.Default.FontFamilies;

    public IEnumerable<FontStyle> GetStyles(string family)
    {
        using SKFontStyleSet styles = SKFontManager.Default.GetFontStyles(family);
        for (int i = 0; i < styles.Count; i++)
        {
            using SKFontStyle style = styles[i];
            yield return PortableStyle(style);
        }
    }

    public FontFace? Match(string family, FontStyle style)
    {
        using SKFontStyle nativeStyle = NativeStyle(style);
        using SKTypeface? source = SKFontManager.Default.MatchFamily(family, nativeStyle);
        return Snapshot(source);
    }

    public FontFace? MatchCharacter(FontStyle style, string language, Rune scalar)
    {
        using SKFontStyle nativeStyle = NativeStyle(style);
        using SKTypeface? source = SKFontManager.Default.MatchCharacter(null, nativeStyle, [language], scalar.Value);
        return Snapshot(source);
    }

    public IFontSession OpenSession() => new Session();

    internal static SKTypeface Realize(FontFace face)
    {
        using SKData data = SKData.CreateCopy(face.Data);
        SKTypeface original = SKTypeface.FromData(data, face.Id.FaceIndex)
            ?? throw new InvalidOperationException("Skia could not realize the captured font.");
        if (face.Coordinates.IsEmpty) { return original; }
        using (original)
        {
            return original.Clone(face.Coordinates.Select(item => new SKFontVariationPositionCoordinate
                { Axis = SKFourByteTag.Parse(item.Tag), Value = (float)item.Value }).ToArray())
                ?? throw new AssetException(AssetFailure.UnsupportedFeature, "Skia could not realize the selected variation instance.");
        }
    }

    private FontFace? Snapshot(SKTypeface? source)
    {
        if (source is null) { return null; }
        using SKStreamAsset? stream = source.OpenStream(out int index);
        if (stream is null || stream.Length <= 0 || stream.Length > FontLoader.FontLimit) { return null; }

        byte[] data = new byte[stream.Length];
        int read = stream.Read(data, data.Length);
        if (read != data.Length) { return null; }

        try
        {
            FontStyle? style = FontLoader.ValidateDirectory(data, index);
            return Load(data, index, style);
        }
        catch (AssetException)
        {
            // The system can report faces that this outline provider cannot capture.
            return null;
        }
    }

    private static FontStyle PortableStyle(SKFontStyle style) =>
        new(Math.Clamp(style.Weight, 1, 1000), (FontSlant)style.Slant, (FontStretch)Math.Clamp(style.Width, 1, 9));

    private static SKFontStyle NativeStyle(FontStyle style) =>
        new(style.Weight, (int)style.Stretch, (SKFontStyleSlant)style.Slant);

    private static unsafe HB.Face MakeFace(ReadOnlySpan<byte> data, int index)
    {
        fixed (byte* start = data)
        {
            using var blob = new HB.Blob((IntPtr)start, data.Length, HB.MemoryMode.Duplicate);
            return new HB.Face(blob, index);
        }
    }

    private sealed class Session : IFontSession
    {
        private readonly Dictionary<(FontFaceId, string), (HB.Font Font, uint Units)> _faces = [];

        public FontMetrics Metrics(FontFace face, double size)
        {
            (HB.Font font, uint units) = GetFont(face);
            if (!font.TryGetHorizontalFontExtents(out HB.FontExtents extents))
            {
                throw new AssetException(AssetFailure.InvalidData, "The face has no horizontal metrics.");
            }
            double scale = size / units;
            return new(Math.Max(0, extents.Ascender * scale), Math.Max(0, -extents.Descender * scale),
                Math.Max(0, extents.LineGap * scale));
        }

        public RawGlyph[] Shape(FontFace face, double size, ReadOnlySpan<char> context, int start, int length,
            string script, byte level, string language, bool kerning, bool standardLigatures, int glyphLimit)
        {
            (HB.Font font, uint units) = GetFont(face);
            using var buffer = new HB.Buffer
            {
                Direction = (level & 1) == 0 ? HB.Direction.LeftToRight : HB.Direction.RightToLeft,
                Script = HB.Script.Parse(script),
                Language = new HB.Language(language),
                ClusterLevel = HB.ClusterLevel.MonotoneGraphemes,
                Flags = HB.BufferFlags.RemoveDefaultIgnorables |
                        (start == 0 ? HB.BufferFlags.BeginningOfText : 0) |
                        (start + length == context.Length ? HB.BufferFlags.EndOfText : 0)
            };
            buffer.AddUtf16(context, start, length);
            var features = new List<HB.Feature>(3);
            if (!kerning) { features.Add(new(HB.Tag.Parse("kern"), 0)); }
            if (!standardLigatures)
            {
                features.Add(new(HB.Tag.Parse("liga"), 0));
                features.Add(new(HB.Tag.Parse("clig"), 0));
            }
            font.Shape(buffer, features.ToArray());
            ReadOnlySpan<HB.GlyphInfo> glyphs = buffer.GetGlyphInfoSpan();
            ReadOnlySpan<HB.GlyphPosition> positions = buffer.GetGlyphPositionSpan();
            if (glyphs.Length > glyphLimit)
            {
                throw new AssetException(AssetFailure.ResourceLimit, "Shaping exceeded the glyph output limit.");
            }

            double scale = size / units;
            var result = new RawGlyph[glyphs.Length];
            for (int i = 0; i < result.Length; i++)
            {
                HB.GlyphInfo glyph = glyphs[i];
                HB.GlyphPosition position = positions[i];
                Rect2D ink = default;
                if (font.TryGetGlyphExtents(glyph.Codepoint, out HB.GlyphExtents extents))
                {
                    double left = extents.XBearing * scale;
                    double top = -extents.YBearing * scale;
                    double right = left + extents.Width * scale;
                    double bottom = top - extents.Height * scale;
                    ink = new(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top));
                }
                result[i] = new(checked((ushort)glyph.Codepoint), checked((int)glyph.Cluster),
                    new(position.XAdvance * scale, -position.YAdvance * scale),
                    new(position.XOffset * scale, -position.YOffset * scale), ink);
            }
            return result;
        }

        public void Dispose()
        {
            foreach (var entry in _faces.Values) { entry.Font.Dispose(); }
            _faces.Clear();
        }

        private (HB.Font Font, uint Units) GetFont(FontFace face)
        {
            if (_faces.TryGetValue(face.InstanceKey, out var cached)) { return cached; }

            using HB.Face source = MakeFace(face.Data, face.Id.FaceIndex);
            var font = new HB.Font(source);
            try
            {
                font.SetFunctionsOpenType();
                uint units = checked((uint)source.UnitsPerEm);
                font.SetScale(checked((int)units), checked((int)units));
                if (!face.Coordinates.IsEmpty)
                {
                    font.SetVariations(face.Coordinates.Select(item => new HB.Variation
                        { Tag = HB.Tag.Parse(item.Tag), Value = (float)item.Value }).ToArray());
                }
                _faces.Add(face.InstanceKey, (font, units));
                return (font, units);
            }
            catch
            {
                font.Dispose();
                throw;
            }
        }
    }
}

internal sealed class SkiaImageCodec : IImageCodec
{
    public RasterImage Decode(ReadOnlySpan<byte> source, ImageHeader header)
    {
        using SKData data = SKData.CreateCopy(source);
        using SKCodec? codec = SKCodec.Create(data);
        SKEncodedImageFormat format = header.Format == RasterImageFormat.Png
            ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
        if (codec is null || codec.EncodedFormat != format ||
            codec.Info.Width != header.Width || codec.Info.Height != header.Height)
        {
            throw new AssetException(AssetFailure.InvalidData, "The codec rejected the preflight image header.");
        }
        int length = RasterImageDecoder.PixelBytes(header.Width, header.Height);
        using SKColorSpace color = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(header.Width, header.Height, SKColorType.Bgra8888, SKAlphaType.Premul, color);
        byte[] pixels = new byte[length];
        SKCodecResult result = codec.GetPixels(info, pixels);
        if (result != SKCodecResult.Success)
        {
            throw new AssetException(result == SKCodecResult.InvalidConversion ? AssetFailure.UnsupportedFeature :
                AssetFailure.InvalidData, $"Image decoding failed ({result}).");
        }

        SKEncodedOrigin origin = codec.EncodedOrigin;
        if (origin == SKEncodedOrigin.TopLeft) { return new(header.Width, header.Height, header.Format, pixels); }
        if (origin < SKEncodedOrigin.TopLeft || origin > SKEncodedOrigin.LeftBottom)
        {
            throw new AssetException(AssetFailure.InvalidData, "Unsupported image orientation.");
        }

        int width = origin >= SKEncodedOrigin.LeftTop ? header.Height : header.Width;
        int height = origin >= SKEncodedOrigin.LeftTop ? header.Width : header.Height;
        byte[] oriented = new byte[length];
        for (int y = 0; y < header.Height; y++)
        {
            for (int x = 0; x < header.Width; x++)
            {
                (int targetX, int targetY) = origin switch
                {
                    SKEncodedOrigin.TopRight => (width - 1 - x, y),
                    SKEncodedOrigin.BottomRight => (width - 1 - x, height - 1 - y),
                    SKEncodedOrigin.BottomLeft => (x, height - 1 - y),
                    SKEncodedOrigin.LeftTop => (y, x),
                    SKEncodedOrigin.RightTop => (width - 1 - y, x),
                    SKEncodedOrigin.RightBottom => (width - 1 - y, height - 1 - x),
                    _ => (y, height - 1 - x)
                };
                pixels.AsSpan((y * header.Width + x) * 4, 4).CopyTo(oriented.AsSpan((targetY * width + targetX) * 4, 4));
            }
        }

        return new(width, height, header.Format, oriented);
    }
}
