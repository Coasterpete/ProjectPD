using System.Diagnostics;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Controls;
using PD.Designer;
using PD.Designer.App;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Serialization;
using PD.Serialization.CSharp;
using static PD.Tests.AvaloniaDesignerTests;

namespace PD.Tests;

[TestClass]
[TestCategory("GeneratedIntegration")]
public sealed class GeneratedAvaloniaApplicationTests
{
    [TestMethod]
    [DataRow(CSharpFormSourceStyle.Readable)]
    [DataRow(CSharpFormSourceStyle.FullyQualified)]
    public async Task ExportedApplicationsBuildAndRunWithoutDesigner(CSharpFormSourceStyle style)
    {
        string repo = Repository();
        string root = Path.Combine(repo, "artifacts", "M8-Avalonia", "generated", $"{style}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string codecFixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "CurveReview.pdform");

        // The project and launcher run in separate build roots and a separate process.
        using var independent = new IndependentExport(root);
        var (standard, curves, multi, functions) = await HeadlessExports(root, codecFixture, style);
        foreach (var example in new[] { (standard, "standard"), (curves, "curve"), (multi, "multi"), (functions, "functions") })
        {
            bool needsProjectPD = example.Item2 != "standard";
            string exe = await independent.Build(example.Item1, repo);
            AssertRuntimeDependencies(exe, needsProjectPD);
            await independent.RunHeadless(example.Item1, example.Item2, repo);
        }
    }

    [TestMethod]
    [DataRow(DesignSourceStyle.Readable)]
    [DataRow(DesignSourceStyle.FullyQualified)]
    public async Task StructureApplicationsBuildAndNavigate(DesignSourceStyle style)
    {
        string repo = Repository();
        string root = Directory.CreateDirectory(Path.Combine(repo, "artifacts", "M9", "consumers", $"{style}-{Guid.NewGuid():N}")).FullName;
        string path = "";
        await Ui(() =>
        {
            var files = new ApplicationProjectFiles(new(Registry), new(Registry));
            var app = ApplicationStructureTests.Example(Path.Combine(root, "Structure.pdproject"), style);
            files.SaveAll(app, app.Documents.Keys.ToHashSet());
            var project = files.Open(app.Path);
            var folder = Directory.CreateDirectory(Path.Combine(root, "Export")).FullName;
            path = files.CreateApplication(project, folder);
            var developer = Path.Combine(folder, $"Form_{project.Manifest.StartupFormId:N}.cs");
            var pageId = project.Documents.Values.Single(d => d.Window.Name == "FirstPage").Id;
            var pageFile = Path.Combine(folder, $"Form_{pageId:N}.cs");
            File.WriteAllText(pageFile, File.ReadAllText(pageFile).Replace("InitializeComponent();", "InitializeComponent(); DataContext = \"local\";"));
            File.AppendAllText(developer, "\npublic static partial class ProjectForms { public static int Starts, Saves; static partial void BeginApp() => Starts++; static partial void ExecuteSaveAll() => Saves++; }\n");
            var before = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
            files.ExportApplication(project, folder);
            foreach (var file in before) { CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key), file.Key); }
        });
        using var independent = new IndependentExport(root);
        var exe = await independent.Build(path, repo);
        AssertRuntimeDependencies(exe, false);
        await independent.RunHeadless(path, "structure", repo);
    }

    [TestMethod]
    public async Task DesignerBuildAndRunChecksExternalOutputIdentity()
    {
        var folder = Directory.CreateTempSubdirectory("pd-external-");
        try
        {
            string project = Path.Combine(folder.FullName, "External.csproj");
            string marker = Path.Combine(folder.FullName, "started.txt");
            File.WriteAllText(project, """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <OutputType>WinExe</OutputType>
                  </PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(folder.FullName, "Program.cs"),
                """System.IO.File.WriteAllText(@"MARKER", "started");""".Replace("MARKER", marker));
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var build = await ApplicationBuild.Build(project, "Release", "x64", timeout.Token);
            Assert.AreEqual(0, build.ExitCode, build.Output);
            Assert.IsFalse(File.Exists(marker));
            ApplicationBuild.Run(project, build);
            while (!File.Exists(marker)) { await Task.Delay(50, timeout.Token); }
            Assert.AreEqual("started", File.ReadAllText(marker));
            string output = Path.GetDirectoryName(build.Executable!)!;
            File.WriteAllText(Path.Combine(output, "changed.txt"), "new output");
            Assert.ThrowsExactly<IOException>(() => ApplicationBuild.Run(project, build));
        }
        finally { folder.Delete(true); }
    }

    private static async Task<(string Standard, string Curves, string Multi, string Functions)> HeadlessExports(
        string root, string samplePath, CSharpFormSourceStyle style)
    {
        string standard = "", curves = "", multi = "", functions = "";
        await Ui(() =>
        {
            var codec = new DesignDocumentCodec(Registry, SkiaAssetServices.Create());
            var files = new DocumentFiles(codec);
            var exporter = new ProjectExporter(Registry, files);
            var standardForm = Form("MainWindow", Element("pd.text-box", "notes") with
            {
                Properties = Values.Add("text", new DesignLiteral<string>("An authored value"))
            });
            var standardFolder = Directory.CreateDirectory(Path.Combine(root, "Standard"));
            standard = exporter.CreateProject(standardFolder.FullName, standardForm, "Generated", style).ProjectPath;
            string handwrittenPath = Path.Combine(standardFolder.FullName, "MainWindow.cs");
            File.AppendAllText(handwrittenPath, "\n// Handwritten change retained across export.\n");
            byte[] handwritten = File.ReadAllBytes(handwrittenPath);
            byte[] projectFile = File.ReadAllBytes(standard);
            exporter.ExportForm(standardFolder.FullName, standardForm, "Generated", style);
            CollectionAssert.AreEqual(handwritten, File.ReadAllBytes(handwrittenPath));
            CollectionAssert.AreEqual(projectFile, File.ReadAllBytes(standard));

            var sample = files.Open(samplePath).Document;
            var curvesFolder = Directory.CreateDirectory(Path.Combine(root, "CurveReview"));
            curves = exporter.CreateProject(curvesFolder.FullName, sample, "Generated", style).ProjectPath;
            var (functionForm, picker, functionResource) = FunctionIntegrationTests.CreateFunctionForm();
            using (var session = new DesignerSession(Avalonia.Threading.Dispatcher.UIThread, Registry, functionForm, DesignerPreviewServices.Default))
            {
                Assert.IsTrue(session.TryApply(new DesignEdit.SetProperty(picker.Id, "function",
                    new DesignResourceIdReference(functionResource.Id)), out var error), error);
                Assert.IsTrue(session.TryApply(new DesignEdit.SetEventHandler(picker.Id, "function-changed", "ChangeProfile"), out error), error);
                var functionFolder = Directory.CreateDirectory(Path.Combine(root, "Functions"));
                functions = exporter.CreateProject(functionFolder.FullName, session.Document, "Generated", style).ProjectPath;
                string handlers = Path.Combine(functionFolder.FullName, "MainWindow.cs");
                string code = File.ReadAllText(handlers);
                int close = code.LastIndexOf('}');
                code = code.Insert(close, "    public int ProfileChanges { get; private set; }\n");
                int handler = code.IndexOf("ChangeProfile(", StringComparison.Ordinal);
                Assert.IsGreaterThanOrEqualTo(0, handler);
                int body = code.IndexOf('{', handler);
                code = code.Insert(body + 1, "\n        ProfileChanges++;");
                File.WriteAllText(handlers, code);
                byte[] saved = File.ReadAllBytes(handlers);
                exporter.ExportForm(functionFolder.FullName, session.Document, "Generated", style);
                CollectionAssert.AreEqual(saved, File.ReadAllBytes(handlers));
            }
            var projects = new ApplicationProjectFiles(codec, new(Registry));
            var advanced = AdvancedForm();
            var project = new DesignProjectDocument(Guid.NewGuid(), "Advanced", "Generated", advanced.Id,
                [new(advanced.Id, "Advanced", "Forms/Advanced.pdform"), new(sample.Id, "Curves", "Forms/Curves.pdform", DesignWindowKind.Owned, advanced.Id)],
                null, new("Generated", (DesignSourceStyle)style, DesignRuntimeTarget.Windows));
            var model = new ApplicationProjectFiles.Project(Path.Combine(root, "Advanced.pdproject"), project, null, null,
                new() { [advanced.Id] = advanced, [sample.Id] = sample }, new() { [advanced.Id] = null, [sample.Id] = null });
            projects.SaveAll(model, new HashSet<Guid> { advanced.Id, sample.Id });
            var reopened = projects.Open(model.Path);
            var multiFolder = Directory.CreateDirectory(Path.Combine(root, "Multi"));
            multi = projects.CreateApplication(reopened, multiFolder.FullName);
            string developerFile = Path.Combine(multiFolder.FullName, $"Form_{advanced.Id:N}.cs");
            string text = File.ReadAllText(developerFile);
            text = text.Replace("InitializeComponent();", "InitializeComponent();\n        DataContext = new ReviewModel();", StringComparison.Ordinal)
                .Replace("// Write what the command does here.", "Activations++;", StringComparison.Ordinal);
            File.WriteAllText(developerFile, text + """

                public sealed class ReviewModel
                {
                    public string Notes { get; set; } = "Bound text";
                }
                public partial class ReviewWindow
                {
                    public int Activations { get; private set; }
                }
                """);
            byte[] developer = File.ReadAllBytes(developerFile);
            var generated = projects.ExportApplication(reopened, multiFolder.FullName);
            Assert.HasCount(2, generated.Forms);
            CollectionAssert.AreEqual(developer, File.ReadAllBytes(developerFile));
        });
        return (standard, curves, multi, functions);
    }

    private static DesignDocument AdvancedForm()
    {
        var edit = Element("pd.text-box", "boundNotes");
        var button = Element("pd.button", "actionButton") with
        {
            Properties = Values.Add("layout.canvas.left", new DesignLiteral<double>(185))
        };
        var graph = Element("pd.graph-editor", "sharedGraph") with
        {
            Properties = Values.Add("layout.canvas.top", new DesignLiteral<double>(70))
        };
        var documentPane = Element("pd.text-block", "documentPane");
        var toolPane = Element("pd.text-block", "toolPane");
        var workspace = Element("pd.workspace-host", "workspace") with
        {
            Properties = Values.Add("layout.canvas.left", new DesignLiteral<double>(350))
                .Add("width", new DesignLiteral<double?>(340)).Add("height", new DesignLiteral<double?>(205)),
            Children = [new("panes", documentPane, Values),
                new("panes", toolPane, Values.Add("dock-role", new DesignLiteral<DockRole>(DockRole.Tool)))]
        };
        var id = Guid.NewGuid();
        var stroke = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new SolidBrush(new(52, 113, 180))), new StrokeStyle(2))
        {
            WidthMode = PlotStrokeWidthMode.Fixed
        };
        var scalar = new DesignScalarFunction.Keyframes([new(0, 0), new(1, 1)], TimelineInterpolation.Eased);
        var graphData = new DesignGraph(new(new(new(0, 10), new(-1, 3)), null, null, null, null), [])
        {
            SharedRegions = new([new("a", 0), new("b", 4), new("c", 10)],
                [new("amplitude", "Amplitude", stroke, [scalar, scalar], [])])
        };
        var doc = Form("ReviewWindow", edit, button, graph with { PlotResourceId = id }, workspace);
        return doc with
        {
            ResourceLibrary = doc.ResourceLibrary.Add(id, new(id, "Shared plot", DesignResourceKind.Graph, new DesignLiteral<DesignGraph>(graphData))),
            Features = new()
            {
                Sources = [new("Notes", "string", true)],
                Bindings = [new(edit.Id, "text", "Notes", BindingMode.TwoWay, BindingUpdateTrigger.PropertyChanged)],
                Commands = [new(button.Id, "Submit")],
                Shortcuts = [new(null, "Submit", new(Key.S, KeyModifiers.Control)),
                    new(null, "Submit", new(Key.Q, KeyModifiers.Control, ShortcutKeyKind.Physical)),
                    new(edit.Id, "Submit", new(Key.F8, KeyModifiers.None), AllowRepeat: true, AllowInTextEditor: true)],
                Transitions = [new(button.Id, "opacity", new(TimeSpan.FromMilliseconds(100), TransitionTriggers.Hover))],
                Workspaces = [new(workspace.Id, new(new DockSplit("split",
                    new(Orientation.Horizontal, new(GridUnit.Star, 2), new(GridUnit.Star, 1)),
                    new DockGroup("documents", DockRole.Document, [documentPane.Id.ToString("N")]),
                    new DockGroup("tools", DockRole.Tool, [toolPane.Id.ToString("N")])), []))]
            }
        };
    }

    private static void AssertRuntimeDependencies(string app, bool needsProjectPD)
    {
        using var deps = JsonDocument.Parse(File.ReadAllBytes(Path.ChangeExtension(app, ".deps.json")));
        var names = deps.RootElement.GetProperty("libraries").EnumerateObject().Select(item => item.Name.Split('/')[0]).ToHashSet();
        if (Environment.GetEnvironmentVariable("PD_SDK_CONFIG") == null)
        { Assert.AreEqual(needsProjectPD, names.Contains("PD.Controls")); }
        else
        { Assert.AreEqual(needsProjectPD, names.Contains("ProjectPD.Controls")); }
        Assert.AreEqual(needsProjectPD, File.Exists(Path.Combine(Path.GetDirectoryName(app)!, "PD.Controls.dll")));
        Assert.AreEqual(needsProjectPD, names.Contains("QuantumDynamix.Mathematics"));
        if (needsProjectPD)
        {
            var dll = Path.Combine(Path.GetDirectoryName(app)!, "QuantumDynamix.Mathematics.dll");
            Assert.AreEqual("502F15682FD029171CC9DF4F464BEE2F34BAC3ECCB9C400A469899D1800466B0",
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dll))));
        }
        Assert.IsFalse(names.Contains("PD.Designer"));
        Assert.IsFalse(names.Contains("PD.Serialization"));
        Assert.IsFalse(names.Contains("Avalonia.Headless"));
        Assert.IsFalse(names.Any(name => name.StartsWith("AvaloniaUI.", StringComparison.Ordinal)));
    }

    private static string Repository()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "ProjectPD.slnx"))) { return current.FullName; }
        }
        throw new IOException("The ProjectPD checkout could not be located.");
    }

    private sealed class IndependentExport : IDisposable
    {
        private readonly DirectoryInfo _work = Directory.CreateTempSubdirectory("pd-independent-");
        private readonly string _record;

        internal IndependentExport(string record) { _record = record; }

        private static string RuntimeSource(string repo) =>
            Environment.GetEnvironmentVariable("PD_SDK_CONFIG") is string config
                ? "-p:RestoreConfigFile=" + Path.GetFullPath(config) : "-p:ProjectPDRoot=" + repo;

        internal async Task<string> Build(string sourceProject, string repo)
        {
            string name = Path.GetFileNameWithoutExtension(sourceProject);
            string destination = Directory.CreateDirectory(Path.Combine(_work.FullName, name)).FullName;
            CopyExport(Path.GetDirectoryName(sourceProject)!, destination);
            string target = Path.Combine(destination, Path.GetFileName(sourceProject));
            string output = Path.Combine(destination, "publish");
            await Dotnet(destination, name + "-build", "publish", target, "-c", "Release", "-r", "win-x64", "--self-contained", "false",
                RuntimeSource(repo), "-o", output, "-v:m");
            return Path.Combine(output, name + ".exe");
        }

        internal async Task RunHeadless(string sourceProject, string scenario, string repo)
        {
            string name = Path.GetFileNameWithoutExtension(sourceProject);
            string directory = Directory.CreateDirectory(Path.Combine(_work.FullName, name + "-verification")).FullName;
            string project = Path.Combine(directory, "Verification.csproj");
            File.WriteAllText(project, $$"""
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>
                  <ItemGroup>
                    <PackageReference Include="Avalonia.Headless" Version="[{{CSharpProjectScaffold.AvaloniaVersion}}]" />
                    <PackageReference Include="Avalonia.Skia" Version="[{{CSharpProjectScaffold.AvaloniaVersion}}]" />
                    <PackageReference Include="Avalonia.HarfBuzz" Version="[{{CSharpProjectScaffold.AvaloniaVersion}}]" />
                    <ProjectReference Include="../{{name}}/{{name}}.csproj" />
                  </ItemGroup>
                  <PropertyGroup><UsedAvaloniaProducts></UsedAvaloniaProducts></PropertyGroup>
                </Project>
                """);
            File.WriteAllText(Path.Combine(directory, "Program.cs"), Launcher);
            await Dotnet(directory, name + "-headless", "run", "--project", project, "-c", "Release",
                RuntimeSource(repo), "--", scenario);
        }

        private static readonly string Launcher = """
            using System.Reflection;
            using Avalonia;
            using Avalonia.Controls;
            using Avalonia.Headless;
            using Avalonia.Input;
            using Avalonia.VisualTree;

            AppBuilder.Configure<Generated.App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .UseSkia().UseHarfBuzz().SetupWithoutStarting();
            var assembly = typeof(Generated.App).Assembly;
            var form = args[0] is "multi" or "structure"
                ? (Window)assembly.GetType("Generated.ProjectForms")!.GetMethod("CreateStartup")!.Invoke(null, null)!
                : (Window)Activator.CreateInstance(assembly.GetType("Generated.MainWindow")!)!;
            form.Show();
            using var frame = form.CaptureRenderedFrame() ?? throw new InvalidOperationException("A frame was not rendered.");
            var visuals = form.GetVisualDescendants().ToArray();
            if (args[0] == "structure")
            {
                object Field(string name) => form.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
                void Click(string name) => ((Button)Field(name)).Command!.Execute(null);
                object Page() => ((TransitioningContentControl)((Border)Field("pageHost")).Child!).Content!;
                if (!Equals(assembly.GetType("Generated.ProjectForms")!.GetField("Starts")!.GetValue(null), 1))
                    throw new Exception("Startup handler did not run exactly once.");
                if (!visuals.OfType<TextBlock>().Any(t => t.Text == "override") || !visuals.OfType<TextBlock>().Any(t => t.Text == "original"))
                    throw new Exception("Expected two independent component instances.");
                if (visuals.OfType<CheckBox>().Count(c => c.IsChecked == true) != 1 || visuals.OfType<CheckBox>().Count(c => c.IsChecked == false) != 1)
                    throw new Exception("Expected an independent checked state per instance.");
                if (visuals.OfType<Slider>().Count(s => s.Value == Math.PI) != 1)
                    throw new Exception("Expected one exact numeric component override.");
                Click("openPage");
                var first = Page();
                if (!Equals(((Control)first).DataContext, "local")) throw new Exception("Overwrote the page model.");
                Click("nextPage");
                var second = Page();
                Click("goBack");
                if (first.GetType().Name != "FirstPage" || Page() != first) throw new Exception("Lost persistent page.");
                Click("goForward");
                if (Page().GetType().Name != "SecondPage" || Page() == second) throw new Exception("Reused transient page.");
                Click("runShared");
                var other = (Button)Page().GetType().GetField("alsoRunShared", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(Page())!;
                if (!ReferenceEquals(other.Command, ((Button)Field("runShared")).Command)) throw new Exception("Separate command instances.");
                other.Command!.Execute(null);
                if (!Equals(assembly.GetType("Generated.ProjectForms")!.GetField("Saves")!.GetValue(null), 2))
                    throw new Exception("Shared command did not execute once per activation.");
                Click("prompt");
                var prompt = form.OwnedWindows.Single();
                if (prompt.Owner != form) throw new Exception("Missing modal owner.");
                prompt.Close();
            }
            if (args[0] == "standard" && !visuals.OfType<TextBox>().Any(box => box.Text == "An authored value"))
                throw new InvalidOperationException("The authored text did not reach the runtime application.");
            if (args[0] == "curve" && !new[] { "GraphEditor", "TimelineEditor", "VectorView" }.All(name => visuals.Any(control => control.GetType().Name == name)))
                throw new InvalidOperationException("A mathematical control is missing.");
            if (args[0] == "functions")
            {
                var picker = visuals.Single(control => control.GetType().Name == "FunctionPicker");
                var definition = picker.GetType().GetProperty("Definition")!.GetValue(picker)!;
                if (definition.GetType().GetProperty("Kind")!.GetValue(definition)?.ToString() != "Back")
                    throw new InvalidOperationException("Function picker lost the resource assignment.");
                var libraries = AppDomain.CurrentDomain.GetAssemblies()
                    .Where(item => item.GetName().Name == "QuantumDynamix.Mathematics").ToArray();
                if (libraries.Length != 1 || libraries[0].GetName().Version != new Version(0, 1, 0, 0))
                    throw new InvalidOperationException("Expected one verified mathematics assembly.");
                if (!visuals.OfType<Button>().Any(button => button.Transitions?.OfType<Avalonia.Animation.ThicknessTransition>()
                    .Any(transition => transition.Easing.GetType().Name == "__PdEasing") == true))
                    throw new InvalidOperationException("The control transition was not generated.");
                var kind = definition.GetType().GetProperty("Kind")!.PropertyType;
                var defaultMethod = definition.GetType().GetMethod("Default")!;
                picker.GetType().GetProperty("Definition")!.SetValue(picker, defaultMethod.Invoke(null, [Enum.Parse(kind, "Linear")]));
                if (!Equals(form.GetType().GetProperty("ProfileChanges")!.GetValue(form), 1))
                    throw new InvalidOperationException("The handwritten function handler did not receive exactly one event.");
            }
            if (args[0] == "multi")
            {
                if (!visuals.OfType<TextBox>().Any(box => box.Text == "Bound text"))
                    throw new InvalidOperationException("The generated binding did not resolve its data.");
                var button = visuals.OfType<Button>().Single(control => control.Command is not null);
                button.Command!.Execute(null);
                if (!Equals(form.GetType().GetProperty("Activations")!.GetValue(form), 1))
                    throw new InvalidOperationException("The generated command did not run once.");
                void Press(Key key, RawInputModifiers modifiers, int expected)
                {
                    form.KeyPress(key, modifiers, PhysicalKey.None, "");
                    form.KeyPress(key, modifiers, PhysicalKey.None, "");
                    form.KeyRelease(key, modifiers, PhysicalKey.None, "");
                    if (!Equals(form.GetType().GetProperty("Activations")!.GetValue(form), expected))
                        throw new InvalidOperationException($"Shortcut {key} expected {expected} activations.");
                }
                visuals.OfType<TextBox>().First(box => box.Text == "Bound text").Focus();
                Press(Key.S, RawInputModifiers.Control, 1);
                Press(Key.F8, RawInputModifiers.None, 3);
                button.Focus();
                Press(Key.F8, RawInputModifiers.None, 3);
                Press(Key.S, RawInputModifiers.Control, 4);
                Press(Key.S, RawInputModifiers.Control, 5);
                form.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.Q, "");
                form.KeyRelease(Key.A, RawInputModifiers.Control, PhysicalKey.Q, "");
                if (!Equals(form.GetType().GetProperty("Activations")!.GetValue(form), 6))
                    throw new InvalidOperationException("Physical shortcut was interpreted as a logical key.");
                if (!visuals.OfType<GridSplitter>().Any() || visuals.OfType<TabControl>().Count() != 2)
                    throw new InvalidOperationException("The authored workspace split was not applied.");
                var hosted = (Window)assembly.GetType("Generated.ProjectForms")!.GetMethod("ShowMainWindow")!.Invoke(null, [form])!;
                if (hosted.Owner != form) throw new InvalidOperationException("The secondary window has the wrong owner.");
                using var ownedFrame = hosted.CaptureRenderedFrame() ?? throw new InvalidOperationException("The owned window did not render.");
                hosted.Close();
            }
            form.Close();
            Console.WriteLine("PASS " + args[0] + " " + frame.PixelSize);
            """;

        private static void CopyExport(string source, string target)
        {
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(source, file);
                if (relative.EndsWith(".pdform", StringComparison.OrdinalIgnoreCase)) { continue; }
                string destination = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
        }

        private async Task Dotnet(string working, string stage, params string[] arguments)
        {
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = working, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
            };
            start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
            start.Environment["UseSharedCompilation"] = "false";
            if (Environment.GetEnvironmentVariable("PD_SDK_CONFIG") != null)
            {
                start.Environment.Remove("ProjectPDRoot");
                start.Environment["NUGET_PACKAGES"] = Path.Combine(_work.FullName, "packages");
            }
            else if (stage.EndsWith("-headless", StringComparison.Ordinal))
            {
                start.Environment["NUGET_PACKAGES"] = Path.Combine(Repository(), "artifacts", "nuget");
            }
            foreach (string item in arguments) { start.ArgumentList.Add(item); }
            using var process = Process.Start(start) ?? throw new IOException("Could not start the .NET SDK.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var standard = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) { process.Kill(entireProcessTree: true); }
                throw;
            }
            string output = await standard + await errors;
            await File.WriteAllTextAsync(Path.Combine(_record, stage + ".log"), output);
            Assert.AreEqual(0, process.ExitCode, output);
        }

        public void Dispose()
        {
            // This directory was created solely for the copied exports and external builds.
            _work.Delete(recursive: true);
        }
    }
}
