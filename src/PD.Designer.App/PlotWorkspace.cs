using System.Collections.Immutable;
using System.Globalization;
using PD.Controls;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private void OpenPlotWorkspace(DesignResource entry)
    {
        DesignGraph? graph = entry.Value.LiteralValue as DesignGraph;
        DesignTimeline? timeline = entry.Value.LiteralValue as DesignTimeline;
        if ((graph?.SharedRegions ?? timeline?.SharedRegions) is not null)
        {
            OpenSharedRegionWorkspace(entry);
            return;
        }
        DesignPlotView view = graph?.View ?? timeline!.View;
        var page = new DockPanel();
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Height = 36 };
        var fields = new StackPanel { Spacing = 4, Padding = new(7) };
        var status = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var selector = new ComboBox { AccessibleName = "Series or channel" };
        var kind = new ComboBox { AccessibleName = "Series definition", SelectedIndex = -1 };
        var horizontal = Field("Horizontal units");
        var vertical = Field("Vertical units");
        var x = Field("Horizontal domain", Csv(view.Viewport.Horizontal.Minimum, view.Viewport.Horizontal.Maximum));
        var y = Field("Vertical domain", Csv(view.Viewport.Vertical.Minimum, view.Viewport.Vertical.Maximum));
        var position = Field("Evaluation position", view.Position is double at ? Number(at) : "");
        var gridStroke = Field("Grid stroke width", Number(view.GridStroke?.Width ?? .5));
        var strokeWidth = Field("Series stroke width");
        var grid = ResourceChoices(item => item.Kind == DesignResourceKind.Brush);
        var label = ResourceChoices(item => item.Kind == DesignResourceKind.Brush);
        var stroke = ResourceChoices(item => item.Kind == DesignResourceKind.Brush);
        var target = _session.SelectedIds.LastOrDefault();
        var active = _session.Realization.Visuals.GetValueOrDefault(target);
        GraphEditor? graphEditor = graph is null ? null : new GraphEditor { AccessibleName = "Graph authoring plot", Height = null };
        TimelineEditor? timelineEditor = timeline is null ? null : new TimelineEditor { AccessibleName = "Timeline authoring plot", Height = null };
        var plot = (Control?)graphEditor ?? timelineEditor!;
        var readout = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var legend = new StackPanel { Spacing = 3 };
        var axesFormat = new ComboBox
        {
            Items = [new("G6"), new("G12"), new("F2"), new("E4"), new("R")], SelectedIndex = 0,
            AccessibleName = "Axis number format"
        };
        var minorGrid = new ToggleButton { IsChecked = true, Content = Label("Minor grid") };
        var xTitle = Field("Horizontal axis title");
        var yTitle = Field("Vertical axis title");
        var presentation = new PlotPresentation();

        Dock(page, DockSide.Top, toolbar);
        Dock(page, DockSide.Bottom, status);
        Dock(page, DockSide.Bottom, readout);
        Dock(page, DockSide.Right, new ScrollViewer { Content = fields, Width = 330,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        page.AddChild(plot);

        toolbar.AddChild(ActionButton("Undo", new(() => ReplayPlot(true))));
        toolbar.AddChild(ActionButton("Redo", new(() => ReplayPlot(false))));
        toolbar.AddChild(ActionButton("Restore authored viewport", new(() => Refresh(false))));
        toolbar.AddChild(ActionButton("Frame all", new(() => FramePlot(plot, false))));
        toolbar.AddChild(ActionButton("Frame selection", new(() => FramePlot(plot, true))));
        toolbar.AddChild(ActionButton("Zoom in", new(() => Zoom(.8))));
        toolbar.AddChild(ActionButton("Zoom out", new(() => Zoom(1.25))));
        toolbar.AddChild(ActionButton("Remove series or channel", new(Remove)));
        if (graph is { Series.IsEmpty: true } || timeline is { Channels.IsEmpty: true })
        {
            toolbar.AddChild(ActionButton("Shared regions…", new(() =>
            {
                if (!(graph is { Series.IsEmpty: true } || timeline is { Channels.IsEmpty: true }))
                {
                    status.Text = "Create an empty graph or timeline resource for a shared partition.";
                    return;
                }
                InstallSharedRegionExample(entry);
            })));
        }

        fields.AddChild(Label(graph is null ? "Channel" : "Series")); fields.AddChild(selector);
        fields.AddChild(legend);
        if (graph is not null)
        {
            kind.Items = [new("Cubic Bézier"), new("B-spline"), new("NURBS"), new("Catmull–Rom"),
                new("Easing"), new("Cubic Hermite"), new("Scalar spline"), new("Piecewise")];
            kind.SelectedIndex = 0;
            fields.AddChild(kind);
            fields.AddChild(ActionButton("Add series", new(Add)));
        }
        else
        {
            fields.AddChild(ActionButton("Add channel", new(Add)));
        }
        AddField("Horizontal domain min, max", x);
        AddField("Vertical domain min, max", y);
        AddField("Evaluation position (blank clears)", position);
        AddField("Horizontal units", horizontal);
        AddField("Vertical units", vertical);
        AddField("Horizontal axis title", xTitle);
        AddField("Vertical axis title", yTitle);
        AddField("Tick format", axesFormat);
        fields.AddChild(minorGrid);
        fields.AddChild(ActionButton("Apply display options", new(UpdatePresentation)));
        AddField("Grid brush", grid.Control); AddField("Axis label brush", label.Control); AddField("Grid width", gridStroke);
        AddField("Series or channel brush", stroke.Control); AddField("Stroke width", strokeWidth);
        fields.AddChild(ActionButton("Apply plot settings", new(ApplyView)));
        fields.AddChild(ActionButton("Apply curve style", new(ApplyStroke)));
        if (active is GraphEditor existingGraph)
        {
            horizontal.Text = existingGraph.HorizontalUnit;
            vertical.Text = existingGraph.VerticalUnit;
        }
        else if (active is TimelineEditor existingTimeline)
        {
            horizontal.Text = existingTimeline.HorizontalUnit;
            vertical.Text = existingTimeline.VerticalUnit;
        }
        else if (timeline is not null) { horizontal.Text = "s"; }

        if (graphEditor is not null)
        {
            graphEditor.EditCommitted += (_, edit) =>
            {
                var current = graph!;
                var series = current.Series.ToArray();
                for (int index = 0; index < series.Length; index++)
                {
                    series[index] = (series[index], edit.NewValue[index]) switch
                    {
                        (DesignGraphSeries.Parametric definition, ParametricGraphSeries moved) => definition with { Curve = moved.Curve },
                        (DesignGraphSeries.Scalar { Function: DesignScalarFunction.Spline spline } definition,
                         ScalarGraphSeries { Function: ScalarSpline moved }) => definition with
                        {
                            Function = spline with { Coefficients = [.. moved.Coefficients] }
                        },
                        _ => series[index]
                    };
                }
                if (!Commit(current with { Series = [.. series] }, null)) { Refresh(true); }
            };
            var parameters = Editor("Spline degree; knots; weights", "", fields);
            fields.AddChild(Commands(("Read spline", () => RunAuthoring(() =>
            {
                var spline = SelectedSpline();
                parameters.Text = $"{spline.Definition.Degree}; {Csv(spline.Definition.Knots.ToArray())}; {Csv(spline.Definition.Weights.ToArray())}";
            }, status)), ("Apply", () => RunAuthoring(() =>
            {
                int index = selector.SelectedIndex;
                var spline = SelectedSpline();
                string[] parts = parameters.Text.Split(';', StringSplitOptions.TrimEntries);
                if (parts.Length != 3) { throw new FormatException("Enter degree; knots; weights."); }
                int degree = int.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture);
                var edited = new SplineCurve2D(new SplineDefinition(degree, Numbers(parts[1]), Numbers(parts[2])),
                    spline.ControlPoints.ToArray(), spline.IsClosed);
                var current = graph!;
                var series = (DesignGraphSeries.Parametric)current.Series[index];
                Commit(current with { Series = current.Series.SetItem(index, series with { Curve = edited }) }, null);
            }, status))));
        }
        if (timelineEditor is not null)
        {
            timelineEditor.EditCommitted += (_, edit) =>
            {
                var current = timeline!;
                var channels = current.Channels.Select((channel, index) =>
                    channel with { Keys = edit.NewValue[index].Keys, Regions = edit.NewValue[index].Regions }).ToImmutableArray();
                if (!Commit(null, current with { Channels = channels })) { Refresh(true); }
            };

            var key = Editor("Key coordinate, value, optional slope", "5, 4, 0", fields);
            var region = Editor("Region start, end", "0, 5", fields);
            var interpolation = EnumChoices(TimelineInterpolation.Eased);
            var kindOfEasing = EnumChoices(EasingKind.Linear);
            var easingDirection = EnumChoices(EasingDirection.InOut);
            AddField("Outgoing interpolation", interpolation.Control);
            AddField("Built-in easing", kindOfEasing.Control);
            AddField("Easing direction", easingDirection.Control);
            fields.AddChild(Commands(("Add or update key", () => UpdateKey(false)), ("Remove selected key", () => UpdateKey(true))));
            fields.AddChild(Commands(("Add region", () => UpdateRegion(false)), ("Remove selected region", () => UpdateRegion(true))));

            void UpdateKey(bool remove) => ChangeChannel(channel =>
            {
                var keys = channel.Keys;
                if (remove)
                {
                    if (timelineEditor.Selection is not { Kind: TimelineSelectionKind.Keyframe } selected) { return channel; }
                    return channel with { Keys = [.. keys.Where(keyframe => keyframe.Id != selected.ItemId)] };
                }
                double[] values = Numbers(key.Text);
                if (values.Length is not (2 or 3)) { throw new FormatException("Enter coordinate, value, and optional slope."); }
                int index = Array.FindIndex(keys.ToArray(), existing => existing.Keyframe.Coordinate == values[0]);
                var interp = interpolation.Selected();
                EasingFunction? easing = interp == TimelineInterpolation.CubicHermite ? null : new(kindOfEasing.Selected(), easingDirection.Selected());
                var item = new TimelineKey(index < 0 ? Guid.NewGuid().ToString("N") : keys[index].Id,
                    new(values[0], values[1], values.Length == 3 ? values[2] : null), interp, easing);
                return channel with
                {
                    Keys = [.. (index < 0 ? keys.Add(item) : keys.SetItem(index, item)).OrderBy(existing => existing.Keyframe.Coordinate)]
                };
            });

            void UpdateRegion(bool remove) => ChangeChannel(channel =>
            {
                if (remove)
                {
                    if (timelineEditor.Selection is not { } selected || selected.Kind == TimelineSelectionKind.Keyframe) { return channel; }
                    return channel with { Regions = [.. channel.Regions.Where(item => item.Id != selected.ItemId)] };
                }
                double[] values = Numbers(region.Text, 2);
                var added = new TimelineRegion(Guid.NewGuid().ToString("N"), $"Region {channel.Regions.Length + 1}", new(values[0], values[1]));
                return channel with { Regions = [.. channel.Regions.Add(added).OrderBy(item => item.Domain.Minimum)] };
            });

            void ChangeChannel(Func<DesignTimelineChannel, DesignTimelineChannel> update) => RunAuthoring(() =>
            {
                var current = timeline!;
                int index = selector.SelectedIndex;
                if (index < 0) { return; }
                Commit(null, current with { Channels = current.Channels.SetItem(index, update(current.Channels[index])) });
            }, status);
        }

        selector.SelectionChanged += (_, e) =>
        {
            if (graphEditor is not null && graph is not null && e.NewValue >= 0 && e.NewValue < graph.Series.Length &&
                graphEditor.Series.Any(item => item.Id == graph.Series[e.NewValue].Id))
            {
                graphEditor.SelectedSeriesId = graph.Series[e.NewValue].Id;
            }
            ShowCurveStyle();
        };
        plot.AddHandler(InputEvents.PointerMoved, (_, args) =>
        {
            if (!args.TryGetPosition(plot, out var local)) { return; }
            Point2D point;
            bool available = graphEditor is not null ? graphEditor.ReadPlotPoint(local, out point)
                : timelineEditor!.ReadPlotPoint(local, out point);
            if (available)
            {
                readout.Text = $"X {point.X.ToString(presentation.Format, CultureInfo.InvariantCulture)}   " +
                    $"Y {point.Y.ToString(presentation.Format, CultureInfo.InvariantCulture)}";
            }
        });
        UpdatePresentation();
        Refresh(false);
        status.Text = "Drag a point, keyframe, or region boundary. Wheel and middle drag adjust the editor viewport.";
        ShowPanel((graph is null ? "Timeline" : "Graph") + " — " + entry.Name, new(1000, 660), page,
            ("Connect to selected control", () =>
            {
                if (target == Guid.Empty) { Report("Select a matching graph or timeline control on the artboard."); return; }
                Apply(new DesignEdit.Batch("Connect plot",
                    [new DesignEdit.SetPlotResource(target, entry.Id),
                     new DesignEdit.SetProperty(target, "horizontal-unit", new DesignLiteral<string>(horizontal.Text)),
                     new DesignEdit.SetProperty(target, "vertical-unit", new DesignLiteral<string>(vertical.Text))]));
            }), ("Close", null));

        SplineCurve2D SelectedSpline() => selector.SelectedIndex >= 0 &&
            graph!.Series[selector.SelectedIndex] is DesignGraphSeries.Parametric { Curve: SplineCurve2D spline }
                ? spline : throw new InvalidOperationException("Select a B-spline or NURBS series.");

        void AddField(string title, LayoutElement field) { fields.AddChild(Label(title)); fields.AddChild(field); }

        void Zoom(double factor)
        {
            graphEditor?.ZoomPlot(factor);
            timelineEditor?.ZoomPlot(factor);
        }

        void UpdatePresentation()
        {
            presentation = new(axesFormat.SelectedItem?.Text ?? "G6", minorGrid.IsChecked, xTitle.Text, yTitle.Text);
            graphEditor?.SetPlotPresentation(presentation);
            timelineEditor?.SetPlotPresentation(presentation);
        }

        void Add() => RunAuthoring(() =>
        {
            var viewport = (graph?.View ?? timeline!.View).Viewport;
            var h = viewport.Horizontal;
            var v = viewport.Vertical;
            double width = Math.Max(double.Epsilon, .006 * Math.Min(h.Maximum - h.Minimum, v.Maximum - v.Minimum));
            var paint = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new SolidBrush(new(35, 104, 163))), new StrokeStyle(width));
            string id = Guid.NewGuid().ToString("N");
            if (graph is { } currentGraph)
            {
                Point2D[] points = [InDomain(.1, .2), InDomain(.3, .7), InDomain(.7, .3), InDomain(.9, .6)];
                var selected = kind.SelectedIndex;
                DesignGraphSeries series = selected switch
                {
                    0 => new DesignGraphSeries.Parametric(id, paint,
                        new SegmentCurve2D(points[0], new CubicBezierSegment2D(points[1], points[2], points[3]))),
                    1 => new DesignGraphSeries.Parametric(id, paint, new SplineCurve2D(SplineDefinition.Clamped(4, 3), points)),
                    2 => new DesignGraphSeries.Parametric(id, paint, new SplineCurve2D(SplineDefinition.Clamped(4, 3, [1, .75, 1.5, 1]), points)),
                    3 => new DesignGraphSeries.Parametric(id, paint, new CatmullRomCurve2D(points)),
                    4 => new DesignGraphSeries.Scalar(id, paint, new DesignScalarFunction.Segment(h,
                        new DesignScalarFunction.Easing(new(EasingKind.Cubic, EasingDirection.InOut)), 5, 1)),
                    5 => new DesignGraphSeries.Scalar(id, paint, new DesignScalarFunction.Keyframes(
                        [new(h.Minimum, 1, .1), new(double.Lerp(h.Minimum, h.Maximum, .4), 8, 0),
                         new(h.Maximum, 2, -.2)], TimelineInterpolation.CubicHermite)),
                    6 => new DesignGraphSeries.Scalar(id, paint, new DesignScalarFunction.Segment(h,
                        new DesignScalarFunction.Spline(SplineDefinition.Clamped(4, 3), [1, 7, 2, 6]))),
                    _ => new DesignGraphSeries.Scalar(id, paint, new DesignScalarFunction.Piecewise(
                        [new DesignScalarFunction.Segment(new(h.Minimum, double.Lerp(h.Minimum, h.Maximum, .5)), new DesignScalarFunction.Easing(new()), 3, 0),
                         new DesignScalarFunction.Segment(new(double.Lerp(h.Minimum, h.Maximum, .5), h.Maximum), new DesignScalarFunction.Easing(new()), 3, 5)],
                        AllowDiscontinuities: true))
                };
                if (Commit(currentGraph with { Series = currentGraph.Series.Add(series) }, null)) { selector.SelectedIndex = graph!.Series.Length - 1; }
            }
            else if (timeline is { } currentTimeline)
            {
                var domain = currentTimeline.View.Viewport.Horizontal;
                double middle = double.Lerp(domain.Minimum, domain.Maximum, .5);
                var channel = new DesignTimelineChannel(id, $"Channel {currentTimeline.Channels.Length + 1}",
                    [new("start", new(domain.Minimum, 1, 0)), new("middle", new(middle, 6, 0)),
                     new("end", new(domain.Maximum, 2, 0))],
                    [new("left", "First region", new(domain.Minimum, middle)), new("right", "Second region", new(middle, domain.Maximum))], paint);
                if (Commit(null, currentTimeline with { Channels = currentTimeline.Channels.Add(channel) })) { selector.SelectedIndex = timeline!.Channels.Length - 1; }
            }

            Point2D InDomain(double horizontalFraction, double verticalFraction) =>
                new(double.Lerp(h.Minimum, h.Maximum, horizontalFraction), double.Lerp(v.Minimum, v.Maximum, verticalFraction));
        }, status);

        void Remove()
        {
            int index = selector.SelectedIndex;
            if (index < 0) { return; }
            if (graph is { } currentGraph) { Commit(currentGraph with { Series = currentGraph.Series.RemoveAt(index) }, null); }
            else if (timeline is { } currentTimeline) { Commit(null, currentTimeline with { Channels = currentTimeline.Channels.RemoveAt(index) }); }
        }

        void ApplyView() => RunAuthoring(() =>
        {
            double[] h = Numbers(x.Text, 2), v = Numbers(y.Text, 2);
            view = graph?.View ?? timeline!.View;
            var next = view with
            {
                Viewport = new(new(h[0], h[1]), new(v[0], v[1])),
                Position = string.IsNullOrWhiteSpace(position.Text) ? null : ReadNumber(position.Text),
                GridBrush = grid.Selected() is Guid gridId ? new DesignResourceIdReference(gridId) : view.GridBrush,
                LabelBrush = label.Selected() is Guid axisId ? new DesignResourceIdReference(axisId) : view.LabelBrush,
                GridStroke = new StrokeStyle(ReadNumber(gridStroke.Text))
            };
            if (Commit(graph is { } g ? g with { View = next } : null, timeline is { } t ? t with { View = next } : null))
            {
                Refresh(false);
            }
        }, status);

        void ApplyStroke() => RunAuthoring(() =>
        {
            int index = selector.SelectedIndex;
            if (index < 0) { return; }
            var paint = graph is not null ? graph.Series[index].Appearance : timeline!.Channels[index].Appearance;
            paint = paint with
            {
                Brush = stroke.Selected() is Guid id ? new DesignResourceIdReference(id) : paint.Brush,
                Stroke = new StrokeStyle(ReadNumber(strokeWidth.Text))
            };
            if (graph is { } g)
            {
                var series = g.Series[index];
                Commit(g with { Series = g.Series.SetItem(index, series with { Appearance = paint }) }, null);
            }
            else if (timeline is { } t)
            {
                Commit(null, t with { Channels = t.Channels.SetItem(index, t.Channels[index] with { Appearance = paint }) });
            }
        }, status);

        bool Commit(DesignGraph? g, DesignTimeline? t)
        {
            DesignValue value = g is not null ? new DesignLiteral<DesignGraph>(g) : new DesignLiteral<DesignTimeline>(t!);
            if (!_session.TryApply(new DesignEdit.SetResourceEntry(entry with { Value = value }), out string? error))
            {
                status.Text = error ?? "The plot edit was rejected.";
                return false;
            }
            (graph, timeline) = (g, t);
            Refresh(true);
            status.Text = "Updated authored plot.";
            return true;
        }

        void ReplayPlot(bool undo)
        {
            if (!(undo ? _session.TryUndo(out string? error) : _session.TryRedo(out error)))
            {
                status.Text = error ?? "No history action.";
                return;
            }
            var value = _session.Document.ResourceLibrary.GetValueOrDefault(entry.Id)?.Value.LiteralValue;
            if (value is DesignGraph g) { graph = g; }
            else if (value is DesignTimeline t) { timeline = t; }
            else { status.Text = "The plot resource was removed by Undo."; return; }
            Refresh(true);
            status.Text = undo ? "Undid plot edit." : "Redid plot edit.";
        }

        void Refresh(bool keepCamera)
        {
            int index = selector.SelectedIndex;
            if (graphEditor is not null && graph is not null)
            {
                var compiled = (CompiledGraph)_session.Realization.Model.Resources.Get(entry.Id);
                if (!keepCamera) { graphEditor.Viewport = compiled.View.Viewport; }
                graphEditor.AxisAppearance = compiled.Axes;
                graphEditor.Position = compiled.View.Position;
                graphEditor.HorizontalUnit = horizontal.Text;
                graphEditor.VerticalUnit = vertical.Text;
                graphEditor.Series = compiled.Series;
                selector.Items = [.. graph.Series.Select((series, i) => new SelectionItem($"{i + 1}. {SeriesLabel(series)}"))];
            }
            if (timelineEditor is not null && timeline is not null)
            {
                var compiled = (CompiledTimeline)_session.Realization.Model.Resources.Get(entry.Id);
                if (!keepCamera) { timelineEditor.Viewport = compiled.View.Viewport; }
                timelineEditor.AxisAppearance = compiled.Axes;
                timelineEditor.Position = compiled.View.Position;
                timelineEditor.HorizontalUnit = horizontal.Text;
                timelineEditor.VerticalUnit = vertical.Text;
                timelineEditor.Channels = compiled.Channels;
                selector.Items = [.. timeline.Channels.Select(channel => new SelectionItem(channel.Name))];
            }
            selector.SelectedIndex = selector.Items.IsEmpty ? -1 : Math.Clamp(index, 0, selector.Items.Length - 1);
            foreach (var child in legend.Children.ToArray()) { legend.RemoveChild(child); }
            if (graphEditor is not null)
            {
                for (int at = 0; at < graphEditor.Series.Length; at++)
                {
                    AddLegend(selector.Items[at].Text, graphEditor.Series[at].Appearance.Brush, at);
                }
            }
            else if (timelineEditor is not null)
            {
                for (int at = 0; at < timelineEditor.Channels.Length; at++)
                {
                    AddLegend(timelineEditor.Channels[at].Name, timelineEditor.Channels[at].Appearance.Brush, at);
                }
            }
            ShowCurveStyle();
        }

        void AddLegend(string name, DrawingBrush brush, int index)
        {
            var row = new DockPanel();
            Dock(row, DockSide.Left, new Border { Background = brush, Width = 16, Height = 8, VerticalAlignment = LayoutAlignment.Center });
            row.AddChild(ActionButton(name, new(() => selector.SelectedIndex = index)));
            legend.AddChild(row);
        }

        void ShowCurveStyle()
        {
            int index = selector.SelectedIndex;
            if (index < 0) { strokeWidth.Text = ""; return; }
            if (graph is not null && index < graph.Series.Length)
            {
                strokeWidth.Text = Number(graph.Series[index].Appearance.Stroke.Width);
            }
            else if (timeline is not null && index < timeline.Channels.Length)
            {
                strokeWidth.Text = Number(timeline.Channels[index].Appearance.Stroke.Width);
            }
        }
    }

    private static string SeriesLabel(DesignGraphSeries series) => series switch
    {
        DesignGraphSeries.Parametric { Curve: SplineCurve2D spline } => spline.Definition.Weights.Count > 0 ? "NURBS" : "B-spline",
        DesignGraphSeries.Parametric { Curve: CatmullRomCurve2D } => "Catmull–Rom",
        DesignGraphSeries.Parametric => "Parametric",
        DesignGraphSeries.Scalar => "Scalar",
        _ => "Series"
    };
}
