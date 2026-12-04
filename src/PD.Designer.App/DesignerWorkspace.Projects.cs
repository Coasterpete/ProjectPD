using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Layout;
using PD.Platform;
using PD.Serialization;
using PD.Serialization.CSharp;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private sealed record ProjectTab(DesignerSession Session, DesignerSurface Surface, DesignDocument? Saved);
    private ApplicationProjectFiles.Project? _applicationProject;
    private DesignProjectDocument? _savedProject;
    private ApplicationProjectFiles? _applicationFiles;
    private readonly Dictionary<Guid, ProjectTab> _projectOpenTabs = [];
    private readonly Border _projectArtboard = new();
    private TabControl? _projectTabs;
    private DockPanel? _projectDocumentShell;
    private bool _updatingProjectTabs;
    private readonly Stack<(string? Path, DesignDocument? Document)> _libraryUndo = new();
    private readonly Stack<(string? Path, DesignDocument? Document)> _libraryRedo = new();

    private ApplicationProjectFiles ProjectFiles => _applicationFiles ??= new(
        new DesignDocumentCodec(_registry, _appearance.Assets), new CSharpApplicationGenerator(_registry));

    private bool HasDirtyWork => IsDirty || _applicationProject is { } project &&
        (_savedProject != project.Manifest || project.LibraryDirty || project.Hashes.Values.Any(hash => hash is null) ||
            _projectOpenTabs.Values.Any(tab => Dirty(tab.Session.Document, tab.Saved)));

    private static bool Dirty(DesignDocument document, DesignDocument? saved) =>
        !ReferenceEquals(document, saved) && (saved is null || !DesignDraft.SameDocument(document, saved));

    private void NewAuthoredProject()
    {
        if (_owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowSaveFile(_owner, ProjectPicker("New authored project"));
        if (path is null) { return; }
        path = Path.GetFullPath(path);
        if (File.Exists(path) || !path.EndsWith(DesignProjectCodec.FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("Choose a new .pdproject filename.");
        }
        string name = Path.GetFileNameWithoutExtension(path);
        var document = CreateNewForm("WelcomeWindow");
        var manifest = new DesignProjectDocument(Guid.NewGuid(), name, _sourceNamespace, document.Id,
            [new(document.Id, "Welcome", $"Forms/{document.Id:N}.pdform")], null,
            new("Generated", DesignSourceStyle.FullyQualified, DesignRuntimeTarget.Windows));
        var project = new ApplicationProjectFiles.Project(path, manifest, null, null,
            new() { [document.Id] = document }, new() { [document.Id] = null });
        ReplaceIfConfirmed(() =>
        {
            ProjectFiles.SaveAll(project, new HashSet<Guid> { document.Id });
            OpenProjectWorkspace(project);
        });
    }

    private void OpenAuthoredProject()
    {
        if (_owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowOpenFile(_owner, ProjectPicker("Open authored project"));
        if (path is null) { return; }
        var project = ProjectFiles.Open(path);
        ReplaceIfConfirmed(() => OpenProjectWorkspace(project));
    }

    internal void OpenEvidenceProject(string path) => OpenProjectWorkspace(ProjectFiles.Open(path));

    private FileDialogOptions ProjectPicker(string title) => new(title, InitialDirectory(), "Application", "pdproject",
        [new("ProjectPD projects", "*.pdproject")]);

    private void OpenProjectWorkspace(ApplicationProjectFiles.Project project)
    {
        var startup = project.Documents[project.Manifest.StartupFormId];
        var services = new DesignerPreviewServices(_appearance.Text, _appearance.Theme);
        var session = project.Library is { } library ? new DesignerSession(_dispatcher, _registry, startup, services, library)
            : new DesignerSession(_dispatcher, _registry, startup, services);
        var prepared = new ProjectTab(session, new DesignerSurface(session), session.Document);
        LeaveAuthoredProject();
        _applicationProject = project;
        _savedProject = project.Manifest;
        _projectTabs ??= CreateProjectTabs();
        _projectDocumentShell ??= CreateProjectShell();
        string path = ProjectFormPath(project.Manifest.Forms.First(form => form.FormId == startup.Id));
        InstallDocument(startup, true, path, project.Hashes[startup.Id], prepared, inProject: true);
        _session.TrySelect([startup.Window.Id]);
        _surface.FitToView();
        _projectOpenTabs[startup.Id] = prepared;
        RefreshProjectTabs();
        RememberRecent(project.Path);
        Report("Opened project " + project.Manifest.Name);
    }

    private TabControl CreateProjectTabs()
    {
        var tabs = new TabControl { Height = 29, AccessibleName = "Open project forms" };
        tabs.SelectionChanged += (_, args) =>
        {
            if (!_updatingProjectTabs && Guid.TryParseExact(args.NewValue, "N", out Guid id))
            {
                FileCommand(() => SwitchProjectForm(id));
            }
        };
        tabs.TabClosing += (_, args) =>
        {
            args.Cancel = true;
            if (Guid.TryParseExact(args.Item.Id, "N", out Guid id))
            {
                _dispatcher.Post(() => FileCommand(() => CloseProjectForm(id)));
            }
        };
        return tabs;
    }

    private DockPanel CreateProjectShell()
    {
        var panel = new DockPanel();
        Dock(panel, DockSide.Top, _projectTabs!);
        panel.AddChild(_projectArtboard);
        return panel;
    }

    private void LeaveAuthoredProject()
    {
        if (_applicationProject is null) { return; }
        foreach (var tab in _projectOpenTabs.Values)
        {
            if (tab.Session != _session)
            {
                tab.Surface.TrySetMode(DesignerMode.Design, out _);
                tab.Session.Dispose();
            }
        }
        _projectOpenTabs.Clear();
        _libraryUndo.Clear();
        _libraryRedo.Clear();
        _projectArtboard.Child = null;
        _applicationProject = null;
        _savedProject = null;
    }

    private void SwitchProjectForm(Guid id)
    {
        var project = RequireProject();
        if (_session.Document.Id == id && _documentOpen && _projectOpenTabs.ContainsKey(id)) { return; }
        var form = project.Manifest.Forms.First(entry => entry.FormId == id);
        if (_documentOpen && _projectOpenTabs.ContainsKey(_session.Document.Id))
        {
            Guid previous = _session.Document.Id;
            _projectOpenTabs[previous] = new(_session, _surface, _savedContent);
            project.Documents[previous] = _session.Document;
        }
        _projectOpenTabs.TryGetValue(id, out var tab);
        InstallDocument(project.Documents[id], true, ProjectFormPath(form), project.Hashes[id], tab, inProject: true);
        _projectOpenTabs[id] = new(_session, _surface, _savedContent);
        RefreshProjectTabs();
        Report("Editing " + form.DisplayName);
    }

    private void RefreshProjectTabs()
    {
        if (_applicationProject is not { } project || _projectTabs is null) { return; }
        _updatingProjectTabs = true;
        try
        {
            _projectTabs.Items = [.. project.Manifest.Forms.Where(form => _projectOpenTabs.ContainsKey(form.FormId))
                .Select(form => new TabItem(form.FormId.ToString("N"), form.DisplayName, new Canvas()) { IsClosable = true })];
            if (_projectOpenTabs.ContainsKey(_session.Document.Id)) { _projectTabs.SelectedId = _session.Document.Id.ToString("N"); }
        }
        finally { _updatingProjectTabs = false; }
    }

    private ApplicationProjectFiles.Project RequireProject() => _applicationProject ??
        throw new InvalidOperationException("Open an authored application project first.");

    private string ProjectFormPath(DesignProjectForm form) => ApplicationProjectFiles.Resolve(
        Path.GetDirectoryName(RequireProject().Path)!, form.RelativePath);

    private void SaveAuthoredProject(bool all)
    {
        var project = RequireProject();
        var dirty = new HashSet<Guid>();
        foreach (var (id, tab) in _projectOpenTabs)
        {
            project.Documents[id] = tab.Session.Document;
            var saved = id == _session.Document.Id ? _savedContent : tab.Saved;
            if (all && Dirty(tab.Session.Document, saved)) { dirty.Add(id); }
        }
        ProjectFiles.SaveAll(project, dirty);
        _savedProject = project.Manifest;
        if (all)
        {
            foreach (Guid id in _projectOpenTabs.Keys.ToArray())
            {
                ProjectTab tab = _projectOpenTabs[id];
                _projectOpenTabs[id] = tab with { Saved = tab.Session.Document };
            }
            if (_projectOpenTabs.ContainsKey(_session.Document.Id)) { MarkSaved(_documentPath!, project.Hashes[_session.Document.Id]!); }
        }
        Report(all ? "Saved project and all forms" : "Saved project");
    }

    private void ChooseProjectForm()
    {
        var project = RequireProject();
        var picker = new ListBox
        {
            AccessibleName = "Project forms",
            Height = 132,
            Items = [.. project.Manifest.Forms.Select(form => new SelectionItem(form.DisplayName))],
            SelectedIndex = 0
        };
        ShowPanel("Open project form", new(460, 190), picker, ("Open", () => FileCommand(() =>
            SwitchProjectForm(project.Manifest.Forms[picker.SelectedIndex].FormId))), ("Cancel", null));
    }

    private void AddProjectForm()
    {
        _ = RequireProject();
        PromptProjectName("Add form", "NewWindow", name =>
        {
            if (!DesignValues.IsIdentifier(name)) { throw new IOException("Use a valid C# type name."); }
            var project = RequireProject();
            if (project.Documents.Values.Any(form => form.Window.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new IOException("A form already uses that C# name.");
            }
            AddProjectDocument(CreateNewForm(name), name);
        });
    }

    private void RenameProjectForm()
    {
        var project = RequireProject();
        Guid id = _session.Document.Id;
        var form = project.Manifest.Forms.Single(item => item.FormId == id);
        PromptProjectName("Rename form", form.DisplayName, name =>
        {
            if (project.Manifest.Forms.Any(item => item.FormId != id && name.Equals(item.DisplayName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new IOException("A form already uses that display name.");
            }
            project.Manifest = project.Manifest with { Forms = project.Manifest.Forms.Replace(form, form with { DisplayName = name }) };
            RefreshProjectTabs();
        });
    }

    private void DuplicateProjectForm()
    {
        _ = RequireProject();
        var original = _session.Document;
        PromptProjectName("Duplicate form", original.Window.Name + "Copy", name =>
        {
            if (!DesignValues.IsIdentifier(name) || RequireProject().Documents.Values.Any(form =>
                form.Window.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new IOException("Use a C# name distinct from the other forms.");
            }
            AddProjectDocument(Duplicate(original, name), name);
        });
    }

    private void AddProjectDocument(DesignDocument document, string display)
    {
        var project = RequireProject();
        project.Documents.Add(document.Id, document);
        project.Hashes.Add(document.Id, null);
        project.Manifest = project.Manifest with
        {
            Forms = project.Manifest.Forms.Add(new(document.Id, display, $"Forms/{document.Id:N}.pdform"))
        };
        SwitchProjectForm(document.Id);
        _savedContent = null;
        _projectOpenTabs[document.Id] = new(_session, _surface, null);
    }

    private void CloseProjectForm() => CloseProjectForm(_session.Document.Id);

    private void CloseProjectForm(Guid id)
    {
        var project = RequireProject();
        if (!_projectOpenTabs.TryGetValue(id, out var tab)) { return; }
        if (_projectOpenTabs.Count < 2)
        {
            Report("Open another form before closing this tab, or open another project.");
            return;
        }
        ConfirmForm(tab, "Close form tab", () =>
        {
            if (id == _session.Document.Id) { SwitchProjectForm(_projectOpenTabs.Keys.First(key => key != id)); }
            if (_projectOpenTabs[id].Saved is { } saved)
            {
                project.Documents[id] = saved;
            }
            _projectOpenTabs.Remove(id);
            tab.Surface.TrySetMode(DesignerMode.Design, out _);
            tab.Session.Dispose();
            RefreshProjectTabs();
        });
    }

    private void RemoveProjectForm()
    {
        var project = RequireProject();
        Guid id = _session.Document.Id;
        if (project.Manifest.StartupFormId == id || project.Manifest.Forms.Any(form => form.OwnerFormId == id))
        {
            throw new IOException("Choose a different startup or owner before removing this form.");
        }
        var tab = _projectOpenTabs[id];
        var form = project.Manifest.Forms.Single(entry => entry.FormId == id);
        ConfirmForm(tab, "Remove form from project", () =>
        {
            SwitchProjectForm(project.Manifest.StartupFormId);
            _projectOpenTabs.Remove(id);
            tab.Surface.TrySetMode(DesignerMode.Design, out _);
            tab.Session.Dispose();
            project.Manifest = project.Manifest with { Forms = project.Manifest.Forms.Remove(form) };
            project.Hashes.Remove(id);
            project.Documents.Remove(id);
            RefreshProjectTabs();
            Report("Removed form from project. The form file remains on disk.");
        });
    }

    private void ConfirmForm(ProjectTab tab, string title, Action action)
    {
        var saved = tab.Session == _session ? _savedContent : tab.Saved;
        if (!Dirty(tab.Session.Document, saved)) { action(); return; }
        ShowPanel(title, new(480, 130), Label("Save this form before continuing?"),
            ("Save All", () => FileCommand(() => { SaveAuthoredProject(true); action(); })),
            ("Discard", () => FileCommand(action)), ("Cancel", null));
    }

    private void SetProjectStartup()
    {
        var project = RequireProject();
        Guid id = _session.Document.Id;
        if (!project.Manifest.Forms.Any(form => form.FormId == id && form.WindowKind == DesignWindowKind.Independent))
        {
            throw new IOException("The startup form must be independent.");
        }
        project.Manifest = project.Manifest with { StartupFormId = id };
        Report("Set startup form to " + _session.Document.Window.Name);
    }

    private void ExportAuthoredProject()
    {
        var project = RequireProject();
        foreach (var (id, tab) in _projectOpenTabs) { project.Documents[id] = tab.Session.Document; }
        var output = ProjectFiles.Export(project);
        Report($"Exported {output.Forms.Count} forms to {project.Manifest.Generation.OutputDirectory}.");
    }

    private void SetProjectSourceStyle(DesignSourceStyle style)
    {
        var project = RequireProject();
        project.Manifest = project.Manifest with { Generation = project.Manifest.Generation with { SourceStyle = style } };
        Report($"Project C# style set to {style}.");
    }

    private void ReplaceProjectLibrary()
    {
        var project = RequireProject();
        if (_dialogs is null || _owner is null) { return; }
        string? file = _dialogs.ShowOpenFile(_owner, FormPicker("Choose a shared resource library"));
        if (file is null) { return; }
        var library = _files.Open(file).Document;
        string path = project.Manifest.SharedLibraryPath ?? "ApplicationResources.pdform";
        if (project.Manifest.SharedLibraryPath is null &&
            File.Exists(ApplicationProjectFiles.Resolve(Path.GetDirectoryName(project.Path)!, path)))
        {
            throw new IOException("A file already occupies the project's shared resource path.");
        }
        var previous = (project.Manifest.SharedLibraryPath, project.Library);
        PublishProjectLibrary(path, library);
        _libraryUndo.Push(previous);
        _libraryRedo.Clear();
        Report("Validated and installed the shared resource library");
    }

    private void MoveLibraryHistory(bool undo)
    {
        var project = RequireProject();
        var source = undo ? _libraryUndo : _libraryRedo;
        if (!source.TryPeek(out var next)) { return; }
        var previous = (project.Manifest.SharedLibraryPath, project.Library);
        PublishProjectLibrary(next.Path, next.Document);
        source.Pop();
        (undo ? _libraryRedo : _libraryUndo).Push(previous);
    }

    private void PublishProjectLibrary(string? path, DesignDocument? library)
    {
        var project = RequireProject();
        if (library is { } candidate && (candidate.Window.Content is not null || !candidate.Features.IsEmpty ||
            !candidate.Resources.IsEmpty))
        {
            throw new IOException("The shared library must be a resource-only form with GUID resources.");
        }
        if (library is not null)
        {
            new DesignDocumentCodec(_registry, _appearance.Assets).Write(Stream.Null, library, FormatRules.LibraryVersion(library));
        }
        var prepared = new Dictionary<DesignerSession, DesignRealization>();
        try
        {
            foreach (var member in project.Manifest.Forms)
            {
                if (_projectOpenTabs.TryGetValue(member.FormId, out var tab))
                {
                    prepared.Add(tab.Session, tab.Session.PrepareSharedLibrary(library));
                }
                else
                {
                    var services = new DesignerPreviewServices(_appearance.Text, _appearance.Theme);
                    using var validation = library is null
                        ? new DesignerSession(_dispatcher, _registry, project.Documents[member.FormId], services)
                        : new DesignerSession(_dispatcher, _registry, project.Documents[member.FormId], services, library);
                }
            }
            var manifest = project.Manifest with { SharedLibraryPath = path };
            DesignProjectCodec.Validate(manifest);
            foreach (var (session, realization) in prepared) { session.InstallSharedLibrary(library, realization); }
            project.Manifest = manifest;
            project.Library = library;
            project.LibraryDirty = library is not null;
            var published = prepared.Keys.ToArray();
            prepared.Clear();
            foreach (var session in published) { session.PublishSharedLibrary(); }
        }
        finally
        {
            foreach (var realization in prepared.Values) { realization.Dispose(); }
        }
    }

    private void EnableSharedResources()
    {
        var project = RequireProject();
        if (project.Library is not { } library) { throw new IOException("Choose a shared application library first."); }
        SetDeclarations(_session.Document.Features with { SharedResourceIds = [.. library.ResourceLibrary.Keys.Order()] });
        Report("Shared resources are available in this form's property-key editors");
    }

    private void PromptProjectName(string title, string current, Action<string> accept)
    {
        var edit = new TextBox { Text = current, AccessibleName = title };
        ShowPanel(title, new(430, 128), edit, ("Save", () => FileCommand(() =>
        {
            string name = edit.Text.Trim();
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            accept(name);
        })), ("Cancel", null));
    }

    private static DesignDocument Duplicate(DesignDocument original, string name)
    {
        var ids = new Dictionary<Guid, Guid>();
        Guid Fresh(Guid id)
        {
            if (!ids.TryGetValue(id, out Guid next)) { ids.Add(id, next = Guid.NewGuid()); }
            return next;
        }
        DesignElement Copy(DesignElement item) => item with
        {
            Id = Fresh(item.Id),
            Children = [.. item.Children.Select(child => child with { Element = Copy(child.Element) })]
        };
        var content = original.Window.Content is { } root ? Copy(root) : null;
        var f = original.Features;
        return original with
        {
            Id = Fresh(original.Id),
            Window = original.Window with { Id = Fresh(original.Window.Id), Name = name, Content = content },
            Features = f with
            {
                Bindings = [.. f.Bindings.Select(item => item with { TargetId = Fresh(item.TargetId) })],
                Commands = [.. f.Commands.Select(item => item with { TargetId = Fresh(item.TargetId) })],
                Shortcuts = [.. f.Shortcuts.Select(item => item with { ScopeId = item.ScopeId is Guid id ? Fresh(id) : null })],
                Transitions = [.. f.Transitions.Select(item => item with { TargetId = Fresh(item.TargetId) })],
                Inspections = [.. f.Inspections.Select(item => item with { TargetId = Fresh(item.TargetId) })],
                CaptionButtons = [.. f.CaptionButtons.Select(item => item with { TargetId = Fresh(item.TargetId) })],
                Trees = [.. f.Trees.Select(item => item with { TargetId = Fresh(item.TargetId) })],
                Workspaces = [.. f.Workspaces.Select(item => item with
                {
                    TargetId = Fresh(item.TargetId),
                    Layout = item.Layout with
                    {
                        Root = CopyNode(item.Layout.Root),
                        HiddenPaneIds = [.. item.Layout.HiddenPaneIds.Select(PaneId)]
                    }
                })]
            }
        };
        string PaneId(string id) => Guid.TryParseExact(id, "N", out Guid value) ? Fresh(value).ToString("N") : id;
        DockNode CopyNode(DockNode node) => node switch
        {
            DockGroup group => group with { PaneIds = [.. group.PaneIds.Select(PaneId)],
                SelectedPaneId = group.SelectedPaneId is null ? null : PaneId(group.SelectedPaneId) },
            DockSplit split => split with { First = CopyNode(split.First), Second = CopyNode(split.Second) },
            _ => throw new IOException("Unknown workspace node.")
        };
    }
}
