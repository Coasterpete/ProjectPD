using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PD.Geometry;

namespace PD.Rendering.Text;

public enum FontSlant { Normal, Italic, Oblique }
public enum FontStretch
{
    UltraCondensed = 1, ExtraCondensed, Condensed, SemiCondensed, Normal,
    SemiExpanded, Expanded, ExtraExpanded, UltraExpanded
}

public sealed record FontStyle
{
    public FontStyle(int weight = 400, FontSlant slant = FontSlant.Normal, FontStretch stretch = FontStretch.Normal)
    {
        if (weight is < 1 or > 1000) { throw new ArgumentOutOfRangeException(nameof(weight)); }
        if (!Enum.IsDefined(slant)) { throw new ArgumentOutOfRangeException(nameof(slant)); }
        if (!Enum.IsDefined(stretch)) { throw new ArgumentOutOfRangeException(nameof(stretch)); }
        Weight = weight;
        Slant = slant;
        Stretch = stretch;
    }

    public int Weight { get; }
    public FontSlant Slant { get; }
    public FontStretch Stretch { get; }
}

public sealed class FontDescription
{
    public FontDescription(string family, double size, FontStyle? style = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        if (!double.IsFinite(size) || size <= 0) { throw new ArgumentOutOfRangeException(nameof(size)); }

        Family = family;
        Size = size;
        Style = style ?? new();
    }

    public FontDescription(FontFace face, double size)
        : this((face ?? throw new ArgumentNullException(nameof(face))).Family, size, face.Style) => Face = face;

    public FontDescription(FontFace face, double size, ImmutableArray<FontVariation> variations) : this(face, size)
    {
        if (variations.IsDefault || variations.Length > face.VariationAxes.Length)
        {
            throw new ArgumentException("Supply coordinates for supported font axes.", nameof(variations));
        }
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var coordinate in variations)
        {
            var axis = face.VariationAxes.FirstOrDefault(item => item.Tag == coordinate.Tag);
            if (axis.Tag is null || !tags.Add(coordinate.Tag) || !double.IsFinite(coordinate.Value) ||
                coordinate.Value < axis.Minimum || coordinate.Value > axis.Maximum)
            {
                throw new ArgumentException($"The coordinate for '{coordinate.Tag}' is repeated, unsupported, or outside its axis range.", nameof(variations));
            }
        }
        Variations = [.. variations.OrderBy(item => item.Tag, StringComparer.Ordinal)];
        _variationFace = Variations.IsEmpty ? null : face.WithVariations(Variations);
    }

    public string Family { get; }
    public double Size { get; }
    public FontStyle Style { get; }
    public FontFace? Face { get; }
    public ImmutableArray<FontVariation> Variations { get; } = [];
    private readonly FontFace? _variationFace;
    internal FontFace? ShapingFace => _variationFace ?? Face;
}

public readonly record struct FontVariationAxis(string Tag, double Minimum, double Default, double Maximum);
public readonly record struct FontVariation(string Tag, double Value);
public readonly record struct FontFaceId(string Sha256, int FaceIndex);

public sealed class FontFace
{
    private readonly byte[] _data;

    internal FontFace(byte[] ownedData, int faceIndex, string family, FontStyle style,
        ImmutableArray<FontVariationAxis> axes = default)
    {
        _data = ownedData;
        Id = new(Convert.ToHexString(SHA256.HashData(ownedData)), faceIndex);
        Family = family;
        Style = style;
        VariationAxes = axes.IsDefault ? [] : axes;
    }

    private FontFace(FontFace source, ImmutableArray<FontVariation> variations)
    {
        _data = source._data;
        Id = source.Id;
        Family = source.Family;
        Style = source.Style;
        VariationAxes = source.VariationAxes;
        Coordinates = variations;
        VariationKey = string.Concat(variations.Select(item => item.Tag + "=" +
            ((float)item.Value).ToString("R", CultureInfo.InvariantCulture) + ";"));
    }

    public FontFaceId Id { get; }
    public string Family { get; }
    public FontStyle Style { get; }
    public ImmutableArray<FontVariationAxis> VariationAxes { get; }
    /// <summary>The original OpenType OS/2 embedding flag bits, when the face provides them.</summary>
    public ushort? EmbeddingFlags { get { FontLoader.ValidateDirectory(_data, Id.FaceIndex, out var flags); return flags; } }
    public ReadOnlySpan<byte> SourceData => _data;
    internal ReadOnlySpan<byte> Data => SourceData;
    internal ImmutableArray<FontVariation> Coordinates { get; } = [];
    private string VariationKey { get; } = "";
    internal (FontFaceId, string) InstanceKey => (Id, VariationKey);
    internal FontFace WithVariations(ImmutableArray<FontVariation> variations) => new(this, variations);
}

public sealed class FontLoader
{
    internal const int FontLimit = 32 * 1024 * 1024;
    private readonly IFontProvider _provider;

    internal FontLoader(IFontProvider provider) => _provider = provider;

    public FontFace LoadFile(string path, int faceIndex = 0)
    {
        using FileStream stream = File.OpenRead(path);
        return Load(stream, faceIndex);
    }

    public FontFace Load(Stream source, int faceIndex = 0) =>
        LoadOwned(AssetInput.Read(source, FontLimit), faceIndex);

    public FontFace Load(ReadOnlySpan<byte> source, int faceIndex = 0)
    {
        AssetInput.CheckLength(source.Length, FontLimit);
        return LoadOwned(source.ToArray(), faceIndex);
    }

    private FontFace LoadOwned(byte[] data, int faceIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(faceIndex);
        FontStyle? style = ValidateDirectory(data, faceIndex);
        return _provider.Load(data, faceIndex, style);
    }

    internal static FontStyle? ValidateDirectory(ReadOnlySpan<byte> data, int faceIndex) => ValidateDirectory(data, faceIndex, out _);

    internal static FontStyle? ValidateDirectory(ReadOnlySpan<byte> data, int faceIndex, out ushort? embeddingFlags)
    {
        embeddingFlags = null;
        if (data.Length < 12) { throw Invalid(); }
        int offset = 0;
        if (data.StartsWith("ttcf"u8))
        {
            uint count = BinaryPrimitives.ReadUInt32BigEndian(data[8..]);
            if (count == 0 || count > (data.Length - 12) / 4) { throw Invalid(); }
            if (faceIndex >= count) { throw Invalid(); }
            uint face = BinaryPrimitives.ReadUInt32BigEndian(data[(12 + faceIndex * 4)..]);
            if (face > data.Length - 12) { throw Invalid(); }
            offset = (int)face;
        }
        else if (faceIndex != 0) { throw Invalid(); }

        ReadOnlySpan<byte> entry = data[offset..];
        uint signature = BinaryPrimitives.ReadUInt32BigEndian(entry);
        if (signature is not (0x00010000 or 0x4F54544F or 0x74727565))
        {
            throw new AssetException(AssetFailure.UnsupportedFormat, "Expected a TrueType or OpenType SFNT face.");
        }

        int tables = BinaryPrimitives.ReadUInt16BigEndian(entry[4..]);
        if (tables == 0 || tables > (entry.Length - 12) / 16) { throw Invalid(); }
        bool hasOutline = false, hasCmap = false, hasHead = false, hasMaxp = false;
        FontStyle? style = null;
        var tags = new HashSet<uint>();
        for (int i = 0; i < tables; i++)
        {
            ReadOnlySpan<byte> table = entry[(12 + 16 * i)..];
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(table);
            uint position = BinaryPrimitives.ReadUInt32BigEndian(table[8..]);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(table[12..]);
            if (!tags.Add(tag) || position > data.Length || size > data.Length - position) { throw Invalid(); }
            if (tag is 0x676C7966 or 0x43464620 or 0x43464632) { hasOutline |= size > 0; }
            if (tag == 0x636D6170) { hasCmap = size >= 4; }
            if (tag == 0x68656164) { hasHead = size >= 54; }
            if (tag == 0x6D617870) { hasMaxp = size >= 6; }
            if (tag is 0x434F4C52 or 0x53564720 or 0x43424454 or 0x73626978)
            {
                throw new AssetException(AssetFailure.UnsupportedFeature, "Color font tables are outside the outline font subset.");
            }
            if (tag == 0x4F532F32 && size >= 64)
            {
                ReadOnlySpan<byte> os2 = data[(int)position..];
                int weight = BinaryPrimitives.ReadUInt16BigEndian(os2[4..]);
                int width = BinaryPrimitives.ReadUInt16BigEndian(os2[6..]);
                int selection = BinaryPrimitives.ReadUInt16BigEndian(os2[62..]);
                FontSlant slant = (selection & 512) != 0 ? FontSlant.Oblique :
                    (selection & 1) != 0 ? FontSlant.Italic : FontSlant.Normal;
                style = new(Math.Clamp(weight, 1, 1000), slant, (FontStretch)Math.Clamp(width, 1, 9));
            }
            if (tag == 0x4F532F32 && size >= 10)
            {
                embeddingFlags = BinaryPrimitives.ReadUInt16BigEndian(data[((int)position + 8)..]);
            }
        }
        if (!hasCmap || !hasHead || !hasMaxp) { throw Invalid(); }
        if (!hasOutline)
        {
            throw new AssetException(AssetFailure.UnsupportedFeature, "The face has no supported scalable outlines.");
        }
        return style;
    }

    private static AssetException Invalid() => new(AssetFailure.InvalidData, "Invalid font directory or face index.");
}

public sealed class FontCollection
{
    private readonly FontFace[] _applicationFaces;
    private readonly IFontProvider _provider;
    private readonly HashSet<string> _systemFamilies;

    internal FontCollection(IFontProvider provider, ReadOnlySpan<FontFace> applicationFaces, bool includeSystemFonts,
        bool? automaticSystemFallback = null)
    {
        _applicationFaces = applicationFaces.ToArray();
        foreach (FontFace face in _applicationFaces) { ArgumentNullException.ThrowIfNull(face); }

        _provider = provider;
        AutomaticSystemFallback = includeSystemFonts && automaticSystemFallback != false;
        _systemFamilies = includeSystemFonts
            ? new(provider.GetFamilies(), StringComparer.OrdinalIgnoreCase)
            : new(StringComparer.OrdinalIgnoreCase);
        Families = Array.AsReadOnly(_applicationFaces.Select(face => face.Family).Concat(_systemFamilies)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public IReadOnlyList<string> Families { get; }

    public IReadOnlyList<FontStyle> GetStyles(string family)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        IEnumerable<FontStyle> styles = Application(family).Select(face => face.Style);
        if (_systemFamilies.Contains(family)) { styles = styles.Concat(_provider.GetStyles(family)); }
        return Array.AsReadOnly(styles.Distinct().ToArray());
    }

    public FontFace? MatchFace(string family, FontStyle style)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        ArgumentNullException.ThrowIfNull(style);
        FontFace? app = Application(family)
            .OrderBy(face => Math.Abs((int)face.Style.Stretch - (int)style.Stretch))
            .ThenBy(face => face.Style.Slant == style.Slant ? 0 : face.Style.Slant == FontSlant.Normal ||
                style.Slant == FontSlant.Normal ? 2 : 1)
            .ThenBy(face => Math.Abs(face.Style.Weight - style.Weight))
            .FirstOrDefault();
        return app ?? (_systemFamilies.Contains(family) ? _provider.Match(family, style) : null);
    }

    internal bool AutomaticSystemFallback { get; }

    private IEnumerable<FontFace> Application(string family) =>
        _applicationFaces.Where(face => string.Equals(face.Family, family, StringComparison.OrdinalIgnoreCase));
}

internal interface IFontProvider
{
    FontFace Load(byte[] ownedData, int index, FontStyle? authoredStyle);
    IEnumerable<string> GetFamilies();
    IEnumerable<FontStyle> GetStyles(string family);
    FontFace? Match(string family, FontStyle style);
    FontFace? MatchCharacter(FontStyle style, string language, Rune scalar);
    IFontSession OpenSession();
}

internal interface IFontSession : IDisposable
{
    FontMetrics Metrics(FontFace face, double size);
    RawGlyph[] Shape(FontFace face, double size, ReadOnlySpan<char> context, int start, int length,
        string script, byte level, string language, bool kerning, bool standardLigatures, int glyphLimit);
}

internal readonly record struct FontMetrics(double Ascent, double Descent, double Gap);
internal readonly record struct RawGlyph(ushort Id, int Cluster, Vector2D Advance, Vector2D Offset, Rect2D Ink);
