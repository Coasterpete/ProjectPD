using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private static readonly FilePickerFileType Forms = new("PDV Studio forms") { Patterns = ["*.pdform"] };
    private static readonly FilePickerFileType Projects = new("PDV Studio projects") { Patterns = ["*.pdproject"] };
    private static readonly FilePickerFileType CSharpProjects = new("C# projects") { Patterns = ["*.csproj"] };
    private readonly Dictionary<Guid, DesignDocument> _savedTabs = [];
    private bool _projectDirty;
    private bool IsDirty => _project is null
        ? !DesignDraft.SameDocument(_savedDocument, _session.Document)
        : _projectDirty || _projectTabs.Any(pair => IsDirtyTab(pair.Key, pair.Value.Session));

    private bool IsDirtyTab(Guid id, DesignerSession session) =>
        !_savedTabs.TryGetValue(id, out var saved) || !DesignDraft.SameDocument(saved, session.Document);

    private async Task OpenFile()
    {
        string? path = await PickFile("Open a design", [Forms, Projects]);
        if (path is not null) { await OpenPath(path); }
    }

    private async Task OpenPath(string path)
    {
        if (!await ConfirmDiscard()) { return; }
        if (path.EndsWith(DesignProjectCodec.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            var project = _projects.Open(path);
            ResetProject(project);
            SwitchForm(project.Manifest.StartupFormId);
            foreach (var form in project.Documents.Values) { ReportCompatibility(form, project.Library); }
        }
        else
        {
            var (document, hash) = _documents.Open(path);
            ResetProject(null);
            Install(document, path, hash);
            ReportCompatibility(document);
        }
        Report($"Opened {Path.GetFileName(path)}.");
    }

    private async Task NewForm()
    {
        if (!await ConfirmDiscard()) { return; }
        ResetProject(null);
        Install(NewDocument("MainWindow"));
        Report("New form");
    }

    private async Task NewProject()
    {
        if (!await ConfirmDiscard()) { return; }
        string? path = await PickSave("Create an application project", Projects, "Application", "pdproject");
        if (path is null) { return; }
        if (File.Exists(path)) { throw new IOException("Choose a new project file name."); }
        var form = NewDocument("MainWindow");
        string name = Path.GetFileNameWithoutExtension(path);
        var manifest = new DesignProjectDocument(Guid.NewGuid(), name, _namespace, form.Id,
            [new(form.Id, name, $"Forms/{form.Id:N}.pdform")], null,
            new("Generated", (DesignSourceStyle)_sourceStyle, DesignRuntimeTarget.Windows));
        var project = new ApplicationProjectFiles.Project(path, manifest, null, null,
            new() { [form.Id] = form }, new() { [form.Id] = null });
        _projects.SaveAll(project, new HashSet<Guid> { form.Id });
        ResetProject(project);
        SwitchForm(form.Id);
        Report($"Created {Path.GetFileName(path)}.");
    }

    private async Task AddProjectForm()
    {
        if (_project is not { } project) { Report("Open or create a project first."); return; }
        string? name = await Prompt("Add a project form", "C# window class name", "DetailsWindow");
        if (string.IsNullOrWhiteSpace(name)) { return; }
        name = name.Trim();
        if (!DesignValues.IsIdentifier(name)) { Report(DesignValues.IdentifierError(name)); return; }
        if (project.Documents.Values.Any(document => document.Window.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            Report("A form already uses this name.");
            return;
        }
        var document = NewDocument(name);
        _exporter.Generate(document, _namespace, style: _sourceStyle);
        project.Documents.Add(document.Id, document);
        project.Hashes.Add(document.Id, null);
        project.Manifest = project.Manifest with { Forms = project.Manifest.Forms.Add(new(document.Id, name, $"Forms/{document.Id:N}.pdform")) };
        _projectDirty = true;
        RefreshForms();
        SwitchForm(document.Id);
    }

    internal void ResetProject(ApplicationProjectFiles.Project? project)
    {
        foreach (var tab in _projectTabs.Values)
        {
            if (ReferenceEquals(tab.Session, _session)) { continue; }
            tab.Surface.TrySetMode(DesignerMode.Design, out _);
            tab.Session.Dispose();
        }
        if (_welcome != null) { _welcome.IsVisible = false; }
        _lastLibraryPath = project?.Manifest.SharedLibraryPath;
        _projectHistory.Clear();
        _projectTabs.Clear();
        _savedTabs.Clear();
        _projectDirty = false;
        _project = project;
        _buildProjectPath = null;
        _buildResult = null;
        _buildIdentity = null;
        _namespace = project?.Manifest.Namespace ?? "DesignedApplication";
        if (project is not null)
        {
            _sourceStyle = (CSharpFormSourceStyle)project.Manifest.Generation.SourceStyle;
        }
        RefreshForms();
    }

    private void RefreshForms()
    {
        _refreshing = true;
        UpdateApplicationMap();
        _forms.IsVisible = _project is not null;
        _forms.ItemsSource = _project?.Manifest.Forms;
        _forms.DisplayMemberBinding = new Avalonia.Data.ReflectionBinding(nameof(DesignProjectForm.DisplayName));
        _refreshing = false;
    }

    internal void SwitchForm(Guid id)
    {
        if (_cancelResourceDraft is not null)
        {
            _refreshing = true;
            _forms.SelectedItem = _project?.Manifest.Forms.First(form => form.FormId == _session.Document.Id);
            _refreshing = false;
            Report("Apply or cancel the resource draft before switching forms.");
            return;
        }
        if (_project is not { } project) { return; }
        if (!_projectTabs.TryGetValue(id, out var tab))
        {
            Install(project.Documents[id]);
            _savedTabs[id] = _session.Document;
        }
        else if (!ReferenceEquals(_session, tab.Session))
        {
            if (project.Manifest.Components.Any(c => c.FormId == id))
            {
                tab.Session.InstallSharedLibrary(project.Library, tab.Session.PrepareSharedLibrary(project.Library));
            }
            Use(tab.Session, tab.Surface, null, null);
        }
        _refreshing = true;
        _forms.SelectedItem = project.Manifest.Forms.First(member => member.FormId == id);
        MarkActive(id);
        _refreshing = false;
    }

    private void SyncProject(ApplicationProjectFiles.Project project)
    {
        foreach (var pair in _projectTabs) { project.Documents[pair.Key] = pair.Value.Session.Document; }
    }

    private async Task Save(bool asNew = false)
    {
        if (_project is { } project)
        {
            if (asNew) { Report("Create a new standalone C# application from Code > Create runnable application."); return; }
            SyncProject(project);
            var dirty = _projectTabs.Where(pair => IsDirtyTab(pair.Key, pair.Value.Session))
                .Select(pair => pair.Key).ToHashSet();
            if (project.ManifestHash is not null && !_projectDirty && dirty.Count == 0) { Report("The project is saved."); return; }
            string root = Path.GetDirectoryName(project.Path)!;
            var legacy = project.Manifest.Forms.Where(form => dirty.Contains(form.FormId) && project.Hashes[form.FormId] is not null)
                .Select(form => (Path: ApplicationProjectFiles.Resolve(root, form.RelativePath), Hash: project.Hashes[form.FormId]))
                .Where(item => DocumentFiles.IsLegacy(item.Path)).ToArray();
            bool upgrade = false;
            if (project.Manifest.RequiresVersion2 && project.ManifestHash != null)
            {
                using var input = File.OpenRead(project.Path);
                upgrade = !new DesignProjectCodec().Read(input).RequiresVersion2;
            }
            if (legacy.Length != 0 || upgrade)
            {
                string changes = (upgrade ? "Save the application structure in a v2 project. Earlier Studio versions require v1. " : "") +
                    (legacy.Length > 0 ? $"Upgrade {legacy.Length} edited form(s) to v7. " : "");
                if (!await Confirm("Upgrade project files", changes + "Keep original files as backups and continue?", "Upgrade and save"))
                {
                    return;
                }
                if (upgrade) { BackUpLegacy(project.Path, project.ManifestHash); }
                foreach (var item in legacy) { BackUpLegacy(item.Path, item.Hash); }
            }
            _projects.SaveAll(project, dirty);
            foreach (var pair in _projectTabs) { _savedTabs[pair.Key] = pair.Value.Session.Document; }
            _projectDirty = false;
            Refresh();
            Report($"Saved {Path.GetFileName(project.Path)}.");
            return;
        }

        var path = _path;
        var expected = _fingerprint;
        if (asNew || path is null || DocumentFiles.IsLegacy(path))
        {
            if (!asNew && path is not null && !IsDirty) { Report("The legacy form is unchanged."); return; }
            string title = path is not null && !asNew ? "Save an Avalonia copy of the legacy form" : "Save form";
            path = await PickSave(title, Forms, _session.Document.Window.Name, "pdform");
            if (path is null) { return; }
            expected = null;
        }
        else if (!IsDirty) { Report("The form is saved."); return; }
        _fingerprint = _documents.Save(path, _session.Document, expected);
        _path = path;
        _savedDocument = _session.Document;
        Refresh();
        Report($"Saved {Path.GetFileName(path)}.");
    }

    private static void BackUpLegacy(string path, string? expected)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) != expected)
        {
            throw new IOException($"'{path}' changed outside PDV Studio.");
        }
        string backup = path + $".legacy-{Guid.NewGuid():N}.bak";
        FilePublication.WriteNew(backup, bytes);
    }

    private void ReportCompatibility(DesignDocument document, DesignDocument? library = null)
    {
        var notes = DesignCompatibility.Analyze(document, _registry, library);
        if (notes.IsEmpty) { return; }
        _output.Text += Environment.NewLine + $"{document.Window.Name} compatibility" + Environment.NewLine +
            string.Join(Environment.NewLine, notes.Select(note => note.Message));
    }

    private async Task ChangeNamespace()
    {
        string? ns = await Prompt("Generated C# namespace", "Namespace", _namespace);
        if (string.IsNullOrWhiteSpace(ns)) { return; }
        CSharpFormGenerator.SourceNamespace(ns, _sourceStyle == CSharpFormSourceStyle.Readable);
        _namespace = ns;
        if (_project is { } project)
        {
            project.Manifest = project.Manifest with { Namespace = ns };
            _projectDirty = true;
        }
        RefreshSource();
    }

    private async Task Export()
    {
        if (_project is { } project)
        {
            SyncProject(project);
            var files = _buildProjectPath is not null && project.Manifest.Generation.ExistingProjectPath is null
                ? _projects.ExportApplication(project, Path.GetDirectoryName(_buildProjectPath)!)
                : _projects.Export(project);
            string target = _buildProjectPath is not null && project.Manifest.Generation.ExistingProjectPath is null
                ? Path.GetDirectoryName(_buildProjectPath)! : Path.GetFullPath(project.Manifest.Generation.OutputDirectory, Path.GetDirectoryName(project.Path)!);
            Report($"Exported {files.Forms.Count} forms to {target}.");
            return;
        }

        var directory = _buildProjectPath is null ? await PickFolder("Export generated C#") : Path.GetDirectoryName(_buildProjectPath);
        if (directory is null) { return; }
        var output = _exporter.ExportForm(directory, _session.Document, _namespace, _sourceStyle);
        Report($"Exported {output.Files.Length} generated files to {directory}.");
    }

    private async Task CreateApplication()
    {
        string? directory = await PickFolder("Choose an empty folder for the C# application");
        if (directory is null) { return; }
        if (_project is { } project)
        {
            SyncProject(project);
            _buildProjectPath = _projects.CreateApplication(project, directory);
        }
        else { _buildProjectPath = _exporter.CreateProject(directory, _session.Document, _namespace, _sourceStyle).ProjectPath; }
        _buildResult = null;
        Report($"Created {_buildProjectPath}.");
    }

    private async Task BuildApplication()
    {
        if (_buildProjectPath is null && _project is { Manifest.Generation.ExistingProjectPath: { } existing } project)
        {
            _buildProjectPath = ApplicationProjectFiles.Resolve(Path.GetDirectoryName(project.Path)!, existing);
        }
        _buildProjectPath ??= await PickFile("Choose the C# project to build", [CSharpProjects]);
        if (_buildProjectPath is not { } path) { return; }
        _buildResult = null;
        string identity = ApplicationBuild.ProjectIdentity(path);
        ShowPane("output");
        _output.Text = $"Building {path}…";
        Report($"Building {Path.GetFileName(path)} for Windows x64.");
        var result = await ApplicationBuild.Build(path, "Release", "x64", CancellationToken.None);
        _output.Text = result.Output;
        if (result.ExitCode == 0 && ApplicationBuild.ProjectIdentity(path) == identity)
        {
            _buildIdentity = identity;
            _buildResult = result;
            Report($"Build succeeded. {result.Executable}");
        }
        else { Report("No current build. See Output for details."); }
    }

    private void RunApplication()
    {
        try
        {
            if (_buildResult is not { } result || _buildProjectPath is not { } path ||
                ApplicationBuild.ProjectIdentity(path) != _buildIdentity)
            {
                Report("Build the current C# project before running.");
                return;
            }
            ApplicationBuild.Run(path, result);
        }
        catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
    }

    private Task<bool> ConfirmDiscard() => IsDirty
        ? Confirm("Unsaved changes", "Discard the unsaved changes?", "Discard")
        : Task.FromResult(true);

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed) { return; }
        if (_cancelResourceDraft is { } cancelDraft)
        {
            e.Cancel = true;
            if (_draftModified?.Invoke() == true)
            {
                Report("Apply or cancel the modified resource draft before closing.");
                return;
            }
            cancelDraft();
            Avalonia.Threading.Dispatcher.UIThread.Post(Close, Avalonia.Threading.DispatcherPriority.Background);
            return;
        }
        if (!IsDirty && !_busy) { _closeConfirmed = true; return; }
        e.Cancel = true;
        Run(async () =>
        {
            if (await ConfirmDiscard()) { _closeConfirmed = true; Close(); }
        });
    }

    private void DisposeSessions()
    {
        _closeConfirmed = true;
        if (!Designing) { _surface.TrySetMode(DesignerMode.Design, out _); }
        _session.Changed -= SessionChanged;
        _artboard.Content = null;
        _session.Dispose();
        foreach (var tab in _projectTabs.Values)
        {
            if (!ReferenceEquals(tab.Session, _session)) { tab.Session.Dispose(); }
        }
    }

    private async Task<string?> PickFile(string title, IReadOnlyList<FilePickerFileType> filter)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, FileTypeFilter = filter });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickSave(string title, FilePickerFileType type, string name, string extension)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, FileTypeChoices = [type], SuggestedFileName = name, DefaultExtension = extension, ShowOverwritePrompt = true
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> PickFolder(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> Prompt(string title, string label, string initial)
    {
        var input = new TextBox { Text = initial };
        var dialog = Dialog(title, out var panel);
        panel.Children.Add(new TextBlock { Text = label });
        panel.Children.Add(input);
        panel.Children.Add(DialogButtons(dialog, "Apply", () => dialog.Close(input.Text)));
        return await dialog.ShowDialog<string?>(this);
    }

    private async Task<bool> Confirm(string title, string explanation, string accept)
        => await ConfirmIn(this, title, explanation, accept);

    private async Task<bool> ConfirmIn(Window owner, string title, string explanation, string accept)
    {
        var dialog = Dialog(title, out var panel);
        panel.Children.Add(new TextBlock { Text = explanation, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        panel.Children.Add(DialogButtons(dialog, accept, () => dialog.Close(true)));
        return await dialog.ShowDialog<bool>(owner);
    }

    private Window Dialog(string title, out StackPanel panel)
    {
        panel = new StackPanel { Margin = new Avalonia.Thickness(14), Spacing = 10 };
        var layout = new LayoutTransformControl
        {
            Child = panel, LayoutTransform = new Avalonia.Media.ScaleTransform(_interaction.Scale, _interaction.Scale)
        };
        Avalonia.Controls.Documents.TextElement.SetFontSize(layout, _interaction.FontSize);
        var style = InstallInteractionStyles(layout);
        UpdateInteractionResources(style);
        var dialog = new Window { Icon = Icon, Title = title, Width = 540, SizeToContent = SizeToContent.Height, CanResize = true,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, RequestedThemeVariant = RequestedThemeVariant,
            Content = new ScrollViewer { Content = layout } };
        dialog.Opened += (_, _) =>
        {
            var screen = Screens.ScreenFromWindow(this);
            if (screen is not null)
            {
                dialog.MaxWidth = screen.WorkingArea.Width / RenderScaling;
                dialog.MaxHeight = screen.WorkingArea.Height / RenderScaling * .9;
                dialog.Width = Math.Min(dialog.Width * _interaction.Scale, dialog.MaxWidth);
            }
        };
        var entry = (dialog, layout, style);
        _shellDialogs.Add(entry);
        StyleDialog(dialog, layout);
        dialog.Closed += (_, _) => _shellDialogs.Remove(entry);
        RegisterKeyRouting(dialog);
        return dialog;
    }

    private Control DialogButtons(Window dialog, string label, Action accept)
    {
        var buttons = new StackPanel { Spacing = 8, Orientation = Avalonia.Layout.Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        BindLocal(dialog, "dialog.accept", accept);
        BindLocal(dialog, "dialog.cancel", dialog.Close);
        var yes = CommandButton("dialog.accept", label, accept);
        yes.IsDefault = true;
        var no = CommandButton("dialog.cancel", "Cancel", dialog.Close);
        no.IsCancel = true;
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        return buttons;
    }
}
