using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using PD.Designer;
using PD.Platform;
using PD.Rendering;

namespace PD.Serialization;

public sealed record DesignDiagnostic(string Code, string Location, string Message, Guid? ElementId = null);

public sealed class DesignAuthoringException(DesignDiagnostic diagnostic, Exception? innerException = null)
    : IOException($"{diagnostic.Code} {diagnostic.Location}: {diagnostic.Message}", innerException)
{
    public DesignDiagnostic Diagnostic { get; } = diagnostic;
}

public sealed class DesignDocumentCodec(DesignControlRegistry registry, AssetServices? assets = null)
{
    public const int CurrentVersion = 1;
    public const string FileExtension = ".pdform";

    private readonly DesignControlRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));

    public DesignDocument Read(Stream source)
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
            var root = new ObjectFields(json.RootElement, "$", "format version id window resources assets");
            if (root.Text("format") != "projectpd.form" || root["version"].GetInt32() != CurrentVersion)
            {
                throw FormatRules.Fail("PD1002", "$.version", "Expected projectpd.form version 1.");
            }
            var binary = BinaryAssets.Read(root["assets"], assets);
            var reader = new DocumentReader(binary);
            var document = new DesignDocument(root.Guid("id"), reader.Window(root["window"]),
                reader.Values(root["resources"], "$.resources", resources: true))
            {
                AssetLicenses = binary.Licenses()
            };
            FormatRules.ValidateModel(document, _registry);
            binary.CheckReferences();
            return document;
        }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1001", "$", error.Message, error);
        }
    }

    public void Write(Stream destination, DesignDocument document)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(document);
        using var buffer = new CappedBuffer();
        try
        {
            var binary = new BinaryAssets();
            var writer = new DocumentWriter(binary);
            // Check the bounded traversal before invoking the model's recursive validation.
            using (var json = new Utf8JsonWriter(buffer,
                new JsonWriterOptions { Indented = true, MaxDepth = FormatRules.MaximumJsonDepth }))
            {
                json.WriteStartObject();
                json.WriteString("format", "projectpd.form");
                json.WriteNumber("version", CurrentVersion);
                json.WriteString("id", document.Id);
                json.WritePropertyName("window");
                writer.Window(json, document.Window);
                json.WritePropertyName("resources");
                writer.Values(json, document.Resources, "$.resources", resources: true);
                json.WritePropertyName("assets");
                binary.Write(json, document.AssetLicenses);
                json.WriteEndObject();
            }
            FormatRules.ValidateModel(document, _registry);
            buffer.WriteByte((byte)'\n');
        }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1001", "$", error.Message, error);
        }
        buffer.WriteTo(destination);
    }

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
    private static readonly DesignControlRegistry BuiltIn = DesignControlRegistry.CreateBuiltIn();

    internal static DesignAuthoringException Fail(string code, string path, string message,
        Exception? inner = null, Guid? id = null) => new(new(code, path, message, id), inner);

    internal static DesignAuthoringException Limit(string path, string budget) =>
        Fail("PD1003", path, $"Exceeded the version 1 limit for {budget}.");

    internal static bool IsDataError(Exception error) =>
        error is JsonException or InvalidOperationException or ArgumentException or
            FormatException or OverflowException or DesignRejection or AssetException or
            System.Reflection.TargetInvocationException;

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

    internal static void ValidateModel(DesignDocument document, DesignControlRegistry registry)
    {
        try
        {
            var model = DesignModel.Read(document, registry);
            model.ValidateRelationships(document, registry);
            model.ValidateBuiltInProperties(document, BuiltIn);
        }
        catch (DesignRejection error) { throw Fail("PD1004", "$", error.Message, error); }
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
            if (Array.IndexOf(names, entry.Name) < 0)
            {
                throw FormatRules.Fail("PD1001", path, $"Unknown member '{entry.Name}'.");
            }
            _values.Add(entry.Name, entry.Value);
        }
        foreach (string name in names) { _ = this[name]; }
    }

    internal JsonElement this[string name] => _values.TryGetValue(name, out var value) ? value :
        throw FormatRules.Fail("PD1001", _path, $"Missing member '{name}'.");

    internal string Text(string name) => FormatRules.ReadText(this[name], $"{_path}.{name}");

    internal Guid Guid(string name) => System.Guid.TryParseExact(Text(name), "D", out Guid id) ? id :
        throw FormatRules.Fail("PD1001", $"{_path}.{name}", "Expected a GUID in hyphenated form.");
}

internal sealed class DocumentReader(BinaryAssets binary)
{
    private readonly ValueCodec _value = new(binary);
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

    private DesignElement Element(JsonElement json, string path, int depth)
    {
        if (++_elements > FormatRules.MaximumElements || depth > FormatRules.MaximumElementDepth)
        {
            throw FormatRules.Limit(path, "element count or depth");
        }
        var obj = new ObjectFields(json, path, "id type name properties events metadata children");
        var children = ImmutableArray.CreateBuilder<DesignChild>();
        foreach (var child in obj["children"].EnumerateArray())
        {
            string childPath = $"{path}.children[{children.Count}]";
            var edge = new ObjectFields(child, childPath, "slot properties element");
            children.Add(new(edge.Text("slot"), Element(edge["element"], childPath + ".element", depth + 1),
                Values(edge["properties"], childPath + ".properties")));
        }
        return new(obj.Guid("id"), obj.Text("type"), obj["name"].ValueKind == JsonValueKind.Null ? null : obj.Text("name"),
            children.ToImmutable(), Values(obj["properties"], path + ".properties"),
            Strings(obj["events"], path + ".events"), Strings(obj["metadata"], path + ".metadata"));
    }

    internal ImmutableDictionary<string, DesignValue> Values(JsonElement json, string path, bool resources = false)
    {
        var result = ImmutableDictionary.CreateBuilder<string, DesignValue>(StringComparer.Ordinal);
        foreach (var entry in FormatRules.Map(json, path))
        {
            Count(path);
            if (resources && result.Count >= FormatRules.MaximumResources) { throw FormatRules.Limit(path, "resources"); }
            string location = $"{path}.{entry.Name}";
            var obj = new ObjectFields(entry.Value, location,
                entry.Value.TryGetProperty("resource", out _) ? "resource" : "type value");
            DesignValue value;
            if (entry.Value.TryGetProperty("resource", out _)) { value = new DesignResourceReference(obj.Text("resource")); }
            else
            {
                Type type = _value.ResolveTag(obj.Text("type"), location);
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

internal sealed class DocumentWriter(BinaryAssets binary)
{
    private readonly ValueCodec _value = new(binary);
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

    private void Element(Utf8JsonWriter json, DesignElement element, string path, int depth)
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

    internal void Values(Utf8JsonWriter json, ImmutableDictionary<string, DesignValue> values, string path, bool resources = false)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (resources && values.Count > FormatRules.MaximumResources) { throw FormatRules.Limit(path, "resources"); }
        json.WriteStartObject();
        foreach (var entry in values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            Count(path);
            json.WriteStartObject(FormatRules.CheckText(entry.Key, path));
            string location = $"{path}.{entry.Key}";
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
