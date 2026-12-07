using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using PD.Designer;
using PD.Rendering;

namespace PD.Serialization;

internal static class DesignerClipboardCodec
{
    private const string Format = "ProjectPD.DesignerClipboard";
    private const int Limit = 8 * 1024 * 1024;

    internal static string Write(DesignDocument fragment, Guid? library)
    {
        int version = FormatRules.RequiresVersion7(fragment) ? 7 : FormatRules.RequiresVersion6(fragment) ? 6 : FormatRules.RequiresVersion5(fragment) ? 5 :
            FormatRules.RequiresVersion4(fragment) ? 4 :
            FormatRules.RequiresVersion3(fragment) ? 3 : FormatRules.RequiresVersion2(fragment) ? 2 : 1;
        var binary = new BinaryAssets();
        var writer = new DocumentWriter(binary, version >= 2, version >= 3, version >= 4, version >= 5, version >= 6, version >= 7);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new() { MaxDepth = FormatRules.MaximumJsonDepth }))
        {
            json.WriteStartObject();
            json.WriteString("format", Format);
            json.WriteNumber("version", 1);
            json.WriteNumber("formVersion", version);
            json.WriteString("document", fragment.Id);
            if (library is Guid id) { json.WriteString("libraryId", id); }
            else { json.WriteNull("libraryId"); }
            json.WritePropertyName("elements");
            json.WriteStartArray();
            foreach (var child in fragment.Window.Content!.Children)
            {
                json.WriteStartObject();
                json.WriteString("slot", child.SlotId);
                json.WritePropertyName("properties");
                writer.Values(json, child.Properties, "$.elements.properties");
                json.WritePropertyName("element");
                writer.Element(json, child.Element, "$.elements.element", 1);
                json.WriteEndObject();
                json.Flush();
                if (buffer.Length > Limit) { throw new IOException("The Designer clipboard exceeds 8 MiB."); }
            }
            json.WriteEndArray();
            json.WritePropertyName("resources");
            writer.Values(json, fragment.Resources, "$.resources", resources: true);
            json.WritePropertyName("library");
            writer.Library(json, fragment.ResourceLibrary);
            json.WritePropertyName("assets");
            binary.Write(json, fragment.AssetLicenses);
            json.WriteEndObject();
        }
        if (buffer.Length > Limit) { throw new IOException("The Designer clipboard exceeds 8 MiB."); }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    internal static (DesignDocument Fragment, Guid? Library)? Read(string text, AssetServices assets)
    {
        if (text.Length > Limit || Encoding.UTF8.GetByteCount(text) > Limit)
        {
            throw new IOException("The Designer clipboard exceeds 8 MiB.");
        }
        if (!text.AsSpan().TrimStart().StartsWith("{")) { return null; }
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = FormatRules.MaximumJsonDepth });
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("format", out var header) || header.ValueKind != JsonValueKind.String ||
                header.GetString() != Format) { return null; }
            var root = new ObjectFields(document.RootElement, "$",
                "format version formVersion document libraryId elements resources library assets");
            int version = root["formVersion"].GetInt32();
            if (root["version"].GetInt32() != 1 || version is < 1 or > DesignDocumentCodec.CurrentVersion)
            {
                throw new IOException("The Designer clipboard version is unsupported.");
            }
            var binary = BinaryAssets.Read(root["assets"], assets, version >= 2);
            var reader = new DocumentReader(binary, version >= 2, version >= 3, version >= 4, version >= 5, version >= 6, version >= 7);
            JsonElement items = root["elements"];
            if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > FormatRules.MaximumElements)
            {
                throw new IOException("The Designer clipboard element list is invalid.");
            }
            var children = ImmutableArray.CreateBuilder<DesignChild>(items.GetArrayLength());
            var ids = new HashSet<Guid>();
            foreach (var item in items.EnumerateArray())
            {
                var edge = new ObjectFields(item, "$.elements", "slot properties element");
                var element = reader.Element(edge["element"], "$.elements.element", 1);
                ValidateIds(element);
                children.Add(new(edge.Text("slot"), element,
                    reader.Values(edge["properties"], "$.elements.properties", properties: true)));
            }
            var result = new DesignDocument(root.Guid("document"),
                new(Guid.NewGuid(), "Clipboard", new(1, 1),
                    BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid(), Children = children.MoveToImmutable() },
                    BuiltInDesignControls.EmptyValues), reader.Values(root["resources"], "$.resources", resources: true))
            {
                ResourceLibrary = reader.Library(root["library"]),
                AssetLicenses = binary.Licenses()
            };
            binary.CheckReferences();
            return (result, root["libraryId"].ValueKind == JsonValueKind.Null ? null : root.Guid("libraryId"));

            void ValidateIds(DesignElement element)
            {
                if (element.Id == Guid.Empty || !ids.Add(element.Id)) { throw new IOException("The clipboard contains repeated or empty element identities."); }
                foreach (var child in element.Children) { ValidateIds(child.Element); }
            }
        }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1001", "$.clipboard", error.Message, error);
        }
    }
}
