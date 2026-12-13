using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Platform.Storage;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private static readonly FilePickerFileType Libraries = new("PDV component library") { Patterns = ["*.pdcomponents"] };
    private sealed record LibraryFile(string Format, int Schema, string Version, Guid SourceProject,
        byte[][] Documents, DesignComponentInstance[] Instances, DesignNavigation[] Actions);
    private static readonly JsonSerializerOptions LibraryOptions = new()
    {
        AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    private const int MaxLibrarySize = 64 * 1024 * 1024;

    private async Task ExportComponents()
    {
        if (_project is not { } project) { return; }
        var version = await Prompt("Component library", "Library version", "1.0.0");
        if (version == null) { return; }
        var path = await PickSave("Create component library", Libraries, "Components", "pdcomponents");
        if (path == null) { return; }
        byte[] bytes = CreateLibrary(project, version);
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        output.Write(bytes);
        Report($"Created library {version} in {path}.");
    }

    internal byte[] CreateLibrary(ApplicationProjectFiles.Project project, string version)
    {
        SyncProject(project);
        var p = project.Manifest;
        DesignProjectCodec.ValidateLinks(p, project.Documents);
        var codec = new DesignDocumentCodec(_registry, _assets);
        var members = p.Forms.Where(f => f.ViewKind == DesignViewKind.Component).Select(f => f.FormId).ToHashSet();
        if (!Version.TryParse(version, out _) || members.Count == 0) { throw new IOException("Enter a numeric version and create a component first."); }
        var routes = p.Navigation.Where(n => members.Contains(n.SourceFormId)).ToArray();
        if (routes.Any(n => n.DestinationId != null)) { throw new IOException("Disconnect project-specific page destinations before exporting components."); }
        var forms = new List<byte[]>();
        foreach (Guid id in members.Order())
        {
            var doc = DesignApplicationFeatures.WithLibrary(project.Documents[id], project.Library);
            doc = doc with { Features = doc.Features with { SharedResourceIds = [] } };
            foreach (var entry in doc.ResourceLibrary.Values)
            {
                foreach (var hash in DesignResourceSemantics.AssetHashes(entry))
                {
                    if (!doc.AssetLicenses.TryGetValue(hash, out var license) || !license.AllowRedistribution || string.IsNullOrWhiteSpace(license.Notice))
                    { throw new IOException($"Provide a redistribution grant and notice for {entry.Name}."); }
                }
            }
            using var stream = new MemoryStream();
            codec.Write(stream, doc, DesignDocumentFormatVersion.Version7);
            forms.Add(stream.ToArray());
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new LibraryFile("ProjectPD.Components", 1, version, p.Id,
            [.. forms], [.. p.Components.Where(c => members.Contains(c.FormId))], routes), LibraryOptions);
        if (bytes.Length > MaxLibrarySize) { throw new IOException("Library exceeds 64 MiB."); }
        return bytes;
    }

    private async Task ImportComponents()
    {
        if (_project is not { } project || await PickFile("Import component library", [Libraries]) is not string path) { return; }
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxLibrarySize) { throw new IOException("Library exceeds 64 MiB."); }
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        var version = AddLibrary(project, bytes);
        Report($"Imported component library {version}. Save the project to keep the new definitions.");
    }

    internal string AddLibrary(ApplicationProjectFiles.Project project, byte[] bytes)
    {
        LibraryFile? file;
        try { file = JsonSerializer.Deserialize<LibraryFile>(bytes, LibraryOptions); }
        catch (JsonException e) { throw new IOException("Invalid component library.", e); }
        if (file is not { Format: "ProjectPD.Components", Schema: 1, Documents.Length: > 0 and <= 256 } ||
            !Version.TryParse(file.Version, out _) || file.SourceProject == Guid.Empty)
        { throw new IOException("Unknown library version or invalid component count."); }
        SyncProject(project);
        var docs = new Dictionary<Guid, DesignDocument>(project.Documents);
        var codec = new DesignDocumentCodec(_registry, _assets);
        var additions = new List<DesignProjectForm>();
        var ids = new HashSet<Guid>();
        foreach (var data in file.Documents)
        {
            using var input = new MemoryStream(data ?? throw new IOException("Missing component."));
            var doc = codec.Read(input);
            if (doc.Window.Content is { } root)
            {
                var metadata = root.Metadata.SetItem("studio.libraryVersion", file.Version)
                    .SetItem("studio.libraryProject", file.SourceProject.ToString("D"));
                doc = doc with { Window = doc.Window with { Content = root with { Metadata = metadata } } };
            }
            if (!docs.TryAdd(doc.Id, doc)) { throw new IOException($"Conflicting definition {doc.Window.Name}. No definitions replaced."); }
            ids.Add(doc.Id);
            additions.Add(new(doc.Id, doc.Window.Name, $"Forms/{doc.Id:N}.pdform") { ViewKind = DesignViewKind.Component });
        }
        if (file.Instances.Any(c => c == null || !ids.Contains(c.FormId) || !ids.Contains(c.DefinitionId) ||
                c.Overrides.Any(v => v == null)) ||
            file.Actions.Any(a => a == null || !ids.Contains(a.SourceFormId) || a.DestinationId != null))
        { throw new IOException("Library links must stay inside the component library."); }
        var p = project.Manifest;
        var candidate = p with
        {
            Forms = p.Forms.AddRange(additions), Components = p.Components.AddRange(file.Instances),
            Navigation = p.Navigation.AddRange(file.Actions)
        };
        ApplicationProjectFiles.ValidateNames(candidate, docs);
        DesignProjectCodec.ValidateLinks(candidate, docs);
        using var check = new MemoryStream();
        new DesignProjectCodec().Write(check, candidate);
        _ = new CSharpApplicationGenerator(_registry).Generate(candidate, docs, project.Library);
        foreach (var id in ids)
        {
            project.Documents.Add(id, docs[id]);
            project.Hashes.Add(id, null);
        }
        project.Manifest = candidate;
        _projectDirty = true;
        RefreshForms();
        _refreshing = true;
        try { _forms.SelectedItem = candidate.Forms.Single(f => f.FormId == _session.Document.Id); }
        finally { _refreshing = false; }
        MarkActive(_session.Document.Id);
        _sourcePending = true;
        if (_code.IsEffectivelyVisible && _code.IsLoaded) { EnsureSource(); }
        Refresh();
        return file.Version;
    }
}
