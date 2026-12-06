using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

/// <summary>
/// Publishes generated C# and asset files. An ownership manifest in <c>_pd/</c> records the hash of every file that PD
/// Designer wrote; a file is replaced only while it still has the recorded bytes, and files without an ownership entry
/// are never overwritten. Version 2 manifests record Avalonia output. Version 1 manifests belong to exports for the
/// legacy ProjectPD runtime, which PD Designer leaves unchanged.
/// </summary>
internal static class GeneratedPublication
{
    private const int ManifestVersion = 2;
    private const int LegacyManifestVersion = 1;

    private sealed record Manifest(int Version, Guid Document, string Stem, SortedDictionary<string, string> Files);

    /// <summary>Thrown for a folder whose generated files target the legacy ProjectPD runtime.</summary>
    internal sealed class LegacyExportException(string message) : IOException(message);

    internal static string? InstalledStem(string directory, Guid document)
    {
        string root = RequireRoot(directory);
        string? existing = FilePublication.Fingerprint(SafePath(root, ManifestPath(document)));
        return existing is null ? null : ReadManifest(SafePath(root, ManifestPath(document)), document).Stem;
    }

    internal static void Publish(string directory, Guid document, string stem, ImmutableArray<CSharpOutputFile> files)
        => PublishBundle(directory, document, stem, files, project: false);

    internal static void PublishProject(string directory, Guid project, ImmutableArray<CSharpOutputFile> files)
        => PublishBundle(directory, project, "ProjectForms", files, project: true);

    private static void PublishBundle(string directory, Guid document, string stem, ImmutableArray<CSharpOutputFile> files,
        bool project)
    {
        string root = RequireRoot(directory);
        string manifestPath = SafePath(root, project ? $"_pd/{document:N}/project-outputs.json" : ManifestPath(document));
        string journal = SafePath(root, $"_pd/{document:N}/publication.pending");
        if (File.Exists(journal))
        {
            throw new IOException($"An incomplete export needs recovery. Inspect '{journal}' and its recorded staging folder before retrying.");
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            string destination = SafePath(root, file.RelativePath);
            if (Directory.Exists(destination)) { throw new IOException($"A directory occupies generated path '{file.RelativePath}'."); }
            RequireOwnedPath(file.RelativePath, document, stem, project);
            if (!paths.Add(file.RelativePath)) { throw new IOException($"Generated paths collide at '{file.RelativePath}'."); }
            next.Add(file.RelativePath, Convert.ToHexString(SHA256.HashData(file.Bytes.AsSpan())));
        }
        if (!next.ContainsKey(stem + ".g.cs")) { throw new IOException("The output bundle has no generated form source."); }
        string? manifestHash = FilePublication.Fingerprint(manifestPath);
        var previous = manifestHash is null ? null : ReadManifest(manifestPath, document, project);
        if (previous is not null && previous.Stem != stem) { throw new IOException("The existing generated form has a different file stem."); }

        foreach (var entry in previous?.Files ?? [])
        {
            string file = SafePath(root, entry.Key);
            string? actual = FilePublication.Fingerprint(file);
            if (actual != entry.Value)
            {
                throw new IOException($"Generated output '{entry.Key}' is missing or was edited. Restore the recorded output or export to a new folder.");
            }
            if (entry.Key == stem + ".g.cs")
            {
                using var reader = new StreamReader(file);
                if (reader.ReadLine() != CSharpFormGenerator.GeneratedNotice)
                {
                    throw new IOException($"'{entry.Key}' has no ProjectPD generated-file notice.");
                }
            }
        }
        foreach (var entry in next)
        {
            if (previous?.Files.ContainsKey(entry.Key) != true && File.Exists(SafePath(root, entry.Key)))
            {
                throw new IOException($"'{entry.Key}' already exists without a matching ProjectPD ownership entry.");
            }
        }
        if (project && previous is not null)
        {
            foreach (var entry in previous.Files) { next.TryAdd(entry.Key, entry.Value); }
        }
        if (previous is not null && next.SequenceEqual(previous.Files)) { return; }

        string staging = $"_pd/{document:N}/stage-{Guid.NewGuid():N}";
        Directory.CreateDirectory(SafePath(root, staging));
        var changed = files.Where(file => previous?.Files.GetValueOrDefault(file.RelativePath) != next[file.RelativePath]).ToArray();
        string[] obsolete = previous?.Files.Keys.Where(path => !next.ContainsKey(path)).ToArray() ?? [];
        string pendingManifest = SafePath(root, staging + "/outputs.json");
        for (int index = 0; index < changed.Length; index++)
        {
            FilePublication.WriteNew(SafePath(root, $"{staging}/{index}.new"), changed[index].Bytes.AsSpan());
        }
        FilePublication.WriteNew(pendingManifest, JsonSerializer.SerializeToUtf8Bytes(new Manifest(ManifestVersion, document, stem, next)));
        FilePublication.WriteNew(journal, JsonSerializer.SerializeToUtf8Bytes(new
        {
            staging, previous, next, writes = changed.Select(x => x.RelativePath), obsolete
        }));

        for (int index = 0; index < changed.Length; index++)
        {
            string relative = changed[index].RelativePath;
            string destination = SafePath(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            FilePublication.Replace(SafePath(root, $"{staging}/{index}.new"), SafePath(root, relative),
                previous?.Files.GetValueOrDefault(relative));
        }
        for (int index = 0; index < obsolete.Length; index++)
        {
            string relative = obsolete[index];
            string removed = SafePath(root, $"{staging}/{index}.old");
            File.Move(SafePath(root, relative), removed);
            if (FilePublication.Fingerprint(removed) != previous!.Files[relative])
            {
                throw new IOException($"'{relative}' changed during export. The intervening bytes remain at '{removed}'.");
            }
        }
        foreach (var entry in next)
        {
            if (FilePublication.Fingerprint(SafePath(root, entry.Key)) != entry.Value)
            {
                throw new IOException($"'{entry.Key}' changed before the generation manifest could be published.");
            }
        }
        FilePublication.Replace(pendingManifest, manifestPath, manifestHash);
        File.Delete(journal);
        for (int index = 0; index < obsolete.Length; index++) { File.Delete(SafePath(root, $"{staging}/{index}.old")); }
        Directory.Delete(SafePath(root, staging));
    }

    internal static string RequireRoot(string directory)
    {
        string root = Path.GetFullPath(directory);
        if (!Directory.Exists(root) || root.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(Path.GetPathRoot(root)!).DriveType != DriveType.Fixed)
        {
            throw new IOException("Choose an existing folder on a fixed local drive.");
        }
        for (DirectoryInfo? entry = new(root); entry is not null; entry = entry.Parent)
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException($"A reparse point is outside the publication contract: '{entry.FullName}'.");
            }
        }
        return root;
    }

    internal static string SafePath(string root, string relative)
    {
        const string reserved = "<>:\"\\|?*";
        if (relative.Length == 0 || relative.StartsWith('/') || relative.Any(c => c < ' ' || reserved.Contains(c)))
        {
            throw new IOException($"Invalid generated relative path '{relative}'.");
        }
        string current = root;
        string[] parts = relative.Split('/');
        for (int index = 0; index < parts.Length; index++)
        {
            string part = parts[index];
            if (part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') ||
                !CSharpFormGenerator.IsFileStem(part.Split('.')[0]))
            {
                throw new IOException($"Unsafe path component in '{relative}'.");
            }
            current = Path.Combine(current, part);
            try
            {
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException($"A generated path crosses a reparse point: '{current}'.");
                }
                if (index < parts.Length - 1 && (attributes & FileAttributes.Directory) == 0)
                {
                    throw new IOException($"A file blocks a generated output directory: '{current}'.");
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return current;
    }

    private static string ManifestPath(Guid document) => $"_pd/{document:N}/outputs.json";

    private static Manifest ReadManifest(string path, Guid id, bool project = false)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > 1024 * 1024) { throw new IOException($"Ownership manifest exceeds its size limit: '{path}'."); }
        using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = 4 });
        var obj = new ObjectFields(json.RootElement, path, "Version Document Stem Files");
        var stem = obj.Text("Stem");
        int version = obj["Version"].GetInt32();
        if (version == LegacyManifestVersion && obj.Guid("Document") == id)
        {
            throw new LegacyExportException("This folder contains C# exported for the legacy ProjectPD runtime. PD Designer leaves " +
                "it unchanged. Export to a new, empty folder to create the Avalonia application, then move your handwritten " +
                "code into it.");
        }
        if (version != ManifestVersion || obj.Guid("Document") != id || !CSharpFormGenerator.IsFileStem(stem))
        {
            throw new IOException($"Ownership could not be established from '{path}'.");
        }
        var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in FormatRules.Map(obj["Files"], path))
        {
            RequireOwnedPath(entry.Name, id, stem, project);
            string fingerprint = FormatRules.ReadText(entry.Value, path);
            if (fingerprint.Length != 64 || fingerprint.Any(ch => !char.IsAsciiHexDigitUpper(ch)) ||
                !paths.Add(entry.Name))
            {
                throw new IOException($"Invalid output ownership entry '{entry.Name}'.");
            }
            sorted.Add(entry.Name, fingerprint);
        }
        if (!sorted.ContainsKey(stem + ".g.cs")) { throw new IOException("The ownership manifest has no generated form source."); }
        return new(ManifestVersion, id, stem, sorted);
    }

    private static void RequireOwnedPath(string path, Guid id, string stem, bool project = false)
    {
        if (project)
        {
            if (path is "ProjectForms.g.cs" or "ProjectAssets.props") { return; }
            if (path.StartsWith("Form_", StringComparison.Ordinal) && path.EndsWith(".g.cs", StringComparison.Ordinal) &&
                Guid.TryParseExact(path[5..^5], "N", out _)) { return; }
            if (path.StartsWith("_pd/", StringComparison.Ordinal) && path.Length > 37 && path[36] == '/' &&
                Guid.TryParseExact(path.AsSpan(4, 32), "N", out var form))
            {
                RequireOwnedPath(path, form, "Form_" + form.ToString("N"));
                return;
            }
            throw new IOException($"Unexpected generated project file '{path}'.");
        }
        string root = $"_pd/{id:N}/";
        if (path == stem + ".g.cs" || path == root + "form.props") { return; }
        if (path.StartsWith(root, StringComparison.Ordinal) && path.EndsWith(".svg.notice.txt", StringComparison.Ordinal))
        {
            var hash = path[root.Length..^15];
            if (hash.Length == 64 && hash.All(char.IsAsciiHexDigitLower)) { return; }
        }
        if (Hashed(root + "assets/", "png", "jpeg", "font", "license.txt") || Hashed(root + "fonts/", "ttf", "otf", "ttc")) { return; }
        throw new IOException($"Unexpected generated file '{path}' in the ownership manifest or export.");

        bool Hashed(string folder, params string[] extensions)
        {
            if (!path.StartsWith(folder, StringComparison.Ordinal)) { return false; }
            var name = path[folder.Length..].Split('.', 2);
            return name.Length == 2 && name[0].Length == 64 && name[0].All(char.IsAsciiHexDigitLower) && extensions.Contains(name[1]);
        }
    }
}
