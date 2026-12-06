using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using PD.Controls;
using System.Globalization;
using NumericEditor = PD.Controls.NumericUpDown;

namespace ProjectPD.CurveReview;

public partial class MainWindow
{
    private readonly GraphEditor _graph;
    private readonly TimelineEditor _timeline;
    private readonly NumericEditor _position;

    public MainWindow()
    {
        InitializeComponent();
        Title = "Curve Review";
        _graph = this.GetLogicalDescendants().OfType<GraphEditor>().Single();
        _timeline = this.GetLogicalDescendants().OfType<TimelineEditor>().Single();
        _position = this.GetLogicalDescendants().OfType<NumericEditor>().Single();
        var notes = this.GetLogicalDescendants().OfType<TextBox>().Single();
        _position.Maximum = Math.Min(_graph.Viewport.Horizontal.Maximum, _timeline.Viewport.Horizontal.Maximum);
        _position.Minimum = Math.Max(_graph.Viewport.Horizontal.Minimum, _timeline.Viewport.Horizontal.Minimum);
        _position.Step = 0.25;
        _position.Value = _graph.Position ?? _position.Minimum;
        AutomationProperties.SetName(_position, "Evaluation position");
        AutomationProperties.SetName(notes, "Review notes");
        notes.PlaceholderText = "Review notes";
        if (submit.Content is TextBlock caption) { caption.Text = "Evaluate position"; }
    }

    private void OnSubmit(object? sender, RoutedEventArgs e)
    {
        double coordinate = _position.Value;
        _graph.Position = _timeline.Position = coordinate;
        subtitle.Text = string.Create(CultureInfo.CurrentCulture, $"Review position: {coordinate:G6}");
    }
}
