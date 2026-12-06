using System.Collections.Immutable;
using PD.Serialization;
using PD.Serialization.CSharp;
using static PD.Serialization.CSharp.CSharpFormGenerator;

namespace PD.Designer.App;

/// <summary>
/// Turns a single form into Avalonia C#. Generated files are published through their ownership manifest, so regeneration
/// replaces only files that PD Designer wrote. The developer-owned scaffold (project file, Program.cs, App.cs and the
/// handwritten partial class) is written once, into an empty folder, and never changed afterwards.
/// </summary>
internal sealed class ProjectExporter(DesignControlRegistry registry, DocumentFiles documents)
{
    private readonly CSharpFormGenerator _generator = new(registry);

    internal CSharpFormOutput Generate(DesignDocument document, string nameSpace, string? stem = null,
        CSharpFormSourceStyle style = CSharpFormSourceStyle.Readable, DesignDocument? library = null) =>
        _generator.GenerateForm(document, new(nameSpace, stem) { SourceStyle = style }, library);

    /// <summary>The generated source of a form inside an authored project, as the project export writes it.</summary>
    internal CSharpFormOutput Inspect(DesignDocument document, string nameSpace, CSharpFormSourceStyle style,
        DesignDocument? library, bool hosted) => _generator.GenerateForm(document,
            new(nameSpace, hosted ? $"Form_{document.Id:N}" : null) { SourceStyle = style }, library, standalone: !hosted);

    /// <summary>Regenerates the generated files of a form in an existing application folder.</summary>
    internal CSharpFormOutput ExportForm(string directory, DesignDocument document, string nameSpace,
        CSharpFormSourceStyle style = CSharpFormSourceStyle.Readable)
    {
        string stem = GeneratedPublication.InstalledStem(directory, document.Id) ?? DefaultFileStem(document);
        var output = Generate(document, nameSpace, stem, style);
        GeneratedPublication.Publish(directory, document.Id, stem, output.Files);
        return output;
    }

    /// <summary>
    /// Creates a complete Avalonia application in an empty folder: the generated form files, the developer-owned scaffold
    /// and a copy of the design document, which later exports regenerate from.
    /// </summary>
    internal CreatedApplication CreateProject(string directory, DesignDocument document, string nameSpace,
        CSharpFormSourceStyle style = CSharpFormSourceStyle.Readable)
    {
        directory = GeneratedPublication.RequireRoot(directory);
        if (Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new IOException("Creating an application requires an empty folder. Use Export generated C# for an existing application.");
        }
        string stem = DefaultFileStem(document);
        var output = Generate(document, nameSpace, stem, style);
        string projectFile = CSharpProjectScaffold.ProjectFileName(Path.GetFileName(directory));
        string sourceNamespace = SourceNamespace(nameSpace, style == CSharpFormSourceStyle.Readable);
        var scaffold = CSharpProjectScaffold.ForForm(sourceNamespace, projectFile, stem, document.Id, output,
            !document.Features.Bindings.IsEmpty);
        string designPath = GeneratedPublication.SafePath(directory, stem + DesignDocumentCodec.FileExtension);
        GeneratedPublication.Publish(directory, document.Id, stem, output.Files);
        WriteNew(directory, scaffold);
        string fingerprint = documents.Save(designPath, document, expected: null);
        return new(Path.Combine(directory, projectFile), designPath, fingerprint, output, [.. scaffold.Select(file => file.RelativePath)]);
    }

    /// <summary>Writes developer-owned files that do not exist yet. Existing files are never replaced.</summary>
    internal static ImmutableArray<string> WriteNew(string directory, IEnumerable<CSharpOutputFile> files)
    {
        var written = ImmutableArray.CreateBuilder<string>();
        foreach (var file in files)
        {
            string destination = GeneratedPublication.SafePath(directory, file.RelativePath);
            if (File.Exists(destination) || Directory.Exists(destination)) { continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            FilePublication.WriteNew(destination, file.Bytes.AsSpan());
            written.Add(file.RelativePath);
        }
        return written.ToImmutable();
    }

    internal sealed record CreatedApplication(string ProjectPath, string DesignPath, string Fingerprint, CSharpFormOutput Output,
        ImmutableArray<string> DeveloperFiles);
}
