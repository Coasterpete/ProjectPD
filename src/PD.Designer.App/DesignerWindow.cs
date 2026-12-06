using System.Collections.Immutable;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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
    private readonly SettingsStore _settings = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectPD", "Designer", "avalonia-settings.json"));
    private readonly LayoutTransformControl _interface = new();
    private readonly Menu _menu = new();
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

    internal DesignerWindow(string? initialPath = null)
    {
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
        _interface.LayoutTransform = new ScaleTransform(InterfaceScale(), InterfaceScale());
        _interface.Child = Compose();
        Content = _interface;

        _hierarchy.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && Designing && _hierarchy.SelectedItem is TreeViewItem { Tag: Guid id })
            {
                _session.TrySelect([id]);
            }
        };
        _forms.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && _forms.SelectedItem is DesignProjectForm form) { SwitchForm(form.FormId); }
        };
        _preview.Click += (_, _) => TogglePreview();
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
                    var row = new Border { Padding = new Avalonia.Thickness(7, 4), Background = Brushes.Transparent,
                        Child = new TextBlock { Text = item.DisplayName } };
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
        var left = Tabs(("Toolbox", toolbox), ("Hierarchy", _hierarchy));
        var right = Tabs(("Properties and events", Scroll(_inspector)), ("Resources", Scroll(_resources)));
        var bottom = Tabs(("Generated C#", _code), ("Output", _output));

        var work = new Grid { ColumnDefinitions = new ColumnDefinitions("225,5,*,5,340"), RowDefinitions = new RowDefinitions("*,5,185") };
        Add(work, left, 0, 0, rowSpan: 3);
        Add(work, Split(GridResizeDirection.Columns), 1, 0, rowSpan: 3);
        Add(work, _artboard, 2, 0);
        Add(work, Split(GridResizeDirection.Rows), 2, 1);
        Add(work, bottom, 2, 2);
        Add(work, Split(GridResizeDirection.Columns), 3, 0, rowSpan: 3);
        Add(work, right, 4, 0, rowSpan: 3);

        var tools = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Margin = new Avalonia.Thickness(9, 5), ItemSpacing = 5 };
        foreach (Control button in new Control[]
        {
            ActionButton("Open", () => Run(OpenFile)), ActionButton("Save", () => Run(() => Save())),
            ActionButton("Undo", Undo), ActionButton("Redo", Redo), _preview,
            ActionButton("Fit", () => _surface.FitToView()), _forms
        }) { tools.Children.Add(button); }

        _menu.ItemsSource = new[]
            {
                MenuGroup("_File", Command("New form", () => Run(NewForm), "Ctrl+N"), Command("Open…", () => Run(OpenFile), "Ctrl+O"),
                    Command("Save", () => Run(() => Save()), "Ctrl+S"), Command("Save As…", () => Run(() => Save(asNew: true))),
                    Command("New application project…", () => Run(NewProject)), Command("Add project form…", () => Run(AddProjectForm))),
                MenuGroup("_Edit", Command("Undo", Undo, "Ctrl+Z"), Command("Redo", Redo, "Ctrl+Y"),
                    Command("Cut controls", () => Run(() => CopyElements(cut: true))),
                    Command("Copy controls", () => Run(() => CopyElements(cut: false))),
                    Command("Paste controls", () => Run(() => PasteElements(inPlace: false))),
                    Command("Paste in place", () => Run(() => PasteElements(inPlace: true))),
                    Command("Duplicate", () => Apply(_surface.CreateDuplicateEdit())), Command("Delete", DeleteSelection),
                    Command("Align left", () => Align(CanvasAlignment.Left)), Command("Align top", () => Align(CanvasAlignment.Top)),
                    Command("Align center", () => Align(CanvasAlignment.HorizontalCenter)), Command("Bring to front", () => Reorder(front: true)),
                    Command("Send to back", () => Reorder(front: false))),
                MenuGroup("_View", Command("Command palette…", () => Run(ShowCommandPalette), "Ctrl+K"),
                    Command("Design / Preview", TogglePreview), Command("Fit", () => _surface.FitToView()),
                    Command("Frame selection", () => _surface.FitSelection()),
                    Command("Grid", () => _surface.Options = _surface.Options with { ShowGrid = !_surface.Options.ShowGrid }),
                    Command("Snap", () => _surface.Options = _surface.Options with { SnapToGrid = !_surface.Options.SnapToGrid }),
                    Command("Rulers", () => _surface.ShowRulers = !_surface.ShowRulers),
                    Command("Light / dark", ToggleTheme), Command("Open Designer theme…", () => Run(OpenDesignerTheme)),
                    Command("Edit Designer theme…", () => Run(EditDesignerTheme)), Command("Interface scale…", () => Run(ChangeScale))),
                MenuGroup("_Code", Command("Readable style", () => SetCodeStyle(CSharpFormSourceStyle.Readable)),
                    Command("Fully qualified style", () => SetCodeStyle(CSharpFormSourceStyle.FullyQualified)),
                    Command("Namespace…", () => Run(ChangeNamespace)), Command("Export generated C#…", () => Run(Export)),
                    Command("Create runnable application…", () => Run(CreateApplication)),
                    Command("Build Windows x64…", () => Run(BuildApplication)), Command("Run last build", RunApplication))
            };

        var root = new DockPanel();
        DockPanel.SetDock(_menu, Dock.Top);
        DockPanel.SetDock(tools, Dock.Top);
        var status = new Border { Padding = new Avalonia.Thickness(10, 5), Child = _status };
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(_menu);
        root.Children.Add(tools);
        root.Children.Add(status);
        root.Children.Add(work);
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

    private static TabControl Tabs(params (string Name, Control Content)[] tabs) => new()
    {
        ItemsSource = tabs.Select(item => new TabItem { Header = item.Name, Content = item.Content }).ToArray()
    };

    private static MenuItem MenuGroup(string title, params MenuItem[] children) => new() { Header = title, ItemsSource = children };

    private static MenuItem Command(string title, Action action, string? gesture = null)
    {
        var item = new MenuItem { Header = title, HotKey = gesture is null ? null : KeyGesture.Parse(gesture) };
        item.Click += (_, _) => action();
        return item;
    }

    private static Button ActionButton(string title, Action action)
    {
        var button = new Button { Content = title };
        button.Click += (_, _) => action();
        return button;
    }

    private static ScrollViewer Scroll(Control content) => new() { Content = content };

    private static TextBox ReadOnlyText() => new()
    {
        IsReadOnly = true, AcceptsReturn = true,
        FontFamily = new FontFamily("avares://PD.Designer.App/Assets/Fonts#Overpass Mono"),
        HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch
    };

    private static DesignDocument NewDocument(string name) => new(Guid.NewGuid(),
        new(Guid.NewGuid(), name, new(740, 550), BuiltInDesignControls.Empty("pd.canvas") with { Id = Guid.NewGuid() },
            BuiltInDesignControls.EmptyValues), BuiltInDesignControls.EmptyValues);

    private void Install(DesignDocument document, string? path = null, string? fingerprint = null)
    {
        var services = DesignerPreviewServices.Default with { Variant = Avalonia.Styling.ThemeVariant.Light };
        var candidate = _project?.Library is { } library
            ? new DesignerSession(Dispatcher.UIThread, _registry, document, services, library)
            : new DesignerSession(Dispatcher.UIThread, _registry, document, services);
        var surface = new DesignerSurface(candidate) { ShowLayoutGuides = true };
        surface.InteractionFinished += (_, _) =>
        {
            if (surface.LastInteractionError is { } error) { Report(error); }
        };
        surface.ElementActivated += (_, args) =>
        {
            if (candidate.Realization.Model.Nodes.TryGetValue(args.ElementId, out var node) &&
                node.Element.PlotResourceId is Guid resource)
            {
                args.Handled = true;
                Run(() => EditResource(resource));
            }
        };
        if (_project is not null) { _projectTabs.Add(document.Id, (candidate, surface)); }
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
        _path = path;
        _fingerprint = fingerprint;
        _savedDocument = session.Document;
        _shownRevision = -1;
        _artboard.Content = surface;
        ApplyAppearance();
        _preview.Content = "Preview";
        _inspector.IsEnabled = _resources.IsEnabled = true;
        _session.Changed += SessionChanged;
        _session.TrySelect([session.Document.Window.Id]);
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

    private void Refresh()
    {
        _refreshing = true;
        try
        {
            bool changed = _shownRevision != _session.DocumentRevision;
            if (changed)
            {
                _shownRevision = _session.DocumentRevision;
                _hierarchy.ItemsSource = new[] { Node(_session.Document.Window.Id, _session.Document.Window.Name, _session.Document.Window.Content) };
                RefreshSource();
                RefreshResources();
            }
            SelectTree();
            if (changed || !_shownSelection.SequenceEqual(_session.SelectedIds))
            {
                _shownSelection = _session.SelectedIds;
                RefreshInspector();
            }
            Title = $"{_session.Document.Window.Name}{(IsDirty ? " *" : "")} — PD Designer";
        }
        finally { _refreshing = false; }
    }

    private TreeViewItem Node(Guid id, string name, DesignElement? child)
    {
        var node = new TreeViewItem { Header = name, Tag = id, IsExpanded = true };
        if (child is not null) { node.ItemsSource = new[] { NodeForElement(child) }; }
        return node;
    }

    private TreeViewItem NodeForElement(DesignElement element) => new()
    {
        Tag = element.Id, Header = element.Name ?? _registry.Get(element.TypeId).DisplayName, IsExpanded = true,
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

    private void RefreshSource()
    {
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

    private void Undo()
    {
        if (Designing && !_session.TryUndo(out string? error) && error is not null) { Report(error); }
    }

    private void Redo()
    {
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
    private static bool Recoverable(Exception error) => error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or FormatException;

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

    private double InterfaceScale() => _settings.TryGet("scale", out var scale) &&
        double.TryParse(scale?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double value) && value is >= 0.75 and <= 2 ? value : 1;

    private async Task ChangeScale()
    {
        string? input = await Prompt("Interface scale", "Scale from 0.75 to 2", InterfaceScale().ToString("G", System.Globalization.CultureInfo.InvariantCulture));
        if (input is null) { return; }
        if (!double.TryParse(input, System.Globalization.CultureInfo.InvariantCulture, out double scale) || scale is < 0.75 or > 2 || !double.IsFinite(scale))
        {
            Report("Enter a scale from 0.75 to 2.");
            return;
        }
        _interface.LayoutTransform = new ScaleTransform(scale, scale);
        SavePreference("scale", System.Text.Json.Nodes.JsonValue.Create(scale));
    }

    private void SavePreference(string name, System.Text.Json.Nodes.JsonNode? value)
    {
        try { _settings.Put(name, value); _settings.Save(); }
        catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
    }

    private async Task ShowCommandPalette()
    {
        var dialog = Dialog("Command palette", out var panel);
        var commands = _menu.Items.OfType<MenuItem>().SelectMany(group => group.Items.OfType<MenuItem>())
            .Where(item => item.Header?.ToString() != "Command palette…")
            .OrderBy(item => item.Header?.ToString(), StringComparer.CurrentCultureIgnoreCase).ToArray();
        var search = new TextBox { PlaceholderText = "Find a command" };
        var list = new ListBox { DisplayMemberBinding = new Avalonia.Data.ReflectionBinding(nameof(MenuItem.Header)), Height = 250 };
        void Filter()
        {
            string value = search.Text ?? "";
            list.ItemsSource = commands.Where(item => item.Header?.ToString()?.Contains(value, StringComparison.CurrentCultureIgnoreCase) == true).ToArray();
            list.SelectedIndex = 0;
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
        panel.Children.Add(search);
        panel.Children.Add(list);
        panel.Children.Add(DialogButtons(dialog, "Run", () => dialog.Close(list.SelectedItem)));
        if (await dialog.ShowDialog<MenuItem?>(this) is { } chosen)
        {
            Dispatcher.UIThread.Post(() => chosen.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)), DispatcherPriority.Background);
        }
    }
}
