using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal static class DesignerBenchmarks
{
    internal static void Run(string path, bool authoringOnly = false, bool editsOnly = false, bool forceFull = false,
        bool recoveryOnly = false)
    {
        string columns = "elements,workload,samples,first_ms,p50_ms,p95_ms,p99_ms,managed_bytes_per_operation";
        if (editsOnly) { columns += ",authored_visuals,measure_calls,arrange_calls,text_layouts,recordings,inspector_rebuilds,full_candidates,recoveries"; }
        File.WriteAllText(path, columns + "\n");
        var dispatcher = new BenchmarkDispatcher();
        var appearance = new DesignerAppearance();
        var services = new DesignerPreviewServices(appearance.Text, appearance.Theme);
        var registry = DesignControlRegistry.CreateBuiltIn();
        var codec = new DesignDocumentCodec(registry, appearance.Assets);
        var generator = new CSharpFormGenerator(registry);
        var empty = ImmutableDictionary<string, DesignValue>.Empty;

        foreach (int size in new[] { 100, 1000, 5000 })
        {
            Measure(size, "construct_document", () => GC.KeepAlive(BuildDocument(size)));
            DesignDocument document = BuildDocument(size);
            if (authoringOnly)
            {
                Measure(size, "serialize_validated_document", () => codec.Write(Stream.Null, document));
                byte[] data = Pack(codec, document);
                Measure(size, "parse_json", () => JsonDocument.Parse(data).Dispose());
                Measure(size, "validate_model_and_properties", () => FormatRules.ValidateModel(document, registry));
                Measure(size, "read_validate_document", () =>
                {
                    using var stream = new MemoryStream(data, writable: false);
                    GC.KeepAlive(codec.Read(stream));
                });
                var image = ((DesignLiteral<PD.Rendering.Images.RasterImage>)appearance.CreateResources()["sample-image"]).Value;
                Measure(size, "decode_reference_png", () => GC.KeepAlive(appearance.Assets.Images.DecodeForAuthoring(image.EncodedSource)));
                Measure(size, "generate_csharp", () => GC.KeepAlive(generator.Generate(document, new("Benchmarks"))));
                var bundle = generator.Generate(document, new("Benchmarks"));
                var directory = Directory.CreateTempSubdirectory("pd-publication-benchmark-");
                try
                {
                    int iteration = 0;
                    Measure(size, "publish_bundle_to_disk", () =>
                    {
                        // A fresh subdirectory measures publication without hiding it behind unchanged hashes.
                        var target = directory.CreateSubdirectory($"run{++iteration}");
                        GeneratedPublication.Publish(target.FullName, document.Id, document.Window.Name, bundle.Files);
                    });
                }
                finally { directory.Delete(recursive: true); }
                Measure(size, "realize_document", () =>
                {
                    using var candidate = new DesignerSession(dispatcher, registry, document, services);
                });
                continue;
            }
            Measure(size, "realize_document", () =>
            {
                using var candidate = new DesignerSession(dispatcher, registry, document, services);
            });
            using var session = new DesignerSession(dispatcher, registry, document, services) { ForceFullRealization = forceFull };
            var surface = new DesignerSurface(session);
            var inspector = new PropertyGrid();
            var hierarchy = new TreeView();
            var shell = new StackPanel { Orientation = Orientation.Horizontal };
            shell.AddChild(new Border { Width = 740, Height = 550, Child = surface });
            var inspectPanel = new StackPanel { Width = 340 };
            shell.AddChild(inspectPanel);
            inspectPanel.AddChild(hierarchy);
            inspectPanel.AddChild(inspector);
            using var tree = new VisualTree(dispatcher) { Root = new ControlRoot { Content = shell, TextServices = appearance.Text } };
            using var input = new InputManager(tree);
            var viewport = new Size2D(1080, 550);
            tree.Update(viewport);
            Guid canvas = document.Window.Content!.Id;
            Guid first = document.Window.Content.Children[0].Element.Id;
            Guid last = document.Window.Content.Children[^1].Element.Id;
            bool toggle = false;
            Measure(size, "placement_and_shell_prepare", () =>
            {
                Require(session.TryApply(new DesignEdit.Place("pd.button", new(canvas, "children", size - 1), empty), out var error), error);
                tree.Update(viewport);
                Require(session.TryUndo(out error), error);
            });
            Measure(size, "select", () =>
            {
                toggle = !toggle;
                session.TrySelect([toggle ? first : last]);
            });
            Measure(size, "move_commit_and_prepare", () =>
            {
                toggle = !toggle;
                Require(session.TryApply(new DesignEdit.SetProperty(first, "layout.canvas.left", new DesignLiteral<double>(toggle ? 20 : 22)), out var error), error);
                tree.Update(viewport);
            });
            Measure(size, "resize_commit_and_prepare", () =>
            {
                toggle = !toggle;
                Require(session.TryApply(new DesignEdit.SetProperty(first, "width", new DesignLiteral<double?>(toggle ? 68 : 70)), out var error), error);
                tree.Update(viewport);
            });
            Measure(size, "property_commit_inspector_and_prepare", () =>
            {
                toggle = !toggle;
                var source = session.Inspect(first);
                Require(source.TrySetLocalValue("text", toggle ? "Changed" : "Label", out var error), error);
                inspector.Source = session.Inspect(first);
                tree.Update(viewport);
            });
            Measure(size, "hierarchy_projection_and_prepare", () =>
            {
                var model = session.Document.Window.Content!;
                hierarchy.Items = [new(model.Id.ToString("N"), "Canvas",
                    [.. model.Children.Select(child => new TreeItem(child.Element.Id.ToString("N"), "TextBlock"))])];
                hierarchy.TrySetExpanded(model.Id.ToString("N"), true);
                hierarchy.SelectedId = first.ToString("N");
                tree.Update(viewport);
            });
            Measure(size, "undo_redo_and_prepare", () =>
            {
                Require(session.TryUndo(out var error), error);
                tree.Update(viewport);
                Require(session.TryRedo(out error), error);
                tree.Update(viewport);
            });
            Measure(size, "zoom_pan_and_prepare", () =>
            {
                toggle = !toggle;
                surface.View = toggle ? new(0.9, new(13, 12)) : new(1, new(24, 24));
                tree.Update(viewport);
            });
            Measure(size, "preview_design_switch_and_prepare", () =>
            {
                Require(surface.TrySetMode(DesignerMode.Preview, out var error), error);
                tree.Update(viewport);
                Require(surface.TrySetMode(DesignerMode.Design, out error), error);
                tree.Update(viewport);
            });
            if (recoveryOnly)
            {
                bool inject = false;
                Measure(size, "rejected_edit_and_recovery", () =>
                {
                    inject = true;
                    var committed = session.Document;
                    bool accepted = session.TryApply(new DesignEdit.SetProperty(first, "text", new DesignLiteral<string>("Rejected")),
                        out var error);
                    Require(!accepted && !inject && ReferenceEquals(committed, session.Document) &&
                        error?.Contains("Injected publication failure", StringComparison.Ordinal) == true, error);
                    tree.Update(viewport);
                }, stage =>
                {
                    if (!inject || stage != "publication") { return; }
                    inject = false;
                    throw new InvalidOperationException("Injected publication failure");
                });
            }
        }
        File.AppendAllText(path, $"# {RuntimeInformation.ProcessArchitecture}, {RuntimeInformation.FrameworkDescription}, 1080x550 logical, dispatcher-side CPU preparation\n");

        void Measure(int elementCount, string name, Action action, Action<string>? probe = null)
        {
            if (recoveryOnly && probe is null) { return; }
            if (!recoveryOnly && editsOnly && name is not ("realize_document" or "placement_and_shell_prepare" or "move_commit_and_prepare"
                or "resize_commit_and_prepare" or "property_commit_inspector_and_prepare")) { return; }
            int count = elementCount >= 5000 ? 5 : elementCount >= 1000 ? 10 : 25;
            var warmup = probe is null ? null : new RealizationDiagnostics { Probe = probe };
            double first = Sample(warmup);
            for (int i = 0; i < (elementCount >= 5000 ? 1 : 3); i++) { Sample(warmup); }
            var times = new double[count];
            long bytes = 0;
            var metrics = editsOnly ? new RealizationDiagnostics { Probe = probe } : null;
            for (int i = 0; i < times.Length; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                times[i] = Sample(metrics);
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            Array.Sort(times);
            string line = string.Create(CultureInfo.InvariantCulture,
                $"{elementCount},{name},{count},{first:F4},{Percentile(.5):F4},{Percentile(.95):F4},{Percentile(.99):F4},{bytes / (double)count:F0}");
            if (metrics is { } work)
            {
                line += string.Create(CultureInfo.InvariantCulture,
                    $",{work.Visuals / (double)count:F1},{work.Measures / (double)count:F1},{work.Arranges / (double)count:F1},{work.TextLayouts / (double)count:F1},{work.Recordings / (double)count:F1},{work.InspectorRebuilds / (double)count:F1},{work.FullCandidates / (double)count:F1},{work.Recoveries / (double)count:F1}");
            }
            File.AppendAllText(path, line + "\n");

            double Percentile(double p) => times[(int)Math.Ceiling(times.Length * p) - 1];

            double Sample(RealizationDiagnostics? diagnostics)
            {
                RealizationDiagnostics.Current = diagnostics;
                try
                {
                    long start = Stopwatch.GetTimestamp();
                    action();
                    return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                finally { RealizationDiagnostics.Current = null; }
            }
        }
    }

    private static byte[] Pack(DesignDocumentCodec codec, DesignDocument document)
    {
        using var stream = new MemoryStream();
        codec.Write(stream, document);
        return stream.ToArray();
    }

    private static DesignDocument BuildDocument(int count)
    {
        var none = ImmutableDictionary<string, DesignValue>.Empty;
        var children = ImmutableArray.CreateBuilder<DesignChild>(count - 1);
        for (int index = 0; index < count - 1; index++)
        {
            var properties = none
                .Add("layout.canvas.left", new DesignLiteral<double>(12 + index % 15 * 48))
                .Add("layout.canvas.top", new DesignLiteral<double>(12 + index % 25 * 20))
                .Add("text", new DesignLiteral<string>("Label"));
            children.Add(new("children", new(Guid.NewGuid(), "pd.text-block", null, [], properties,
                ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, string>.Empty), none));
        }
        var root = new DesignElement(Guid.NewGuid(), "pd.canvas", null, children.MoveToImmutable(), none,
            ImmutableDictionary<string, string>.Empty, ImmutableDictionary<string, string>.Empty);
        return new(Guid.NewGuid(), new(Guid.NewGuid(), "MainWindow", new(740, 550), root, none), none);
    }

    private static void Require(bool accepted, string? message)
    {
        if (!accepted) { throw new InvalidOperationException(message ?? "The designer benchmark operation was rejected."); }
    }

    private sealed class BenchmarkDispatcher : IPlatformDispatcher
    {
        public bool CheckAccess() => true;
        public void Post(Action callback) => callback();
        public void Run() => throw new NotSupportedException();
        public void RequestStop() => throw new NotSupportedException();
    }
}
