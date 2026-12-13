using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Serialization;

namespace PD.Designer.App;

internal sealed record ShellFont(string Family, double Size, int Weight = 400,
    FontSlant Slant = FontSlant.Normal, FontStretch Stretch = FontStretch.Normal)
{
    internal bool IsValid => !string.IsNullOrWhiteSpace(Family) && Family.Length <= 128 &&
        double.IsFinite(Size) && Size is >= 10 and <= 20 && Weight is >= 1 and <= 1000 &&
        Enum.IsDefined(Slant) && Enum.IsDefined(Stretch);

    internal FontStyle Style => new(Weight, Slant, Stretch);
}

internal sealed class ShellTheme
{
    internal const string Format = "ProjectPD.DesignerTheme";
    private const int Limit = 1024 * 1024;
    private static readonly JsonSerializerOptions Fonts = new()
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false) }
    };
    internal static readonly IReadOnlyDictionary<string, Type> ReferenceKeys =
        new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["Window"] = typeof(DrawingBrush), ["Panel"] = typeof(DrawingBrush), ["Field"] = typeof(DrawingBrush),
            ["Raised"] = typeof(DrawingBrush), ["Text"] = typeof(DrawingBrush), ["MutedText"] = typeof(DrawingBrush),
            ["DisabledText"] = typeof(DrawingBrush), ["Outline"] = typeof(DrawingBrush), ["Divider"] = typeof(DrawingBrush),
            ["Accent"] = typeof(DrawingBrush), ["Selection"] = typeof(DrawingBrush), ["Hover"] = typeof(DrawingBrush),
            ["Pressed"] = typeof(DrawingBrush), ["Danger"] = typeof(DrawingBrush), ["OnDanger"] = typeof(DrawingBrush),
            ["FieldPadding"] = typeof(Thickness), ["ButtonPadding"] = typeof(Thickness), ["PanelPadding"] = typeof(Thickness),
            ["Radius"] = typeof(double), ["RowHeight"] = typeof(double), ["ShadowDepth"] = typeof(double), ["Heading"] = typeof(ShellFont)
        };
    internal static readonly string[] DesignerKeys =
    [
        "GraphBackground", "TimelineBackground", "VectorBackground", "FunctionBackground", "AxisLabels", "TickMarks",
        "DialogBackground", "CodeBackground",
        "Workspace", "Artboard", "SelectionOutline", "HandleFill", "HandleOutline", "Marquee", "DropRegion",
        "InsertionPreview", "AlignmentGuide", "RulerBackground", "RulerTick", "RulerText", "HintBackground",
        "HintText", "LayoutOverlay", "IconLayout", "IconInput", "IconDisplay", "IconOther", "CodeKeyword",
        "CodeComment", "CodeString", "CodeNumber", "CodeHighlight",
        "Artwork.Icon.Layout", "Artwork.Icon.Input", "Artwork.Icon.Display", "Artwork.Icon.Other",
        "Artwork.Toolbar.New", "Artwork.Toolbar.Undo", "Artwork.Toolbar.Redo", "Artwork.Toolbar.Delete",
        "Artwork.Toolbar.Duplicate", "Artwork.Toolbar.ZoomIn", "Artwork.Toolbar.ZoomOut", "Artwork.Toolbar.Fit"
    ];
    private readonly JsonObject _document;

    internal ShellTheme(string name, string basis) : this(new JsonObject
    {
        ["format"] = Format, ["version"] = 1, ["name"] = name, ["base"] = basis, ["tokens"] = new JsonObject()
    }) { }

    private ShellTheme(JsonObject document) => _document = document;
    internal string Name => _document["name"]!.GetValue<string>();
    internal string Base => _document["base"]!.GetValue<string>();
    // Keep the v1 Dark base readable by earlier builds. The preset only supplies missing Studio paints.
    internal const string MutedDark = "Low Contrast Dark";
    internal string Preset => Base == "Dark" && Tokens["StudioPreset"] is JsonValue token &&
        token.TryGetValue<string>(out var preset) && preset == MutedDark ? MutedDark : Base;

    internal ShellTheme WithPreset(string preset)
    {
        if (Version > 1) { throw new IOException("This theme uses a newer format version."); }
        var copy = Duplicate(Name);
        copy._document["base"] = preset == MutedDark ? "Dark" : preset;
        if (preset == MutedDark) { copy.Tokens["StudioPreset"] = MutedDark; }
        else { copy.Tokens.Remove("StudioPreset"); }
        return copy;
    }

    internal int Version => _document["version"]!.GetValue<int>();
    private JsonObject Tokens => (JsonObject)_document["tokens"]!;
    internal IEnumerable<string> TokenNames => ReferenceKeys.Keys.Concat(DesignerKeys).Distinct();

    internal static ShellTheme Read(string path) => Parse(ReadBounded(path));

    internal static ShellTheme Parse(byte[] bytes)
    {
        if (bytes.Length > Limit || JsonNode.Parse(bytes, documentOptions: new() { MaxDepth = 32 }) is not JsonObject root ||
            root["format"] is not JsonValue format || !format.TryGetValue<string>(out var tag) || tag != Format ||
            root["version"] is not JsonValue rawVersion || !rawVersion.TryGetValue<int>(out int version) || version < 1 ||
            root["name"] is not JsonValue rawName || !rawName.TryGetValue<string>(out var name) ||
            string.IsNullOrWhiteSpace(name) || name.Length > 128 ||
            root["base"] is not JsonValue rawBase || !rawBase.TryGetValue<string>(out var basis) ||
            basis is not ("Light" or "Dark" or "High contrast") || root["tokens"] is not JsonObject)
        {
            throw new FormatException("Expected a PDV Studio theme with a name, reference base, and token object.");
        }
        return new(root);
    }

    internal ShellTheme Duplicate(string name)
    {
        var copy = (JsonObject)_document.DeepClone();
        copy["name"] = name;
        return new(copy);
    }

    internal byte[] Bytes() => JsonSerializer.SerializeToUtf8Bytes(_document, new JsonSerializerOptions { WriteIndented = true });

    internal object? Get(string key, List<string> notices)
    {
        if (!Tokens.TryGetPropertyValue(key, out var node)) { return null; }
        try
        {
            if (key == "Heading")
            {
                if (node.Deserialize<ShellFont>(Fonts) is { IsValid: true } font) { return font; }
            }
            else if (ReferenceKeys.TryGetValue(key, out var reference) && reference == typeof(double))
            {
                if (node is JsonValue scalar && scalar.TryGetValue<double>(out var number) &&
                    double.IsFinite(number) && number >= (key == "RowHeight" ? 12 : 0) && number <= 100) { return number; }
            }
            else if (ReferenceKeys.TryGetValue(key, out reference) && reference == typeof(Thickness))
            {
                return new ValueCodec(new(), advanced: true, phaseD: true).Read(typeof(Thickness),
                    JsonSerializer.SerializeToElement(node), key);
            }
            else if (key.StartsWith("Artwork.", StringComparison.Ordinal))
            {
                return new ValueCodec(new(), advanced: true, phaseD: true).Read(typeof(VectorAsset),
                    JsonSerializer.SerializeToElement(node), key) ?? throw new FormatException("Expected vector artwork.");
            }
            else if (DesignerKeys.Contains(key) || ReferenceKeys.ContainsKey(key))
            {
                if (node is JsonValue hex && hex.TryGetValue<string>(out var text) && TryColor(text, out var color))
                {
                    return new SolidBrush(color);
                }
                return new ValueCodec(new(), advanced: true, phaseD: true).Read(typeof(DrawingBrush),
                    JsonSerializer.SerializeToElement(node), key) ?? throw new FormatException("Expected a brush.");
            }
        }
        catch (Exception error) when (SettingsStore.IsReadFailure(error)) { }
        string message = $"Invalid token in {Name}: {key}.";
        if (!notices.Contains(message)) { notices.Add(message); }
        return null;
    }

    internal void Set(string key, object? value)
    {
        if (Version > 1) { throw new IOException("This theme uses a newer format version."); }
        if (value is null) { Tokens.Remove(key); return; }
        if (value is SolidBrush solid)
        {
            Tokens[key] = ColorText(solid.Color);
        }
        else if (value is DrawingBrush or Thickness or VectorAsset)
        {
            using var memory = new MemoryStream();
            using (var writer = new Utf8JsonWriter(memory))
            {
                new ValueCodec(new(), advanced: true, phaseD: true).Write(writer,
                    value is DrawingBrush ? typeof(DrawingBrush) : value.GetType(), value, key);
            }
            Tokens[key] = JsonNode.Parse(memory.ToArray());
        }
        else
        {
            Tokens[key] = JsonSerializer.SerializeToNode(value, Fonts);
        }
    }

    internal static bool TryColor(string value, out ColorRgba32 result)
    {
        result = default;
        if (value.Length != 9 || value[0] != '#' ||
            !uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint color)) { return false; }
        result = new((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color);
        return true;
    }

    internal static string ColorText(ColorRgba32 color) => $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}{color.Alpha:X2}";

    internal static byte[] ReadBounded(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > Limit) { throw new IOException("The Designer theme exceeds 1 MiB."); }
        var bytes = new byte[checked((int)file.Length)];
        file.ReadExactly(bytes);
        return bytes;
    }

    internal static string Install(string directory, string suffix, byte[] bytes)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() + suffix);
        if (File.Exists(path)) { return path; }
        string temp = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            try { File.Move(temp, path); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally { if (File.Exists(temp)) { File.Delete(temp); } }
        return path;
    }
}
