using System.Collections.Immutable;
using System.Text;
using PD.Controls;
using PD.Core;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering.Skia;
using PD.Serialization;
using PD.Serialization.CSharp;
using PD.Themes;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private readonly DocumentFiles _files;
    private readonly ProjectExporter _exporter;
    private IPlatformBackend? _backend;
    private IPlatformWindow? _owner;
    private IFileDialogService? _dialogs;
    private bool _documentOpen, _modalOpen, _fileBusy, _closeAllowed;
    private string? _documentPath, _savedFileHash, _savedContentHash, _documentTitle;
    private DesignDocument? _savedContent, _comparedContent;
    private bool _contentIsDirty;
    private string _sourceNamespace = "ProjectPD.Application";
    private string? _projectPath;
    private DesignDocument? _exportedDocument;
    private CancellationTokenSource? _buildCancellation;
    private (BuildResult Result, string Identity, DesignDocument Document)? _lastBuild;
    private readonly ScrollViewer _events = new() { AccessibleName = "Events inspector" };
    private bool _showEvents;
    private readonly TextBox _propertySearch = new() { AccessibleName = "Search properties", MinHeight = 26 };
    private readonly ComboBox _propertyView = new() { AccessibleName = "Property view", Height = 26,
        Items = [new("Categorized"), new("Alphabetical")], SelectedIndex = 0 };
    private readonly CheckBox _modifiedProperties = new() { AccessibleName = "Show authored properties only",
        Content = new TextBlock { Text = "Modified only" } };
    private readonly CheckBox _advancedProperties = new() { AccessibleName = "Include advanced properties", IsChecked = true,
        Content = new TextBlock { Text = "Include advanced" } };
    private readonly StackPanel _propertyFilters = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(0, 3, 0, 3) };
    private FilteredInspection? _propertySource;
    private Guid _inspectedId;
    private long _inspectedVersion = -1;

    private bool IsDirty
    {
        get
        {
            if (!_documentOpen) { return false; }
            var document = _session.Document;
            if (_savedContent is { } saved && (ReferenceEquals(saved, document) || DesignDraft.SameDocument(saved, document)))
            {
                return false;
            }
            if (!ReferenceEquals(_comparedContent, document))
            {
                _comparedContent = document;
                // Most edits differ structurally. Try canonical equality when a document has a baseline.
                _contentIsDirty = true;
                if (_savedContentHash is { } baseline)
                {
                    try { _contentIsDirty = _files.ContentIdentity(document) != baseline; }
                    catch (DesignAuthoringException) { }
                }
            }
            return _contentIsDirty;
        }
    }

    internal void OpenEvidenceForm(string path, string? resource)
    {
        var opened = _files.Open(path);
        InstallDocument(opened.Document, open: true, path, opened.Fingerprint);
        if (resource is not null)
        {
            var entry = _session.Document.ResourceLibrary.Values.Single(item => item.Name == resource);
            // Evidence captures keep the separate editor window regardless of the docking preference.
            OpenResourceInWindow(entry.Id);
        }
    }

    internal void AttachFileCommands(IPlatformBackend backend, IPlatformWindow owner, IFileDialogService dialogs,
        bool confirmOnClose)
    {
        _backend = backend;
        _owner = owner;
        _dialogs = dialogs;
        _systemAppearance = WindowsPlatform.GetAppearanceService(backend);
        _systemAppearance.Changed += SystemAppearanceChanged;
        SystemAppearanceChanged(this, EventArgs.Empty);
        if (owner is IPlatformWindowPlacement placement && _preferences.MainPlacement is { } state)
        {
            _ = placement.TryRestoreState(state);
        }
        if (confirmOnClose)
        {
            owner.Closing += (_, args) =>
            {
                if (_closeAllowed) { return; }
                if (!_modalOpen && !_fileBusy && !HasDirtyWork) { return; }
                args.Cancel = true;
                if (!_modalOpen && !_fileBusy)
                {
                    _dispatcher.Post(() => FileCommand(() => ReplaceIfConfirmed(() =>
                    {
                        _closeAllowed = true;
                        try { owner.Close(); }
                        finally { _closeAllowed = false; }
                    })));
                }
            };
        }
        owner.Closing += (_, args) =>
        {
            if (!args.Cancel && owner is IPlatformWindowPlacement position && _settings is not null)
            {
                try { _preferences = _preferences with { MainPlacement = position.CaptureRestoreState() }; }
                catch (System.ComponentModel.Win32Exception error) { Report(error.Message); }
            }
        };
        RefreshDocumentTitle();
    }

    private ImmutableArray<MenuItem> ApplicationMenu() =>
    [
        Menu("New authored project…", () => FileCommand(NewAuthoredProject)),
        Menu("Open authored project…", () => FileCommand(OpenAuthoredProject)),
        Menu("Save project", () => FileCommand(() => SaveAuthoredProject(false))),
        Menu("Save All", () => FileCommand(() => SaveAuthoredProject(true))),
        new MenuItem { Header = "Forms", Items =
        [
            Menu("Add form…", () => FileCommand(AddProjectForm)),
            Menu("Rename form…", () => FileCommand(RenameProjectForm)),
            Menu("Duplicate form…", () => FileCommand(DuplicateProjectForm)),
            Menu("Open form…", () => FileCommand(ChooseProjectForm)),
            Menu("Close tab", () => FileCommand(CloseProjectForm)),
            Menu("Remove form", () => FileCommand(RemoveProjectForm)),
            Menu("Set startup form", () => FileCommand(SetProjectStartup))
        ] },
        Menu("Export authored project", () => FileCommand(ExportAuthoredProject)),
        new MenuItem { Header = "Shared resources", Items =
        [
            Menu("Choose or replace library…", () => FileCommand(ReplaceProjectLibrary)),
            Menu("Enable for current form", () => FileCommand(EnableSharedResources)),
            Menu("Undo library change", () => FileCommand(() => MoveLibraryHistory(true))),
            Menu("Redo library change", () => FileCommand(() => MoveLibraryHistory(false)))
        ] },
        new MenuItem { Header = "Declarations", Items =
        [
            Menu("Binding…", () => FileCommand(EditBinding)),
            Menu("Command and shortcut…", () => FileCommand(EditCommand)),
            Menu("Transition…", () => FileCommand(EditTransition)),
            Menu("Window behavior…", () => FileCommand(EditWindowBehavior)),
            Menu("Caption action…", () => FileCommand(EditCaptionAction)),
            Menu("Inspection source…", () => FileCommand(EditInspectionSource)),
            Menu("Menu tree…", () => FileCommand(EditMenuTree)),
            Menu("Workspace layout…", () => FileCommand(EditWorkspaceLayout)),
            Menu("Sample tree…", () => FileCommand(EditSampleTree))
        ] },
        new MenuItem { Header = "Project C# style", Items =
        [
            Menu("Readable", () => FileCommand(() => SetProjectSourceStyle(DesignSourceStyle.Readable))),
            Menu("Fully qualified", () => FileCommand(() => SetProjectSourceStyle(DesignSourceStyle.FullyQualified)))
        ] },
        new MenuItem { Kind = MenuItemKind.Separator },
        Menu("Create application project…", () => FileCommand(() => ExportApplication(newProject: true))),
        Menu("Select application project…", () => FileCommand(SelectProject)),
        Menu("Build…", () => FileCommand(ChooseBuild)),
        Menu("Build results…", () => FileCommand(() =>
        {
            if (_buildOutput is { } output) { ShowBuildResults(output); }
        })),
        Menu("Cancel build", () => _buildCancellation?.Cancel()),
        Menu("Run", () => FileCommand(RunApplication))
    ];

    private void InitializeFileState(bool open, string? path, string? fileHash, string? contentHash)
    {
        _documentOpen = open;
        _documentPath = path;
        _savedFileHash = fileHash;
        _savedContent = open ? _session.Document : null;
        _savedContentHash = contentHash;
        _comparedContent = null;
        _documentTitle = null;
        _projectPath = null;
        _exportedDocument = null;
        _lastBuild = null;
        _inspectedVersion = -1;
    }

    private void RefreshDocumentTitle()
    {
        string title = !_documentOpen ? "PD Designer" :
            $"{(IsDirty ? "*" : "")}{(_documentPath is null ? _session.Document.Window.Name : Path.GetFileName(_documentPath))} — PD Designer";
        if (_owner is not null && title != _documentTitle)
        {
            _owner.Title = title;
            _documentTitle = title;
        }
    }

    private void FileCommand(Action action)
    {
        if (_fileBusy || _modalOpen || _disposed) { return; }
        _fileBusy = true;
        try { action(); }
        catch (Exception error) when (IsFileFailure(error)) { Report(error.Message); }
        finally { _fileBusy = false; }
    }

    private static bool IsFileFailure(Exception error) => error is IOException or UnauthorizedAccessException or
        ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or
        System.Text.Json.JsonException or System.ComponentModel.Win32Exception;

    private void ReplaceIfConfirmed(Action replace)
    {
        if (!HasDirtyWork) { replace(); return; }
        var text = new TextBlock
        {
            Text = _applicationProject is null ? "Save changes to the current design before continuing?" :
                "Save project and form changes before continuing?", Wrap = PD.Rendering.Text.TextWrap.Word
        };
        ShowPanel("Unsaved design", new(470, 125), text,
            ("Save", () => FileCommand(() =>
            {
                if (_applicationProject is not null) { SaveAuthoredProject(true); replace(); }
                else if (SaveDesign(false)) { replace(); }
            })),
            ("Discard", () => FileCommand(replace)), ("Cancel", null));
    }

    private void OpenDesign()
    {
        if (_owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowOpenFile(_owner, FormPicker("Open ProjectPD design"));
        if (path is null) { return; }
        OpenDesignPath(path);
    }

    private void OpenDesignPath(string path)
    {
        // Parse before asking to discard anything. A realization is prepared before publishing the candidate.
        var loaded = _files.Open(path);
        ReplaceIfConfirmed(() =>
        {
            if (FilePublication.Fingerprint(path) != loaded.Fingerprint)
            {
                if (!string.Equals(path, _documentPath, StringComparison.OrdinalIgnoreCase) ||
                    FilePublication.Fingerprint(path) != _savedFileHash)
                {
                    throw new IOException("The selected design changed after opening the picker. Open it again.");
                }
                loaded = _files.Open(path);
            }
            LeaveAuthoredProject();
            InstallDocument(loaded.Document, open: true, Path.GetFullPath(path), loaded.Fingerprint);
            RememberRecent(path);
            Report("Opened " + Path.GetFileName(path));
        });
    }

    private FileDialogOptions FormPicker(string title) => new(title, InitialDirectory(),
        _documentPath is null ? _session.Document.Window.Name : Path.GetFileName(_documentPath),
        "pdform", [new("ProjectPD designs", "*.pdform")]);

    private string? InitialDirectory() => _documentPath is { } path ? Path.GetDirectoryName(path) : null;

    private bool SaveDesign(bool saveAs)
    {
        if (!_documentOpen) { Report("Open or create a design first."); return false; }
        if (_applicationProject is not null && !saveAs) { SaveAuthoredProject(true); return true; }
        string? path = saveAs ? null : _documentPath;
        if (path is null)
        {
            if (_owner is null || _dialogs is null) { return false; }
            path = _dialogs.ShowSaveFile(_owner, FormPicker("Save ProjectPD design"));
            if (path is null) { return false; }
        }
        path = Path.GetFullPath(path);
        if (!Path.GetExtension(path).Equals(".pdform", StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Choose a .pdform filename.");
        }
        string? expected = string.Equals(path, _documentPath, StringComparison.OrdinalIgnoreCase)
            ? _savedFileHash : FilePublication.Fingerprint(path);
        string hash = _files.Save(path, _session.Document, expected);
        MarkSaved(path, hash);
        Report("Saved " + Path.GetFileName(path));
        RememberRecent(path);
        return true;
    }

    private void MarkSaved(string path, string fingerprint)
    {
        _documentPath = path;
        _savedFileHash = fingerprint;
        _savedContent = _session.Document;
        _savedContentHash = fingerprint;
        _comparedContent = null;
        RefreshDocumentTitle();
    }

    private void ShowGeneratedSource(CSharpFormSourceStyle style)
    {
        if (!_documentOpen) { Report("Open or create a design first."); return; }
        InspectGeneratedSource(style);
    }

    private void ExportApplication(bool newProject)
    {
        if (!_documentOpen || _owner is null || _dialogs is null) { Report("Open or create a design first."); return; }
        string? folder = _dialogs.ShowSelectFolder(_owner,
            newProject ? "Choose an empty application project folder" : "Choose the application project folder", InitialDirectory());
        if (folder is null) { return; }
        var name = new TextBox { Text = _sourceNamespace, Height = 30, AccessibleName = "Generated C# namespace" };
        var fields = new StackPanel { Spacing = 6 };
        fields.AddChild(Label("C# namespace"));
        fields.AddChild(name);
        var readable = new CheckBox { Content = Label("Generate readable C#"), Height = 31 };
        fields.AddChild(readable);
        var stub = new CheckBox { Content = Label("Create initial handwritten code-behind and handler stubs"), Height = 31 };
        if (newProject) { fields.AddChild(stub); }
        ShowPanel(newProject ? "Create application project" : "Export generated form", new(590, newProject ? 198 : 168),
            fields, (newProject ? "Create" : "Export", () => FileCommand(() =>
            {
                var style = readable.IsChecked ? CSharpFormSourceStyle.Readable : CSharpFormSourceStyle.FullyQualified;
                if (newProject)
                {
                    var created = _exporter.CreateProject(folder, _session.Document, name.Text.Trim(), stub.IsChecked, style);
                    SetProject(created.Project);
                    _exportedDocument = _session.Document;
                    MarkSaved(created.Design, created.Fingerprint);
                    Report("Created " + created.Project);
                }
                else
                {
                    _exporter.ExportForm(folder, _session.Document, name.Text.Trim(), style);
                    if (string.Equals(Path.TrimEndingDirectorySeparator(folder), Path.GetDirectoryName(_projectPath),
                        StringComparison.OrdinalIgnoreCase))
                    {
                        _exportedDocument = _session.Document;
                    }
                    _lastBuild = null;
                    Report("Exported generated C# to " + folder);
                }
                _sourceNamespace = name.Text.Trim();
            })), ("Cancel", null));
    }

    private void ImportRaster() => ImportRaster(null);

    private void ImportRaster(ResourceSlot? connect)
    {
        if (!Designing || _owner is null || _dialogs is null) { Report("Open a design and switch to Design mode first."); return; }
        string? path = _dialogs.ShowOpenFile(_owner, new("Import an image resource", InitialDirectory(),
            Filters: [new("PNG and JPEG images", "*.png;*.jpg;*.jpeg")]));
        if (path is null) { return; }
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 1 or > 16 * 1024 * 1024) { throw new IOException("The encoded image exceeds the document asset limit."); }
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        var image = _appearance.Assets.Images.DecodeForAuthoring(bytes);
        string hash = BinaryAssets.Hash(bytes);
        var fields = new StackPanel { Spacing = 5 };
        var key = new TextBox { Text = Path.GetFileNameWithoutExtension(path), Height = 29, AccessibleName = "Resource key" };
        var grant = new CheckBox { Content = Label("I have permission to redistribute this image"), Height = 28 };
        var notice = new TextBox { Height = 52, IsMultiline = true, AccessibleName = "Image license notice" };
        fields.AddChild(Label("Resource key"));
        fields.AddChild(key);
        fields.AddChild(grant);
        fields.AddChild(Label("License notice"));
        fields.AddChild(notice);
        ShowPanel("Import image resource", new(590, 250), fields, ("Import", () => FileCommand(() =>
        {
            string id = key.Text.Trim();
            if (id.Length == 0 || _session.Document.Resources.ContainsKey(id))
            {
                throw new IOException("Choose a nonempty, unused resource key.");
            }
            ImmutableArray<DesignEdit> edits = [new DesignEdit.SetResource(id, new DesignLiteral<PD.Rendering.Images.RasterImage>(image))];
            if (grant.IsChecked || notice.Text.Length != 0)
            {
                edits = edits.Add(new DesignEdit.SetAssetLicense(hash, new(notice.Text, grant.IsChecked)));
            }
            if (connect is not null) { edits = edits.Add(AssignResourceEdit(connect, null, id)); }
            if (Apply(new DesignEdit.Batch("Import image resource", edits)))
            {
                Report(connect is null ? "Imported resource " + id : $"Imported resource {id} and connected it to {ElementLabel(connect.ElementId)}.");
            }
        })), ("Cancel", null));
    }

    private void EditAssetLicenses()
    {
        if (!Designing) { Report("Open a design and switch to Design mode first."); return; }
        var document = _session.Document;
        var binaries = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Collect(document.Resources.Values);
        foreach (var resource in document.ResourceLibrary.Values)
        {
            Collect([resource.Value]);
            if (!resource.OriginalSvg.IsDefaultOrEmpty)
            {
                binaries.TryAdd(BinaryAssets.Hash(resource.OriginalSvg.AsSpan()), resource.Name + " SVG source");
            }
            if (_session.Realization.Model.Resources.Get(resource.Id) is PD.Rendering.Text.FontFace face)
            {
                binaries.TryAdd(face.Id.Sha256.ToLowerInvariant(), face.Family + " font");
            }
        }
        Collect(document.Window.Properties.Values);
        foreach (var node in _session.Realization.Model.Nodes.Values)
        {
            Collect(node.Element.Properties.Values);
            if (node.Edge is { } edge) { Collect(edge.Properties.Values); }
        }
        if (binaries.Count == 0) { Report("This form has no embedded binary assets."); return; }

        var entries = binaries.ToArray();
        var fields = new StackPanel { Spacing = 5 };
        var asset = new ComboBox
        {
            Items = [.. entries.Select(entry => new SelectionItem($"{entry.Value} ({entry.Key[..12]})"))],
            SelectedIndex = 0, Height = 29
        };
        var grant = new CheckBox { Content = Label("I have permission to redistribute this asset"), Height = 28 };
        var notice = new TextBox { Height = 105, IsMultiline = true, AccessibleName = "Asset license notice" };
        fields.AddChild(asset);
        fields.AddChild(grant);
        fields.AddChild(Label("Developer-supplied license notice"));
        fields.AddChild(notice);
        asset.SelectionChanged += (_, _) => LoadLicense();
        LoadLicense();
        ShowPanel("Embedded asset licenses", new(600, 250), fields,
            ("Save license", () => FileCommand(() =>
            {
                string hash = entries[asset.SelectedIndex].Key;
                DesignAssetLicense? license = !grant.IsChecked && notice.Text.Length == 0 ? null : new(notice.Text, grant.IsChecked);
                Apply(new DesignEdit.SetAssetLicense(hash, license));
            })), ("Cancel", null));

        void Collect(IEnumerable<DesignValue> values)
        {
            foreach (var value in values)
            {
                if (value.LiteralValue is PD.Rendering.Text.TextFormat { Font.Face: { } face })
                {
                    binaries.TryAdd(face.Id.Sha256.ToLowerInvariant(), face.Family + " font");
                }
                if (value.LiteralValue is PD.Rendering.Images.RasterImage image && !image.EncodedSource.IsEmpty)
                {
                    binaries.TryAdd(BinaryAssets.Hash(image.EncodedSource), $"{image.Format} {image.PixelWidth}×{image.PixelHeight}");
                }
            }
        }

        void LoadLicense()
        {
            var license = document.AssetLicenses.GetValueOrDefault(entries[Math.Max(0, asset.SelectedIndex)].Key);
            grant.IsChecked = license?.AllowRedistribution == true;
            notice.Text = license?.Notice ?? "";
        }
    }

    private void SelectProject()
    {
        if (_owner is null || _dialogs is null) { return; }
        string? project = _dialogs.ShowOpenFile(_owner,
            new("Select a local application project", InitialDirectory(), Filters: [new(".NET C# projects", "*.csproj")]));
        if (project is not null) { SetProject(project); Report("Selected " + _projectPath); }
    }

    private void SetProject(string path)
    {
        _projectPath = ApplicationBuild.ValidateProject(path);
        _exportedDocument = null;
        _lastBuild = null;
    }

    private void ChooseBuild()
    {
        if (_buildCancellation is not null) { Report("A build is already running."); return; }
        if (_projectPath is null) { SelectProject(); }
        if (_projectPath is not { } project) { return; }
        var fields = new StackPanel { Spacing = 8 };
        fields.AddChild(new TextBlock { Text = project, Wrap = PD.Rendering.Text.TextWrap.WordOrGrapheme });
        fields.AddChild(new TextBlock
        {
            Text = "Build only a trusted project. The .NET SDK may execute MSBuild targets, generators, and other build-time code.",
            Wrap = PD.Rendering.Text.TextWrap.Word
        });
        var configuration = new ComboBox { Items = [new("Debug"), new("Release")], SelectedIndex = 0, Height = 29 };
        var architecture = new ComboBox { Items = [new("Windows x64"), new("Windows x86")], SelectedIndex = 0, Height = 29 };
        fields.AddChild(configuration);
        fields.AddChild(architecture);
        ShowPanel("Build trusted application", new(660, 225), fields,
            ("Build", () => FileCommand(() => StartBuild(project, configuration.SelectedIndex == 1 ? "Release" : "Debug",
                architecture.SelectedIndex == 1 ? "x86" : "x64"))), ("Cancel", null));
    }

    private void StartBuild(string project, string config, string arch)
    {
        _lastBuild = null;
        var document = _session.Document;
        if (_exportedDocument is { } exported && !DesignDraft.SameDocument(exported, document))
        {
            Report("Export the current design to the selected project before building it.");
            return;
        }
        var cancellation = new CancellationTokenSource();
        _buildCancellation = cancellation;
        Report($"Building {config} win-{arch}…");
        _ = BuildAndPublish();

        async Task BuildAndPublish()
        {
            BuildResult? result = null;
            string? identity = null;
            string? failure = null;
            try
            {
                await Task.Run(async () =>
                {
                    identity = ApplicationBuild.ProjectIdentity(project);
                    result = await ApplicationBuild.Build(project, config, arch, cancellation.Token);
                    if (identity != ApplicationBuild.ProjectIdentity(project))
                    {
                        failure = "Project inputs changed during the build. Build again.";
                    }
                }, cancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { failure = "Build cancelled."; }
            catch (Exception error) when (IsFileFailure(error)) { failure = error.Message; }
            try
            {
                _dispatcher.Post(() =>
                {
                    _buildCancellation = null;
                    cancellation.Dispose();
                    if (_disposed) { return; }
                    if (failure is null && result is { ExitCode: 0 } && _projectPath == project &&
                        ReferenceEquals(document, _session.Document))
                    {
                        _lastBuild = (result, identity!, document);
                        Report($"Build succeeded · {config} win-{arch}");
                    }
                    else { Report(failure ?? (result is { ExitCode: 0 } ? "Build was superseded." : "Build failed.")); }
                    _buildOutput = failure is null ? result?.Output : failure + "\n" + result?.Output;
                    if (!_modalOpen && _buildOutput is { Length: > 0 }) { ShowBuildResults(_buildOutput); }
                });
            }
            catch (InvalidOperationException) { cancellation.Dispose(); }
        }
    }

    private string? _buildOutput;

    private void RunApplication()
    {
        if (_lastBuild is not { } built || _projectPath is not { } project ||
            !ReferenceEquals(_session.Document, built.Document) || built.Identity != ApplicationBuild.ProjectIdentity(project))
        {
            Report("Build the current trusted application before running it.");
            return;
        }
        ApplicationBuild.Run(project, built.Result);
        Report("Started compiled application");
    }

    private void ShowText(string title, string source, int selectedLine = 1)
    {
        var pages = new List<(int Line, string Text)>();
        var buffer = new StringBuilder();
        int line = 1, start = 1;
        foreach (var text in source.ReplaceLineEndings("\n").Split('\n'))
        {
            if (buffer.Length >= 24_000 || line - start >= 280 || (line == selectedLine && selectedLine > 32))
            {
                pages.Add((start, buffer.ToString()));
                buffer.Clear();
                start = line;
            }
            for (int index = 0; index < text.Length; index += 24_000)
            {
                if (buffer.Length != 0 && buffer.Length + Math.Min(24_000, text.Length - index) > 49_000)
                {
                    pages.Add((start, buffer.ToString()));
                    buffer.Clear();
                    start = line;
                }
                buffer.Append(text.AsSpan(index, Math.Min(24_000, text.Length - index)));
            }
            buffer.Append('\n');
            line++;
        }
        pages.Add((start, buffer.ToString()));
        int current = Math.Max(0, pages.FindLastIndex(page => page.Line <= selectedLine));
        var readOnly = new TextBox { IsMultiline = true, IsReadOnly = true, AccessibleName = title };
        var body = new DockPanel();
        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Height = 31 };
        var range = Label("");
        navigation.AddChild(ActionButton("Previous", new(() => ShowPage(Math.Max(0, current - 1)))));
        navigation.AddChild(ActionButton("Next", new(() => ShowPage(Math.Min(pages.Count - 1, current + 1)))));
        navigation.AddChild(range);
        if (pages.Count > 1) { Dock(body, DockSide.Top, navigation); }
        body.AddChild(readOnly);
        ShowPage(current);
        ShowPanel(title, new(950, 635), body,
            ("Copy", () => Report(Root.Clipboard?.TryWriteText(source) == true ? "Copied to clipboard" : "Clipboard unavailable")),
            ("Close", null));

        void ShowPage(int index)
        {
            current = index;
            readOnly.Text = pages[index].Text;
            readOnly.ScrollTo(0, 0);
            range.Text = $"Line {pages[index].Line} · Page {index + 1} of {pages.Count}";
        }
    }

    private void ShowPanel(string title, WindowSize size, LayoutElement body, params (string Label, Action? Action)[] choices) =>
        ShowOwnedPanel(title, size, body, null, null, [.. choices.Select(choice => (choice.Label, choice.Action, true))]);

    private void ShowOwnedPanel(string title, WindowSize size, LayoutElement body, Action? closed,
        LayoutElement? focus, params (string Label, Action? Action, bool Close)[] choices)
    {
        if (_backend is null || _owner is null || _modalOpen) { return; }
        double scale = Math.Max(1, _appearanceService.Scale);
        var ownerSize = _owner.ClientSize;
        var clientSize = new WindowSize(
            Math.Clamp(ownerSize.Width, size.Width, size.Width * scale),
            Math.Clamp(ownerSize.Height * .9, size.Height, size.Height * scale));
        var window = (IPlatformOwnedWindow)_backend.CreateWindow(new WindowOptions
        {
            Owner = _owner, Title = title, InitialClientSize = clientSize,
            StartupPlacement = WindowStartupPlacement.CenterOwner
        });
        var root = new ControlRoot { TextServices = _appearanceService.Text, Clipboard = WindowsPlatform.GetClipboard(window) };
        _dialogRoot = root;
        _dialogWindow = window;
        ApplyShellTheme(root);
        bool preferences = title == "Preferences";
        if (preferences && _preferences.PreferencesPlacement is { } restore && window is IPlatformWindowPlacement position)
        {
            _ = position.TryRestoreState(restore);
        }
        var content = new DockPanel { Padding = new(10) };
        foreach (var plot in Descendants(body).Prepend(body).OfType<Control>().Where(control => control is GraphEditor or TimelineEditor))
        {
            ConfigurePlot(plot);
        }
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, MinHeight = 34 };
        Dock(content, DockSide.Bottom, actions);
        content.AddChild(body);
        root.Content = content;
        Action? result = null;
        foreach (var choice in choices)
        {
            Action? selected = choice.Action;
            actions.AddChild(ActionButton(choice.Label, new(() =>
            {
                if (choice.Close) { result = selected; window.Close(); }
                else { selected?.Invoke(); }
            })));
        }
        root.AddHandler(InputEvents.KeyPressed, (_, args) =>
        {
            if (args.Input.LogicalKey == Key.Escape) { args.Handled = true; window.Close(); }
        });
        var tree = new VisualTree(_dispatcher) { Root = root };
        var input = new InputManager(tree);
        IDisposable? presentation = null;
        bool ready = false;
        try
        {
            presentation = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(),
                DesignerAppearance.Background, input, enableAccessibility: true);
            if (preferences && window is IPlatformWindowPlacement placement)
            {
                window.Closing += (_, _) =>
                {
                    try { _pendingPreferencesPlacement = placement.CaptureRestoreState(); }
                    catch (System.ComponentModel.Win32Exception error) { Report(error.Message); }
                };
            }
            window.Closed += (_, _) => _dispatcher.Post(() =>
            {
                if (!ready) { return; }
                presentation.Dispose();
                input.Dispose();
                tree.Dispose();
                window.Dispose();
                _modalOpen = false;
                _dialogRoot = null;
                _dialogWindow = null;
                if (!_disposed) { try { result?.Invoke(); } finally { closed?.Invoke(); } }
            });
            _modalOpen = true;
            _ = window.ShowDialogAsync();
            ready = true;
            if (focus is Control control) { _dispatcher.Post(() => { if (ReferenceEquals(_dialogRoot, root)) { control.TryFocus(); } }); }
        }
        catch
        {
            _modalOpen = false;
            _dialogRoot = null;
            _dialogWindow = null;
            presentation?.Dispose();
            input.Dispose();
            tree.Dispose();
            window.Dispose();
            throw;
        }
    }

    private LayoutElement CreateInspector()
    {
        var panel = new DockPanel { Padding = new(5, 3, 5, 3) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, MinHeight = 31 };
        var properties = ActionButton("Properties", new(() => SetInspectorMode(false)));
        var events = ActionButton("Events", new(() => SetInspectorMode(true)));
        Styling.SetClasses(properties, ["icon-button", "tool-selected"]);
        Styling.SetClasses(events, ["icon-button"]);
        _propertySearch.Margin = new(0, 3, 0, 3);
        buttons.AddChild(AddCommand("inspect-properties", properties));
        buttons.AddChild(AddCommand("inspect-events", events));
        Dock(panel, DockSide.Top, buttons);
        Dock(panel, DockSide.Top, _propertySearch);
        Dock(panel, DockSide.Top, _propertyView);
        _propertyFilters.AddChild(_modifiedProperties);
        _propertyFilters.AddChild(_advancedProperties);
        Dock(panel, DockSide.Top, _propertyFilters);
        Dock(panel, DockSide.Top, _resourceStrip);
        _inspector.Category = descriptor => _propertyView.SelectedIndex == 0 ? FilteredInspection.Category(descriptor).ToString() : null;
        _propertySearch.TextChanged += (_, _) => _propertySource?.Refresh();
        _propertyView.SelectionChanged += (_, _) => _propertySource?.Refresh();
        _modifiedProperties.CheckedChanged += (_, _) => _propertySource?.Refresh();
        _advancedProperties.CheckedChanged += (_, _) => _propertySource?.Refresh();
        var pages = new OverlayPanel();
        pages.AddChild(_inspector);
        pages.AddChild(_events);
        pages.AddChild(_brushPage);
        _events.Visibility = Visibility.Collapsed;
        panel.AddChild(pages);
        return panel;
    }

    private void SetInspectorMode(bool events)
    {
        CloseBrushPage();
        _showEvents = events;
        Styling.SetClasses(_commands["inspect-properties"], events ? ["icon-button"] : ["icon-button", "tool-selected"]);
        Styling.SetClasses(_commands["inspect-events"], events ? ["icon-button", "tool-selected"] : ["icon-button"]);
        _events.Visibility = events ? Visibility.Visible : Visibility.Collapsed;
        _inspector.Visibility = events ? Visibility.Collapsed : Visibility.Visible;
        _propertySearch.Visibility = _propertyView.Visibility = _propertyFilters.Visibility = _inspector.Visibility;
        _inspectedVersion = -1;
        RefreshInspector(_session.SelectedIds.LastOrDefault());
    }

    private LayoutElement? ResourcePropertyEditor(PropertyEditorContext context)
    {
        string id = context.Row.Descriptor.Id;
        if (!id.StartsWith("resource/", StringComparison.Ordinal) || _propertySource is not { } source ||
            source.ValueType(id["resource/".Length..]) is not { } type) { return null; }
        var model = _session.Realization.Model;
        var names = _session.Document.ResourceLibrary.Values.Where(entry =>
            model.Resources.Values.TryGetValue(entry.Id, out var runtime) && DesignValues.Accepts(type, runtime))
            .Select(entry => entry.Name)
            .Concat(_session.Document.Resources.Where(pair => DesignValues.Accepts(type, pair.Value.LiteralValue))
                .Select(pair => pair.Key))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        int selected = context.Row.Value.EffectiveValue is string current ? Array.IndexOf(names, current) + 1 : 0;
        var choices = new ComboBox { AccessibleName = context.Row.Descriptor.Name, SelectedIndex = -1,
            Items = [new("No resource reference"), .. names.Select(entry => new SelectionItem(entry))] };
        choices.SelectedIndex = selected;
        choices.SelectionChanged += (_, args) =>
        {
            if (args.NewValue >= 0)
            {
                _dispatcher.Post(() =>
                {
                    bool accepted = args.NewValue == 0 ? context.TryClear(out var error) :
                        context.TryCommit(names[args.NewValue - 1], out error);
                    if (!accepted && error is not null) { Report(error); }
                });
            }
        };
        return ResourceRowEditor(choices, context, source, type);
    }

    private void RefreshInspector(Guid id)
    {
        if (!Designing) { id = Guid.Empty; }
        long version = _session.InspectionVersion;
        if (_inspectedId == id && _inspectedVersion == version) { return; }
        _inspectedId = id;
        _inspectedVersion = version;
        RefreshResourceStrip(id);
        if (!_showEvents && id != Guid.Empty)
        {
            var selection = _session.SelectedIds;
            if (_propertySource is null || !ReferenceEquals(_propertySource.Session, _session) ||
                !_propertySource.Selection.AsSpan().SequenceEqual(selection.AsSpan()))
            {
                _propertySource = new(_session, selection, () => _propertySearch.Text, () => _propertyView.SelectedIndex == 0,
                    () => _modifiedProperties.IsChecked, () => _advancedProperties.IsChecked);
                _inspector.Source = _propertySource;
            }
            else { _propertySource.Refresh(); }
        }
        else
        {
            _inspector.Source = null;
            _propertySource = null;
        }
        if (!_showEvents) { _events.Content = null; return; }
        var rows = new StackPanel { Spacing = 7, Padding = new(5) };
        _events.Content = rows;
        if (id == Guid.Empty) { rows.AddChild(Label("Select a control or window.")); return; }
        var window = _session.Document.Window;
        var element = id == window.Id ? null : _session.Realization.Model.Get(id).Element;
        var descriptors = element is null ? _registry.WindowEvents : _registry.Get(element.TypeId).Events;
        var handlers = element?.EventHandlers ?? window.EventHandlers;
        foreach (var entry in descriptors)
        {
            var editor = new TextBox
            {
                Text = handlers.GetValueOrDefault(entry.Id) ?? "", Height = 27, AccessibleName = entry.DisplayName
            };
            rows.AddChild(Label(entry.DisplayName));
            if (entry.HandlerEventArgsType is { } args)
            {
                rows.AddChild(new TextBlock
                {
                    Text = $"void Handler(object? sender, {EventTypeName(args)} e)",
                    Wrap = PD.Rendering.Text.TextWrap.WordOrGrapheme
                });
            }
            var row = new DockPanel();
            Dock(row, DockSide.Right, ActionButton("Set", new(Commit)));
            row.AddChild(editor);
            rows.AddChild(row);
            editor.AddHandler(InputEvents.KeyPressed, (_, routing) =>
            {
                if (routing.Input.LogicalKey != Key.Enter) { return; }
                routing.Handled = true;
                Commit();
            }, RoutingPhase.Tunnel);

            void Commit()
            {
                string handler = editor.Text.Trim();
                _dispatcher.Post(() =>
                {
                    if (_disposed || !Designing || version != _session.InspectionVersion ||
                        _session.SelectedIds.LastOrDefault() != id) { return; }
                    if (Apply(new DesignEdit.SetEventHandler(id, entry.Id, handler.Length == 0 ? null : handler)))
                    {
                        Report(handler.Length == 0 ? "Cleared " + entry.DisplayName : "Assigned " + handler);
                    }
                });
            }
        }
    }

    private sealed class FilteredInspection(DesignerSession session, ImmutableArray<Guid> selection,
        Func<string> search, Func<bool> categorized, Func<bool> modifiedOnly, Func<bool> includeAdvanced)
        : IDocumentPropertyInspection
    {
        private readonly Dictionary<string, Projection> _rows = new(StringComparer.Ordinal);
        private long _projectedVersion = -1;
        internal DesignerSession Session => session;
        internal ImmutableArray<Guid> Selection => selection;
        public event EventHandler? Changed;

        internal void Refresh() => Changed?.Invoke(this, EventArgs.Empty);

        public IReadOnlyList<PropertyRow> GetProperties()
        {
            Project();
            string term = search().Trim();
            var result = _rows.Values.Select(item => item.Row).Where(row => !IsBrushKey(row) &&
                (!modifiedOnly() || row.Value.Local.HasValue) &&
                (includeAdvanced() || Category(row.Descriptor) != InspectorCategory.Advanced) &&
                (term.Length == 0 || row.Descriptor.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    row.Descriptor.Id.Contains(term, StringComparison.OrdinalIgnoreCase)));
            return (categorized() ? result.OrderBy(row => Category(row.Descriptor)).ThenBy(row => row.Descriptor.Name, StringComparer.Ordinal)
                : result.OrderBy(row => row.Descriptor.Name, StringComparer.Ordinal)).ToArray();
        }

        // A DrawingBrush property links shared brushes from its own swatch editor, so its separate key row is omitted.
        private bool IsBrushKey(PropertyRow row) => row.Descriptor.Id.StartsWith("resource/", StringComparison.Ordinal) &&
            _rows.TryGetValue(row.Descriptor.Id["resource/".Length..], out var target) &&
            (Nullable.GetUnderlyingType(target.Row.Descriptor.ValueType) ?? target.Row.Descriptor.ValueType) == typeof(PD.Rendering.DrawingBrush);

        public bool TrySetLocalValue(string id, object? value, out string? error) =>
            TryEdit(id, new(true, value), out _, out error);

        public bool TryClearLocalValue(string id, out string? error) =>
            TryEdit(id, default, out _, out error);

        public string? Describe(string id) => _rows.TryGetValue(id, out var item) && item.Mixed ? "Mixed" : null;
        internal Type? ValueType(string id) => _rows.GetValueOrDefault(id)?.Row.Descriptor.ValueType;

        public bool TryEdit(string id, PropertyValueLayer value, out bool changed, out string? error)
        {
            changed = false;
            if (!selection.AsSpan().SequenceEqual(session.SelectedIds.AsSpan()))
            {
                error = "The selection has changed.";
                return false;
            }
            Project();
            if (!_rows.TryGetValue(id, out var item))
            {
                error = "This property is unavailable for the selection.";
                return false;
            }
            var edits = ImmutableArray.CreateBuilder<DesignEdit>(selection.Length);
            foreach (Guid target in selection)
            {
                var inspection = (DesignInspection)session.Inspect(target);
                object? next = value.Value;
                if (next is PropertyValueTransform transform)
                {
                    var original = inspection.GetProperties().Single(row => row.Descriptor.Id == id).Value.EffectiveValue;
                    try { next = transform.Apply(original); }
                    catch (Exception failure) when (failure is ArgumentException or FormatException)
                    {
                        error = failure.Message;
                        return false;
                    }
                }
                if (!inspection.TryPrepare(item.Row.Descriptor, next, !value.HasValue, out var edit, out error))
                {
                    return false;
                }
                edits.Add(edit!);
            }
            long revision = session.DocumentRevision;
            bool accepted = session.TryApply(edits.Count == 1 ? edits[0] :
                new DesignEdit.Batch("Edit " + item.Row.Descriptor.Name, edits.MoveToImmutable()), out error);
            changed = accepted && revision != session.DocumentRevision;
            return accepted;
        }

        private void Project()
        {
            long version = session.InspectionVersion;
            if (_projectedVersion == version) { return; }
            _rows.Clear();
            for (int index = 0; index < selection.Length; index++)
            {
                Guid target = selection[index];
                if (!session.Realization.Model.Contains(target, session.Document.Window.Id)) { _rows.Clear(); break; }
                var rows = session.Inspect(target).GetProperties();
                if (index == 0)
                {
                    foreach (PropertyRow row in rows)
                    {
                        if (selection.Length == 1 || row.Descriptor.Property is not null)
                        {
                            _rows.Add(row.Descriptor.Id, new(row, false));
                        }
                    }
                    continue;
                }

                var candidates = rows.ToDictionary(row => row.Descriptor.Id, StringComparer.Ordinal);
                foreach (var (id, current) in _rows.ToArray())
                {
                    if (!candidates.TryGetValue(id, out var next) || current.Row.Descriptor != next.Descriptor)
                    {
                        _rows.Remove(id);
                        continue;
                    }
                    var value = current.Row.Value;
                    bool mixed = current.Mixed || value != next.Value ||
                        (value.EffectiveValue is double a && next.Value.EffectiveValue is double b &&
                            BitConverter.DoubleToInt64Bits(a) != BitConverter.DoubleToInt64Bits(b));
                    if (!value.Local.HasValue && next.Value.Local.HasValue) { value = value with { Local = next.Value.Local }; }
                    _rows[id] = new(current.Row with { Value = value }, mixed);
                }
            }
            _projectedVersion = version;
        }

        internal static InspectorCategory Category(PropertyRowDescriptor descriptor)
        {
            string id = descriptor.Id;
            string name = descriptor.Property?.Name ?? descriptor.Name;
            if (name.StartsWith("Accessible", StringComparison.Ordinal) || name is "IsTabStop" or "TabIndex" or "Focusable")
            {
                return InspectorCategory.Accessibility;
            }
            if (name.Contains("TextFormat", StringComparison.Ordinal) || name.Contains("Font", StringComparison.Ordinal))
            {
                return InspectorCategory.Typography;
            }
            if (id.StartsWith("layout.", StringComparison.Ordinal) || id.StartsWith("slot/", StringComparison.Ordinal) ||
                descriptor.Property?.OwnerType == typeof(LayoutElement) || name.Contains("client size", StringComparison.Ordinal))
            {
                return InspectorCategory.Layout;
            }
            if (id.StartsWith("resource/", StringComparison.Ordinal) || name is "Template" or "Opacity" ||
                descriptor.Property is { } property && (property.ValueOptions & PropertyValueOptions.Styleable) != 0)
            {
                return InspectorCategory.Appearance;
            }
            if (name.StartsWith("Is", StringComparison.Ordinal) || name is "Minimum" or "Maximum" or "Step" or "Value")
            {
                return InspectorCategory.Behavior;
            }
            return id.StartsWith("designer/", StringComparison.Ordinal) || name is "Title" or "Text" or "Name"
                ? InspectorCategory.General : InspectorCategory.Advanced;
        }

        internal enum InspectorCategory { General, Layout, Appearance, Typography, Behavior, Accessibility, Advanced }
        private sealed record Projection(PropertyRow Row, bool Mixed);
    }

    private static string EventTypeName(Type type)
    {
        if (type == typeof(bool)) { return "bool"; }
        if (type == typeof(int)) { return "int"; }
        if (type == typeof(double)) { return "double"; }
        if (type == typeof(string)) { return "string"; }
        return type.IsGenericType ? type.Name.Split((char)96)[0] +
            "<" + string.Join(", ", type.GetGenericArguments().Select(EventTypeName)) + ">" : type.Name;
    }
}
