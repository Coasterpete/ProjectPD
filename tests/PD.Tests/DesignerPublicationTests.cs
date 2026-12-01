using System.Collections.Immutable;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Designer;
using PD.Designer.App;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Tests;

[TestClass]
public sealed class DesignerPublicationTests
{
    [TestMethod]
    public void SaveProtectsExternalChangesAndLeavesOriginalOnValidationFailure()
    {
        var directory = Directory.CreateTempSubdirectory("pd-save-test-");
        try
        {
            string path = Path.Combine(directory.FullName, "MainWindow.pdform");
            var files = new DocumentFiles(new(DesignControlRegistry.CreateBuiltIn()));
            var authored = CreateDocument();
            string hash = files.Save(path, authored, null);
            byte[] original = File.ReadAllBytes(path);
            Assert.ThrowsExactly<DesignAuthoringException>(() => files.Save(path, authored with { Id = Guid.Empty }, hash));
            CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
            Assert.AreEqual(hash, files.Open(path).Fingerprint);

            File.AppendAllText(path, "\n");
            byte[] external = File.ReadAllBytes(path);
            Assert.ThrowsExactly<IOException>(() => files.Save(path, authored, hash));
            CollectionAssert.AreEqual(external, File.ReadAllBytes(path));
        }
        finally { directory.Delete(recursive: true); }
    }

    [TestMethod]
    public void RegenerationProtectsHandwrittenAndModifiedGeneratedFiles()
    {
        var directory = Directory.CreateTempSubdirectory("pd-publish-test-");
        try
        {
            var registry = DesignControlRegistry.CreateBuiltIn();
            var exporter = new ProjectExporter(registry, new(new(registry)));
            var document = CreateDocument();
            string path = Path.Combine(directory.FullName, "MainWindow.g.cs");
            string codeBehind = Path.Combine(directory.FullName, "MainWindow.cs");
            File.WriteAllText(codeBehind, "Handwritten content");
            byte[] handwritten = File.ReadAllBytes(codeBehind);

            exporter.ExportForm(directory.FullName, document, "Fixture");
            byte[] first = File.ReadAllBytes(path);
            var updated = document with { Window = document.Window with { ClientSize = new(640, 480) } };
            exporter.ExportForm(directory.FullName, updated, "Fixture");
            byte[] second = File.ReadAllBytes(path);
            Assert.IsFalse(first.AsSpan().SequenceEqual(second));
            CollectionAssert.AreEqual(handwritten, File.ReadAllBytes(codeBehind));
            File.AppendAllText(path, "// manual edit");
            byte[] edited = File.ReadAllBytes(path);
            Assert.ThrowsExactly<IOException>(() => exporter.ExportForm(directory.FullName, document, "Fixture"));
            CollectionAssert.AreEqual(edited, File.ReadAllBytes(path));
            CollectionAssert.AreEqual(handwritten, File.ReadAllBytes(codeBehind));
        }
        finally { directory.Delete(recursive: true); }
    }

    [TestMethod]
    public void OwnershipRejectsTraversalAndUnfinishedPublication()
    {
        var directory = Directory.CreateTempSubdirectory("pd-conflict-test-");
        try
        {
            Guid document = Guid.NewGuid();
            string outside = $"{Guid.NewGuid():N}.cs";
            var files = ImmutableArray.Create(new CSharpOutputFile("../" + outside, [.. Encoding.UTF8.GetBytes("No")]));
            Assert.ThrowsExactly<IOException>(() => GeneratedPublication.Publish(directory.FullName, document, "MainWindow", files));
            Assert.IsFalse(File.Exists(Path.Combine(directory.Parent!.FullName, outside)));
            DirectoryInfo marker = directory.CreateSubdirectory($"_pd/{document:N}");
            File.WriteAllText(Path.Combine(marker.FullName, "publication.pending"), "{}");
            Assert.ThrowsExactly<IOException>(() => GeneratedPublication.Publish(directory.FullName, document, "MainWindow", [
                new("MainWindow.g.cs", [.. Encoding.UTF8.GetBytes("// generated")])
            ]));
            Assert.IsFalse(File.Exists(Path.Combine(directory.FullName, "MainWindow.g.cs")));
        }
        finally { directory.Delete(recursive: true); }
    }

    private static DesignDocument CreateDocument() =>
        new(Guid.NewGuid(), new(Guid.NewGuid(), "MainWindow", new(740, 550), null,
            ImmutableDictionary<string, DesignValue>.Empty), ImmutableDictionary<string, DesignValue>.Empty);
}
