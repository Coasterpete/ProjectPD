using System.Security.Cryptography;
using System.Text.Json;
using PD.Designer;
using PD.Serialization;

namespace PD.Designer.App;

internal sealed class DocumentFiles(DesignDocumentCodec codec)
{
    internal (DesignDocument Document, string Fingerprint) Open(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var document = codec.Read(stream);
        stream.Position = 0;
        return (document, Convert.ToHexString(SHA256.HashData(stream)));
    }

    internal string ContentIdentity(DesignDocument document)
    {
        using var stream = new MemoryStream();
        codec.Write(stream, document);
        return Convert.ToHexString(SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length))));
    }

    internal static bool IsLegacy(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > FormatRules.MaximumBytes) { throw new IOException("The form is too large."); }
        using var json = JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = FormatRules.MaximumJsonDepth });
        return json.RootElement.GetProperty("version").GetInt32() < 7;
    }

    internal string Save(string path, DesignDocument document, string? expected)
    {
        path = Path.GetFullPath(path);
        string pending = Path.Combine(Path.GetDirectoryName(path)!, $".pd-save-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                codec.Write(output, document, DesignDocumentFormatVersion.Version7);
                output.Flush(flushToDisk: true);
            }
            string identity = FilePublication.Fingerprint(pending)!;
            FilePublication.Replace(pending, path, expected);
            return identity;
        }
        finally
        {
            if (File.Exists(pending)) { File.Delete(pending); }
        }
    }
}

internal static class FilePublication
{
    internal static string? Fingerprint(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static void Replace(string pending, string path, string? expected)
    {
        if (Fingerprint(path) != expected)
        {
            throw new IOException($"'{path}' changed externally. Reopen it or choose another destination.");
        }
        if (expected is null)
        {
            File.Move(pending, path, overwrite: false);
            return;
        }

        string backup = Path.Combine(Path.GetDirectoryName(path)!, $".pd-recovery-{Guid.NewGuid():N}.bak");
        try
        {
            File.Replace(pending, path, backup);
            if (Fingerprint(backup) != expected)
            {
                throw new IOException($"'{path}' was replaced concurrently. The intervening version is preserved at '{backup}'.");
            }
        }
        catch (IOException error) when (File.Exists(backup))
        {
            throw new IOException($"Could not confirm publication of '{path}'. Recovery copy: '{backup}'. {error.Message}", error);
        }
        File.Delete(backup);
    }

    internal static void WriteNew(string path, ReadOnlySpan<byte> contents)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(contents);
        stream.Flush(flushToDisk: true);
    }
}
