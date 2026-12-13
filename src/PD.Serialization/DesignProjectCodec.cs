using System.Collections.Immutable;
using System.Text.Json;
using PD.Designer;

namespace PD.Serialization;

public sealed partial class DesignProjectCodec
{
    private const int MaximumBytes = 1024 * 1024;
    private const int MaximumForms = 256;
    public const int CurrentVersion = 2;
    public const string FileExtension = ".pdproject";

    public DesignProjectDocument Read(Stream source)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            using var buffer = new MemoryStream();
            Span<byte> chunk = stackalloc byte[8192];
            int read;
            while ((read = source.Read(chunk[..Math.Min(chunk.Length, MaximumBytes - (int)buffer.Length + 1)])) != 0)
            {
                if (buffer.Length + read > MaximumBytes) { throw FormatRules.Limit("$", "project bytes"); }
                buffer.Write(chunk[..read]);
            }
            using var json = JsonDocument.Parse(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), new() { MaxDepth = 16 });
            var root = new ObjectFields(json.RootElement, "$", "format version id name namespace startupFormId forms sharedLibraryPath generation structure?");
            bool advanced = root.Contains("structure");
            if (root.Text("format") != "projectpd.project" || root["version"].GetInt32() != (advanced ? CurrentVersion : 1))
            {
                throw FormatRules.Fail("PD1101", "$", "Expected projectpd.project v1 or v2 with structure.");
            }
            var forms = ImmutableArray.CreateBuilder<DesignProjectForm>();
            foreach (JsonElement child in root["forms"].EnumerateArray())
            {
                if (forms.Count == MaximumForms) { throw FormatRules.Limit("$.forms", "form count"); }
                var form = new ObjectFields(child, "$.forms", "formId displayName relativePath windowKind ownerFormId");
                forms.Add(new(form.Guid("formId"), form.Text("displayName"), form.Text("relativePath"),
                    ReadEnum<DesignWindowKind>(form, "windowKind"), form["ownerFormId"].ValueKind == JsonValueKind.Null
                        ? null : form.Guid("ownerFormId")));
            }
            var generation = new ObjectFields(root["generation"], "$.generation",
                "outputDirectory sourceStyle runtimeTarget existingProjectPath");
            var project = new DesignProjectDocument(root.Guid("id"), root.Text("name"), root.Text("namespace"),
                root.Guid("startupFormId"), forms.ToImmutable(), Optional(root, "sharedLibraryPath"),
                new(generation.Text("outputDirectory"), ReadEnum<DesignSourceStyle>(generation, "sourceStyle"),
                    ReadEnum<DesignRuntimeTarget>(generation, "runtimeTarget"), Optional(generation, "existingProjectPath")));
            if (advanced) { project = ReadStructure(root["structure"], project); }
            Validate(project);
            return project;
        }
        catch (Exception error) when (FormatRules.IsDataError(error))
        {
            throw FormatRules.Fail("PD1101", "$", error.Message, error);
        }
    }

    public void Write(Stream destination, DesignProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(destination);
        Validate(project);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new() { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", "projectpd.project");
            writer.WriteNumber("version", project.RequiresVersion2 ? CurrentVersion : 1);
            writer.WriteString("id", project.Id);
            writer.WriteString("name", project.Name);
            writer.WriteString("namespace", project.Namespace);
            writer.WriteString("startupFormId", project.StartupFormId);
            writer.WriteStartArray("forms");
            foreach (DesignProjectForm form in project.Forms)
            {
                writer.WriteStartObject();
                writer.WriteString("formId", form.FormId);
                writer.WriteString("displayName", form.DisplayName);
                writer.WriteString("relativePath", form.RelativePath);
                writer.WriteString("windowKind", form.WindowKind.ToString());
                if (form.OwnerFormId is Guid owner) { writer.WriteString("ownerFormId", owner); }
                else { writer.WriteNull("ownerFormId"); }
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteString("sharedLibraryPath", project.SharedLibraryPath);
            writer.WriteStartObject("generation");
            writer.WriteString("outputDirectory", project.Generation.OutputDirectory);
            writer.WriteString("sourceStyle", project.Generation.SourceStyle.ToString());
            writer.WriteString("runtimeTarget", project.Generation.RuntimeTarget.ToString());
            writer.WriteString("existingProjectPath", project.Generation.ExistingProjectPath);
            writer.WriteEndObject();
            if (project.RequiresVersion2) { WriteStructure(writer, project); }
            writer.WriteEndObject();
        }
        if (buffer.Length >= MaximumBytes) { throw FormatRules.Limit("$", "project bytes"); }
        buffer.WriteByte((byte)'\n');
        buffer.WriteTo(destination);
    }

    internal static void Validate(DesignProjectDocument project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.Id == Guid.Empty || project.Forms.IsDefaultOrEmpty || project.Forms.Length > MaximumForms ||
            string.IsNullOrWhiteSpace(project.Name) || project.Namespace is null ||
            !project.Namespace.Split('.').All(DesignValues.IsIdentifier) || project.Generation is not { } generation ||
            !Enum.IsDefined(generation.RuntimeTarget) || !Enum.IsDefined(generation.SourceStyle))
        {
            throw FormatRules.Fail("PD1102", "$", "Invalid project identity, namespace, form count or generation settings.");
        }
        var entries = new Dictionary<Guid, DesignProjectForm>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _ = FormatRules.CheckText(project.Name, "$.name");
        _ = FormatRules.CheckText(project.Namespace, "$.namespace");
        CheckPath(generation.OutputDirectory, null);
        if (project.SharedLibraryPath is { } library) { AddPath(library, ".pdform"); }
        if (generation.ExistingProjectPath is { } target) { AddPath(target, ".csproj"); }
        foreach (var form in project.Forms)
        {
            if (form is null || form.FormId == Guid.Empty || form.FormId == project.Id || !entries.TryAdd(form.FormId, form) ||
                string.IsNullOrWhiteSpace(form.DisplayName) || !names.Add(form.DisplayName) || !Enum.IsDefined(form.WindowKind) ||
                (form.WindowKind == DesignWindowKind.Independent) != (form.OwnerFormId is null))
            {
                throw FormatRules.Fail("PD1102", "$.forms", "A form needs a distinct identity, name and valid ownership.");
            }
            _ = FormatRules.CheckText(form.DisplayName, "$.forms.displayName");
            AddPath(form.RelativePath, ".pdform");
        }
        if (!entries.TryGetValue(project.StartupFormId, out var startup) || startup.WindowKind != DesignWindowKind.Independent)
        {
            throw FormatRules.Fail("PD1102", "$.startupFormId", "Select an independent startup form in this project.");
        }
        foreach (DesignProjectForm form in project.Forms)
        {
            var visited = new HashSet<Guid> { form.FormId };
            for (Guid? owner = form.OwnerFormId; owner is Guid id; owner = entries[id].OwnerFormId)
            {
                if (!visited.Add(id) || !entries.ContainsKey(id))
                {
                    throw FormatRules.Fail("PD1102", "$.forms.ownerFormId", "The owner graph contains a cycle or a missing form.");
                }
            }
        }

        ValidateStructure(project, entries);

        void AddPath(string path, string extension)
        {
            CheckPath(path, extension);
            if (!paths.Add(path) || path.Equals(generation.OutputDirectory, StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith(generation.OutputDirectory + "/", StringComparison.OrdinalIgnoreCase))
            {
                throw FormatRules.Fail("PD1103", "$", $"Path '{path}' conflicts with another project path or the generated output directory.");
            }
        }
    }

    internal static void CheckPath(string path, string? extension)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 512 ||
            extension is not null && !path.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ||
            path.Split('/').Any(InvalidComponent))
        {
            throw FormatRules.Fail("PD1103", "$", $"'{path}' is not a normalized project-relative path.");
        }
    }

    private static bool InvalidComponent(string part)
    {
        if (part.Length == 0 || part[^1] is '.' or ' ' || part.Any(ch => ch < ' ' || "<>:\"\\|?*".Contains(ch)))
        {
            return true;
        }
        string stem = part.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
            stem[^1] is >= '0' and <= '9' or '¹' or '²' or '³';
    }

    private static string? Optional(ObjectFields fields, string name) =>
        fields[name].ValueKind == JsonValueKind.Null ? null : fields.Text(name);

    private static T ReadEnum<T>(ObjectFields fields, string name) where T : struct, Enum =>
        Enum.TryParse<T>(fields.Text(name), out T value) && value.ToString() == fields.Text(name)
            ? value : throw FormatRules.Fail("PD1102", "$." + name, "Unknown enum value.");
}
