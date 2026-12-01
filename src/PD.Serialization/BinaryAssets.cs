using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using PD.Designer;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Serialization;

internal sealed record BinaryAsset(string Kind, byte[] Bytes);

internal sealed class BinaryAssets(AssetServices? services = null)
{
    private const int MaximumEncodedBytes = 16 * 1024 * 1024;
    private const int MaximumDecodedBytes = 64 * 1024 * 1024;
    private readonly SortedDictionary<string, BinaryAsset> _assets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DesignAssetLicense> _licenses = new(StringComparer.Ordinal);
    private readonly Dictionary<object, string> _identities = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, RasterImage> _rasters = new(StringComparer.Ordinal);
    private readonly Dictionary<(string, int), FontFace> _fonts = [];
    private readonly HashSet<(string, int)> _retainedFaces = [];
    private readonly HashSet<string> _references = new(StringComparer.Ordinal);
    private int _encodedBytes, _decodedBytes;

    internal IEnumerable<KeyValuePair<string, BinaryAsset>> Entries => _assets;

    internal string Register(RasterImage raster, string path) =>
        Register(raster, raster.EncodedSource, raster.Format == RasterImageFormat.Png ? "png" : "jpeg", path);

    internal string Register(FontFace font, string path)
    {
        string hash = Register(font, font.SourceData, "font", path);
        ChargeFace(hash, font.Id.FaceIndex, font.SourceData.Length, path);
        return hash;
    }

    private string Register(object identity, ReadOnlySpan<byte> bytes, string kind, string path)
    {
        if (_identities.TryGetValue(identity, out string? previous)) { return previous; }
        if (bytes.IsEmpty)
        {
            throw FormatRules.Fail("PD1101", path, "Original encoded bytes are unavailable. Import the original asset again.");
        }
        if (bytes.Length > MaximumEncodedBytes) { throw FormatRules.Limit(path, "encoded asset bytes"); }
        string hash = Hash(bytes);
        if (!_assets.TryGetValue(hash, out var asset))
        {
            Reserve(bytes.Length, path);
            CheckHeader(kind, bytes, path);
            _assets.Add(hash, new(kind, bytes.ToArray()));
        }
        else if (asset.Kind != kind) { throw FormatRules.Fail("PD1101", path, "One binary asset has incompatible kinds."); }
        _identities.Add(identity, hash);
        return hash;
    }

    internal string RegisterSvg(ImmutableArray<byte> bytes, string path) =>
        Register(bytes, bytes.AsSpan(), "svg", path);

    internal ImmutableArray<byte> Svg(string hash, string path)
    {
        var asset = Find(hash, path);
        if (asset.Kind != "svg") { throw FormatRules.Fail("PD1101", path, "Expected original SVG bytes."); }
        return System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(asset.Bytes);
    }

    internal static BinaryAssets Read(JsonElement json, AssetServices? services, bool advanced = false)
    {
        var table = new BinaryAssets(services);
        foreach (var entry in FormatRules.Map(json, "$.assets"))
        {
            string path = "$.assets." + entry.Name;
            RequireHash(entry.Name, path);
            var fields = new ObjectFields(entry.Value, path, "kind data license");
            string kind = fields.Text("kind");
            if (!advanced && kind == "svg") { throw FormatRules.Fail("PD1101", path, "SVG provenance requires version 2."); }
            string? encoded = fields["data"].GetString();
            if (encoded is null || (encoded.Length & 3) != 0)
            {
                throw FormatRules.Fail("PD1101", path, "Invalid base64 asset data.");
            }
            int length = encoded.Length / 4 * 3 - (encoded.EndsWith("==") ? 2 : encoded.EndsWith('=') ? 1 : 0);
            table.Reserve(length, path);
            byte[] bytes = new byte[length];
            if (!Convert.TryFromBase64String(encoded, bytes, out int written) || written != length ||
                Convert.ToBase64String(bytes) != encoded || Hash(bytes) != entry.Name)
            {
                throw FormatRules.Fail("PD1101", path, "The encoded bytes do not match their SHA-256 identifier or canonical base64 encoding.");
            }
            table.CheckHeader(kind, bytes, path);
            table._assets.Add(entry.Name, new(kind, bytes));
            if (fields["license"].ValueKind != JsonValueKind.Null)
            {
                var license = new ObjectFields(fields["license"], path + ".license", "notice redistribute");
                table._licenses.Add(entry.Name, new(license.Text("notice"), license["redistribute"].GetBoolean()));
            }
        }
        return table;
    }

    internal void Write(Utf8JsonWriter json, ImmutableDictionary<string, DesignAssetLicense> licenses)
    {
        foreach (var entry in licenses)
        {
            if (!_assets.ContainsKey(entry.Key))
            {
                throw FormatRules.Fail("PD1102", "$.assets", $"License '{entry.Key}' has no authored binary asset.");
            }
        }
        json.WriteStartObject();
        foreach (var entry in _assets)
        {
            json.WriteStartObject(entry.Key);
            json.WriteString("kind", entry.Value.Kind);
            json.WriteBase64String("data", entry.Value.Bytes);
            json.WritePropertyName("license");
            if (licenses.TryGetValue(entry.Key, out var license))
            {
                json.WriteStartObject();
                json.WriteString("notice", FormatRules.CheckText(license.Notice, "$.assets." + entry.Key));
                json.WriteBoolean("redistribute", license.AllowRedistribution);
                json.WriteEndObject();
            }
            else { json.WriteNullValue(); }
            json.WriteEndObject();
            json.Flush();
        }
        json.WriteEndObject();
    }

    internal RasterImage Raster(string hash, string path)
    {
        var asset = Find(hash, path);
        if (asset.Kind is not ("png" or "jpeg")) { throw FormatRules.Fail("PD1101", path, "Expected a raster asset."); }
        if (!_rasters.TryGetValue(hash, out var raster))
        {
            raster = Decode(path, () => RequireServices(path).Images.DecodeForAuthoring(asset.Bytes));
            _rasters.Add(hash, raster);
        }
        return raster;
    }

    internal FontFace Font(string hash, int faceIndex, string path)
    {
        var asset = Find(hash, path);
        if (asset.Kind != "font") { throw FormatRules.Fail("PD1101", path, "Expected a font asset."); }
        if (!_fonts.TryGetValue((hash, faceIndex), out var font))
        {
            // Different faces may each retain a copy of the same font file in the runtime loader.
            ChargeFace(hash, faceIndex, asset.Bytes.Length, path);
            font = Decode(path, () => RequireServices(path).Fonts.Load(asset.Bytes, faceIndex));
            _fonts.Add((hash, faceIndex), font);
        }
        return font;
    }

    private void ChargeFace(string hash, int index, int length, string path)
    {
        if (!_retainedFaces.Add((hash, index))) { return; }
        if (_decodedBytes > MaximumDecodedBytes - length) { throw FormatRules.Limit(path, "decoded asset bytes"); }
        _decodedBytes += length;
    }

    internal ImmutableDictionary<string, DesignAssetLicense> Licenses() =>
        _licenses.ToImmutableDictionary(StringComparer.Ordinal);

    internal void CheckReferences()
    {
        foreach (var hash in _assets.Keys)
        {
            if (!_references.Contains(hash))
            {
                throw FormatRules.Fail("PD1101", "$.assets." + hash, "The asset has no authored reference.");
            }
        }
    }

    private BinaryAsset Find(string hash, string path)
    {
        RequireHash(hash, path);
        if (!_assets.TryGetValue(hash, out var asset))
        {
            throw FormatRules.Fail("PD1101", path, $"Embedded asset '{hash}' is missing.");
        }
        _references.Add(hash);
        return asset;
    }

    private AssetServices RequireServices(string path) => services ??
        throw FormatRules.Fail("PD1101", path, "AssetServices are required to load encoded raster or font assets.");

    private static T Decode<T>(string path, Func<T> decode)
    {
        try { return decode(); }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1101", path, error.Message, error);
        }
    }

    private void Reserve(int length, string path)
    {
        if (length <= 0) { throw FormatRules.Fail("PD1101", path, "An encoded asset must contain data."); }
        if (_assets.Count >= FormatRules.MaximumResources || length > MaximumEncodedBytes - _encodedBytes)
        {
            throw FormatRules.Limit(path, "encoded asset count or bytes");
        }
        _encodedBytes += length;
    }

    private void CheckHeader(string kind, ReadOnlySpan<byte> bytes, string path)
    {
        if (kind == "font") { return; }
        if (kind == "svg")
        {
            try { _ = SvgAssetCodec.Import(bytes); }
            catch (AssetException error) { throw FormatRules.Fail("PD1101", path, error.Message, error); }
            return;
        }
        if (kind is not ("png" or "jpeg")) { throw FormatRules.Fail("PD1101", path, $"Unsupported asset kind '{kind}'."); }
        try
        {
            var header = ImageHeader.Read(bytes);
            if (header.Format != (kind == "png" ? RasterImageFormat.Png : RasterImageFormat.Jpeg))
            {
                throw FormatRules.Fail("PD1101", path, "Raster format does not match the asset kind.");
            }
            int length = RasterImageDecoder.PixelBytes(header.Width, header.Height);
            if (length > MaximumDecodedBytes - _decodedBytes) { throw FormatRules.Limit(path, "decoded asset bytes"); }
            _decodedBytes += length;
        }
        catch (AssetException error) { throw FormatRules.Fail("PD1101", path, error.Message, error); }
    }

    internal static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static void RequireHash(string value, string path)
    {
        if (value.Length != 64 || value.Any(c => c is not (>= 'a' and <= 'f') and not (>= '0' and <= '9')))
        {
            throw FormatRules.Fail("PD1101", path, "Expected a lowercase SHA-256 identifier.");
        }
    }
}
