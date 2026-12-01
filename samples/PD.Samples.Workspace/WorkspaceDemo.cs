using System.Collections.Immutable;
using System.Globalization;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;

namespace PD.Samples.Workspace;

internal sealed class WorkspaceDemo
{
    internal static readonly ColorRgba32 ClearColor = new(32, 39, 49);
    private static readonly SolidBrush Page = new(ClearColor);
    private static readonly SolidBrush Ink = new(new(222, 232, 243));
    private static readonly SolidBrush Rule = new(new(77, 91, 109));
    private static readonly SolidBrush Surface = new(new(41, 51, 64));
    private static readonly SolidBrush Accent = new(new(119, 212, 217));
    private readonly Settings _settings = new();
    private readonly TextBlock _status = new() { Text = "Ready" };
    private readonly IPlatformBackend? _backend;
    private readonly IPlatformWindow? _window;
    private readonly ControlTextServices _text;
    private readonly ControlTheme _theme;
    private readonly EditHistory _history = new();
    private readonly Button _undo, _redo;
    private readonly Button _maximize, _minimize;
    private readonly MenuItem _file;
    private readonly ContextMenu _context;
    private readonly WindowTitleBar _titleBar;
    private readonly PropertyGrid _propertyGrid;
    private readonly TimelineEditor _timeline;
    private int _modalOpen;
    private int _ownedOpen;

    internal WorkspaceHost Workspace { get; } = new();
    internal GraphEditor Graph { get; }
    internal TreeView ObjectTree { get; }
    internal ControlRoot Root { get; }

    internal WorkspaceDemo(IPlatformBackend? backend = null, IPlatformWindow? window = null)
    {
        _backend = backend;
        _window = window;
        AssetServices assets = SkiaAssetServices.Create();
        FontFace regular = Font("NotoSans-Regular");
        FontFace bold = Font("NotoSans-Bold");
        _text = new(assets.Text, assets.CreateFontCollection([regular, bold]), new(new(regular, 13)));
        _theme = Theme(bold);
        Root = new() { TextServices = _text, AccessibleName = "Workspace demonstration" };
        Styling.SetTheme(Root, _theme);

        var layout = new DockPanel { Padding = new(9) };
        Root.Content = layout;
        var title = new DockPanel();
        _titleBar = new() { Content = title, Height = 34, AccessibleName = "ProjectPD Workspace title bar" };
        WindowChrome.SetHitRole(_titleBar, WindowChromeHitRole.Drag);
        var close = CaptionButton("Close window", () => window?.Close(),
            [new(new(3, 3), new(9, 9)), new(new(9, 3), new(3, 9))]);
        _maximize = CaptionButton("Maximize or restore", () =>
        {
            if (window is not null) { window.State = window.State == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
        }, [new(new(3, 3), new(9, 3)), new(new(9, 3), new(9, 9)), new(new(9, 9), new(3, 9)), new(new(3, 9), new(3, 3))]);
        _minimize = CaptionButton("Minimize window", () => { if (window is not null) { window.State = WindowState.Minimized; } },
            [new(new(3, 8), new(9, 8))]);
        foreach (var button in new[] { close, _maximize, _minimize })
        {
            WindowChrome.SetHitRole(button, WindowChromeHitRole.Client);
            DockPanel.SetDock(button, DockSide.Right);
            title.AddChild(button);
        }
        title.AddChild(new TextBlock { Text = "ProjectPD Workspace", TextFormat = new(new(bold, 18)),
            Padding = new(9, 3, 0, 0), VerticalAlignment = LayoutAlignment.Center });
        DockPanel.SetDock(_titleBar, DockSide.Top);
        layout.AddChild(_titleBar);

        var redoCommand = new DemoCommand(() => { if (_history.Redo()) { Report("Redid the last edit"); } }, () => _history.CanRedo);
        var undoCommand = new DemoCommand(() => { if (_history.Undo()) { Report("Undid the last edit"); } }, () => _history.CanUndo);
        _history.Changed += (_, _) => { undoCommand.Refresh(); redoCommand.Refresh(); };
        var dialogs = new MenuItem { Header = "Dialogs", AccessKey = Key.D,
            Items = [Menu("Owned inspector", OpenOwned), Menu("Modal inspector", OpenModal)] };
        _file = new() { Header = "Workspace", AccessKey = Key.W,
            Items = [dialogs, new() { Kind = MenuItemKind.Separator }, Menu("Close", () => window?.Close())] };
        var edit = new MenuItem { Header = "Edit", AccessKey = Key.E, Items =
            [new() { Header = "Undo", Command = undoCommand, Shortcut = new(Key.Z, KeyModifiers.Control), AccessKey = Key.U },
             new() { Header = "Redo", Command = redoCommand, Shortcut = new(Key.Y, KeyModifiers.Control), AccessKey = Key.R }] };
        var view = new MenuItem { Header = "View", Items = [Menu("Show inspector", () => Workspace.TrySetPaneVisible("inspector", true)),
            Menu("Reset graph view", ResetGraph), new() { Header = "Grid", Kind = MenuItemKind.Check, IsChecked = true,
                Command = new DemoCommand(ToggleGraphGrid) }] };
        var menus = new MenuBar { Items = [_file, edit, view], Height = 32, AccessibleName = "Workspace menu" };
        DockPanel.SetDock(menus, DockSide.Top);
        layout.AddChild(menus);

        var icon = Artwork();
        _undo = new() { Content = Label("Undo"), Command = undoCommand, Height = 29 };
        _redo = new() { Content = Label("Redo"), Command = redoCommand, Height = 29 };
        ToolTipService.SetText(_undo, "Undo the last workspace edit");
        ToolTipService.SetText(_redo, "Redo the last workspace edit");
        var reset = ActionButton("Fit graph", "Reset graph viewport", ResetGraph);
        var grid = new ToggleButton { Content = Label("Grid"), IsChecked = true };
        grid.CheckedChanged += (_, e) => ApplyGraphGrid(e.NewValue);
        var toolbar = new ToolBar { Height = 37, Items =
            [new VectorView { Source = icon, Width = 34, Height = 25 }, reset, new Separator { Orientation = Orientation.Vertical, Width = 10 },
            _undo, _redo, new Separator { Orientation = Orientation.Vertical, Width = 10 }, grid,
            ActionButton("Modal", "Open modal inspector", OpenModal), ActionButton("Owned", "Open owned inspector", OpenOwned)] };
        DockPanel.SetDock(toolbar, DockSide.Top);
        layout.AddChild(toolbar);

        var status = new StatusBar { Height = 28, Items = [_status] };
        DockPanel.SetDock(status, DockSide.Bottom);
        layout.AddChild(status);

        Graph = new() { Viewport = GraphViewport(), Series = Curves(), HorizontalUnit = "m",
            AccessibleName = "Function and curve editor", EditSink = _history };
        Graph.EditCommitted += (_, _) => Report("Graph point moved");
        _timeline = new() { Viewport = new(new(0, 10), new(0, 5)), Channels = Channels(), Position = 4.5,
            HorizontalUnit = "m", SnapInterval = 0.25, EditSink = _history, AccessibleName = "Channel transitions" };
        _timeline.EditCommitted += (_, _) => Report("Timeline edit committed");
        ObjectTree = new() { Items =
            [new("document", "Workspace", [new("geometry", "Spline and functions", Icon: new VectorControlIcon(icon)),
                new("channels", "Transition channels"), new("settings", "Display settings")])], AccessibleName = "Objects" };
        _propertyGrid = new() { Source = new PropertyObjectInspectionSource(_settings), EditSink = _history,
            AccessibleName = "Property inspector" };
        _propertyGrid.PropertyEdited += (_, e) => Report($"Updated {e.NewValue.Descriptor.Name}");
        ObjectTree.TrySetExpanded("document", true);
        ObjectTree.SelectedId = "settings";
        ObjectTree.SelectionChanged += (_, e) =>
        {
            var target = e.NewValue switch { "geometry" => (PropertyObject)Graph, "channels" => _timeline, _ => _settings };
            _propertyGrid.Source = new PropertyObjectInspectionSource(target);
            Report(e.NewValue is { } id ? "Selected " + id : "Selection cleared");
        };
        _settings.PropertyChanged += (_, _) =>
        {
            Graph.HorizontalUnit = _settings.Units;
            _timeline.HorizontalUnit = _settings.Units;
            Graph.ShowGrid = _settings.ShowGrid;
            Graph.IndicatorBrush = new SolidBrush(_settings.HandleColor);
        };
        _context = new ContextMenu { Items = [Menu("Fit graph", ResetGraph), Menu("Open inspector dialog", OpenModal)] };
        ContextMenu.SetMenu(Graph, _context);
        Workspace.EditSink = _history;
        var notes = new TextBlock { Text = "Drag a tab to a pane edge to dock it. Drag a point or a region boundary to edit it.",
            Wrap = TextWrap.WordOrGrapheme, Padding = new(16) };
        var panes = ImmutableArray.Create(new DockPane(DockRole.Tool, new("objects", "Objects", ObjectTree)),
            new DockPane(DockRole.Tool, new("inspector", "Properties", _propertyGrid) { IsClosable = true }),
            new DockPane(DockRole.Document, new("graph", "Curves", Graph)),
            new DockPane(DockRole.Document, new("notes", "Interaction guide", notes) { IsClosable = true }),
            new DockPane(DockRole.Document, new("timeline", "Transitions", _timeline)));
        Workspace.SetWorkspace(panes, new(new DockSplit("workspace", Split(Orientation.Horizontal, Fixed(194, 130), Star(1, 275)),
            new DockGroup("objects-group", DockRole.Tool, ["objects"], "objects"),
            new DockSplit("main", Split(Orientation.Horizontal, Star(1, 260), Fixed(310, 215)),
                new DockSplit("editors", Split(Orientation.Vertical, Star(3, 145), Star(2, 120)),
                    new DockGroup("graph-group", DockRole.Document, ["graph", "notes"], "graph"),
                    new DockGroup("timeline-group", DockRole.Document, ["timeline"], "timeline")),
                new DockGroup("property-group", DockRole.Tool, ["inspector"], "inspector"))), []));
        Workspace.LayoutChanged += (_, _) => Report("Workspace layout updated");
        layout.AddChild(Workspace);
        Root.CommandBindings = [new(new(Key.Z, KeyModifiers.Control), undoCommand), new(new(Key.Y, KeyModifiers.Control), redoCommand)];

        FontFace Font(string name)
        {
            using Stream stream = typeof(WorkspaceDemo).Assembly.GetManifestResourceStream($"ProjectPD.Fonts.{name}.ttf")!;
            return assets.Fonts.Load(stream);
        }
    }

    internal void SmokeEdit()
    {
        if (!Graph.TryMovePoint(new("spline", 2), new(4.5, 3.4)) || !_history.Undo() || !_history.Redo() ||
            !_timeline.TryMoveRegionBoundary("upper", "early", false, 4.75))
        {
            throw new InvalidOperationException("Workspace editing and replay did not complete.");
        }
    }

    internal string VerificationState(VisualSnapshot snapshot)
    {
        Graph.TryGetPoint(new("spline", 2), out var authoredPoint, out _);
        Graph.TryGraphToLocal(authoredPoint, out var controlPoint);
        return $"undo={_history.CanUndo} redo={_history.CanRedo} modal={_modalOpen} owned={_ownedOpen} " +
            $"nodes={CountNodes(Workspace.Layout?.Root)} status={_status.Text.Replace(' ', '_')} " +
            $"source={ObjectTree.SelectedId} menu={_file.IsSubmenuOpen} context={_context.IsOpen} " +
            FormattableString.Invariant($"curve={authoredPoint.X:F3},{authoredPoint.Y:F3} view={Graph.Viewport.Horizontal.Minimum:F3} ") +
            $"points={Location(_file, 0.5, 0.5)}|{Location(Graph, 0.8, 0.45)}|{GraphPoint()}|" +
            $"{Location(_timeline, 0.6, 0.5)}|{Location(_undo, 0.5, 0.5)}|{Location(_titleBar, 0.4, 0.5)}|" +
            $"{Location(ObjectTree, 0.5, 0.28)}|{TabPosition("Interaction guide")}|{TabPosition("Transitions")}|" +
            $"{Location(_timeline, 0.12, 0.55)}|{Location(_maximize, 0.5, 0.5)}|{Location(_minimize, 0.5, 0.5)}";

        string GraphPoint()
        {
            return snapshot.TryConvertPoint(Graph, null, controlPoint, out var xy)
                ? FormattableString.Invariant($"{xy.X:F0},{xy.Y:F0}") : "0,0";
        }
        string TabPosition(string text)
        {
            var pending = new Stack<Visual>();
            pending.Push(Root);
            while (pending.TryPop(out var visual))
            {
                if (visual is TextBlock label && label.Text == text && snapshot.TryGetPlacement(visual, out var place) && place.IsVisible)
                {
                    return Location(visual, 0.5, 0.5);
                }
                foreach (var child in visual.Children) { pending.Push(child); }
            }
            return "0,0";
        }
        string Location(Visual visual, double x, double y) => snapshot.TryGetPlacement(visual, out var place) &&
            snapshot.TryConvertPoint(visual, null, new(place.LocalBounds.Width * x, place.LocalBounds.Height * y), out var xy)
            ? FormattableString.Invariant($"{xy.X:F0},{xy.Y:F0}") : "0,0";
    }

    private static int CountNodes(DockNode? node) => node is DockSplit split ? 1 + CountNodes(split.First) + CountNodes(split.Second) :
        node is null ? 0 : 1;

    private void ResetGraph() => Graph.Viewport = GraphViewport();
    private void ToggleGraphGrid() => ApplyGraphGrid(!Graph.ShowGrid);
    private void ApplyGraphGrid(bool enabled) => Graph.ShowGrid = enabled;
    private void Report(string text) => _status.Text = text;
    private void OpenOwned() { if (_window is not null) { OpenDialog(_window, false, 0); } }
    private void OpenModal() { if (_window is not null) { OpenDialog(_window, true, 0); } }

    private void OpenDialog(IPlatformWindow owner, bool modal, int level)
    {
        if (_backend is not { } backend) { return; }
        var window = (IPlatformOwnedWindow)backend.CreateWindow(new WindowOptions
        {
            Title = modal ? (level == 0 ? "Workspace modal inspector" : "Workspace nested dialog") : "Workspace owned inspector",
            Owner = owner, InitialClientSize = new(435, 200), IsResizable = false
        });
        var panel = new StackPanel { Spacing = 11, Padding = new(18) };
        panel.AddChild(Label(modal ? "The owner is paused while this dialog is open." : "This inspector can stay open while you work."));
        if (modal && level == 0)
        {
            panel.AddChild(ActionButton("Open nested dialog", "Open nested dialog", () => OpenDialog(window, true, level + 1)));
        }
        panel.AddChild(ActionButton("Close", "Close dialog", window.Close));
        var root = new ControlRoot { Content = panel, TextServices = _text, AccessibleRoleOverride = AccessibleRole.Dialog };
        Styling.SetTheme(root, _theme);
        var tree = new VisualTree(backend.Dispatcher) { Root = root };
        var input = new InputManager(tree);
        IDisposable? attachment = null;
        bool counted = false;
        window.Closed += (_, _) =>
        {
            attachment?.Dispose();
            input.Dispose();
            tree.Dispose();
            window.Dispose();
            if (counted)
            {
                if (modal) { _modalOpen--; } else { _ownedOpen--; }
            }
        };
        try
        {
            attachment = WindowsRetainedRendering.Attach(window, tree, SkiaRendering.CreateCpuRenderer(), ClearColor, input);
            counted = true;
            if (modal) { _modalOpen++; _ = window.ShowDialogAsync(); }
            else { _ownedOpen++; window.IsVisible = true; }
        }
        catch
        {
            window.Dispose();
            throw;
        }
    }

    private static ControlTheme Theme(FontFace bold)
    {
        var focus = new SolidBrush(new(111, 162, 209));
        return new(ResourceDictionary.Empty, new StyleSheet(
            Style<Control>(Set(Control.ForegroundProperty, Ink), Set(Control.IndicatorBrushProperty, Accent)),
            Style<ControlRoot>(Set(Control.BackgroundProperty, Page)),
            Style<TabControl>(Set(Control.BackgroundProperty, Surface)),
            Style<GraphEditor>(Set(Control.BackgroundProperty, Page), Set(Control.BorderBrushProperty, Rule)),
            Style<TimelineEditor>(Set(Control.BackgroundProperty, Page), Set(Control.BorderBrushProperty, Rule)),
            Style<TreeView>(Set(Control.BackgroundProperty, Page)),
            Style<ButtonBase>(Set(Control.BackgroundProperty, Surface), Set(Control.BorderBrushProperty, Rule),
                Set(Control.BorderThicknessProperty, 1d), Set(Control.FocusBrushProperty, focus),
                Set(Control.FocusThicknessProperty, 1d), Set(LayoutElement.PaddingProperty, new Thickness(3, 0, 3, 0))),
            Style<TextBox>(Set(Control.BackgroundProperty, Page), Set(Control.BorderBrushProperty, Rule),
                Set(Control.BorderThicknessProperty, 1d), Set(TextBox.CaretBrushProperty, Accent)),
            Style<ScrollBar>(Set(ScrollBar.TrackBrushProperty, Surface), Set(ScrollBar.ThumbBrushProperty, Rule)),
            Style<StatusBar>(Set(Control.TextFormatProperty, new TextFormat(new(bold, 12)))),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Hovered), Set(Control.BackgroundProperty,
                new SolidBrush(new(63, 82, 104)))),
            new Style(new(typeof(ButtonBase), requiredStates: StyleStates.Selected),
                Set(Control.BackgroundProperty, new SolidBrush(new(55, 76, 91)))),
            new Style(new(typeof(Control), requiredStates: StyleStates.Disabled), Set(Control.ForegroundProperty,
                new SolidBrush(new(129, 145, 164))))));
    }

    private static Style Style<T>(params StyleSetter[] setters) where T : Visual => new(new(typeof(T)), setters);
    private static StyleSetter Set<T>(Property<T> property, T value) => StyleSetter.Value(property, value);
    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = LayoutAlignment.Center, Padding = new(5, 0, 5, 0) };
    private static Button ActionButton(string text, string name, Action action, double? width = null) =>
        new() { Content = Label(text), AccessibleName = name, Height = 28, Width = width, Command = new DemoCommand(action) };
    private static Button CaptionButton(string name, Action action, LineSegment2D[] lines)
    {
        var shapes = lines.Select(line => (VectorNode)new VectorShape(new VectorGeometry.Line(line),
            stroke: new VectorPaint(Ink), strokeStyle: new(1.25))).ToArray();
        return new() { Width = 32, Height = 28, Command = new DemoCommand(action), AccessibleName = name,
            Content = new VectorView { Source = new(new(0, 0, 12, 12), new(shapes)), Width = 15, Height = 15,
                HorizontalAlignment = LayoutAlignment.Center, VerticalAlignment = LayoutAlignment.Center } };
    }
    private static MenuItem Menu(string title, Action invoke) => new() { Header = title, Command = new DemoCommand(invoke) };
    private static GridTrack Star(double weight, double min) => new(GridUnit.Star, weight, min);
    private static GridTrack Fixed(double width, double min) => new(GridUnit.Fixed, width, min);
    private static SplitDefinition Split(Orientation orientation, GridTrack first, GridTrack second) => new(orientation, first, second);
    private static PlotViewport GraphViewport() => new(new(0, 10), new(0, 6));

    private static ImmutableArray<GraphSeries> Curves() =>
        [new ParametricGraphSeries("spline", new SplineCurve2D(
                SplineDefinition.Clamped(5, 3, [1, 1.2, 0.68, 1.45, 1]),
                [new(0.3, 0.9), new(2, 1.4), new(4.2, 3.1), new(7.1, 1.6), new(9.8, 3.3)]),
            new(Accent, new(0.035))),
         new ParametricGraphSeries("interpolant", new CatmullRomCurve2D(
                [new(0.3, 4), new(2.4, 4.8), new(6, 3.9), new(9.5, 4.9)]),
            new(new SolidBrush(new(238, 182, 108)), new(0.028))),
         new ScalarGraphSeries("function", new FunctionSegment(new(0, 10),
                new EasingFunction(EasingKind.Cubic, EasingDirection.InOut), 1.2, 0.3),
            new(new SolidBrush(new(176, 160, 237)), new(0.022)))];

    internal static ImmutableArray<TimelineChannel> Channels() =>
        [new("upper", "A", [new("a0", new(0, 0.8), Easing: new(EasingKind.Cubic, EasingDirection.InOut)),
            new("a1", new(4, 2.6)), new("a2", new(7, 1.8)), new("a3", new(10, 4.2))],
            [new("early", "Entry", new(0, 4.5)), new("late", "Exit", new(4.5, 10))],
            new(Accent, new(0.027))),
         new("lower", "B", [new("b0", new(0, 3.6)), new("b1", new(6, 3.1)), new("b2", new(10, 2.8))],
            [], new(new SolidBrush(new(238, 182, 108)), new(0.023)))];

    private static VectorAsset Artwork()
    {
        var path = new Path2D([new(new(2, 17), [new CubicBezierSegment2D(new(6, 0), new(16, 22), new(23, 4))])]);
        return new(new(0, 0, 25, 22),
            new VectorGroup([new VectorShape(new VectorGeometry.Path(path), stroke: new VectorPaint(Accent), strokeStyle: new(2))]));
    }

    private sealed class DemoCommand(Action execute, Func<bool>? canExecute = null) : IControlCommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
        public void Execute(object? parameter) => execute();
        internal void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Settings : PropertyObject
    {
        internal static readonly Property<string> UnitsProperty = Property<string>.Register<Settings>("Units", new("m",
            validate: text => !string.IsNullOrWhiteSpace(text) && text.Length <= 8));
        internal static readonly Property<bool> ShowGridProperty = Property<bool>.Register<Settings>("Show grid", new(true));
        internal static readonly Property<ColorRgba32> HandleColorProperty = Property<ColorRgba32>.Register<Settings>("Handle color",
            new(new(119, 212, 217)));
        internal string Units => GetValue(UnitsProperty);
        internal bool ShowGrid => GetValue(ShowGridProperty);
        internal ColorRgba32 HandleColor => GetValue(HandleColorProperty);
    }
}

