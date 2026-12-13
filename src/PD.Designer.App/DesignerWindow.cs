using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PD.Serialization;
using PD.Serialization.CSharp;
using PD.Themes;
using PD.Rendering.Skia;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow : Window
{
    private readonly DesignControlRegistry _registry = DesignControlRegistry.CreateApplicationCatalog();
    private readonly PD.Rendering.AssetServices _assets = SkiaAssetServices.Create();
    private readonly DocumentFiles _documents;
    private readonly ProjectExporter _exporter;
    private readonly ApplicationProjectFiles _projects;
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBox _code = ReadOnlyText();
    private readonly TextBox _output = ReadOnlyText();
    private readonly ContentControl _artboard = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private readonly TreeView _hierarchy = new();
    private readonly StackPanel _inspector = new() { Spacing = 7, Margin = new Avalonia.Thickness(9) };
    private readonly StackPanel _resources = new() { Spacing = 7, Margin = new Avalonia.Thickness(9) };
    private readonly ComboBox _forms = new() { MinWidth = 165, IsVisible = false };
    private readonly Button _preview = new() { Content = "Preview" };
    private readonly SettingsStore _settings;
    private readonly LayoutTransformControl _interface = new();
    private readonly Menu _menu = new();
    private readonly ContentControl _dockedResourceEditor = new() { IsVisible = false, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch };
    private readonly Dictionary<Guid, (DesignerSession Session, DesignerSurface Surface)> _projectTabs = [];
    private DesignerSession _session = null!;
    private DesignerSurface _surface = null!;
    private ApplicationProjectFiles.Project? _project;
    private string? _path;
    private string? _fingerprint;
    private DesignDocument _savedDocument = null!;
    private long _shownRevision = -1;
    private ImmutableArray<Guid> _shownSelection = [];
    private string _namespace = "DesignedApplication";
    private CSharpFormSourceStyle _sourceStyle = CSharpFormSourceStyle.Readable;
    private bool _refreshQueued;
    private bool _refreshing;
    private bool _busy;
    private bool _closeConfirmed;
    private bool _dark = true;
    private string? _buildProjectPath;
    private string? _buildIdentity;
    private BuildResult? _buildResult;

    internal DesignerWindow(string? initialPath = null, string? settingsDirectory = null)
    {
        settingsDirectory ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectPD", "Designer");
        _settings = new(Path.Combine(settingsDirectory, "avalonia-settings.json"));
        RegisterCommands(settingsDirectory);
        var codec = new DesignDocumentCodec(_registry, _assets);
        _documents = new(codec);
        _exporter = new(_registry, _documents);
        _projects = new(codec, new(_registry));

        Title = "PD Designer";
        Width = 1380;
        Height = 850;
        MinWidth = 840;
        MinHeight = 560;
        _dark = !_settings.TryGet("dark", out var dark) || dark?.ToString() != "false";
        RestoreAppearance();
        _interaction = DesignerInteractionPreferences.Load(_settings);
        _interface.Child = Compose();
        Content = _interface;
        ApplyInteractionPreferences();
        RestoreWorkspace();
        _code.AttachedToVisualTree += (_, _) => EnsureSource();
        foreach (var host in _paneHosts.Values)
        {
            host.SelectionChanged += (_, _) =>
            {
                if (host.SelectedItem is TabItem tab && ReferenceEquals(tab.Content, _code)) { EnsureSource(); }
            };
        }

        _hierarchy.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && Designing && _hierarchy.SelectedItem is TreeViewItem { Tag: Guid id })
            {
                _session.TrySelect([id]);
            }
        };
        _hierarchy.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (Designing && e.GetCurrentPoint(_hierarchy).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed &&
                e.Source is Visual visual && visual.GetSelfAndVisualAncestors().OfType<TreeViewItem>().FirstOrDefault() is { } row)
            {
                _hierarchy.SelectedItem = row;
                row.Focus();
            }
        }, RoutingStrategies.Tunnel);
        _forms.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && _forms.SelectedItem is DesignProjectForm form) { SwitchForm(form.FormId); }
        };
        Closing += OnClosing;
        Closed += (_, _) => DisposeSessions();

        Install(NewDocument("MainWindow"));
        Report("Drag a control from the toolbox onto the form.");
        if (!string.IsNullOrWhiteSpace(initialPath))
        {
            Opened += (_, _) => Run(() => OpenPath(initialPath));
        }
    }

    internal DesignerSession Session => _session;
    internal DesignerSurface Surface => _surface;
    private bool Designing => _surface.Mode == DesignerMode.Design;

    private Control Compose()
    {
        var search = new TextBox { PlaceholderText = "Find controls" };
        var palette = new StackPanel { Spacing = 2 };
        void UpdateToolbox()
        {
            palette.Children.Clear();
            foreach (var category in _registry.Search(search.Text).GroupBy(item => item.Category).OrderBy(group => group.Key))
            {
                palette.Children.Add(new TextBlock { Text = category.Key, FontWeight = FontWeight.SemiBold, Margin = new Avalonia.Thickness(6, 8, 0, 2) });
                foreach (var item in category)
                {
                    var row = new Border { Background = Brushes.Transparent, Focusable = true,
                        Child = new TextBlock { Text = item.DisplayName, TextWrapping = TextWrapping.Wrap, IsHitTestVisible = false } };
                    row.Classes.Add("toolbox-row");
                    Avalonia.Automation.AutomationProperties.SetName(row, item.DisplayName);
                    Action insert = () =>
                    {
                        if (_surface.CreateToolboxInsert(item.TypeId) is { } edit && Apply(edit)) { _surface.Focus(); }
                        else if (_surface.LastInteractionError is { } error) { Report(error); }
                    };
                    BindLocal(row, "toolbox.insert", insert);
                    row.ContextMenu = new ContextMenu { Items = { Command("toolbox.insert", insert, ShortcutScope.Toolbox) } };
                    row.AddHandler(PointerPressedEvent, (_, e) =>
                    {
                        if (_surface.TryBeginToolboxDrag(item.TypeId, e)) { e.Handled = true; }
                    }, RoutingStrategies.Tunnel);
                    palette.Children.Add(row);
                }
            }
        }
        search.TextChanged += (_, _) => UpdateToolbox();
        UpdateToolbox();

        var toolbox = new DockPanel { Margin = new Avalonia.Thickness(8) };
        DockPanel.SetDock(search, Dock.Top);
        toolbox.Children.Add(search);
        toolbox.Children.Add(Scroll(palette));
        var left = PaneTabs("left", ("toolbox", "Toolbox", toolbox, search), ("hierarchy", "Hierarchy", _hierarchy, _hierarchy));
        var right = PaneTabs("right", ("inspector", "Properties and events", Scroll(_inspector), null),
            ("resources", "Resources", Scroll(_resources), null));
        var bottom = PaneTabs("bottom", ("source", "Generated C#", _code, _code), ("output", "Output", _output, _output));

        _work = new Grid { ColumnDefinitions = new ColumnDefinitions("225,5,*,5,340"), RowDefinitions = new RowDefinitions("*,5,185") };
        Add(_work, left, 0, 0, rowSpan: 3);
        Add(_work, PanelSplitter("left", GridResizeDirection.Columns), 1, 0, rowSpan: 3);
        _artboardScale.Child = _artboard;
        Add(_work, _artboardScale, 2, 0);
        Add(_work, _dockedResourceEditor, 2, 0);
        Add(_work, PanelSplitter("bottom", GridResizeDirection.Rows), 2, 1);
        Add(_work, bottom, 2, 2);
        Add(_work, PanelSplitter("right", GridResizeDirection.Columns), 3, 0, rowSpan: 3);
        Add(_work, right, 4, 0, rowSpan: 3);

        var tools = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Margin = new Avalonia.Thickness(9, 5), ItemSpacing = 5 };
        foreach (Control control in new Control[]
        {
            CommandButton("file.open", "Open"), CommandButton("file.save"), CommandButton("edit.undo"), CommandButton("edit.redo"),
            CommandButton("view.preview", existing: _preview), CommandButton("view.fit", "Fit"), _forms
        })
        {
            control.Classes.Add("designer-toolbar");
            tools.Children.Add(control);
        }

        MenuItem Group(string title, params string[] ids) => MenuGroup(title, ids.Select(id => Command(id)).ToArray());
        _menu.ItemsSource = new[]
        {
            Group("_File", "file.new", "file.open", "file.save", "file.saveAs", "file.newProject", "file.addForm",
                "file.previousForm", "file.nextForm", "file.exit"),
            Group("_Edit", "edit.undo", "edit.redo", "edit.cut", "edit.copy", "edit.paste", "edit.pasteInPlace", "edit.duplicate",
                "edit.delete", "edit.rename", "edit.selectAll", "edit.selectParent", "edit.clearSelection"),
            Group("_Arrange", "arrange.align.left", "arrange.align.horizontalCenter", "arrange.align.right", "arrange.align.top",
                "arrange.align.verticalCenter", "arrange.align.bottom", "arrange.distributeHorizontal", "arrange.distributeVertical",
                "arrange.resize.wider", "arrange.resize.narrower", "arrange.resize.taller", "arrange.resize.shorter", "arrange.front", "arrange.back"),
            MenuGroup("_View", Command("view.palette"), Command("view.preview"), Command("view.fit"), Command("view.frameSelection"),
                Command("view.zoomIn"), Command("view.zoomOut"), Command("view.zoomActual"), Command("view.grid"), Command("view.snap"),
                Command("view.rulers"), Command("view.guides"), Group("Workspace", "workspace.artboard", "workspace.show.toolbox",
                    "workspace.show.hierarchy", "workspace.show.inspector", "workspace.show.resources", "workspace.show.source",
                    "workspace.show.output", "workspace.toggle.left", "workspace.toggle.right", "workspace.toggle.bottom")),
            Group("_Code", "code.readable", "code.qualified", "code.namespace", "code.refresh", "code.copy", "code.export",
                "application.declarations", "application.export", "application.build", "application.run"),
            Group("_Resources", "resource.manager", "resource.functionLibrary", "resource.new", "resource.import",
                "resource.importLibrary", "resource.exportLibrary", "workspace.show.resources"),
            Group("_Preferences", "preferences.interface", "preferences.shortcuts", "appearance.toggle", "appearance.openTheme", "appearance.editTheme")
        };

        foreach (var (host, scope) in new[] { ((Control)_hierarchy, ShortcutScope.Hierarchy), (_artboard, ShortcutScope.Artboard) })
        {
            host.ContextMenu = new ContextMenu
            {
                ItemsSource = new[] { "edit.cut", "edit.copy", "edit.paste", "edit.duplicate", "edit.delete", "edit.rename", "edit.selectParent" }
                    .Select(id => Command(id, preferredScope: scope)).ToArray()
            };
            if (host == _artboard) { host.ContextMenu.Opening += (_, e) => e.Cancel = !Designing; }
        }

        var root = new DockPanel();
        DockPanel.SetDock(_menu, Dock.Top);
        DockPanel.SetDock(tools, Dock.Top);
        var status = new Border { Padding = new Avalonia.Thickness(10, 5), Child = _status };
        DockPanel.SetDock(status, Dock.Bottom);
        _shellFontRoots.AddRange([_menu, tools, status]);
        root.Children.Add(_menu);
        root.Children.Add(tools);
        root.Children.Add(status);
        root.Children.Add(_work);
        return root;
    }

    private static void Add(Grid grid, Control control, int column, int row, int rowSpan = 1)
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        Grid.SetRowSpan(control, rowSpan);
        grid.Children.Add(control);
    }

    private static GridSplitter Split(GridResizeDirection direction) => new()
    {
        ResizeDirection = direction, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
    };

    private static MenuItem MenuGroup(string title, params MenuItem[] children) => new() { Header = title, ItemsSource = children };

    private static Button ActionButton(string title, Action action)
    {
        var button = new Button { Content = title };
        button.Click += (_, _) => action();
        return button;
    }

    private static ScrollViewer Scroll(Control content) => new()
    {
        Content = content, AllowAutoHide = false,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
    };

    private static TextBox ReadOnlyText() => new()
    {
        IsReadOnly = true, AcceptsReturn = true,
        FontFamily = new FontFamily("avares://PD.Designer.App/Assets/Fonts#Overpass Mono"),
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
    };

    private static DesignDocument NewDocument(string name) => new(Guid.NewGuid(),
        new(Guid.NewGuid(), name, new(740, 550), BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid() },
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues);

    internal void Install(DesignDocument document, string? path = null, string? fingerprint = null)
    {
        var services = DesignerPreviewServices.Default with { Variant = Avalonia.Styling.ThemeVariant.Light };
        var candidate = _project?.Library is { } library
            ? new DesignerSession(Dispatcher.UIThread, _registry, document, services, library)
            : new DesignerSession(Dispatcher.UIThread, _registry, document, services);
        var surface = new DesignerSurface(candidate) { ShowLayoutGuides = true, UseDesignerKeymap = true };
        surface.InteractionFinished += (_, _) =>
        {
            if (surface.LastInteractionError is { } error) { Report(error); }
        };
        surface.ElementActivated += (_, args) =>
        {
            if (candidate.Realization.Model.Nodes.TryGetValue(args.ElementId, out var node) &&
                node.Element.PlotResourceId is Guid resource)
            {
                args.Handled = Invoke("resource.editAssigned", () => Run(() => EditResource(resource)));
            }
        };
        if (_project is not null)
        {
            _projectTabs.Add(document.Id, (candidate, surface));
            candidate.EditRecorded = () => _projectHistory.Record(new("Edit form",
                () => ReplayForm(candidate, true), () => ReplayForm(candidate, false)));
        }
        Use(candidate, surface, path, fingerprint);
    }

    private void Use(DesignerSession session, DesignerSurface surface, string? path, string? fingerprint)
    {
        if (_session is not null)
        {
            if (!Designing) { _surface.TrySetMode(DesignerMode.Design, out _); }
            _surface.CancelGesture();
            _session.Changed -= SessionChanged;
            _artboard.Content = null;
            if (!ReferenceEquals(_session, session) && !_projectTabs.Values.Any(tab => ReferenceEquals(tab.Session, _session)))
            {
                _session.Dispose();
            }
        }

        _session = session;
        _surface = surface;
        _surface.ResizeHandleHitRadius = _interaction.ResizeRadius;
        _path = path;
        _fingerprint = fingerprint;
        _savedDocument = session.Document;
        _shownRevision = -1;
        _artboard.Content = surface;
        ApplyAppearance();
        _preview.Content = "Preview";
        _inspector.IsEnabled = _resources.IsEnabled = true;
        _session.Changed += SessionChanged;
        if (session.SelectedIds.IsEmpty) { _session.TrySelect([session.Document.Window.Id]); }
        Refresh();
    }

    private void SessionChanged(object? sender, EventArgs e)
    {
        if (_refreshQueued) { return; }
        _refreshQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _refreshQueued = false;
            if (!_closeConfirmed) { Refresh(); }
        }, DispatcherPriority.Background);
    }

    internal Action<string, long>? RefreshSample { get; set; }

    internal void Refresh()
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        void Sample(string name)
        {
            if (RefreshSample is null) { return; }
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            RefreshSample(name, now - start);
            start = now;
        }
        _refreshing = true;
        try
        {
            var document = _session.Document;
            var previous = _shownRevision < 0 ? null : _shownDocument;
            bool selectionChanged = !_shownSelection.SequenceEqual(_session.SelectedIds);
            bool changed = _shownRevision != _session.DocumentRevision;
            if (changed)
            {
                _shownRevision = _session.DocumentRevision;
                _shownDocument = document;
                if (previous is null || previous.Window.Name != document.Window.Name ||
                    !SameHierarchy(previous.Window.Content, document.Window.Content))
                {
                    _hierarchy.ItemsSource = new[] { Node(document.Window.Id, document.Window.Name, document.Window.Content) };
                }
                Sample("tree");
                _sourcePending = true;
                if (_code.IsAttachedToVisualTree() && _code.IsEffectivelyVisible) { EnsureSource(); }
                Sample("source");
                if (previous is null || !document.ResourceLibrary.IsEmpty || !document.Resources.IsEmpty ||
                    !previous.ResourceLibrary.IsEmpty || !previous.Resources.IsEmpty || _project is not null)
                {
                    RefreshResources();
                }
                Sample("resources");
            }
            else if (selectionChanged && Equals(_resourceFilter.SelectedItem, ResourceCatalog.SelectionFilter)) { RefreshResources(); }
            SelectTree();
            Sample("selection");
            if (changed || selectionChanged)
            {
                _shownSelection = _session.SelectedIds;
                RefreshInspector(!selectionChanged && previous is not null && previous.Resources == document.Resources &&
                    previous.ResourceLibrary == document.ResourceLibrary && previous.Features == document.Features &&
                    _shownLibrary == _project?.Library);
                _shownLibrary = _project?.Library;
                Sample("inspector");
            }
            Title = $"{_session.Document.Window.Name}{(IsDirty ? " *" : "")} — PD Designer";
        }
        finally { _refreshing = false; Sample("title"); }
    }

    private TreeViewItem Node(Guid id, string name, DesignElement? child)
    {
        var node = new TreeViewItem { Header = name, Tag = id, IsExpanded = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (child is not null) { node.ItemsSource = new[] { NodeForElement(child) }; }
        return node;
    }

    private TreeViewItem NodeForElement(DesignElement element) => new()
    {
        HorizontalAlignment = HorizontalAlignment.Stretch, Tag = element.Id, Header = element.Name ?? _registry.Get(element.TypeId).DisplayName, IsExpanded = true,
        ItemsSource = element.Children.Select(child => NodeForElement(child.Element)).ToArray()
    };

    private void SelectTree()
    {
        if (_session.SelectedIds.FirstOrDefault() is var selected && selected != Guid.Empty)
        {
            _hierarchy.SelectedItem = Find(_hierarchy.Items.OfType<TreeViewItem>(), selected);
        }
        else { _hierarchy.SelectedItem = null; }

        static TreeViewItem? Find(IEnumerable<TreeViewItem> items, Guid id)
        {
            foreach (var item in items)
            {
                if (item.Tag is Guid tag && tag == id) { return item; }
                if (Find(item.Items.OfType<TreeViewItem>(), id) is { } child) { return child; }
            }
            return null;
        }
    }

    private DesignDocument? _shownDocument;
    private DesignDocument? _shownLibrary;
    private bool _sourcePending;

    private static bool SameHierarchy(DesignElement? a, DesignElement? b)
    {
        if (ReferenceEquals(a, b)) { return true; }
        if (a is null || b is null || a.Id != b.Id || a.TypeId != b.TypeId || a.Name != b.Name ||
            a.Children.Length != b.Children.Length) { return false; }
        for (int i = 0; i < a.Children.Length; i++)
        {
            if (!SameHierarchy(a.Children[i].Element, b.Children[i].Element)) { return false; }
        }
        return true;
    }

    private void EnsureSource()
    {
        if (_sourcePending) { RefreshSource(); }
    }

    private void RefreshSource()
    {
        _sourcePending = false;
        try
        {
            var form = _exporter.Inspect(_session.Document, _namespace, _sourceStyle, _project?.Library, hosted: _project is not null);
            _code.Text = System.Text.Encoding.UTF8.GetString(form.Files.First(file => file.RelativePath.EndsWith(".g.cs", StringComparison.Ordinal)).Bytes.AsSpan());
            if (!form.Notes.IsEmpty) { _output.Text = string.Join(Environment.NewLine, form.Notes); }
        }
        catch (Exception error) when (Recoverable(error)) { _code.Text = error.Message; }
    }

    private bool Apply(DesignEdit? edit)
    {
        if (edit is null || !Designing) { return false; }
        bool applied = _session.TryApply(edit, out var error);
        if (!applied && error is not null) { Report(error); }
        return applied;
    }

    internal void Undo()
    {
        if (_project is not null) { ReplayProject(true); return; }
        if (Designing && !_session.TryUndo(out string? error) && error is not null) { Report(error); }
    }

    internal void Redo()
    {
        if (_project is not null) { ReplayProject(false); return; }
        if (Designing && !_session.TryRedo(out string? error) && error is not null) { Report(error); }
    }

    private void DeleteSelection() => Apply(new DesignEdit.Delete(_session.SelectedIds.Where(id => id != _session.Document.Window.Id).ToImmutableArray()));
    private void Align(CanvasAlignment alignment) => Apply(_surface.CreateAlignmentEdit(alignment));

    private void Reorder(bool front)
    {
        if (!Designing || _session.SelectedIds.Length != 1) { return; }
        var model = _session.Realization.Model;
        if (!model.Nodes.TryGetValue(_session.SelectedIds[0], out var node) ||
            node.Edge is not { } edge || !model.Nodes.TryGetValue(node.ParentId, out var parentNode)) { return; }
        int index = front ? parentNode.Element.Children.Count(child => child.SlotId == edge.SlotId) - 1 : 0;
        Apply(new DesignEdit.MoveTo(node.Element.Id, new(node.ParentId, edge.SlotId, index)));
    }

    private void TogglePreview()
    {
        var mode = Designing ? DesignerMode.Preview : DesignerMode.Design;
        if (!_surface.TrySetMode(mode, out var error)) { Report(error!); return; }
        _preview.Content = mode == DesignerMode.Preview ? "Return to Design" : "Preview";
        _inspector.IsEnabled = _resources.IsEnabled = Designing;
        Report(mode == DesignerMode.Preview ? "Interactive preview" : "Design mode");
    }

    private void SetCodeStyle(CSharpFormSourceStyle style)
    {
        _sourceStyle = style;
        if (_project is { } project)
        {
            project.Manifest = project.Manifest with { Generation = project.Manifest.Generation with { SourceStyle = (DesignSourceStyle)style } };
            _projectDirty = true;
        }
        RefreshSource();
    }

    private void Report(string message) => _status.Text = message;
    private static bool Recoverable(Exception error) => error is DesignRejection or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or FormatException;

    private async void Run(Func<Task> operation)
    {
        if (_busy) { return; }
        _busy = true;
        try { await operation(); }
        catch (Exception error) when (Recoverable(error))
        {
            Report(error.GetBaseException().Message);
            _output.Text = error.Message;
        }
        finally { _busy = false; }
    }

    private void ToggleTheme()
    {
        _dark = !_dark;
        _customAppearance = null;
        ApplyAppearance();
        SavePreference("themePath", null);
        SavePreference("dark", System.Text.Json.Nodes.JsonValue.Create(_dark));
    }

    private void SavePreference(string name, System.Text.Json.Nodes.JsonNode? value)
    {
        try { _settings.Put(name, value); _settings.Save(); }
        catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
    }

}
