using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using PD.Designer;
using PD.Rendering;

namespace PD.Serialization;

public sealed record DesignDiagnostic(string Code, string Location, string Message, Guid? ElementId = null);

public sealed class DesignAuthoringException(DesignDiagnostic diagnostic, Exception? innerException = null)
    : IOException($"{diagnostic.Code} {diagnostic.Location}: {diagnostic.Message}", innerException)
{
    public DesignDiagnostic Diagnostic { get; } = diagnostic;
}

public enum DesignDocumentFormatVersion { Automatic = 0, Version1 = 1, Version2 = 2, Version3 = 3, Version4 = 4, Version5 = 5, Version6 = 6, Version7 = 7 }

public sealed class DesignDocumentCodec(DesignControlRegistry registry, AssetServices? assets = null)
{
    public const int CurrentVersion = 7;
    public const string FileExtension = ".pdform";
    private const string AvaloniaCatalog = "avalonia";

    private readonly DesignControlRegistry _registry = registry?.IsBuiltIn == true ? DesignControlRegistry.CreateApplicationCatalog() :
        registry ?? throw new ArgumentNullException(nameof(registry));

    public DesignDocument Read(Stream source) => ReadDocument(source, null);

    public DesignDocument Read(Stream source, DesignDocument sharedLibrary) =>
        ReadDocument(source, sharedLibrary ?? throw new ArgumentNullException(nameof(sharedLibrary)));

    private DesignDocument ReadDocument(Stream source, DesignDocument? sharedLibrary)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            using var buffer = new MemoryStream();
            Span<byte> chunk = stackalloc byte[8192];
            int count;
            while ((count = source.Read(chunk[..Math.Min(chunk.Length,
                FormatRules.MaximumBytes - (int)buffer.Length + 1)])) != 0)
            {
                if (buffer.Length + count > FormatRules.MaximumBytes) { throw FormatRules.Limit("$", "document bytes"); }
                buffer.Write(chunk[..count]);
            }

            using var json = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length),
                new JsonDocumentOptions { MaxDepth = FormatRules.MaximumJsonDepth });
            int version = json.RootElement.TryGetProperty("version", out var field) ? field.GetInt32() : 0;
            if (version is < 1 or > CurrentVersion)
            {
                throw FormatRules.Fail("PD1002", "$.version", $"Expected projectpd.form version 1 through {CurrentVersion}.");
            }
            bool advanced = version >= 2, phaseB = version >= 3, phaseC = version >= 4;
            var root = new ObjectFields(json.RootElement, "$", version >= 7 ?
                "format version catalog id window resources library theme features assets" :
                !advanced ? "format version id window resources assets" :
                phaseB ? "format version id window resources library theme features assets" :
                "format version id window resources library theme assets");
            if (root.Text("format") != "projectpd.form")
            {
                throw FormatRules.Fail("PD1002", "$.format", "Expected projectpd.form.");
            }
            if (version >= 7 && root.Text("catalog") != AvaloniaCatalog)
            {
                throw FormatRules.Fail("PD1002", "$.catalog", "Expected the Avalonia control catalog.");
            }
            var binary = BinaryAssets.Read(root["assets"], assets, advanced);
            var reader = new DocumentReader(binary, advanced, phaseB, phaseC, version >= 5, version >= 6, version >= 7);
            var featureCodec = new ValueCodec(binary, advanced, phaseB, phaseC, version >= 5, version >= 6, version >= 7);
            var document = new DesignDocument(root.Guid("id"), reader.Window(root["window"]),
                reader.Values(root["resources"], "$.resources", resources: true))
            {
                AssetLicenses = binary.Licenses(),
                ResourceLibrary = advanced ? reader.Library(root["library"]) : ImmutableDictionary<Guid, DesignResource>.Empty,
                ThemeId = advanced && root["theme"].ValueKind != JsonValueKind.Null ? root.Guid("theme") : null,
                Features = phaseB ? (DesignFormFeatures?)featureCodec.Read(typeof(DesignFormFeatures), root["features"], "$.features")
                    ?? throw FormatRules.Fail("PD1001", "$.features", "Expected form features.") : new()
            };
            if (!phaseB && FormatRules.RequiresVersion3(document))
            {
                throw FormatRules.Fail("PD1002", "$.version", "The document uses version 3 declarations.");
            }
            if (version < 5 && FormatRules.RequiresVersion5(document))
            {
                throw FormatRules.Fail("PD1002", "$.version", "The document uses version 5 appearances.");
            }
            if (version < 6 && FormatRules.RequiresVersion6(document))
            {
                throw FormatRules.Fail("PD1002", "$.version", "The document uses version 6 fixed-width plot strokes.");
            }
            if (version < 7 && FormatRules.RequiresVersion7(document))
            {
                throw FormatRules.Fail("PD1002", "$.version", "The document uses version 7 mathematical functions.");
            }
            FormatRules.ValidateModel(document, _registry, sharedLibrary);
            FormatRules.ValidateSymbols(document, featureCodec);
            binary.CheckReferences();
            return document;
        }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1001", "$", error.Message, error);
        }
    }

    public void Write(Stream destination, DesignDocument document) =>
        Write(destination, document, DesignDocumentFormatVersion.Automatic);

    public void Write(Stream destination, DesignDocument document, DesignDocumentFormatVersion version) =>
        WriteDocument(destination, document, version, null);

    public void Write(Stream destination, DesignDocument document, DesignDocumentFormatVersion version,
        DesignDocument sharedLibrary) =>
        WriteDocument(destination, document, version, sharedLibrary ?? throw new ArgumentNullException(nameof(sharedLibrary)));

    private void WriteDocument(Stream destination, DesignDocument document, DesignDocumentFormatVersion version,
        DesignDocument? sharedLibrary)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(document);
        using var buffer = new CappedBuffer();
        try
        {
            bool needsPhaseF = FormatRules.RequiresVersion7(document);
            bool needsPhaseE = needsPhaseF || FormatRules.RequiresVersion6(document);
            bool needsPhaseD = needsPhaseE || FormatRules.RequiresVersion5(document);
            bool needsPhaseC = needsPhaseD || FormatRules.RequiresVersion4(document);
            bool needsPhaseB = needsPhaseC || FormatRules.RequiresVersion3(document);
            bool needsAdvanced = needsPhaseB || FormatRules.RequiresVersion2(document);
            int selected = version switch
            {
                DesignDocumentFormatVersion.Automatic => needsPhaseF ? 7 : needsPhaseE ? 6 : needsPhaseD ? 5 : needsPhaseC ? 4 : needsPhaseB ? 3 : needsAdvanced ? 2 : 1,
                DesignDocumentFormatVersion.Version1 when !needsAdvanced => 1,
                DesignDocumentFormatVersion.Version2 when !needsPhaseB => 2,
                DesignDocumentFormatVersion.Version3 when !needsPhaseC => 3,
                DesignDocumentFormatVersion.Version4 when !needsPhaseD => 4,
                DesignDocumentFormatVersion.Version5 when !needsPhaseE => 5,
                DesignDocumentFormatVersion.Version6 when !needsPhaseF => 6,
                DesignDocumentFormatVersion.Version7 => 7,
                _ => throw FormatRules.Fail("PD1002", "$.version", "This document cannot be written in the requested version.")
            };
            bool advanced = selected >= 2, phaseB = selected >= 3, phaseC = selected >= 4;
            var binary = new BinaryAssets();
            var writer = new DocumentWriter(binary, advanced, phaseB, phaseC, selected >= 5, selected >= 6, selected >= 7);
            var featureCodec = new ValueCodec(binary, advanced, phaseB, phaseC, selected >= 5, selected >= 6, selected >= 7);
            // Check the bounded traversal before invoking the model's recursive validation.
            using (var json = new Utf8JsonWriter(buffer,
                new JsonWriterOptions { Indented = true, MaxDepth = FormatRules.MaximumJsonDepth }))
            {
                json.WriteStartObject();
                json.WriteString("format", "projectpd.form");
                json.WriteNumber("version", selected);
                if (selected >= 7) { json.WriteString("catalog", AvaloniaCatalog); }
                json.WriteString("id", document.Id);
                json.WritePropertyName("window");
                writer.Window(json, document.Window);
                json.WritePropertyName("resources");
                writer.Values(json, document.Resources, "$.resources", resources: true);
                if (advanced)
                {
                    json.WritePropertyName("library");
                    writer.Library(json, document.ResourceLibrary);
                    if (document.ThemeId is Guid theme) { json.WriteString("theme", theme); }
                    else { json.WriteNull("theme"); }
                }
                if (phaseB)
                {
                    json.WritePropertyName("features");
                    featureCodec.Write(json, typeof(DesignFormFeatures), Canonical(document.Features), "$.features");
                }
                json.WritePropertyName("assets");
                binary.Write(json, document.AssetLicenses);
                json.WriteEndObject();
            }
            FormatRules.ValidateModel(document, _registry, sharedLibrary);
            FormatRules.ValidateSymbols(document, featureCodec);
            buffer.WriteByte((byte)'\n');
        }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1001", "$", error.Message, error);
        }
        buffer.WriteTo(destination);
    }

    private static DesignFormFeatures Canonical(DesignFormFeatures features) => features with
    {
        Sources = [.. features.Sources.OrderBy(source => source.Id, StringComparer.Ordinal)],
        Converters = [.. features.Converters.OrderBy(converter => converter.Id, StringComparer.Ordinal)],
        Bindings = [.. features.Bindings.OrderBy(binding => binding.TargetId).ThenBy(binding => binding.PropertyId, StringComparer.Ordinal)],
        Commands = [.. features.Commands.OrderBy(command => command.TargetId)],
        Shortcuts = [.. features.Shortcuts.OrderBy(shortcut => shortcut.ScopeId).ThenBy(shortcut => shortcut.Gesture.KeyKind)
            .ThenBy(shortcut => shortcut.Gesture.Modifiers).ThenBy(shortcut => shortcut.Gesture.Key)],
        Transitions = [.. features.Transitions.OrderBy(transition => transition.TargetId)
            .ThenBy(transition => transition.PropertyId, StringComparer.Ordinal)],
        Inspections = [.. features.Inspections.OrderBy(inspection => inspection.TargetId)],
        CaptionButtons = [.. features.CaptionButtons.OrderBy(button => button.TargetId)],
        Workspaces = [.. features.Workspaces.OrderBy(workspace => workspace.TargetId)],
        Trees = [.. features.Trees.OrderBy(tree => tree.TargetId)],
        SharedResourceIds = [.. features.SharedResourceIds.Order()]
    };

    private sealed class CappedBuffer : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count)
        {
            Check(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Check(buffer.Length);
            // MemoryStream.Write(span) delegates to Write(array) for derived types.
            byte[] segment = buffer.ToArray();
            base.Write(segment, 0, segment.Length);
        }

        public override void WriteByte(byte value)
        {
            Check(1);
            base.WriteByte(value);
        }

        private void Check(int count)
        {
            if (Position + count > FormatRules.MaximumBytes) { throw FormatRules.Limit("$", "document bytes"); }
        }
    }
}

internal static class FormatRules
{
    internal const int MaximumBytes = 32 * 1024 * 1024;
    internal const int MaximumJsonDepth = 256;
    internal const int MaximumElementDepth = 64;
    internal const int MaximumElements = 10_000;
    internal const int MaximumAssignments = 100_000;
    internal const int MaximumResources = 1024;
    internal const int MaximumStringBytes = 64 * 1024;
    internal const int MaximumGeometryEntries = 100_000;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly DesignControlRegistry BuiltIn = DesignControlRegistry.CreateApplicationCatalog();

    internal static DesignAuthoringException Fail(string code, string path, string message,
        Exception? inner = null, Guid? id = null) => new(new(code, path, message, id), inner);

    internal static DesignAuthoringException Limit(string path, string budget) =>
        Fail("PD1003", path, $"Exceeded the document limit for {budget}.");

    internal static bool RequiresVersion2(DesignDocument document)
    {
        if (!document.ResourceLibrary.IsEmpty || document.ThemeId is not null || NewValue(document.Window.Properties, false) ||
            NewValue(document.Resources, false)) { return true; }
        return document.Window.Content is { } root && Visit(root, 1);

        static bool Visit(DesignElement element, int depth)
        {
            if (depth > MaximumElementDepth) { throw Limit("$.window.content", "element depth"); }
            return element.PlotResourceId is not null || NewValue(element.Properties, true) ||
                element.Children.Any(child => NewValue(child.Properties, true) || Visit(child.Element, depth + 1));
        }
    }

    internal static bool AdvancedProperty(string key) =>
        key is "template" or "header-template" or "classes" or "focus-brush" or "focus-thickness";

    private static bool NewValue(ImmutableDictionary<string, DesignValue> values, bool properties) =>
        values.Any(pair => (properties && AdvancedProperty(pair.Key)) ||
            pair.Value is DesignResourceIdReference || pair.Value.LiteralType == typeof(PD.Rendering.Text.FontDescription));


    internal static bool IsDataError(Exception error) =>
        error is JsonException or InvalidOperationException or ArgumentException or
            FormatException or OverflowException or DesignRejection or AssetException or
            ArithmeticException or System.Reflection.TargetInvocationException;

    internal static string CheckText(string? value, string path)
    {
        if (value is null) { throw Fail("PD1001", path, "Expected a string."); }
        try
        {
            if (StrictUtf8.GetByteCount(value) > MaximumStringBytes) { throw Limit(path, "UTF-8 string bytes"); }
        }
        catch (EncoderFallbackException error) { throw Fail("PD1001", path, "Invalid Unicode string.", error); }
        return value;
    }

    internal static string ReadText(JsonElement value, string path) => CheckText(value.GetString(), path);

    internal static void ValidateModel(DesignDocument document, DesignControlRegistry registry, DesignDocument? sharedLibrary = null)
    {
        try
        {
            var model = DesignModel.Read(document, registry, sharedLibrary: sharedLibrary);
            model.ValidateRelationships(document, registry);
            model.ValidateBuiltInProperties(document, BuiltIn);
        }
        catch (DesignRejection error) { throw Fail("PD1004", "$", error.Message, error); }
    }

    internal static bool RequiresVersion3(DesignDocument document) =>
        !document.Features.IsEmpty || document.Window.Content is { } root && Visit(root, 1);

    internal static DesignDocumentFormatVersion LibraryVersion(DesignDocument document) =>
        RequiresVersion7(document) ? DesignDocumentFormatVersion.Version7 :
        RequiresVersion6(document) ? DesignDocumentFormatVersion.Version6 :
        RequiresVersion5(document) ? DesignDocumentFormatVersion.Version5 : RequiresVersion4(document)
            ? DesignDocumentFormatVersion.Version4 : DesignDocumentFormatVersion.Version2;

    internal static bool RequiresVersion5(DesignDocument document) =>
        document.Resources.Values.Any(Uses5) || document.Window.Properties.Values.Any(Uses5) ||
        document.ResourceLibrary.Values.Any(resource => resource.Kind == DesignResourceKind.GridAppearance || Uses5(resource.Value)) ||
        Uses5(document.Features) || document.Window.Content is { } root && VisitValues(root, 1, Uses5, phaseD: true);

    internal static bool RequiresVersion7(DesignDocument document) =>
        document.Window.EventHandlers.ContainsKey("opened") ||
        document.Resources.Values.Any(Uses7) || document.Window.Properties.Values.Any(Uses7) ||
        document.ResourceLibrary.Values.Any(resource => Uses7(resource.Value)) || Uses7(document.Features) ||
        document.Window.Content is { } root && VisitValues(root, 1, Uses7, phaseF: true);

    // Fixed-width plot strokes are the only version 6 data. Documents without them keep their earlier version.
    internal static bool RequiresVersion6(DesignDocument document) =>
        document.Resources.Values.Any(ValueCodec.UsesVersion6) ||
        document.ResourceLibrary.Values.Any(resource => ValueCodec.UsesVersion6(resource.Value));

    internal static bool RequiresVersion4(DesignDocument document) =>
        document.Resources.Values.Any(Uses) || document.Window.Properties.Values.Any(Uses) ||
        document.ResourceLibrary.Values.Any(resource => Uses(resource.Value)) || Uses(document.Features) ||
        document.Window.Content is { } root && VisitValues(root, 1, Uses);

    private static bool Uses(object? value) => ValueCodec.UsesVersion4(value);
    private static bool Uses5(object? value) => ValueCodec.UsesVersion5(value);
    private static bool Uses7(object? value) => ValueCodec.UsesVersion7(value);

    private static bool VisitValues(DesignElement element, int depth, Func<object?, bool> uses, bool phaseD = false, bool phaseF = false)
    {
        if (depth > MaximumElementDepth) { throw Limit("$.window.content", "element depth"); }
        return (phaseF && (element.TypeId == "pd.function-picker" || element.Properties.ContainsKey(BuiltInDesignControls.Right) ||
            element.Properties.ContainsKey(BuiltInDesignControls.Bottom))) ||
            (phaseD && (element.TypeId == "pd.grid-layer" || element.Properties.Keys.Any(key =>
                key is "grid-appearance" or "plot-appearance" or "presentation" or "corner-radius" or "shadow-depth" ||
                key == "item-spacing" && element.TypeId == "pd.tool-bar"))) || element.Properties.Values.Any(uses) ||
            element.Children.Any(child => child.Properties.Values.Any(uses) || VisitValues(child.Element, depth + 1, uses, phaseD, phaseF));
    }

    private static bool Visit(DesignElement element, int depth)
    {
        if (depth > MaximumElementDepth) { throw Limit("$.window.content", "element depth"); }
        return element.TypeId is "pd.menu-bar" or "pd.menu-item" or "pd.context-menu" or "pd.tool-bar" or "pd.status-bar" or
            "pd.window-title-bar" or "pd.property-grid" or "pd.workspace-host" or "pd.grid-splitter" ||
            element.Properties.Keys.Any(key => key is "chrome.hit-role" or "tool-tip.text" or "tool-tip.delay" or
                "opacity" or "translation" or "rotation-radians" or "scale" or "position") ||
            element.Children.Any(child => child.SlotId == "context-menu" || child.Properties.ContainsKey("is-closable") ||
                Visit(child.Element, depth + 1));
    }

    internal static void ValidateSymbols(DesignDocument document, ValueCodec codec)
    {
        foreach (var source in document.Features.Sources) { _ = codec.ResolveTag(source.ValueTag, "$.features.sources"); }
        foreach (var converter in document.Features.Converters)
        {
            _ = codec.ResolveTag(converter.SourceValueTag, "$.features.converters");
            _ = codec.ResolveTag(converter.TargetValueTag, "$.features.converters");
        }
    }

    internal static IEnumerable<JsonProperty> Map(JsonElement value, string path)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in value.EnumerateObject())
        {
            CheckText(entry.Name, path);
            if (!keys.Add(entry.Name)) { throw Fail("PD1001", path, $"Duplicate member '{entry.Name}'."); }
            yield return entry;
        }
    }
}

internal sealed class ObjectFields
{
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);
    private readonly string _path;

    internal ObjectFields(JsonElement value, string path, string fields)
    {
        _path = path;
        string[] names = fields.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var entry in FormatRules.Map(value, path))
        {
            if (Array.IndexOf(names, entry.Name) < 0 && Array.IndexOf(names, entry.Name + "?") < 0)
            {
                throw FormatRules.Fail("PD1001", path, $"Unknown member '{entry.Name}'.");
            }
            _values.Add(entry.Name, entry.Value);
        }
        foreach (string name in names) { if (!name.EndsWith('?')) { _ = this[name]; } }
    }

    internal bool Contains(string name) => _values.ContainsKey(name);
    internal JsonElement this[string name] => _values.TryGetValue(name, out var value) ? value :
        throw FormatRules.Fail("PD1001", _path, $"Missing member '{name}'.");

    internal string Text(string name) => FormatRules.ReadText(this[name], $"{_path}.{name}");

    internal Guid Guid(string name) => System.Guid.TryParseExact(Text(name), "D", out Guid id) ? id :
        throw FormatRules.Fail("PD1001", $"{_path}.{name}", "Expected a GUID in hyphenated form.");
}

internal sealed class DocumentReader(BinaryAssets binary, bool advanced = false, bool phaseB = false, bool phaseC = false, bool phaseD = false,
    bool phaseE = false, bool phaseF = false)
{
    private readonly ValueCodec _value = new(binary, advanced, phaseB, phaseC, phaseD, phaseE, phaseF);
    private int _elements, _assignments;

    internal DesignWindow Window(JsonElement json)
    {
        const string path = "$.window";
        var obj = new ObjectFields(json, path, "id name clientSize properties events content");
        return new(obj.Guid("id"), obj.Text("name"),
            (WindowSize)_value.Read(typeof(WindowSize), obj["clientSize"], path + ".clientSize")!,
            obj["content"].ValueKind == JsonValueKind.Null ? null : Element(obj["content"], path + ".content", 1),
            Values(obj["properties"], path + ".properties"))
        {
            EventHandlers = Strings(obj["events"], path + ".events")
        };
    }

    internal DesignElement Element(JsonElement json, string path, int depth)
    {
        if (++_elements > FormatRules.MaximumElements || depth > FormatRules.MaximumElementDepth)
        {
            throw FormatRules.Limit(path, "element count or depth");
        }
        var obj = new ObjectFields(json, path, advanced
            ? "id type name properties events metadata children plotResource" : "id type name properties events metadata children");
        var children = ImmutableArray.CreateBuilder<DesignChild>();
        foreach (var child in obj["children"].EnumerateArray())
        {
            string childPath = $"{path}.children[{children.Count}]";
            var edge = new ObjectFields(child, childPath, "slot properties element");
            children.Add(new(edge.Text("slot"), Element(edge["element"], childPath + ".element", depth + 1),
                Values(edge["properties"], childPath + ".properties", properties: true)));
        }
        return new(obj.Guid("id"), obj.Text("type"), obj["name"].ValueKind == JsonValueKind.Null ? null : obj.Text("name"),
            children.ToImmutable(), Values(obj["properties"], path + ".properties", properties: true),
            Strings(obj["events"], path + ".events"), Strings(obj["metadata"], path + ".metadata"))
        {
            PlotResourceId = advanced && obj["plotResource"].ValueKind != JsonValueKind.Null ? obj.Guid("plotResource") : null
        };
    }

    internal ImmutableDictionary<Guid, DesignResource> Library(JsonElement json)
    {
        var library = ImmutableDictionary.CreateBuilder<Guid, DesignResource>();
        foreach (var entry in json.EnumerateArray())
        {
            string path = $"$.library[{library.Count}]";
            if (library.Count >= FormatRules.MaximumResources) { throw FormatRules.Limit(path, "resources"); }
            var fields = new ObjectFields(entry, path, "id name kind value originalSvg");
            Guid id = fields.Guid("id");
            var kind = (DesignResourceKind)_value.Read(typeof(DesignResourceKind), fields["kind"], path + ".kind")!;
            if (!library.TryAdd(id, new DesignResource(id, fields.Text("name"), kind,
                _value.ReadEnvelope(fields["value"], path + ".value"), fields["originalSvg"].ValueKind == JsonValueKind.Null
                    ? default : binary.Svg(fields.Text("originalSvg"), path + ".originalSvg"))))
            {
                throw FormatRules.Fail("PD1001", path, "Duplicate library identity.");
            }
        }
        return library.ToImmutable();
    }

    internal ImmutableDictionary<string, DesignValue> Values(JsonElement json, string path, bool resources = false, bool properties = false)
    {
        var result = ImmutableDictionary.CreateBuilder<string, DesignValue>(StringComparer.Ordinal);
        foreach (var entry in FormatRules.Map(json, path))
        {
            Count(path);
            if (resources && result.Count >= FormatRules.MaximumResources) { throw FormatRules.Limit(path, "resources"); }
            string location = $"{path}.{entry.Name}";
            if (!advanced && properties && FormatRules.AdvancedProperty(entry.Name))
            {
                throw FormatRules.Fail("PD1002", location, "This property requires version 2.");
            }
            if (advanced)
            {
                result.Add(entry.Name, _value.ReadEnvelope(entry.Value, location));
                continue;
            }
            var obj = new ObjectFields(entry.Value, location,
                entry.Value.TryGetProperty("resource", out _) ? "resource" : "type value");
            DesignValue value;
            if (entry.Value.TryGetProperty("resource", out _)) { value = new DesignResourceReference(obj.Text("resource")); }
            else
            {
                Type type = _value.ResolveTag(obj.Text("type"), location);
                if (type == typeof(PD.Rendering.Text.FontDescription))
                {
                    throw FormatRules.Fail("PD1002", location, "A standalone font definition requires version 2.");
                }
                value = DesignValues.Box(type, _value.Read(type, obj["value"], location + ".value"));
            }
            result.Add(entry.Name, value);
        }
        return result.ToImmutable();
    }

    private ImmutableDictionary<string, string> Strings(JsonElement json, string path)
    {
        var result = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var entry in FormatRules.Map(json, path))
        {
            Count(path);
            result.Add(entry.Name, FormatRules.ReadText(entry.Value, path));
        }
        return result.ToImmutable();
    }

    private void Count(string path)
    {
        if (++_assignments > FormatRules.MaximumAssignments) { throw FormatRules.Limit(path, "assignments"); }
    }
}

internal sealed class DocumentWriter(BinaryAssets binary, bool advanced = false, bool phaseB = false, bool phaseC = false, bool phaseD = false,
    bool phaseE = false, bool phaseF = false)
{
    private readonly ValueCodec _value = new(binary, advanced, phaseB, phaseC, phaseD, phaseE, phaseF);
    private int _elements, _assignments;

    internal void Window(Utf8JsonWriter json, DesignWindow window)
    {
        const string path = "$.window";
        ArgumentNullException.ThrowIfNull(window);
        json.WriteStartObject();
        json.WriteString("id", window.Id);
        json.WriteString("name", FormatRules.CheckText(window.Name, path));
        json.WritePropertyName("clientSize");
        _value.Write(json, typeof(WindowSize), window.ClientSize, path + ".clientSize");
        json.WritePropertyName("properties");
        Values(json, window.Properties, path + ".properties");
        json.WritePropertyName("events");
        Strings(json, window.EventHandlers, path + ".events");
        json.WritePropertyName("content");
        if (window.Content is { } content) { Element(json, content, path + ".content", 1); }
        else { json.WriteNullValue(); }
        json.WriteEndObject();
    }

    internal void Element(Utf8JsonWriter json, DesignElement element, string path, int depth)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (element.Children.IsDefault) { throw FormatRules.Fail("PD1001", path, "The child array is uninitialized."); }
        if (++_elements > FormatRules.MaximumElements || depth > FormatRules.MaximumElementDepth)
        {
            throw FormatRules.Limit(path, "element count or depth");
        }
        json.WriteStartObject();
        json.WriteString("id", element.Id);
        json.WriteString("type", FormatRules.CheckText(element.TypeId, path));
        json.WriteString("name", element.Name is null ? null : FormatRules.CheckText(element.Name, path));
        if (advanced)
        {
            if (element.PlotResourceId is Guid plot) { json.WriteString("plotResource", plot); }
            else { json.WriteNull("plotResource"); }
        }
        json.WritePropertyName("properties");
        Values(json, element.Properties, path + ".properties");
        json.WritePropertyName("events");
        Strings(json, element.EventHandlers, path + ".events");
        json.WritePropertyName("metadata");
        Strings(json, element.Metadata, path + ".metadata");
        json.WriteStartArray("children");
        for (int index = 0; index < element.Children.Length; index++)
        {
            var child = element.Children[index];
            string childPath = $"{path}.children[{index}]";
            json.WriteStartObject();
            json.WriteString("slot", FormatRules.CheckText(child.SlotId, childPath));
            json.WritePropertyName("properties");
            Values(json, child.Properties, childPath + ".properties");
            json.WritePropertyName("element");
            Element(json, child.Element, childPath + ".element", depth + 1);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
        FlushChunk(json);
    }

    internal void Library(Utf8JsonWriter json, ImmutableDictionary<Guid, DesignResource> library)
    {
        if (library.Count > FormatRules.MaximumResources) { throw FormatRules.Limit("$.library", "resources"); }
        json.WriteStartArray();
        foreach (var entry in library.OrderBy(pair => pair.Key.ToString("D"), StringComparer.Ordinal))
        {
            var resource = entry.Value;
            string path = $"$.library[{entry.Key:D}]";
            if (resource is null || resource.Id != entry.Key) { throw FormatRules.Fail("PD1001", path, "Resource identity mismatch."); }
            json.WriteStartObject();
            json.WriteString("id", entry.Key);
            json.WriteString("name", FormatRules.CheckText(resource.Name, path + ".name"));
            json.WritePropertyName("kind");
            _value.Write(json, typeof(DesignResourceKind), resource.Kind, path + ".kind");
            json.WritePropertyName("value");
            _value.WriteEnvelope(json, resource.Value, path + ".value");
            if (resource.OriginalSvg.IsDefaultOrEmpty) { json.WriteNull("originalSvg"); }
            else { json.WriteString("originalSvg", binary.RegisterSvg(resource.OriginalSvg, path + ".originalSvg")); }
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    internal void Values(Utf8JsonWriter json, ImmutableDictionary<string, DesignValue> values, string path, bool resources = false)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (resources && values.Count > FormatRules.MaximumResources) { throw FormatRules.Limit(path, "resources"); }
        json.WriteStartObject();
        foreach (var entry in values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            Count(path);
            string location = $"{path}.{entry.Key}";
            if (advanced)
            {
                json.WritePropertyName(FormatRules.CheckText(entry.Key, path));
                _value.WriteEnvelope(json, entry.Value, location);
                FlushChunk(json);
                continue;
            }
            json.WriteStartObject(FormatRules.CheckText(entry.Key, path));
            if (entry.Value is DesignResourceReference reference)
            {
                json.WriteString("resource", FormatRules.CheckText(reference.Key, location));
            }
            else
            {
                Type type = entry.Value?.LiteralType ?? throw FormatRules.Fail("PD1005", location, "Expected a typed authored value.");
                json.WriteString("type", _value.Tag(type, location));
                json.WritePropertyName("value");
                _value.Write(json, type, DesignValues.ReadLiteral(entry.Value), location + ".value");
            }
            json.WriteEndObject();
            FlushChunk(json);
        }
        json.WriteEndObject();
    }

    private void Strings(Utf8JsonWriter json, ImmutableDictionary<string, string> values, string path)
    {
        ArgumentNullException.ThrowIfNull(values);
        json.WriteStartObject();
        foreach (var entry in values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            Count(path);
            json.WriteString(FormatRules.CheckText(entry.Key, path), FormatRules.CheckText(entry.Value, path));
            FlushChunk(json);
        }
        json.WriteEndObject();
    }

    private void Count(string path)
    {
        if (++_assignments > FormatRules.MaximumAssignments) { throw FormatRules.Limit(path, "assignments"); }
    }

    private static void FlushChunk(Utf8JsonWriter json)
    {
        if (json.BytesPending >= 64 * 1024) { json.Flush(); }
    }
}
