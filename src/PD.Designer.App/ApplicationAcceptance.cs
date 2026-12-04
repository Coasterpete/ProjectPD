using System.Collections.Immutable;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Serialization;
using PD.Serialization.CSharp;
using PD.Themes;

namespace PD.Designer.App;

internal static class ApplicationAcceptance
{
    private const string Namespace = "Review";

    internal static void Create(string directory, DesignSourceStyle style, bool phaseC = false, bool? referenceDark = null)
    {
        string root = Path.GetFullPath(directory);
        Directory.CreateDirectory(root);
        if (Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new IOException("Choose an empty directory for the acceptance fixture.");
        }
        var color = new ColorRgba32(30, 110, 170);
        var sharedBrush = new DesignResource(Id(91), "Review accent", DesignResourceKind.Brush,
            new DesignLiteral<DrawingBrush>(new SolidBrush(color)));
        var shared = Form(90, "SharedPalette", "", null) with { ResourceLibrary = Library(sharedBrush) };
        DesignDocument welcome = MakeWelcome(sharedBrush.Id);
        DesignDocument main = MakeMain(sharedBrush.Id, referenceDark);
        DesignDocument settings = MakeSettings();
        if (phaseC)
        {
            var (regions, view) = DesignerWorkspace.SharedRegionExample();
            if (referenceDark.HasValue)
            {
                regions = regions with { Channels = [.. regions.Channels.Select(channel => channel with
                { Appearance = channel.Appearance with { Stroke = new(.17) } })] };
            }
            var graph = new DesignResource(Id(57), "Five-channel distance graph", DesignResourceKind.Graph,
                new DesignLiteral<DesignGraph>(new(view, []) { SharedRegions = regions }));
            var timeline = new DesignResource(Id(96), "Five-channel distance timeline", DesignResourceKind.Timeline,
                new DesignLiteral<DesignTimeline>(new(view, []) { SharedRegions = regions }));
            var type = new DesignResource(Id(97), "Reference typography", DesignResourceKind.Typography,
                new DesignLiteral<DesignTypography>(new(new DesignLiteral<FontDescription>(new("Noto Sans", 14)), [],
                    TextDirection.Auto, TextAlignment.Start, null, 1.14, true, true) { Tracking = .2 }));
            shared = shared with { ResourceLibrary = Library(sharedBrush, graph, timeline, type) };
            main = main with { ResourceLibrary = main.ResourceLibrary.Remove(graph.Id), Features = main.Features with
                { SharedResourceIds = main.Features.SharedResourceIds.Add(graph.Id) } };
            var parent = settings.Window.Content!;
            var plot = E(95, "timeline-editor", [], ("height", new DesignLiteral<double?>(190))) with { PlotResourceId = timeline.Id };
            var title = parent.Children[0];
            title = title with { Element = title.Element with { Properties = title.Element.Properties.SetItem("text-format", new DesignResourceIdReference(type.Id)) } };
            settings = settings with
            {
                Window = settings.Window with { ClientSize = new(660, 525), Content = parent with
                    { Children = parent.Children.SetItem(0, title).Add(Child("children", plot)) } },
                Features = settings.Features with { SharedResourceIds = [timeline.Id, type.Id] }
            };
        }
        if (referenceDark is bool dark)
        {
            welcome = ApplyReference(welcome, dark, 191);
            main = ApplyReference(main, dark, 192);
            settings = ApplyReference(settings, dark, 193);
            var panel = settings.Window.Content!;
            var fields = panel.Children;
            var numeric = fields[2].Element;
            fields = fields.SetItem(2, fields[2] with { Element = numeric with { Properties = numeric.Properties.Remove("display-format") } });
            settings = settings with { Window = settings.Window with { Content = panel with { Children = fields } } };
        }
        var documents = new[] { welcome, main, settings }.ToDictionary(item => item.Id);
        var project = new DesignProjectDocument(Id(100), "Application Review", Namespace, welcome.Id,
            [new(welcome.Id, "Welcome", "Forms/Welcome.pdform"), new(main.Id, "Main workspace", "Forms/Main.pdform"),
             new(settings.Id, "Settings", "Forms/Settings.pdform", DesignWindowKind.Modal, main.Id)],
            "Resources.pdform", new("Generated", style, DesignRuntimeTarget.Windows));
        var registry = DesignControlRegistry.CreateApplicationCatalog();
        var codec = new DesignDocumentCodec(registry);
        using (var stream = File.Create(Path.Combine(root, "Resources.pdform")))
        {
            codec.Write(stream, shared, FormatRules.LibraryVersion(shared));
        }
        var projectFiles = new ApplicationProjectFiles(codec, new CSharpApplicationGenerator(registry));
        var state = new ApplicationProjectFiles.Project(Path.Combine(root, "Application.pdproject"), project,
            null, shared, documents, documents.Keys.ToDictionary(id => id, _ => (string?)null));
        projectFiles.SaveAll(state, documents.Keys.ToHashSet());
        projectFiles.Export(state);
        FilePublication.WriteNew(Path.Combine(root, "Application.csproj"), System.Text.Encoding.UTF8.GetBytes(ProjectExporter.ProjectFile(null)));
        FilePublication.WriteNew(Path.Combine(root, "Program.cs"), System.Text.Encoding.UTF8.GetBytes(Startup));
        foreach (var file in new[]
        {
            ProjectExporter.Embedded("FormAppearance.cs", "ProjectPD.Scaffold.FormAppearance.cs"),
            ProjectExporter.Embedded("Fonts/NotoSans-Regular.ttf", "ProjectPD.Fonts.NotoSans-Regular.ttf"),
            ProjectExporter.Embedded("Fonts/NotoSans-Bold.ttf", "ProjectPD.Fonts.NotoSans-Bold.ttf"),
            ProjectExporter.Embedded("ThirdParty/Fonts/Noto-OFL.txt", "ProjectPD.Scaffold.Noto-OFL.txt")
        })
        {
            string destination = ApplicationProjectFiles.Resolve(root, file.RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            FilePublication.WriteNew(destination, file.Bytes.AsSpan());
        }
    }

    private static DesignDocument MakeWelcome(Guid accent)
    {
        var start = Button(12, "Start");
        var settings = Button(14, "Settings");
        var exit = Button(16, "Exit");
        var title = Label(10, "Application Review") with
        {
            Properties = Values(("text", new DesignLiteral<string>("Application Review")),
                ("foreground", new DesignResourceIdReference(accent)))
        };
        return Form(1, "WelcomeWindow", "Application Review", Stack(11, title, start, settings, exit), size: new(410, 260)) with
        {
            Features = new() { SharedResourceIds = [accent], Commands =
                [new(start.Id, "open"), new(settings.Id, "settings"), new(exit.Id, "exit")] }
        };
    }

    private static DesignDocument MakeMain(Guid accent, bool? referenceDark)
    {
        var minimize = Button(20, "–");
        var maximize = Button(22, "□");
        var close = Button(24, "×");
        var captionLabel = Label(26, "Application Review");
        if (referenceDark is bool dark)
        {
            ColorRgba32 paint = dark ? new(230, 237, 246) : new(35, 49, 70);
            minimize = Caption(minimize, "Minimize", paint, [new(new(4, 8), new(12, 8))]);
            maximize = Caption(maximize, "Maximize or restore", paint,
                [new(new(4, 4), new(12, 4)), new(new(12, 4), new(12, 12)), new(new(12, 12), new(4, 12)), new(new(4, 12), new(4, 4))]);
            close = Caption(close, "Close", paint, [new(new(4, 4), new(12, 12)), new(new(4, 12), new(12, 4))], closeButton: true);
            captionLabel = captionLabel with { Properties = captionLabel.Properties.SetItem("vertical-alignment",
                new DesignLiteral<LayoutAlignment>(LayoutAlignment.Center)) };
        }
        var caption = E(27, "window-title-bar", [Child("content", E(28, "dock-panel",
            [Docked(close, DockSide.Right), Docked(maximize, DockSide.Right), Docked(minimize, DockSide.Right),
             Docked(captionLabel, DockSide.Left)]))], ("height", new DesignLiteral<double?>(35)),
            ("background", new DesignLiteral<DrawingBrush>(new SolidBrush(new(226, 236, 248)))),
            ("chrome.hit-role", new DesignLiteral<WindowChromeHitRole>(WindowChromeHitRole.Drag)));
        if (referenceDark.HasValue) { caption = caption with { Properties = caption.Properties.Remove("background") }; }
        var reviewMenu = E(30, "menu-item", [Child("items", E(31, "menu-item", [], ("header", new DesignLiteral<string>("Review")))),
            Child("items", E(32, "menu-item", [], ("header", new DesignLiteral<string>("Settings")))),
            Child("items", E(33, "menu-item", [], ("kind", new DesignLiteral<MenuItemKind>(MenuItemKind.Separator)))),
            Child("items", E(34, "menu-item", [], ("header", new DesignLiteral<string>("Exit"))))],
            ("header", new DesignLiteral<string>("Application")));
        var menus = E(35, "menu-bar", [Child("items", reviewMenu)]);
        var review = Button(36, "Review");
        var add = Button(38, "Add");
        var remove = Button(40, "Remove");
        var move = Button(42, "Move");
        var cancelReview = Button(62, "Cancel next review");
        var toolbar = E(44, "tool-bar", [Child("items", review), Child("items", add),
            Child("items", remove), Child("items", move), Child("items", cancelReview)]);
        var status = E(45, "status-bar", [Child("items", Label(46, "Ready"))]);
        var hierarchy = E(47, "tree-view");
        var propertyGrid = E(48, "property-grid");
        var list = E(49, "list-box", [], ("height", new DesignLiteral<double?>(130))) with { Name = "rows" };
        var slider = E(50, "slider", [], ("maximum", new DesignLiteral<double>(1)), ("step", new DesignLiteral<double>(0.025)),
            ("height", new DesignLiteral<double?>(34)), ("thumb-brush", new DesignResourceIdReference(accent)),
            ("track-brush", Brush(180, 192, 205)));
        var central = Stack(51, Label(52, "Graphical workspace"), slider, list) with
        {
            Children = Stack(51, Label(52, "Graphical workspace"), slider, list).Children.Add(Child("context-menu",
                E(53, "context-menu", [Child("items", E(54, "menu-item", [], ("header", new DesignLiteral<string>("Review"))))])))
        };
        var graph = E(55, "graph-editor") with { PlotResourceId = Id(57) };
        var graphResource = new DesignResource(Id(57), "Review curve", DesignResourceKind.Graph,
            new DesignLiteral<DesignGraph>(new(new(new(new(0, 1), new(0, 1)), Brush(218, 224, 234),
                    Brush(45, 58, 76), new(1), 0.3),
                [new DesignGraphSeries.Scalar("ease", new(new DesignResourceIdReference(accent), new(0.008)),
                    new DesignScalarFunction.Easing(new(EasingKind.Cubic, EasingDirection.InOut)))])));
        var workspace = E(56, "workspace-host",
            [Pane(hierarchy, "Hierarchy", DockRole.Tool), Pane(propertyGrid, "Inspector", DockRole.Tool),
             Pane(central, "Document", DockRole.Document), Pane(graph, "Graph", DockRole.Tool)]);
        var layout = new WorkspaceLayout(Split("main-split", Orientation.Vertical, referenceDark.HasValue ? 5 : 3, referenceDark.HasValue ? 4 : 2,
            Split("left-split", Orientation.Horizontal, 1, 5, Group("left", hierarchy, DockRole.Tool),
                Split("right-split", Orientation.Horizontal, 3, 1, Group("center", central, DockRole.Document),
                    Group("right", propertyGrid, DockRole.Tool))), Group("bottom", graph, DockRole.Tool)), []);
        var baseStyles = new[] { "text-block", "menu-item", "tree-view", "list-box", "graph-editor", "tab-control", "property-grid" }
            .Select((type, index) => new DesignResource(Id(180 + index), $"{type} ink", DesignResourceKind.Style,
                new DesignLiteral<DesignStyle>(new("pd." + type, null, StyleStates.None, StyleStates.None,
                    [new("foreground", Brush(38, 51, 68))])))).ToArray();
        var buttonStyle = new DesignResource(Id(187), "Button outline", DesignResourceKind.Style,
            new DesignLiteral<DesignStyle>(new("pd.button", null, StyleStates.None, StyleStates.None,
                [new("background", Brush(251, 252, 254)), new("border-brush", Brush(172, 188, 205)),
                 new("border-thickness", new DesignLiteral<double>(1)), new("foreground", Brush(38, 51, 68))])));
        var theme = new DesignResource(Id(58), "Review theme", DesignResourceKind.Theme,
            new DesignLiteral<DesignTheme>(new([], [.. baseStyles.Select(item => item.Id), buttonStyle.Id, Id(59), Id(60)])));
        var normal = new DesignResource(Id(59), "Review normal", DesignResourceKind.Style,
            new DesignLiteral<DesignStyle>(new("pd.button", "review", StyleStates.None, StyleStates.None,
                [new("background", new DesignLiteral<DrawingBrush>(new SolidBrush(new(217, 232, 249))))])));
        var hover = new DesignResource(Id(60), "Review hovered", DesignResourceKind.Style,
            new DesignLiteral<DesignStyle>(new("pd.button", "review", StyleStates.Hovered, StyleStates.None,
                [new("background", new DesignLiteral<DrawingBrush>(new SolidBrush(new(127, 191, 243))))])));
        toolbar = toolbar with { Children = toolbar.Children.SetItem(0,
            Child("items", review with { Properties = review.Properties.Add("classes", new DesignLiteral<ImmutableArray<string>>(["review"])) })) };
        var root = E(61, "dock-panel", [Docked(caption, DockSide.Top), Docked(menus, DockSide.Top),
            Docked(toolbar, DockSide.Top), Docked(status, DockSide.Bottom), Docked(workspace, DockSide.Top)]);
        return Form(2, "MainWindow", "Application Review — Workspace", root, WindowChromeMode.Custom, new(1000, 680)) with
        {
            ResourceLibrary = referenceDark.HasValue ? Library(graphResource) : Library([graphResource, theme, normal, hover, buttonStyle, .. baseStyles]),
            ThemeId = referenceDark.HasValue ? null : theme.Id,
            Features = new()
            {
                SharedResourceIds = [accent], Sources = [new("position", "f64", true), new("marker", "nullable:f64", false)],
                Bindings = [new(slider.Id, "value", "position", BindingMode.TwoWay, BindingUpdateTrigger.EditCommit,
                    SampleValue: new DesignLiteral<double>(0.3)),
                    new(graph.Id, "position", "marker", BindingMode.OneWay, BindingUpdateTrigger.PropertyChanged)],
                Commands = [new(Id(31), "review"), new(Id(54), "review"), new(Id(32), "settings"), new(Id(34), "exit"),
                    new(review.Id, "review"), new(add.Id, "add"), new(remove.Id, "remove"), new(move.Id, "move"),
                    new(cancelReview.Id, "cancel-review")],
                Shortcuts = [new(null, "review", new(Key.R, KeyModifiers.Control))],
                Transitions = [new(review.Id, "background", new(TimeSpan.FromMilliseconds(referenceDark.HasValue ? 120 : 220), TransitionTriggers.Hover)
                    { Easing = new(EasingKind.Cubic, EasingDirection.InOut) })],
                Inspections = [new(propertyGrid.Id, "position", [new("position", "Review position", new DesignLiteral<double>(0.3))])],
                CaptionButtons = [new(minimize.Id, WindowCaptionAction.Minimize), new(maximize.Id, WindowCaptionAction.ToggleMaximize),
                    new(close.Id, WindowCaptionAction.Close)],
                Trees = [new(hierarchy.Id, [new("session", "Review session", [new("position", "Review position", [])])])],
                Workspaces = [new(workspace.Id, layout)]
            }
        };
    }

    private static DesignDocument ApplyReference(DesignDocument document, bool dark, int id)
    {
        var reference = new DesignResource(Id(id), dark ? "Dark reference" : "Light reference", DesignResourceKind.Theme,
            new DesignLiteral<DesignTheme>(new([], []) { ReferenceDark = dark }));
        return document with { ResourceLibrary = document.ResourceLibrary.Add(reference.Id, reference), ThemeId = reference.Id };
    }

    private static DesignElement Caption(DesignElement button, string name, ColorRgba32 color, LineSegment2D[] strokes, bool closeButton = false)
    {
        var paint = new VectorPaint(new SolidBrush(color));
        var icon = new VectorAsset(new(0, 0, 16, 16), new(strokes.Select(stroke =>
            new VectorShape(new VectorGeometry.Line(stroke), stroke: paint, strokeStyle: new(1.4, StrokeCap.Round))).ToArray()));
        var content = E(button.Id.ToByteArray()[0] + 1, "vector-view", [], ("source", new DesignLiteral<VectorAsset>(icon)),
            ("width", new DesignLiteral<double?>(16)), ("height", new DesignLiteral<double?>(16)));
        var classes = closeButton ? ImmutableArray.Create("caption", "caption-close") : ["caption"];
        return button with { Children = [Child("content", content)], Properties = button.Properties
            .SetItem("classes", new DesignLiteral<ImmutableArray<string>>(classes))
            .SetItem("accessible-name", new DesignLiteral<string>(name)) };
    }

    private static DesignDocument MakeSettings()
    {
        var numeric = E(70, "numeric-up-down", [], ("maximum", new DesignLiteral<double>(1)),
            ("step", new DesignLiteral<double>(0.025)), ("display-format", new DesignLiteral<string>("G17")));
        var slider = E(71, "slider", [], ("maximum", new DesignLiteral<double>(1)));
        var apply = Button(72, "Apply");
        var cancel = Button(74, "Cancel");
        var root = Stack(76, Label(77, "Settings"), E(78, "text-box", [], ("accessible-name", new DesignLiteral<string>("Name"))),
            numeric, slider, E(79, "check-box", [Child("content", Label(80, "Show details"))]),
            E(81, "combo-box", [], ("items", new DesignLiteral<ImmutableArray<SelectionItem>>([new("Normal"), new("Compact")]))),
            E(82, "tool-bar", [Child("items", apply), Child("items", cancel)]));
        return Form(3, "SettingsWindow", "Application Review — Settings", root, size: new(450, 310)) with
        {
            Features = new()
            {
                StartupPlacement = WindowStartupPlacement.CenterOwner, Sources = [new("position", "f64", true)],
                Bindings = [new(numeric.Id, "value", "position", BindingMode.TwoWay, BindingUpdateTrigger.EditCommit),
                    new(slider.Id, "value", "position", BindingMode.TwoWay, BindingUpdateTrigger.EditCommit)],
                Commands = [new(apply.Id, "apply"), new(cancel.Id, "cancel")]
            }
        };
    }

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);
    private static DesignDocument Form(int id, string name, string title, DesignElement? element,
        WindowChromeMode chrome = WindowChromeMode.Standard, WindowSize? size = null) =>
        new(Id(id), new(Id(id + 1000), name, size ?? new WindowSize(410, 250), element,
            Values(("title", new DesignLiteral<string>(title)), ("chrome", new DesignLiteral<WindowChromeMode>(chrome)))),
            BuiltInDesignControls.EmptyValues);
    private static DesignElement E(int id, string control, ImmutableArray<DesignChild> children = default,
        params (string Id, DesignValue Value)[] properties) => BuiltInDesignControls.Empty("pd." + control) with
        { Id = Id(id), Properties = Values(properties), Children = children.IsDefault ? [] : children };
    private static DesignElement Label(int id, string text) => E(id, "text-block", [], ("text", new DesignLiteral<string>(text)));
    private static DesignElement Button(int id, string text) => E(id, "button", [Child("content", Label(id + 1, text))],
        ("min-width", new DesignLiteral<double>(54)), ("min-height", new DesignLiteral<double>(28)),
        ("chrome.hit-role", new DesignLiteral<WindowChromeHitRole>(WindowChromeHitRole.Client)));
    private static DesignElement Stack(int id, params DesignElement[] contents) =>
        E(id, "stack-panel", [.. contents.Select(item => Child("children", item))],
            ("spacing", new DesignLiteral<double>(8)), ("padding", new DesignLiteral<Thickness>(new(10, 10, 10, 10))));
    private static DesignChild Child(string slot, DesignElement item) => new(slot, item, BuiltInDesignControls.EmptyValues);
    private static DesignChild Docked(DesignElement item, DockSide side) => Child("children", item with
    {
        Properties = item.Properties.SetItem("layout.dock.side", new DesignLiteral<DockSide>(side))
    });
    private static DesignChild Pane(DesignElement item, string title, DockRole role) =>
        new("panes", item, Values(("header", new DesignLiteral<string>(title)), ("dock-role", new DesignLiteral<DockRole>(role))));
    private static DockGroup Group(string id, DesignElement pane, DockRole role) =>
        new(id, role, [pane.Id.ToString("N")], pane.Id.ToString("N"));
    private static DockSplit Split(string id, Orientation orientation, double first, double second, DockNode a, DockNode b) =>
        new(id, new(orientation, new(GridUnit.Star, first), new(GridUnit.Star, second)), a, b);
    private static ImmutableDictionary<Guid, DesignResource> Library(params DesignResource[] resources) =>
        resources.ToImmutableDictionary(resource => resource.Id);
    private static DesignLiteral<DrawingBrush> Brush(byte red, byte green, byte blue) => new(new SolidBrush(new(red, green, blue)));
    private static ImmutableDictionary<string, DesignValue> Values(params (string Id, DesignValue Value)[] values) =>
        BuiltInDesignControls.Values(values);

    private const string Startup = """
        using System.Collections.ObjectModel;
        using System.ComponentModel;
        using PD.Controls;
        using PD.Core;
        using PD.Platform;
        using PD.Platform.Windows;
        using PD.Rendering.Skia;
        using PD.Rendering.Text;
        using ProjectPD.ApplicationSupport;
        using Review;

        internal static class Program
        {
            [STAThread]
            private static void Main(string[] args)
            {
                var assets = SkiaAssetServices.Create();
                var appearance = new FormAppearance(assets);
                using var app = new ApplicationHost(WindowsPlatform.CreateBackend(), SkiaRendering.CreateCpuRenderer(),
                    assets, (window, tree, input, renderer, clear) =>
                        WindowsRetainedRendering.Attach(window, tree, renderer, clear, input, enableAccessibility: true),
                    new(appearance.Text, new(248, 250, 252))
                    { GetClipboard = WindowsPlatform.GetClipboard, Theme = appearance.Theme,
                      MotionEnabled = WindowsPlatform.ClientAnimationsEnabled });
                var model = new ReviewModel();
                var entries = new ObservableCollection<string> { "Curve A", "Curve B" };
                var connections = new FormConnections();
                connections.AddSource("position", BindingSource<double>.From(model, nameof(model.Position), x => x.Position,
                    (x, value) => { x.Position = value; return true; }));
                connections.AddSource("marker", BindingSource<double?>.From(model, nameof(model.Position), x => x.Position));
                connections.AddInspection("position", new PositionInspection(model));
                var catalog = new ProjectForms(app, connections);
                ApplicationWindow? welcome = null;
                ApplicationWindow? main = null;
                ApplicationWindow? settings = null;
                bool cancelNextReview = false;
                var review = new DelegateCommand(_ => { model.Reviews++; main!.Window.Title = $"Application Review — {model.Reviews} review(s)"; },
                    _ => entries.Count != 0);
                var cancelReview = new DelegateCommand(_ =>
                {
                    cancelNextReview = true;
                    main!.Window.Title = $"Application Review — {model.Reviews} review(s) — cancellation armed";
                });
                using var reviewRegistration = app.Commands.Register("review", review);
                using var cancelReviewRegistration = app.Commands.Register("cancel-review", cancelReview);
                using var open = app.Commands.Register("open", new DelegateCommand(_ => OpenMain()));
                using var setup = app.Commands.Register("settings", new DelegateCommand(_ => OpenSettings()));
                using var exit = app.Commands.Register("exit", new DelegateCommand(_ => app.Dispatcher.Post(() => app.RequestShutdown())));
                using var apply = app.Commands.Register("apply", new DelegateCommand(_ => settings?.Close()));
                using var cancel = app.Commands.Register("cancel", new DelegateCommand(_ => settings?.Close()));
                using var add = app.Commands.Register("add", new DelegateCommand(_ => entries.Add("Curve " + Guid.NewGuid().ToString("N")[..5])));
                using var remove = app.Commands.Register("remove", new DelegateCommand(_ => { if (entries.Count > 0) entries.RemoveAt(0); }));
                using var move = app.Commands.Register("move", new DelegateCommand(_ => { if (entries.Count > 1) entries.Move(0, entries.Count - 1); }));
                entries.CollectionChanged += (_, _) => review.RaiseCanExecuteChanged();
                welcome = catalog.CreateStartup();
                app.MainWindow = welcome;
                welcome.Show();
                if (args is ["--smoke"])
                {
                    app.Dispatcher.Post(() =>
                    {
                        OpenMain();
                        var mainRoot = main!.Root;
                        var reviewButton = Find<Button>(mainRoot, button => ReferenceEquals(button.Command, review));
                        reviewButton.RequestActivation();
                        Find<Button>(mainRoot, button => ReferenceEquals(button.Command, cancelReview)).RequestActivation();
                        reviewButton.RequestActivation();
                        entries.Clear();
                        if (reviewButton.CanActivate()) { throw new InvalidOperationException("An empty review was enabled."); }
                        reviewButton.RequestActivation();
                        if (model.Reviews != 1) { throw new InvalidOperationException("Only one review should have executed."); }
                        entries.Add("Curve A");
                        entries.Add("Curve B");
                        OpenSettings();
                        model.Position = 0.625;
                        entries.Insert(1, "Probe");
                        entries.Move(2, 0);
                        entries.RemoveAt(2);
                        app.Dispatcher.Post(() =>
                        {
                            if (app.Windows.Count != 2 || main is null || settings is null ||
                                Find<GraphEditor>(main.Root).Position != 0.625 ||
                                Find<Slider>(main.Root).Value != 0.625 || Find<Slider>(settings.Root).Value != 0.625 ||
                                Find<NumericUpDown>(settings.Root).Value != 0.625 ||
                                !Find<ListBox>(main.Root).Items.Select(item => item.Text).SequenceEqual(["Curve B", "Curve A"]))
                                throw new InvalidOperationException("Project fixture did not reach its expected state.");
                            var graph = Find<GraphEditor>(main.Root);
                            if (graph.SharedRegions is { } regions)
                            {
                                var timeline = Find<TimelineEditor>(settings.Root);
                                if (regions.Channels.Length != 5 || regions.Boundaries.Length != 5 ||
                                    timeline.SharedRegions?.Channels.Length != 5 || !graph.TryMoveSharedBoundary("a", 16) ||
                                    graph.SharedRegions?.Boundaries[1].Coordinate != 16 ||
                                    timeline.SharedRegions.Boundaries[1].Coordinate != 12)
                                {
                                    throw new InvalidOperationException("The shared-region fixture did not reach its expected state.");
                                }
                            }
                            app.RequestShutdown();
                        });
                    });
                }
                app.Run();

                void OpenMain()
                {
                    if (main is not null) { return; }
                    main = catalog.CreateMainWindow();
                    main.Window.Closed += (_, _) => main = null;
                    main.Own(ObservableItems.Attach(Find<ListBox>(main.Root), app.Dispatcher, entries, text => text,
                        item => new SelectionItem(item)));
                    main.Root.AddHandler(ButtonBase.ActivatingEvent, (_, activation) =>
                    {
                        if (activation.Source is ButtonBase button && ReferenceEquals(button.Command, review))
                        {
                            activation.Cancel = CancelReviewIfArmed();
                        }
                    }, RoutingPhase.Tunnel);
                    main.Root.ShortcutActivating += (_, activation) =>
                    {
                        if (ReferenceEquals(activation.Binding.Command, review)) { activation.Cancel = CancelReviewIfArmed(); }
                    };
                    app.MainWindow = main;
                    main.Show();
                    welcome?.Close();
                    welcome = null;
                }

                bool CancelReviewIfArmed()
                {
                    if (!cancelNextReview) { return false; }
                    cancelNextReview = false;
                    main!.Window.Title = $"Application Review — {model.Reviews} review(s) — last review cancelled";
                    return true;
                }

                void OpenSettings()
                {
                    OpenMain();
                    if (settings is not null) { return; }
                    settings = catalog.CreateSettingsWindow(main);
                    settings.Window.Closed += (_, _) => settings = null;
                    _ = settings.ShowDialogAsync();
                }
            }

            private static T Find<T>(Visual visual, Predicate<T>? predicate = null) where T : Visual
            {
                var pending = new Stack<Visual>();
                pending.Push(visual);
                while (pending.TryPop(out var next))
                {
                    if (next is T result && (predicate is null || predicate(result))) { return result; }
                    foreach (var child in next.Children) { pending.Push(child); }
                }
                throw new InvalidOperationException($"The authored {typeof(T).Name} is missing.");
            }
        }

        internal sealed class ReviewModel : INotifyPropertyChanged
        {
            private double _position = 0.3;
            public event PropertyChangedEventHandler? PropertyChanged;
            internal event EventHandler? PositionChanged;
            public int Reviews { get; set; }
            public double Position
            {
                get => _position;
                set
                {
                    _position = value;
                    PropertyChanged?.Invoke(this, new(nameof(Position)));
                    PositionChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        internal sealed class PositionInspection(ReviewModel model) : IPropertyInspectionSource
        {
            public event EventHandler? Changed
            {
                add => model.PositionChanged += value;
                remove => model.PositionChanged -= value;
            }
            public IReadOnlyList<PropertyRow> GetProperties() =>
                [new(new("position", "Review position", typeof(double), true),
                    new(model.Position, PropertyValueSource.Default, default, default, default, default, model.Position))];
            public bool TrySetLocalValue(string id, object? value, out string? error) { error = "Review only"; return false; }
            public bool TryClearLocalValue(string id, out string? error) { error = "Review only"; return false; }
        }
        """;
}
