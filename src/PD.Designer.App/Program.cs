using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using PD.Core;
using PD.Designer;
using PD.Designer.App;
using PD.Input;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering.Skia;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        long startup = Stopwatch.GetTimestamp();
        if (args is ["--create-application-fixture", string directory, "FullyQualified" or "Readable"])
        {
            ApplicationAcceptance.Create(directory, Enum.Parse<DesignSourceStyle>(args[2]));
            return;
        }
        if (args is ["--create-application-fixture", string phaseDirectory, "FullyQualified" or "Readable", "--shared-regions"])
        {
            ApplicationAcceptance.Create(phaseDirectory, Enum.Parse<DesignSourceStyle>(args[2]), phaseC: true);
            return;
        }
        if (args is ["--create-application-fixture", string referenceDirectory, "FullyQualified" or "Readable", "--reference-light" or "--reference-dark"])
        {
            ApplicationAcceptance.Create(referenceDirectory, Enum.Parse<DesignSourceStyle>(args[2]), phaseC: true,
                referenceDark: args[3] == "--reference-dark");
            return;
        }
        if (args is ["--benchmark-application", string applicationReport, string applicationProject])
        {
            ApplicationBenchmarks.Run(applicationReport, applicationProject);
            return;
        }
        if (args is ["--benchmark", string report])
        {
            DesignerBenchmarks.Run(report);
            return;
        }
        if (args is ["--benchmark-realization", string realizationReport, "full" or "incremental"])
        {
            DesignerBenchmarks.Run(realizationReport, editsOnly: true, forceFull: args[2] == "full");
            return;
        }
        if (args is ["--benchmark-recovery", string recoveryReport])
        {
            DesignerBenchmarks.Run(recoveryReport, editsOnly: true, recoveryOnly: true);
            return;
        }
        if (args is ["--benchmark-authoring", string authoringReport])
        {
            DesignerBenchmarks.Run(authoringReport, authoringOnly: true);
            return;
        }
        bool smoke = args is ["--smoke"];
        string? probe = args is ["--verify-desktop", string path] ? Path.GetFullPath(path) : null;
        bool evidence = args is ["--inspect-authoring", _, ..] && args.Length is 2 or 3;
        bool projectEvidence = args is ["--inspect-project", _];
        if (args.Length != 0 && !smoke && probe is null && !evidence && !projectEvidence)
        {
            throw new ArgumentException("Use --smoke, --benchmark <csv>, --benchmark-authoring <csv>, " +
                "--benchmark-realization <csv> full|incremental, --benchmark-recovery <csv>, --verify-desktop <json>, " +
                "--inspect-authoring <form> [resource name], --inspect-project <project>, " +
                "--create-application-fixture <directory> FullyQualified|Readable [--shared-regions|--reference-light|--reference-dark], " +
                "or --benchmark-application <csv> <project>.");
        }

        using IPlatformBackend backend = WindowsPlatform.CreateBackend();
        backend.Initialize();
        var dispatcher = backend.Dispatcher;
        using IPlatformWindow window = backend.CreateWindow(new WindowOptions
        {
            Title = "PD Designer",
            InitialClientSize = new(1280, 780),
            MinimumClientSize = new(900, 560),
            StartupPlacement = WindowStartupPlacement.CenterScreen,
            Icon = LoadApplicationIcon()
        });

        using var workspace = new DesignerWorkspace(dispatcher, new DesignerAppearance(),
            args.Length == 0 ? Path.Combine(Path.GetDirectoryName(WorkspacePreferences.UserPath)!, "settings.json") : null);
        workspace.Root.Clipboard = WindowsPlatform.GetClipboard(window);
        workspace.AttachFileCommands(backend, window, WindowsPlatform.GetFileDialogService(), confirmOnClose: !smoke);
        if (probe is not null) { workspace.EnableDesktopProbe(); }
        workspace.SetScale(window.ScaleFactor);
        window.ScaleChanged += (_, _) => workspace.SetScale(window.ScaleFactor);
        using var tree = new VisualTree(dispatcher) { Root = workspace.Root };
        using var input = new InputManager(tree);
        using var attachment = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(),
            DesignerAppearance.Background, input, enableAccessibility: !smoke);
        window.Closed += (_, _) => dispatcher.RequestStop();
        window.IsVisible = true;
        if (evidence)
        {
            dispatcher.Post(() => workspace.OpenEvidenceForm(Path.GetFullPath(args[1]), args.Length == 3 ? args[2] : null));
        }
        if (projectEvidence) { dispatcher.Post(() => workspace.OpenEvidenceProject(Path.GetFullPath(args[1]))); }

        int stage = 0;
        long version = 0;
        double? firstPresentationMs = null;
        using Timer? timer = smoke || probe is not null ? new(_ =>
        {
            try { dispatcher.Post(Check); }
            catch (InvalidOperationException) { }
        }, null, 10, 40) : null;
        dispatcher.Run();

        void Check()
        {
            if (!window.IsVisible) { return; }
            if (smoke && Stopwatch.GetElapsedTime(startup) > TimeSpan.FromSeconds(12))
            {
                throw new InvalidOperationException("Designer presentation did not complete.");
            }
            if (input.PresentedSnapshot is not { } snapshot || !snapshot.TryGetPlacement(workspace.Surface, out _)) { return; }
            firstPresentationMs ??= Stopwatch.GetElapsedTime(startup).TotalMilliseconds;
            if (probe is not null)
            {
                try
                {
                    string pending = probe + ".pending";
                    File.WriteAllText(pending, JsonSerializer.Serialize(new { processId = Environment.ProcessId, firstPresentationMs, state = workspace.Probe(snapshot) }));
                    File.Move(pending, probe, overwrite: true);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (!smoke) { return; }

            var session = workspace.Session;
            if (stage == 0)
            {
                var empty = ImmutableDictionary<string, DesignValue>.Empty;
                var canvas = session.Document.Window.Content!;
                Require(session.TryApply(new DesignEdit.Place("pd.button", new(canvas.Id, "children", 0), empty), out var error), error);
                Require(workspace.Surface.TrySetMode(DesignerMode.Preview, out error), error);
            }
            else if (snapshot.Version == version) { return; }
            else if (stage == 1)
            {
                Require(workspace.Surface.TrySetMode(DesignerMode.Design, out var error), error);
                Require(session.TryUndo(out error), error);
                Require(session.TryRedo(out error), error);
            }
            else { window.Close(); }
            version = snapshot.Version;
            stage++;
        }

        static void Require(bool accepted, string? error)
        {
            if (!accepted) { throw new InvalidOperationException(error ?? "The designer smoke operation was rejected."); }
        }
    }

    private static WindowIcon LoadApplicationIcon()
    {
        const string resourceName = "ProjectPD.Branding.PDDesigner.png";
        using Stream stream = typeof(Program).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing PD Designer branding resource: {resourceName}");
        var image = SkiaAssetServices.Create().Images.Decode(stream);
        var pixels = new byte[checked(image.Stride * image.PixelHeight)];
        image.CopyPixelsTo(pixels);
        return new WindowIcon(new(image.PixelWidth, image.PixelHeight), pixels);
    }
}
