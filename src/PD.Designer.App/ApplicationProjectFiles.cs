using System.Security.Cryptography;
using System.Text.Json;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal sealed class ApplicationProjectFiles(DesignDocumentCodec forms, CSharpApplicationGenerator generator)
{
    private readonly DesignProjectCodec _projects = new();
    private sealed record PendingFile(string Path, string Stage, string? Expected, string Next);
    private sealed record SaveJournal(int Version, string Manifest, PendingFile[] Files);

    internal sealed class Project(string path, DesignProjectDocument manifest, string? manifestHash, DesignDocument? library,
        Dictionary<Guid, DesignDocument> documents, Dictionary<Guid, string?> hashes)
    {
        internal string Path { get; } = path;
        internal DesignProjectDocument Manifest { get; set; } = manifest;
        internal string? ManifestHash { get; set; } = manifestHash;
        internal DesignDocument? Library { get; set; } = library;
        internal string? LibraryHash { get; set; }
        internal bool LibraryDirty { get; set; }
        internal Dictionary<Guid, DesignDocument> Documents { get; } = documents;
        internal Dictionary<Guid, string?> Hashes { get; } = hashes;
    }

    internal Project Open(string path)
    {
        path = Path.GetFullPath(path);
        string root = GeneratedPublication.RequireRoot(Path.GetDirectoryName(path)!);
        string manifestName = Path.GetFileName(path);
        path = Resolve(root, manifestName);
        Recover(root, manifestName);
        DesignProjectDocument manifest;
        string hash;
        using (var stream = File.OpenRead(path))
        {
            manifest = _projects.Read(stream);
            stream.Position = 0;
            hash = Convert.ToHexString(SHA256.HashData(stream));
        }
        DesignDocument? library = null;
        string? libraryHash = null;
        if (manifest.SharedLibraryPath is { } libraryPath)
        {
            using var stream = File.OpenRead(Resolve(root, libraryPath));
            library = forms.Read(stream);
            stream.Position = 0;
            libraryHash = Convert.ToHexString(SHA256.HashData(stream));
            if (library.Window.Content is not null || !library.Features.IsEmpty)
            {
                throw new IOException("The project library must be a resource-only form.");
            }
        }
        if (manifest.Generation.ExistingProjectPath is { } projectPath && !File.Exists(Resolve(root, projectPath)))
        {
            throw new IOException($"The target C# project '{projectPath}' could not be found.");
        }
        _ = Resolve(root, manifest.Generation.OutputDirectory);
        var documents = new Dictionary<Guid, DesignDocument>();
        var hashes = new Dictionary<Guid, string?>();
        foreach (var form in manifest.Forms)
        {
            using var stream = File.OpenRead(Resolve(root, form.RelativePath));
            var document = library is null ? forms.Read(stream) : forms.Read(stream, library);
            if (document.Id != form.FormId) { throw new IOException($"'{form.RelativePath}' has a different document identity."); }
            stream.Position = 0;
            documents.Add(document.Id, document);
            hashes.Add(document.Id, Convert.ToHexString(SHA256.HashData(stream)));
        }
        ValidateNames(manifest, documents);
        DesignProjectCodec.ValidateLinks(manifest, documents);
        return new(path, manifest, hash, library, documents, hashes) { LibraryHash = libraryHash };
    }

    internal void SaveAll(Project project, ISet<Guid> dirty, Action<int>? afterPublication = null)
    {
        string root = GeneratedPublication.RequireRoot(Path.GetDirectoryName(project.Path)!);
        string manifest = Path.GetFileName(project.Path);
        string journalPath = Resolve(root, JournalPath(manifest));
        if (File.Exists(journalPath)) { throw new IOException("Reopen the project to recover its interrupted Save All."); }
        ValidateNames(project.Manifest, project.Documents);
        DesignProjectCodec.ValidateLinks(project.Manifest, project.Documents);
        var writes = new List<(string Path, string? Expected, byte[] Bytes)>();
        using (var stream = new MemoryStream())
        {
            _projects.Write(stream, project.Manifest);
            byte[] bytes = stream.ToArray();
            writes.Add((manifest, project.ManifestHash, bytes));
        }
        foreach (var form in project.Manifest.Forms)
        {
            string? expected = project.Hashes[form.FormId];
            if (FilePublication.Fingerprint(Resolve(root, form.RelativePath)) != expected)
            {
                throw new IOException($"'{form.RelativePath}' changed outside Designer. Reopen the project before saving.");
            }
            if (expected is not null && !dirty.Contains(form.FormId)) { continue; }
            using var stream = new MemoryStream();
            if (project.Library is null) { forms.Write(stream, project.Documents[form.FormId], DesignDocumentFormatVersion.Version7); }
            else { forms.Write(stream, project.Documents[form.FormId], DesignDocumentFormatVersion.Version7, project.Library); }
            writes.Insert(writes.Count - 1, (form.RelativePath, expected, stream.ToArray()));
        }
        if (project.Manifest.SharedLibraryPath is { } libraryPath)
        {
            string? current = FilePublication.Fingerprint(Resolve(root, libraryPath));
            if (current != project.LibraryHash && (project.LibraryDirty || project.LibraryHash is not null))
            {
                throw new IOException("The shared library changed outside Designer. Reopen the project before saving.");
            }
            if (project.LibraryDirty)
            {
                using var stream = new MemoryStream();
                forms.Write(stream, project.Library!, FormatRules.LibraryVersion(project.Library!));
                writes.Insert(0, (libraryPath, project.LibraryHash, stream.ToArray()));
            }
        }
        string stage = $"ProjectPD-Save-{Guid.NewGuid():N}";
        var journal = new SaveJournal(1, manifest, [.. writes.Select((write, index) =>
            new PendingFile(write.Path, $"{stage}/{index}.new", write.Expected, Convert.ToHexString(SHA256.HashData(write.Bytes))))]);
        foreach (var item in journal.Files)
        {
            if (FilePublication.Fingerprint(Resolve(root, item.Path)) != item.Expected)
            {
                throw new IOException($"'{item.Path}' changed before Save All.");
            }
        }
        Directory.CreateDirectory(Resolve(root, stage));
        for (int index = 0; index < journal.Files.Length; index++)
        {
            FilePublication.WriteNew(Resolve(root, journal.Files[index].Stage), writes[index].Bytes);
        }
        FilePublication.WriteNew(journalPath, JsonSerializer.SerializeToUtf8Bytes(journal));
        Publish(root, journal, afterPublication);
        File.Delete(journalPath);
        Directory.Delete(Resolve(root, stage));
        project.ManifestHash = journal.Files[^1].Next;
        if (project.Manifest.SharedLibraryPath is { } sharedPath)
        {
            project.LibraryHash = FilePublication.Fingerprint(Resolve(root, sharedPath));
            project.LibraryDirty = false;
        }
        foreach (var form in project.Manifest.Forms)
        {
            if (journal.Files.FirstOrDefault(item => item.Path == form.RelativePath) is { } item)
            {
                project.Hashes[form.FormId] = item.Next;
            }
        }
    }

    internal CSharpProjectOutput Export(Project project)
    {
        string projectRoot = GeneratedPublication.RequireRoot(Path.GetDirectoryName(project.Path)!);
        string output = Resolve(projectRoot, project.Manifest.Generation.OutputDirectory);
        Directory.CreateDirectory(output);
        var files = generator.Generate(project.Manifest, project.Documents, project.Library);
        GeneratedPublication.PublishProject(output, project.Manifest.Id, files.Files);
        return files;
    }

    internal CSharpProjectOutput ExportApplication(Project project, string directory)
    {
        string root = GeneratedPublication.RequireRoot(directory);
        string output = Resolve(root, "Generated");
        Directory.CreateDirectory(output);
        var files = generator.Generate(project.Manifest, project.Documents, project.Library);
        GeneratedPublication.PublishProject(output, project.Manifest.Id, files.Files);
        return files;
    }

    internal string CreateApplication(Project project, string directory)
    {
        string root = GeneratedPublication.RequireRoot(directory);
        if (Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new IOException("Choose an empty folder for the new C# application.");
        }
        var output = ExportApplication(project, root);
        string projectName = CSharpProjectScaffold.ProjectFileName(project.Manifest.Name);
        string sourceNamespace = CSharpFormGenerator.SourceNamespace(project.Manifest.Namespace,
            project.Manifest.Generation.SourceStyle == DesignSourceStyle.Readable);
        ProjectExporter.WriteNew(root, CSharpProjectScaffold.ForProject(sourceNamespace, projectName, "Generated", output,
            id => $"Form_{id:N}.cs", id => !project.Documents[id].Features.Bindings.IsEmpty));
        return Resolve(root, projectName);
    }

    internal static string Resolve(string root, string relative)
    {
        DesignProjectCodec.CheckPath(relative, null);
        string current = root;
        var parts = relative.Split('/');
        for (int index = 0; index < parts.Length; index++)
        {
            current = Path.Combine(current, parts[index]);
            try
            {
                FileAttributes attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0 ||
                    index != parts.Length - 1 && (attributes & FileAttributes.Directory) == 0)
                {
                    throw new IOException($"Unsafe project path '{current}'.");
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return current;
    }

    private static string JournalPath(string manifest) => manifest + ".pending.json";

    private static void Recover(string root, string manifest)
    {
        string path = Resolve(root, JournalPath(manifest));
        if (!File.Exists(path)) { return; }
        using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024) { throw new IOException("The Save All recovery journal is too large."); }
        var journal = JsonSerializer.Deserialize<SaveJournal>(stream) ?? throw new IOException("Empty Save All recovery journal.");
        stream.Dispose();
        if (journal.Version != 1 || journal.Manifest != manifest || journal.Files is not { Length: > 0 and <= 258 } ||
            journal.Files[^1].Path != manifest)
        {
            throw new IOException("Invalid Save All recovery journal.");
        }
        string stage = journal.Files[0].Stage.Split('/')[0];
        if (!stage.StartsWith("ProjectPD-Save-", StringComparison.Ordinal) || !Guid.TryParseExact(stage[15..], "N", out _))
        {
            throw new IOException("Invalid Save All recovery folder.");
        }
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < journal.Files.Length; i++)
        {
            var item = journal.Files[i];
            if (!paths.Add(item.Path) || item.Stage != $"{stage}/{i}.new" || !ValidHash(item.Next) ||
                item.Expected is not null && !ValidHash(item.Expected) ||
                i != journal.Files.Length - 1 && !item.Path.EndsWith(".pdform", StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Invalid Save All recovery entry.");
            }
        }
        Publish(root, journal, null);
        File.Delete(path);
        string staging = Resolve(root, stage);
        if (Directory.Exists(staging) && !Directory.EnumerateFileSystemEntries(staging).Any()) { Directory.Delete(staging); }

        static bool ValidHash(string? hash) => hash is { Length: 64 } && hash.All(char.IsAsciiHexDigit);
    }

    private static void Publish(string root, SaveJournal journal, Action<int>? afterPublication)
    {
        foreach (PendingFile item in journal.Files)
        {
            string? current = FilePublication.Fingerprint(Resolve(root, item.Path));
            if (current == item.Next) { continue; }
            if (current != item.Expected || FilePublication.Fingerprint(Resolve(root, item.Stage)) != item.Next)
            {
                throw new IOException($"Cannot recover '{item.Path}'. Its bytes conflict with the Save All journal.");
            }
        }
        for (int index = 0; index < journal.Files.Length; index++)
        {
            PendingFile item = journal.Files[index];
            string destination = Resolve(root, item.Path);
            string pending = Resolve(root, item.Stage);
            if (FilePublication.Fingerprint(destination) == item.Next)
            {
                if (FilePublication.Fingerprint(pending) == item.Next) { File.Delete(pending); }
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            FilePublication.Replace(Resolve(root, item.Stage), Resolve(root, item.Path), item.Expected);
            afterPublication?.Invoke(index);
        }
    }

    internal static void ValidateNames(DesignProjectDocument project, IReadOnlyDictionary<Guid, DesignDocument> documents)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ProjectForms", "Startup" };
        var ids = new HashSet<Guid> { project.Id };
        foreach (var member in project.Forms)
        {
            if (!documents.TryGetValue(member.FormId, out var document) || !ids.Add(document.Id) ||
                !ids.Add(document.Window.Id) || !names.Add(document.Window.Name))
            {
                throw new IOException($"'{member.DisplayName}' has a conflicting document identity or generated type name.");
            }
        }
    }
}
