using System.Collections.Immutable;
using System.Globalization;
using PD.Controls;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Themes;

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
        string noun = graph is null ? "channel" : "series";
        var page = new DockPanel();
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Height = 36 };
        var fields = new StackPanel { Spacing = 4, Padding = new(7) };
        var status = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var selector = new ComboBox { AccessibleName = graph is null ? "Channel" : "Series" };
        var kind = new ComboBox { AccessibleName = "Series definition", SelectedIndex = -1 };
        var horizontal = Field("Horizontal units");
        var vertical = Field("Vertical units");
        var x = Field("Horizontal domain");
        var y = Field("Vertical domain");
        var position = Field("Evaluation position");
        var gridStroke = Field("Grid line width");
        var strokeWidth = Field("Stroke width");
        var active = _session.Realization.Visuals.GetValueOrDefault(_session.SelectedIds.LastOrDefault());
        GraphEditor? graphEditor = graph is null ? null : new GraphEditor { AccessibleName = "Graph authoring plot", Height = null };
        TimelineEditor? timelineEditor = timeline is null ? null : new TimelineEditor { AccessibleName = "Timeline authoring plot", Height = null };
        var plot = (Control?)graphEditor ?? timelineEditor!;
        var readout = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var legend = new StackPanel { Spacing = 2 };
        var axesFormat = new ComboBox
        {
            Items = [new("G6"), new("G12"), new("F2"), new("E4"), new("R")], SelectedIndex = 0,
            AccessibleName = "Axis number format"
        };
        var minorGrid = new ToggleButton { IsChecked = true, Content = Label("Minor grid") };
        var xTitle = Field("Horizontal axis title");
        var yTitle = Field("Vertical axis title");
        var presentation = new PlotPresentation();
        // Text fields that mirror the document. Each commits on Enter or when it loses focus, and only when its text changed.
        var mirrored = new List<(TextBox Field, Func<string> Current)>();
        BrushField? strokeField = null, gridField = null, labelField = null;
        // Fixed keeps a constant thickness in display-independent units. Graph coordinates scale with the plot axes.
        PlotStrokeWidthMode[] widthModes = [PlotStrokeWidthMode.Fixed, PlotStrokeWidthMode.GraphCoordinates];
        var widthMode = new ComboBox { AccessibleName = "Stroke width mode", MinHeight = 26,
            Items = [new("Fixed (display units)"), new("Graph coordinates")] };
        var widthLabel = Label("Stroke width");
        bool showingMode = false;

        Dock(page, DockSide.Top, toolbar);
        Dock(page, DockSide.Bottom, status);
        Dock(page, DockSide.Bottom, readout);
        Dock(page, DockSide.Right, new ScrollViewer { Content = fields, Width = 340,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        page.AddChild(plot);

        toolbar.AddChild(ActionButton("Undo", new(() => ReplayPlot(true))));
        toolbar.AddChild(ActionButton("Redo", new(() => ReplayPlot(false))));
        toolbar.AddChild(ActionButton("Restore authored viewport", new(() => Refresh(false))));
        toolbar.AddChild(ActionButton("Frame all", new(() => FramePlot(plot, false))));
        toolbar.AddChild(ActionButton("Frame selection", new(() => FramePlot(plot, true))));
        toolbar.AddChild(ActionButton("Zoom in", new(() => Zoom(.8))));
        toolbar.AddChild(ActionButton("Zoom out", new(() => Zoom(1.25))));
        if (graph is { Series.IsEmpty: true } || timeline is { Channels.IsEmpty: true })
        {
            toolbar.AddChild(ActionButton("Shared regions…", new(() =>
            {
                if (!(graph is { Series.IsEmpty: true } || timeline is { Channels.IsEmpty: true }))
                {
                    status.Text = "Create an empty graph or timeline resource for a shared partition.";
                    return;
                }
                InstallSharedRegionExample(_session.Document.ResourceLibrary.GetValueOrDefault(entry.Id) ?? entry);
            })));
        }

        // Series or channels: choose, add, and remove.
        Section(graph is null ? "Channels" : "Series");
        fields.AddChild(selector);
        fields.AddChild(legend);
        if (graph is not null)
        {
            kind.Items = [new("Cubic Bézier"), new("B-spline"), new("NURBS"), new("Catmull–Rom"),
                new("Easing"), new("Cubic Hermite"), new("Scalar spline"), new("Piecewise")];
            kind.SelectedIndex = 0;
            var add = new DockPanel();
            Dock(add, DockSide.Right, ActionButton("Add series", new(Add)));
            add.AddChild(kind);
            fields.AddChild(add);
        }
        else { fields.AddChild(ActionButton("Add channel", new(Add))); }
        fields.AddChild(ActionButton("Remove selected " + noun, new(Remove)));

        // The selected series or channel: stroke paint, width, and its definition.
        Section(graph is null ? "Selected channel" : "Selected series");
        strokeField = new BrushField(this, new BrushBinding("Stroke", () => $"{SelectedName()} · stroke",
            () => SelectedPaint()?.Brush, () => ResolveBrush(SelectedPaint()?.Brush),
            value => value is null ? null : PaintEdit(paint => paint with { Brush = value }),
            ResetText: "Reset to default color", ResetBrush: new SolidBrush(new(35, 104, 163)),
            Available: () => SelectedPaint() is not null, Applied: Sync));
        fields.AddChild(strokeField.Element);
        fields.AddChild(Label("Width mode"));
        fields.AddChild(widthMode);
        fields.AddChild(widthLabel);
        fields.AddChild(strokeWidth);
        Hint("Fixed keeps the same thickness at any zoom. Graph coordinates scale with the axes. Changing the mode resets the width.");
        widthMode.SelectionChanged += (_, args) =>
        {
            if (showingMode || args.NewValue < 0 || SelectedPaint() is not { } current || current.WidthMode == widthModes[args.NewValue]) { return; }
            var mode = widthModes[args.NewValue];
            RunAuthoring(() => Apply(PaintEdit(paint => paint with
            {
                WidthMode = mode,
                Stroke = new StrokeStyle(DefaultStrokeWidth(mode), paint.Stroke.Cap, paint.Stroke.Join, paint.Stroke.MiterLimit)
            })), status);
        };
        Mirror(strokeWidth, () => SelectedPaint() is { } paint ? Number(paint.Stroke.Width) : "",
            text => Apply(PaintEdit(paint => paint with
            {
                Stroke = new StrokeStyle(ReadNumber(text), paint.Stroke.Cap, paint.Stroke.Join, paint.Stroke.MiterLimit)
            })));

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
            var parameters = Field("Spline degree; knots; weights");
            AddField("Spline degree; knots; weights", parameters);
            Hint("B-spline and NURBS series. Press Enter to apply.");
            Mirror(parameters, () => selector.SelectedIndex >= 0 && selector.SelectedIndex < graph!.Series.Length &&
                    graph.Series[selector.SelectedIndex] is DesignGraphSeries.Parametric { Curve: SplineCurve2D spline }
                    ? $"{spline.Definition.Degree}; {Csv(spline.Definition.Knots.ToArray())}; {Csv(spline.Definition.Weights.ToArray())}" : "",
                text =>
                {
                    int index = selector.SelectedIndex;
                    var spline = SelectedSpline();
                    string[] parts = text.Split(';', StringSplitOptions.TrimEntries);
                    if (parts.Length != 3) { throw new FormatException("Enter degree; knots; weights."); }
                    int degree = int.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture);
                    var edited = new SplineCurve2D(new SplineDefinition(degree, Numbers(parts[1]), Numbers(parts[2])),
                        spline.ControlPoints.ToArray(), spline.IsClosed);
                    var current = graph!;
                    var series = (DesignGraphSeries.Parametric)current.Series[index];
                    Commit(current with { Series = current.Series.SetItem(index, series with { Curve = edited }) }, null);
                });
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
            var interpolation = EnumChoices(TimelineInterpolation.Eased);
            var kindOfEasing = EnumChoices(EasingKind.Linear);
            var easingDirection = EnumChoices(EasingDirection.InOut);
            AddField("Outgoing interpolation", interpolation.Control);
            AddField("Built-in easing", kindOfEasing.Control);
            AddField("Easing direction", easingDirection.Control);
            fields.AddChild(Commands(("Add or update key", () => UpdateKey(false)), ("Remove selected key", () => UpdateKey(true))));
            var region = Editor("Region start, end", "0, 5", fields);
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

        // The authored plot area. Each value commits by itself, so an unchanged field never rewrites the stored value.
        Section("Plot area");
        AddField("Horizontal domain (minimum, maximum)", x);
        Mirror(x, () => Csv(View().Viewport.Horizontal.Minimum, View().Viewport.Horizontal.Maximum), text =>
        {
            double[] h = Numbers(text, 2);
            if (Apply(ViewEdit(view => view with { Viewport = new(new(h[0], h[1]), view.Viewport.Vertical) }))) { Refresh(false); }
        });
        AddField("Vertical domain (minimum, maximum)", y);
        Mirror(y, () => Csv(View().Viewport.Vertical.Minimum, View().Viewport.Vertical.Maximum), text =>
        {
            double[] v = Numbers(text, 2);
            if (Apply(ViewEdit(view => view with { Viewport = new(view.Viewport.Horizontal, new(v[0], v[1])) }))) { Refresh(false); }
        });
        AddField("Evaluation position (blank clears)", position);
        Mirror(position, () => View().Position is double at ? Number(at) : "",
            text => Apply(ViewEdit(view => view with { Position = text.Length == 0 ? null : ReadNumber(text) })));

        Section("Grid and labels");
        gridField = new BrushField(this, new BrushBinding("Grid lines", () => "Grid lines",
            () => View().GridBrush, () => View().GridBrush is { } value ? ResolveBrush(value) : Axes()?.GridBrush,
            value => ViewEdit(view => view with { GridBrush = value }), Applied: Sync));
        fields.AddChild(gridField.Element);
        AddField("Grid line width", gridStroke);
        Mirror(gridStroke, () => Number(View().GridStroke?.Width ?? .5), text => Apply(ViewEdit(view => view with
        {
            GridStroke = view.GridStroke is { } stroke
                ? new StrokeStyle(ReadNumber(text), stroke.Cap, stroke.Join, stroke.MiterLimit) : new StrokeStyle(ReadNumber(text))
        })));
        labelField = new BrushField(this, new BrushBinding("Axis labels", () => "Axis labels",
            () => View().LabelBrush, () => View().LabelBrush is { } value ? ResolveBrush(value) : Axes()?.LabelBrush,
            value => ViewEdit(view => view with { LabelBrush = value }), Applied: Sync));
        fields.AddChild(labelField.Element);

        // Editor display options are not saved with the resource. Units are applied when connecting to a control.
        Section("Editor display");
        Hint("These options change only this editor. Units are written to a control when you connect the resource to it.");
        AddField("Horizontal units", horizontal);
        AddField("Vertical units", vertical);
        AddField("Horizontal axis title", xTitle);
        AddField("Vertical axis title", yTitle);
        AddField("Tick format", axesFormat);
        fields.AddChild(minorGrid);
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
        horizontal.TextChanged += (_, _) => ShowUnits();
        vertical.TextChanged += (_, _) => ShowUnits();
        xTitle.TextChanged += (_, _) => UpdatePresentation();
        yTitle.TextChanged += (_, _) => UpdatePresentation();
        axesFormat.SelectionChanged += (_, _) => UpdatePresentation();
        minorGrid.CheckedChanged += (_, _) => UpdatePresentation();

        selector.SelectionChanged += (_, e) =>
        {
            if (graphEditor is not null && graph is not null && e.NewValue >= 0 && e.NewValue < graph.Series.Length &&
                graphEditor.Series.Any(item => item.Id == graph.Series[e.NewValue].Id))
            {
                graphEditor.SelectedSeriesId = graph.Series[e.NewValue].Id;
            }
            ShowSelected();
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
        PresentResourceEditor(entry.Id, graph is null ? "Timeline" : "Graph", new(1040, 680), page, Sync,
            ("Connect to selected control", () =>
            {
                // A docked editor connects the control selected now. A modal editor's selection cannot change.
                var target = _session.SelectedIds.LastOrDefault();
                if (target == Guid.Empty || target == _session.Document.Window.Id)
                {
                    Report("Select a matching graph or timeline control on the artboard.");
                    return;
                }
                Apply(new DesignEdit.Batch("Connect plot",
                    [new DesignEdit.SetPlotResource(target, entry.Id),
                     new DesignEdit.SetProperty(target, "horizontal-unit", new DesignLiteral<string>(horizontal.Text)),
                     new DesignEdit.SetProperty(target, "vertical-unit", new DesignLiteral<string>(vertical.Text))]));
            }), ("Close", null));

        // Docked editors follow document changes made elsewhere, such as Undo, Redo, or a rename. Brush fields call this after each preview.
        void Sync()
        {
            if (_disposed || _session.IsDisposed) { return; }
            var value = _session.Document.ResourceLibrary.GetValueOrDefault(entry.Id)?.Value.LiteralValue;
            if ((value as DesignGraph)?.SharedRegions is not null || (value as DesignTimeline)?.SharedRegions is not null)
            {
                CloseResourceEditor();
                Report("Reopen the resource to edit its shared regions.");
                return;
            }
            if (value is DesignGraph g && graph is not null && !ReferenceEquals(g, graph)) { graph = g; Refresh(true); }
            else if (value is DesignTimeline t && timeline is not null && !ReferenceEquals(t, timeline)) { timeline = t; Refresh(true); }
        }

        DesignPlotView View() => graph?.View ?? timeline!.View;

        DesignPlotStroke? SelectedPaint()
        {
            int index = selector.SelectedIndex;
            if (graph is not null) { return (uint)index < (uint)graph.Series.Length ? graph.Series[index].Appearance : null; }
            return (uint)index < (uint)timeline!.Channels.Length ? timeline.Channels[index].Appearance : null;
        }

        string SelectedName() => selector.SelectedItem?.Text is { Length: > 0 } name ? name : "Selected " + noun;

        DrawingBrush? ResolveBrush(DesignValue? value)
        {
            if (value is null) { return null; }
            try { return _session.Realization.Model.Resources.Resolve<DrawingBrush>(value); }
            catch (DesignRejection) { return null; }
        }

        PlotAxisAppearance? Axes()
        {
            if (!_session.Document.ResourceLibrary.ContainsKey(entry.Id)) { return null; }
            return _session.Realization.Model.Resources.Get(entry.Id) switch
            {
                CompiledGraph compiled => compiled.Axes,
                CompiledTimeline compiled => compiled.Axes,
                _ => null
            };
        }

        DesignEdit? PlotEdit(DesignGraph? g, DesignTimeline? t)
        {
            // Start from the current entry so a rename made after the editor opened is kept.
            if (_session.Document.ResourceLibrary.GetValueOrDefault(entry.Id) is not { } current) { return null; }
            DesignValue value = g is not null ? new DesignLiteral<DesignGraph>(g) : new DesignLiteral<DesignTimeline>(t!);
            return new DesignEdit.SetResourceEntry(current with { Value = value });
        }

        DesignEdit? PaintEdit(Func<DesignPlotStroke, DesignPlotStroke> change)
        {
            int index = selector.SelectedIndex;
            if (SelectedPaint() is null) { return null; }
            if (graph is { } g)
            {
                var series = g.Series[index];
                return PlotEdit(g with { Series = g.Series.SetItem(index, series with { Appearance = change(series.Appearance) }) }, null);
            }
            var t = timeline!;
            return PlotEdit(null, t with { Channels = t.Channels.SetItem(index, t.Channels[index] with { Appearance = change(t.Channels[index].Appearance) }) });
        }

        DesignEdit? ViewEdit(Func<DesignPlotView, DesignPlotView> change) =>
            graph is { } g ? PlotEdit(g with { View = change(g.View) }, null) : PlotEdit(null, timeline! with { View = change(timeline.View) });

        bool Apply(DesignEdit? edit)
        {
            if (edit is null) { return false; }
            if (!_session.TryApply(edit, out string? error))
            {
                status.Text = error ?? "The plot edit was rejected.";
                return false;
            }
            Sync();
            status.Text = "Updated authored plot.";
            return true;
        }

        void Mirror(TextBox field, Func<string> current, Action<string> apply)
        {
            mirrored.Add((field, current));
            BindEnter(field, Run);
            field.AddHandler(InputEvents.FocusLost, (_, _) => Run(), handledEventsToo: true);

            void Run()
            {
                if (_disposed || !Designing || !_session.Document.ResourceLibrary.ContainsKey(entry.Id)) { return; }
                string text = field.Text.Trim();
                if (text == current()) { return; }
                RunAuthoring(() => apply(text), status);
            }
        }

        void ShowFields()
        {
            foreach (var (field, current) in mirrored)
            {
                bool editing = field.Tree is { } tree && InputManager.GetForTree(tree)?.FocusedVisual == field;
                if (!editing) { field.Text = current(); }
            }
        }

        void Section(string title)
        {
            var heading = Label(title);
            Styling.SetClasses(heading, ["heading"]);
            heading.Margin = new(0, fields.Children.Count == 0 ? 0 : 10, 0, 2);
            fields.AddChild(heading);
        }

        void Hint(string text)
        {
            var hint = new TextBlock { Text = text, Wrap = TextWrap.Word };
            Styling.SetClasses(hint, ["secondary"]);
            fields.AddChild(hint);
        }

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

        void ShowUnits()
        {
            if (graphEditor is not null) { graphEditor.HorizontalUnit = horizontal.Text; graphEditor.VerticalUnit = vertical.Text; }
            if (timelineEditor is not null) { timelineEditor.HorizontalUnit = horizontal.Text; timelineEditor.VerticalUnit = vertical.Text; }
        }

        void Add() => RunAuthoring(() =>
        {
            var viewport = (graph?.View ?? timeline!.View).Viewport;
            var h = viewport.Horizontal;
            var v = viewport.Vertical;
            // New series and channels use a fixed display width. Existing strokes keep their stored mode.
            var paint = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new SolidBrush(new(35, 104, 163))),
                new StrokeStyle(DefaultStrokeWidth(PlotStrokeWidthMode.Fixed))) { WidthMode = PlotStrokeWidthMode.Fixed };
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

        bool Commit(DesignGraph? g, DesignTimeline? t)
        {
            string? error = "The plot resource is no longer in this design.";
            if (PlotEdit(g, t) is not { } edit || !_session.TryApply(edit, out error))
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
            if (!_session.Document.ResourceLibrary.ContainsKey(entry.Id)) { return; }
            int index = selector.SelectedIndex;
            if (graphEditor is not null && graph is not null)
            {
                var compiled = (CompiledGraph)_session.Realization.Model.Resources.Get(entry.Id);
                if (!keepCamera) { graphEditor.Viewport = compiled.View.Viewport; }
                graphEditor.AxisAppearance = compiled.Axes;
                graphEditor.Position = compiled.View.Position;
                graphEditor.Series = compiled.Series;
                selector.Items = [.. graph.Series.Select((series, i) => new SelectionItem($"{i + 1}. {SeriesLabel(series)}"))];
            }
            if (timelineEditor is not null && timeline is not null)
            {
                var compiled = (CompiledTimeline)_session.Realization.Model.Resources.Get(entry.Id);
                if (!keepCamera) { timelineEditor.Viewport = compiled.View.Viewport; }
                timelineEditor.AxisAppearance = compiled.Axes;
                timelineEditor.Position = compiled.View.Position;
                timelineEditor.Channels = compiled.Channels;
                selector.Items = [.. timeline.Channels.Select(channel => new SelectionItem(channel.Name))];
            }
            ShowUnits();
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
            gridField?.Sync();
            labelField?.Sync();
            ShowSelected();
        }

        void AddLegend(string name, DrawingBrush brush, int index)
        {
            var row = new DockPanel();
            Dock(row, DockSide.Left, new BrushSwatch { Brush = brush, Width = 22, Height = 12, Margin = new(0, 0, 6, 0),
                VerticalAlignment = LayoutAlignment.Center });
            row.AddChild(ActionButton(name, new(() => selector.SelectedIndex = index)));
            legend.AddChild(row);
        }

        double DefaultStrokeWidth(PlotStrokeWidthMode mode)
        {
            if (mode == PlotStrokeWidthMode.Fixed) { return 2; }
            var viewport = View().Viewport;
            return Math.Max(double.Epsilon, .006 * Math.Min(viewport.Horizontal.Maximum - viewport.Horizontal.Minimum,
                viewport.Vertical.Maximum - viewport.Vertical.Minimum));
        }

        void ShowSelected()
        {
            showingMode = true;
            try
            {
                var paint = SelectedPaint();
                widthMode.IsEnabled = strokeWidth.IsEnabled = paint is not null;
                widthMode.SelectedIndex = paint is null ? -1 : Array.IndexOf(widthModes, paint.WidthMode);
                widthLabel.Text = paint?.WidthMode == PlotStrokeWidthMode.GraphCoordinates ? "Stroke width (graph units)" : "Stroke width (display units)";
            }
            finally { showingMode = false; }
            strokeField?.Sync();
            ShowFields();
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
