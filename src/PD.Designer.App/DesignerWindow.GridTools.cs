using System.Globalization;
using Avalonia.Controls;
using PD.Controls;
using PD.Geometry;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private Action<GridPreferences>? _gridStatus;

    private void GridTools(GridSpace space, Dictionary<string, Action> commands, Action<GridPreferences> preview, Action coordinates)
    {
        string prefix = space.ToString().ToLowerInvariant();
        void Update(GridPreferences p) { preview(p); _gridStatus?.Invoke(p); }
        commands.Add(prefix + ".grid", () => ToggleGrid(space, false, Update));
        commands.Add(prefix + ".snap", () => ToggleGrid(space, true, Update));
        commands.Add(prefix + ".settings", () => RunResourceEditor(() => GridDialog(space, Update)));
        commands.Add(prefix + ".coordinates", coordinates);
        preview(GridValue(space));
    }

    private void PlotTools(PdControl editor, Dictionary<string, Action> commands)
    {
        var graph = editor as GraphEditor;
        var timeline = editor as TimelineEditor;
        var space = graph != null ? GridSpace.Graph : GridSpace.Timeline;
        GridTools(space, commands, p => ApplyPlotGrid(editor, p), () =>
        {
            var shared = graph?.SharedRegions ?? timeline?.SharedRegions;
            var id = graph?.SelectedSharedBoundaryId ?? timeline?.SelectedSharedBoundaryId;
            if (shared != null && shared.Boundaries.FirstOrDefault(b => b.Id == id) is { } boundary)
            {
                Coordinates(new(boundary.Coordinate, 0), point => graph?.TryMoveSharedBoundary(boundary.Id, point.X)
                    ?? timeline!.TryMoveSharedBoundary(boundary.Id, point.X), editY: false);
            }
            else if (shared == null && graph?.Selection is { } selected && graph.TryGetPoint(selected, out var current, out var kind))
            {
                Coordinates(current, point => graph.TryMovePoint(selected, point), editX: kind != GraphPointKind.ScalarCoefficient);
            }
            else if (shared == null && timeline?.Selection is { Kind: TimelineSelectionKind.Keyframe } key)
            {
                var channel = timeline.Channels.First(c => c.Id == key.ChannelId);
                var item = channel.Keys.First(k => k.Id == key.ItemId);
                int index = channel.Keys.IndexOf(item);
                Coordinates(new(item.Keyframe.Coordinate, item.Keyframe.Value), point =>
                {
                    // Pointer drags can clamp at neighbors. Typed coordinates must be accepted exactly or rejected.
                    if (index > 0 && point.X <= channel.Keys[index - 1].Keyframe.Coordinate ||
                        index + 1 < channel.Keys.Length && point.X >= channel.Keys[index + 1].Keyframe.Coordinate ||
                        !channel.Regions.IsEmpty && (index == 0 && point.X > channel.Regions[0].Domain.Minimum ||
                            index == channel.Keys.Length - 1 && point.X < channel.Regions[^1].Domain.Maximum))
                    {
                        throw new ArgumentException("Keep keyframes in order and all regions inside the keyframe range.");
                    }
                    return timeline.TryMoveKey(key.ChannelId, key.ItemId, point.X, point.Y);
                });
            }
            else { Report("Select a point, keyframe or shared boundary first."); }
        });
    }

    private void ApplyPlotGrid(PdControl editor, GridPreferences p)
    {
        var appearance = p.Appearance(GridDark, GridValue(GridSpace.Artboard));
        var navigation = new PlotNavigationOptions(AxisModifiers: true, Workspace: WithAxisColors(p.Policy(Targets)));
        if (editor is GraphEditor graph)
        {
            graph.Navigation = navigation;
            graph.GridAppearance = appearance;
            graph.PlotAppearance = graph.SharedRegions == null ? p.Presentation :
                p.Presentation with { ShowLegend = true, ShowRegionHeaders = true };
            graph.HorizontalUnit = p.UnitX;
            graph.VerticalUnit = p.UnitY;
            graph.ShowAxisLabels = p.Labels;
            graph.ShowGrid = p.Visible;
        }
        else if (editor is TimelineEditor timeline)
        {
            timeline.Navigation = navigation;
            timeline.GridAppearance = appearance;
            timeline.PlotAppearance = timeline.SharedRegions == null ? p.Presentation :
                p.Presentation with { ShowLegend = true, ShowRegionHeaders = true };
            timeline.HorizontalUnit = p.UnitX;
            timeline.VerticalUnit = p.UnitY;
            timeline.ShowAxisLabels = p.Labels;
            timeline.ShowGrid = p.Visible;
        }
        editor.InvalidateVisual();

        IEnumerable<Point2D> Targets()
        {
            var g = editor as GraphEditor;
            var t = editor as TimelineEditor;
            if ((g?.SharedRegions ?? t?.SharedRegions) is { } shared)
            {
                foreach (var b in shared.Boundaries)
                {
                    if (b.Id != (g?.SelectedSharedBoundaryId ?? t?.SelectedSharedBoundaryId)) { yield return new(b.Coordinate, 0); }
                }
            }
            else if (g != null)
            {
                foreach (var point in g.SnapPoints()) { yield return point; }
            }
            else if (t != null)
            {
                foreach (var track in t.Channels)
                {
                    foreach (var k in track.Keys)
                    {
                        if (t.Selection != new TimelineSelection(track.Id, TimelineSelectionKind.Keyframe, k.Id))
                        {
                            yield return new(k.Keyframe.Coordinate, k.Keyframe.Value);
                        }
                    }
                    foreach (var region in track.Regions)
                    {
                        yield return new(region.Domain.Minimum, 0);
                        yield return new(region.Domain.Maximum, 0);
                    }
                }
            }
        }
    }

    private void Coordinates(Point2D initial, Func<Point2D, bool> move, bool editX = true, bool editY = true)
    {
        RunResourceEditor(async () =>
        {
            var dialog = Dialog("Edit coordinates", out var panel);
            var x = Field("X", initial.X, editX);
            var y = Field("Y", initial.Y, editY);
            var feedback = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            panel.Children.Add(feedback);
            panel.Children.Add(ActionButton("Set coordinates", () =>
            {
                if (!Parse(x, out double a) || !Parse(y, out double b))
                {
                    feedback.Text = "Enter finite numbers using a decimal point.";
                    return;
                }
                var point = new Point2D(a, b);
                try
                {
                    if (initial == point || move(point)) { dialog.Close(); }
                    else { feedback.Text = "The selection cannot move to these coordinates."; }
                }
                catch (Exception error) when (Recoverable(error) || error is ArithmeticException) { feedback.Text = error.Message; }
            }));
            panel.Children.Add(DialogCommand(dialog, "dialog.cancel", "Cancel", dialog.Close));
            await dialog.ShowDialog(this);

            TextBox Field(string label, double value, bool editable)
            {
                var box = new TextBox { Text = value.ToString("R", CultureInfo.InvariantCulture), IsReadOnly = !editable };
                panel.Children.Add(new TextBlock { Text = label });
                panel.Children.Add(box);
                return box;
            }
            static bool Parse(TextBox box, out double number) =>
                double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
        });
    }
}
