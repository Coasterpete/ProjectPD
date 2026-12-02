using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Vector;

namespace ProjectPD.CurveReview;

internal partial class MainWindow
{
    private readonly TextBlock _reviewStatus = new() { Text = "Choose a position and review the curves." };
    private GraphEditor _reviewGraph = null!;
    private TimelineEditor _reviewTimeline = null!;
    private TextBox _reviewNotes = null!;
    private NumericUpDown _reviewPosition = null!;
    private Button _reviewButton = null!;

    internal void MountReviewShell(ControlRoot root, IPlatformWindow window, bool snapExperiment)
    {
        var authored = root.Content ?? throw new InvalidOperationException("The form is empty.");
        _reviewGraph = Find<GraphEditor>(authored);
        _reviewTimeline = Find<TimelineEditor>(authored);
        _reviewNotes = Find<TextBox>(authored);
        _reviewPosition = Find<NumericUpDown>(authored);
        _reviewButton = Find<Button>(authored);
        _reviewPosition.Maximum = Math.Min(_reviewGraph.Viewport.Horizontal.Maximum, _reviewTimeline.Viewport.Horizontal.Maximum);
        _reviewPosition.Step = 0.25;
        _reviewPosition.DisplayFormat = "G6";
        _reviewPosition.AccessibleName = "Evaluation position";
        _reviewNotes.AccessibleName = "Review notes";
        if (_reviewNotes.Text.Length == 0) { _reviewNotes.Text = "Review notes"; }
        var inspector = new PropertyGrid { AccessibleName = "Curve properties", Source = new PropertyObjectInspectionSource(_reviewGraph) };
        var graphView = _reviewGraph.Viewport;
        var timelineView = _reviewTimeline.Viewport;
        void InspectGraph() => inspector.Source = new PropertyObjectInspectionSource(_reviewGraph);
        void InspectTimeline() => inspector.Source = new PropertyObjectInspectionSource(_reviewTimeline);
        void ResetView()
        {
            _reviewGraph.Viewport = graphView;
            _reviewTimeline.Viewport = timelineView;
            _reviewStatus.Text = "Restored graph and timeline viewports.";
        }

        root.Content = null;
        var layout = new DockPanel();
        root.Content = layout;
        var caption = new DockPanel();
        var title = new WindowTitleBar { Content = caption, Height = 34, Background = new SolidBrush(new(225, 231, 238)) };
        WindowChrome.SetHitRole(title, WindowChromeHitRole.Drag);
        Dock(caption, DockSide.Right, Caption("×", "Close window", window.Close));
        var maximize = Caption("□", "Maximize or restore", () =>
            window.State = window.State == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        if (snapExperiment) { WindowChrome.SetHitRole(maximize, WindowChromeHitRole.MaximizeButton); }
        Dock(caption, DockSide.Right, maximize);
        Dock(caption, DockSide.Right, Caption("−", "Minimize window", () => window.State = WindowState.Minimized));
        caption.AddChild(new TextBlock { Text = "Curve Review", Padding = new(10, 4, 0, 0) });
        Dock(layout, DockSide.Top, title);
        Dock(layout, DockSide.Top, new MenuBar { Height = 29, Items =
        [
            new() { Header = "Review", Items = [Menu("Evaluate", Evaluate), Menu("Close", window.Close)] },
            new() { Header = "View", Items = [Menu("Graph properties", InspectGraph),
                Menu("Timeline properties", InspectTimeline), Menu("Reset viewports", ResetView)] }
        ] });
        Dock(layout, DockSide.Top, new ToolBar { Height = 35, Items =
        [
            ActionButton("Evaluate", Evaluate, withIcon: true),
            ActionButton("Graph properties", InspectGraph), ActionButton("Timeline properties", InspectTimeline),
            ActionButton("Reset viewports", ResetView)
        ] });
        Dock(layout, DockSide.Bottom, new StatusBar { Height = 27, Items = [_reviewStatus] });
        Dock(layout, DockSide.Right, new Border { Width = 264, Child = inspector });
        layout.AddChild(new ScrollViewer
        {
            Content = new Border { Width = 740, Height = 505, Child = authored },
            AccessibleName = "Designer-authored curves and notes"
        });
    }

    internal void CheckReview()
    {
        _reviewPosition.Value = 3.25;
        _reviewButton.RequestActivation();
        if (_reviewGraph.Position != 3.25 || _reviewTimeline.Position != 3.25)
        {
            throw new InvalidOperationException("The generated Button did not run the handwritten review handler.");
        }
    }

    private void OnSubmit(object? sender, ActivationEventArgs e) => Evaluate();

    private void Evaluate()
    {
        double point = _reviewPosition.Value;
        _reviewGraph.Position = point;
        _reviewTimeline.Position = point;
        _reviewStatus.Text = FormattableString.Invariant($"Reviewed at {point:G6}   {_reviewNotes.Text}");
    }

    private static Button Caption(string symbol, string name, Action action)
    {
        var button = ActionButton(symbol, action);
        button.AccessibleName = name;
        button.Width = 42;
        WindowChrome.SetHitRole(button, WindowChromeHitRole.Client);
        return button;
    }

    private static Button ActionButton(string label, Action action, bool withIcon = false)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Padding = new(6, 3, 6, 3) };
        if (withIcon)
        {
            var ink = new SolidBrush(new(25, 88, 147));
            var trace = new Path2D([new PathContour2D(new(1, 13),
                [new CubicBezierSegment2D(new(5, 17), new(10, 1), new(15, 4))])]);
            row.AddChild(new VectorView
            {
                Width = 16, Height = 16,
                Source = new VectorAsset(new(0, 0, 16, 16),
                    new([new VectorShape(new VectorGeometry.Path(trace), stroke: new VectorPaint(ink), strokeStyle: new(1.5))]))
            });
        }
        row.AddChild(new TextBlock { Text = label });
        return new Button { Content = row, AccessibleName = label, Template = null, Background = new SolidBrush(new(242, 245, 248)),
            Command = new Command(action) };
    }

    private static MenuItem Menu(string text, Action action) => new() { Header = text, Command = new Command(action) };

    private static void Dock(DockPanel parent, DockSide side, LayoutElement child)
    {
        DockPanel.SetDock(child, side);
        parent.AddChild(child);
    }

    private static T Find<T>(Visual parent) where T : Visual
    {
        var pending = new Queue<Visual>();
        pending.Enqueue(parent);
        while (pending.TryDequeue(out var item))
        {
            if (item is T found) { return found; }
            foreach (var child in item.Children) { pending.Enqueue(child); }
        }
        throw new InvalidOperationException($"The generated form needs a {typeof(T).Name}.");
    }

    private sealed class Command(Action action) : IControlCommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => action();
    }
}
