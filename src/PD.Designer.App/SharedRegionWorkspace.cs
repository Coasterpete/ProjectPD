using System.Collections.Immutable;
using PD.Controls;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Rendering;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private void InstallSharedRegionExample(DesignResource entry)
    {
        var (shared, view) = SharedRegionExample();
        DesignValue value = entry.Kind == DesignResourceKind.Graph
            ? new DesignLiteral<DesignGraph>(new(view, []) { SharedRegions = shared })
            : new DesignLiteral<DesignTimeline>(new(view, []) { SharedRegions = shared });
        if (Apply(new DesignEdit.SetResourceEntry(entry with { Value = value })))
        {
            Report("Installed the five-channel shared-region example. Reopen the resource to edit its partition.");
        }
    }

    internal static (DesignSharedRegions Regions, DesignPlotView View) SharedRegionExample()
    {
        var boundaries = ImmutableArray.Create(new SharedRegionBoundary("start", 0), new("a", 12), new("b", 35),
            new("c", 58), new("end", 100));
        ColorRgba32[] colors = [new(69, 150, 229), new(229, 120, 82), new(55, 180, 132), new(176, 113, 209), new(214, 165, 56)];
        string[] names = ["Reference", "Offset", "Response", "Gain", "Correction"];
        var channels = Enumerable.Range(0, 5).Select(i => new DesignSharedRegionChannel($"channel-{i + 1}", names[i],
            new(new DesignLiteral<DrawingBrush>(new SolidBrush(colors[i])), new(.13)),
            [.. Enumerable.Range(0, 4).Select<int, DesignScalarFunction>(region =>
            {
                double start = i + Math.Sin(i + region) * .4;
                double end = i + Math.Sin(i + region + 1) * .4;
                return new DesignScalarFunction.Keyframes([new(0, start), new(1, end)], TimelineInterpolation.Eased,
                    new EasingFunction((EasingKind)(region + 1), EasingDirection.InOut));
            })], [new("a", true), new("b", true), new("c", true)]));
        var shared = new DesignSharedRegions(boundaries, [.. channels]);
        var view = new DesignPlotView(new(new(0, 100), new(-1, 5)), null, null, null, 35)
            { SharedRegionDisplay = new("distance", "value", true, true) };
        return (shared, view);
    }

    private void OpenSharedRegionWorkspace(DesignResource entry)
    {
        bool graph = entry.Kind == DesignResourceKind.Graph;
        var page = new DockPanel();
        var fields = new StackPanel { Spacing = 5, Padding = new(8) };
        var status = new TextBlock { Wrap = PD.Rendering.Text.TextWrap.WordOrGrapheme };
        var readout = new TextBlock { Wrap = PD.Rendering.Text.TextWrap.WordOrGrapheme };
        var readoutFormat = new NumericPresentation();
        var channel = new ComboBox { AccessibleName = "Channel" };
        var boundary = new ComboBox { AccessibleName = "Boundary or left edge of region" };
        var coordinate = Field("Horizontal coordinate");
        var id = Field("New boundary ID");
        var channelName = Field("New channel name");
        var legendLabel = Field("Channel legend label");
        var channelWidth = Field("Channel stroke width");
        BrushField? channelStroke = null;
        PlotStrokeWidthMode[] widthModes = [PlotStrokeWidthMode.Fixed, PlotStrokeWidthMode.GraphCoordinates];
        var widthMode = new ComboBox { AccessibleName = "Channel stroke width mode", MinHeight = 26,
            Items = [new("Fixed (display units)"), new("Graph coordinates")] };
        bool showingMode = false;
        var endpoint = Field("Boundary value");
        var applyEndpoint = new Button { Content = Label("Apply endpoint value"), Height = 28 };
        var sides = EnumChoices(EvaluationSide.Left, EvaluationSide.Left, EvaluationSide.Right);
        var linked = new CheckBox { Content = Label("Link endpoint values") };
        var c0 = Field("C0 absolute tolerance");
        var c1 = Field("C1 absolute tolerance in domain units");
        var values = Field("Region values at start and end");
        var slopes = Field("Region slopes at start and end in local units");
        var easing = EnumChoices(EasingKind.Cubic, EasingKind.Linear, EasingKind.Quadratic, EasingKind.Cubic,
            EasingKind.Quartic, EasingKind.Quintic, EasingKind.Sine, EasingKind.Cosine);
        var xUnit = Field("Horizontal axis label or units");
        var yUnit = Field("Vertical axis label or units");
        var xRange = Field("Horizontal viewport minimum, maximum");
        var yRange = Field("Vertical viewport minimum, maximum");
        var marker = Field("Evaluation coordinate");
        var grid = new CheckBox { Content = Label("Show grid") };
        var labels = new CheckBox { Content = Label("Show axis labels") };
        var graphEditor = graph ? new GraphEditor { AccessibleName = "Shared-region graph" } : null;
        var timeline = graph ? null : new TimelineEditor { AccessibleName = "Shared-region timeline" };
        Control plot = (Control?)graphEditor ?? timeline!;
        var legend = new StackPanel { Spacing = 3 };
        DesignSharedRegions authored = null!;
        DesignPlotView view = null!;
        CompiledSharedRegions compiled = null!;
        bool refreshing = false;

        Dock(page, DockSide.Top, Commands(("Undo", () => Replay(true)), ("Redo", () => Replay(false)),
            ("Fit authored view", () => Refresh(false)), ("Zoom in", () => Zoom(.8)), ("Zoom out", () => Zoom(1.25))));
        Dock(page, DockSide.Right, new ScrollViewer { Width = 345, Content = fields, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Dock(page, DockSide.Bottom, status);
        Dock(page, DockSide.Bottom, readout);
        page.AddChild(plot);

        Add("Channel", channel);
        fields.AddChild(legend);
        Add("Legend label", legendLabel);
        // The stroke brush edits live as one transaction per gesture. Label and width keep their explicit Apply.
        channelStroke = new BrushField(this, new BrushBinding("Stroke brush",
            () => SelectedChannel() is { } item ? item.Name + " · stroke" : "",
            () => SelectedChannel()?.Appearance.Brush,
            () => SelectedChannel() is { } item ? ResolveStroke(item.Appearance.Brush) : null,
            value => value is null || SelectedChannel() is not { } item ? null : ChannelEdit(item with { Appearance = item.Appearance with { Brush = value } }),
            Available: () => SelectedChannel() is not null, Applied: () => Refresh(true)));
        fields.AddChild(channelStroke.Element);
        // The width mode applies immediately. Fixed keeps a constant thickness in display-independent units.
        widthMode.SelectionChanged += (_, args) =>
        {
            if (showingMode || args.NewValue < 0 || SelectedChannel() is not { } item || item.Appearance.WidthMode == widthModes[args.NewValue]) { return; }
            var mode = widthModes[args.NewValue];
            var stroke = item.Appearance.Stroke;
            double width = mode == PlotStrokeWidthMode.Fixed ? 2 : Math.Max(double.Epsilon,
                .006 * Math.Min(view.Viewport.Horizontal.Maximum - view.Viewport.Horizontal.Minimum,
                    view.Viewport.Vertical.Maximum - view.Viewport.Vertical.Minimum));
            RunAuthoring(() =>
            {
                if (ChannelEdit(item with { Appearance = item.Appearance with
                    { WidthMode = mode, Stroke = new StrokeStyle(width, stroke.Cap, stroke.Join, stroke.MiterLimit) } }) is not { } edit) { return; }
                bool accepted = _session.TryApply(edit, out string? failure);
                Refresh(true);
                status.Text = accepted ? "Updated the channel width mode." : failure ?? "The edit was rejected.";
            }, status);
        };
        Add("Width mode", widthMode);
        Add("Stroke width", channelWidth);
        fields.AddChild(ActionButton("Apply label and width", new(ApplyChannelAppearance)));
        Add("New channel name", channelName);
        fields.AddChild(Commands(("Add channel", AddChannel), ("Remove channel", RemoveChannel)));
        Add("Boundary or region start", boundary);
        Add("Coordinate", coordinate);
        Add("New boundary ID", id);
        fields.AddChild(Commands(("Move boundary", () => Update(model => model.MoveBoundary(BoundaryId(), ReadNumber(coordinate.Text)))),
            ("Split region", () => Update(model => model.Split(id.Text.Trim(), ReadNumber(coordinate.Text))))));
        fields.AddChild(ActionButton("Merge across boundary", new(() => Update(model => model.Merge(BoundaryId())))));
        fields.AddChild(linked);
        Add("C0 tolerance (blank clears)", c0);
        Add("C1 tolerance (blank clears)", c1);
        fields.AddChild(Commands(("Apply constraint", () => Update(model => model.SetJoin(ChannelId(), new(BoundaryId(),
            linked.IsChecked, Optional(c0), Optional(c1))))), ("Inspect continuity", Inspect)));
        Add("Boundary side", sides.Control);
        Add("Endpoint value", endpoint);
        applyEndpoint.Command = new DesignerCommand(() => Update(model => model.SetEndpointValue(ChannelId(),
            BoundaryId(), sides.Selected(), ReadNumber(endpoint.Text))));
        fields.AddChild(applyEndpoint);
        Add("Region start and end values", values);
        Add("Local Hermite slopes", slopes);
        Add("Easing function", easing.Control);
        fields.AddChild(Commands(("Set eased region", () => SetFunction(false)), ("Set Hermite region", () => SetFunction(true))));
        fields.AddChild(ActionButton("Insert eased region", new(InsertRegion)));
        Add("Horizontal axis", xUnit);
        Add("Vertical axis", yUnit);
        Add("Horizontal viewport", xRange);
        Add("Vertical viewport", yRange);
        Add("Evaluation coordinate", marker);
        fields.AddChild(grid); fields.AddChild(labels);
        fields.AddChild(Commands(("Apply plot display", ApplyDisplay)));

        channel.SelectionChanged += (_, _) => { ReadChannelAppearance(); ReadSelection(); };
        boundary.SelectionChanged += (_, _) => ReadSelection();
        sides.Control.SelectionChanged += (_, _) => ReadEndpoint();
        if (graphEditor is not null)
        {
            graphEditor.SharedRegionEditCommitted += (_, edit) => CommitRuntime(edit.NewValue!);
            graphEditor.SharedRegionErrorChanged += (_, edit) => status.Text = edit.NewValue ?? "";
        }
        else
        {
            timeline!.SharedRegionEditCommitted += (_, edit) => CommitRuntime(edit.NewValue!);
            timeline.SharedRegionErrorChanged += (_, edit) => status.Text = edit.NewValue ?? "";
        }
        plot.AddHandler(InputEvents.PointerMoved, (_, args) =>
        {
            if (!args.TryGetPosition(plot, out var local)) { return; }
            bool found = graphEditor is not null ? graphEditor.ReadPlotPoint(local, out var point) : timeline!.ReadPlotPoint(local, out point);
            if (!found || point.X < compiled.Model.Domain.Minimum || point.X > compiled.Model.Domain.Maximum) { return; }
            var model = graphEditor?.SharedRegions ?? timeline?.SharedRegions ?? compiled.Model;
            readout.Text = $"{xUnit.Text} {readoutFormat.Format(point.X)} · " + string.Join("   ", model.Channels.Select(item =>
                $"{item.Name} {readoutFormat.Format(model.Function(item.Id).Evaluate(point.X).Value)}"));
        });
        Refresh(false);
        ShowPanel("Shared regions — " + entry.Name, new(1140, 750), page,
            ("Close", null), ("Use on selected controls", () => ApplyResource(entry.Id)));

        void Add(string label, LayoutElement control) { fields.AddChild(Label(label)); fields.AddChild(control); }
        string ChannelId() => authored.Channels[Math.Max(0, channel.SelectedIndex)].Id;
        string BoundaryId() => authored.Boundaries[Math.Max(0, boundary.SelectedIndex)].Id;
        double? Optional(TextBox field) => string.IsNullOrWhiteSpace(field.Text) ? null : ReadNumber(field.Text);
        void Zoom(double factor) { if (graphEditor is not null) { graphEditor.ZoomPlot(factor); } else { timeline!.ZoomPlot(factor); } }

        void ReadSelection()
        {
            if (refreshing || boundary.SelectedIndex < 0 || channel.SelectedIndex < 0) { return; }
            int index = boundary.SelectedIndex;
            var item = authored.Boundaries[index];
            coordinate.Text = Number(item.Coordinate);
            var definition = authored.Channels[channel.SelectedIndex];
            if (graphEditor is not null)
            {
                graphEditor.SelectedSharedChannelId = definition.Id;
                graphEditor.SelectedSharedBoundaryId = item.Id;
            }
            else
            {
                timeline!.SelectedSharedChannelId = definition.Id;
                timeline.SelectedSharedBoundaryId = item.Id;
            }
            var join = definition.Joins.FirstOrDefault(value => value.BoundaryId == item.Id);
            linked.IsChecked = join?.LinkValue ?? false;
            c0.Text = join?.ValueTolerance is double value ? Number(value) : "";
            c1.Text = join?.SlopeTolerance is double slope ? Number(slope) : "";
            ReadEndpoint();
            if (index < definition.Functions.Length)
            {
                var local = compiled.Model.Channels[channel.SelectedIndex].Functions[index];
                var a = local.Evaluate(local.Domain.Minimum, EvaluationSide.Right);
                var b = local.Evaluate(local.Domain.Maximum, EvaluationSide.Left);
                values.Text = Csv(a.Value, b.Value);
                slopes.Text = a.DerivativeOrder > 0 && b.DerivativeOrder > 0 ? Csv(a.Derivative(1), b.Derivative(1)) : "";
            }
        }

        void ReadEndpoint()
        {
            int index = boundary.SelectedIndex;
            if (refreshing || index < 0 || channel.SelectedIndex < 0) { return; }
            bool interior = index > 0 && index < authored.Boundaries.Length - 1;
            EvaluationSide side = interior ? sides.Selected() : index == 0 ? EvaluationSide.Right : EvaluationSide.Left;
            double value = compiled.Model.Function(ChannelId()).Evaluate(authored.Boundaries[index].Coordinate, side).Value;
            endpoint.Text = Number(value);
            endpoint.IsReadOnly = !interior;
            sides.Control.IsEnabled = interior;
            applyEndpoint.IsEnabled = interior;
        }

        void ReadChannelAppearance()
        {
            if (refreshing || channel.SelectedIndex < 0) { return; }
            var definition = authored.Channels[channel.SelectedIndex];
            legendLabel.Text = definition.Name;
            channelWidth.Text = Number(definition.Appearance.Stroke.Width);
            showingMode = true;
            try { widthMode.SelectedIndex = Array.IndexOf(widthModes, definition.Appearance.WidthMode); }
            finally { showingMode = false; }
            channelStroke?.Sync();
        }

        void Refresh(bool keepCamera)
        {
            var resource = _session.Document.ResourceLibrary[entry.Id];
            authored = resource.Value.LiteralValue is DesignGraph g ? g.SharedRegions! : ((DesignTimeline)resource.Value.LiteralValue!).SharedRegions!;
            var realized = _session.Realization.Model.Resources.Get(entry.Id);
            PlotAxisAppearance axes;
            if (realized is CompiledGraph actualGraph) { (view, axes, compiled) = (actualGraph.View, actualGraph.Axes, actualGraph.Shared!); }
            else { var actual = (CompiledTimeline)realized; (view, axes, compiled) = (actual.View, actual.Axes, actual.Shared!); }
            var options = view.SharedRegionDisplay ?? new("", "", true, true);
            xUnit.Text = options.HorizontalUnit; yUnit.Text = options.VerticalUnit;
            xRange.Text = Csv(view.Viewport.Horizontal.Minimum, view.Viewport.Horizontal.Maximum);
            yRange.Text = Csv(view.Viewport.Vertical.Minimum, view.Viewport.Vertical.Maximum);
            marker.Text = view.Position is double at ? Number(at) : "";
            grid.IsChecked = options.ShowGrid; labels.IsChecked = options.ShowLabels;
            if (graphEditor is not null)
            {
                graphEditor.SharedRegions = compiled.Model; graphEditor.SharedRegionStyles = compiled.Appearances;
                graphEditor.AxisAppearance = axes; graphEditor.Position = view.Position;
                graphEditor.HorizontalUnit = options.HorizontalUnit; graphEditor.VerticalUnit = options.VerticalUnit;
                graphEditor.ShowGrid = options.ShowGrid; graphEditor.ShowAxisLabels = options.ShowLabels;
                if (!keepCamera) { graphEditor.Viewport = view.Viewport; }
            }
            else
            {
                timeline!.SharedRegions = compiled.Model; timeline.SharedRegionStyles = compiled.Appearances;
                timeline.AxisAppearance = axes; timeline.Position = view.Position;
                timeline.HorizontalUnit = options.HorizontalUnit; timeline.VerticalUnit = options.VerticalUnit;
                timeline.ShowGrid = options.ShowGrid; timeline.ShowAxisLabels = options.ShowLabels;
                if (!keepCamera) { timeline.Viewport = view.Viewport; }
            }
            refreshing = true;
            int ci = channel.SelectedIndex, bi = boundary.SelectedIndex;
            channel.Items = [.. authored.Channels.Select(value => new SelectionItem(value.Name))];
            boundary.Items = [.. authored.Boundaries.Select(value => new SelectionItem($"{value.Id} · {Number(value.Coordinate)}"))];
            channel.SelectedIndex = Math.Clamp(ci, 0, channel.Items.Length - 1);
            boundary.SelectedIndex = Math.Clamp(bi, 0, boundary.Items.Length - 1);
            refreshing = false;
            foreach (var child in legend.Children.ToArray()) { legend.RemoveChild(child); }
            for (int i = 0; i < authored.Channels.Length; i++)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                row.AddChild(new Border { Width = 12, Height = 3, Background = compiled.Appearances[i].Brush });
                row.AddChild(Label(authored.Channels[i].Name));
                legend.AddChild(row);
            }
            ReadChannelAppearance();
            ReadSelection();
        }

        void Replay(bool undo)
        {
            if (!(undo ? _session.TryUndo(out string? error) : _session.TryRedo(out error)))
            {
                status.Text = error ?? "No history action.";
                return;
            }
            if (_session.Document.ResourceLibrary.GetValueOrDefault(entry.Id)?.Value.LiteralValue is
                DesignGraph { SharedRegions: not null } or DesignTimeline { SharedRegions: not null }) { Refresh(true); }
            else { status.Text = "Redo the shared-region creation or reopen the resource."; }
        }

        void Update(Func<SharedRegionModel, SharedRegionModel> edit) => RunAuthoring(() => CommitRuntime(edit(compiled.Model)), status);

        void CommitRuntime(SharedRegionModel next)
        {
            if (ReferenceEquals(next, compiled.Model)) { return; }
            var originals = new Dictionary<IScalarFunction, DesignScalarFunction>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < authored.Channels.Length; i++)
            for (int j = 0; j < authored.Channels[i].Functions.Length; j++)
            {
                originals.TryAdd(compiled.Model.Channels[i].Functions[j], authored.Channels[i].Functions[j]);
            }
            var channels = next.Channels.Select((value, index) => authored.Channels[index] with
                { Functions = [.. value.Functions.Select(Author)], Joins = value.Joins });
            Commit(new(next.Boundaries, [.. channels]), view, true);

            DesignScalarFunction Author(IScalarFunction function)
            {
                if (originals.TryGetValue(function, out var original)) { return original; }
                return function switch
                {
                    ScalarRegion slice => new DesignScalarFunction.Restriction(Author(slice.Function), slice.Domain),
                    ScalarDomainMap map => new DesignScalarFunction.Remap(Author(map.Function), map.SourceDomain, map.Domain),
                    PiecewiseScalarFunction { Keyframes.Count: > 0 } keyed => new DesignScalarFunction.Keyframes([.. keyed.Keyframes],
                        keyed.Segments[0] is FunctionSegment ? TimelineInterpolation.Eased : TimelineInterpolation.CubicHermite,
                        (keyed.Segments[0] as FunctionSegment)?.Function as EasingFunction, keyed.Boundary),
                    PiecewiseScalarFunction pieces => new DesignScalarFunction.Piecewise([.. pieces.Segments.Select(Author)], pieces.Boundary, pieces.AllowsDiscontinuities),
                    _ => throw new DesignRejection("Choose an editable built-in region function.")
                };
            }
        }

        DesignSharedRegionChannel? SelectedChannel() =>
            authored is not null && (uint)channel.SelectedIndex < (uint)authored.Channels.Length ? authored.Channels[channel.SelectedIndex] : null;

        DrawingBrush? ResolveStroke(DesignValue value)
        {
            try { return _session.Realization.Model.Resources.Resolve<DrawingBrush>(value); }
            catch (DesignRejection) { return null; }
        }

        // Replaces only the selected channel, keeping the stored view and the current resource name.
        DesignEdit? ChannelEdit(DesignSharedRegionChannel updated)
        {
            int index = channel.SelectedIndex;
            if (_session.Document.ResourceLibrary.GetValueOrDefault(entry.Id) is not { } current ||
                (uint)index >= (uint)authored.Channels.Length) { return null; }
            var next = authored with { Channels = authored.Channels.SetItem(index, updated) };
            DesignValue? value = current.Value.LiteralValue switch
            {
                DesignGraph g => new DesignLiteral<DesignGraph>(g with { SharedRegions = next }),
                DesignTimeline t => new DesignLiteral<DesignTimeline>(t with { SharedRegions = next }),
                _ => null
            };
            return value is null ? null : new DesignEdit.SetResourceEntry(current with { Value = value });
        }

        void Commit(DesignSharedRegions next, DesignPlotView display, bool keepCamera)
        {
            DesignValue value = graph ? new DesignLiteral<DesignGraph>(new(display, []) { SharedRegions = next }) :
                new DesignLiteral<DesignTimeline>(new(display, []) { SharedRegions = next });
            bool accepted = _session.TryApply(new DesignEdit.SetResourceEntry(entry with { Value = value }), out string? failure);
            Refresh(keepCamera);
            status.Text = accepted ? "Updated shared regions." : failure ?? "The edit was rejected.";
        }

        void SetFunction(bool hermite) => RunAuthoring(() =>
        {
            int index = boundary.SelectedIndex;
            if (index < 0 || index >= authored.Boundaries.Length - 1) { throw new DesignRejection("Select the left edge of a region."); }
            int which = channel.SelectedIndex;
            var item = authored.Channels[which];
            var next = item with { Functions = item.Functions.SetItem(index, Definition(hermite)) };
            Commit(authored with { Channels = authored.Channels.SetItem(which, next) }, view, true);
        }, status);

        void AddChannel() => RunAuthoring(() =>
        {
            string name = channelName.Text.Trim();
            if (string.IsNullOrWhiteSpace(name)) { throw new DesignRejection("Enter a name for the new channel."); }
            var template = authored.Channels[Math.Max(0, channel.SelectedIndex)].Appearance;
            DesignScalarFunction function = new DesignScalarFunction.Keyframes([new(0, 0), new(1, 0)], TimelineInterpolation.Eased);
            var next = new DesignSharedRegionChannel(Guid.NewGuid().ToString("N"), name, template,
                [.. Enumerable.Repeat(function, authored.Boundaries.Length - 1)], []);
            Commit(authored with { Channels = authored.Channels.Add(next) }, view, true);
            if (authored.Channels[^1].Id == next.Id) { channel.SelectedIndex = authored.Channels.Length - 1; }
        }, status);

        void ApplyChannelAppearance() => RunAuthoring(() =>
        {
            int index = channel.SelectedIndex;
            if (index < 0) { return; }
            string label = legendLabel.Text.Trim();
            if (label.Length == 0) { throw new DesignRejection("Enter a legend label for this channel."); }
            var current = authored.Channels[index];
            var paint = current.Appearance;
            double width = ReadNumber(channelWidth.Text);
            var stroke = paint.Stroke;
            var brush = paint.Brush;
            if (label == current.Name && width == stroke.Width) { return; }
            var updated = current with
            {
                Name = label,
                Appearance = paint with { Brush = brush, Stroke = width == stroke.Width ? stroke : new StrokeStyle(width, stroke.Cap, stroke.Join, stroke.MiterLimit) }
            };
            Commit(authored with { Channels = authored.Channels.SetItem(index, updated) }, view, true);
        }, status);

        void RemoveChannel() => RunAuthoring(() =>
        {
            if (authored.Channels.Length == 1) { throw new DesignRejection("Keep at least one channel in the partition."); }
            Commit(authored with { Channels = authored.Channels.RemoveAt(Math.Max(0, channel.SelectedIndex)) }, view, true);
        }, status);

        void InsertRegion() => RunAuthoring(() =>
        {
            var changed = compiled.Model.Split(id.Text.Trim(), ReadNumber(coordinate.Text));
            var g = Definition(false);
            var actual = _session.Realization.Model.Resources.Scalar(g, 1);
            var inserted = changed.SetFunction(ChannelId(), id.Text.Trim(), actual);
            // Reuse the selected authored easing when converting the edited runtime definition.
            CommitRuntime(inserted);
        }, status);

        DesignScalarFunction Definition(bool hermite)
        {
            double[] y = Numbers(values.Text, 2), s = hermite ? Numbers(slopes.Text, 2) : [0, 0];
            return new DesignScalarFunction.Keyframes([new(0, y[0], hermite ? s[0] : null), new(1, y[1], hermite ? s[1] : null)],
                hermite ? TimelineInterpolation.CubicHermite : TimelineInterpolation.Eased,
                hermite ? null : new EasingFunction(easing.Selected(), EasingDirection.InOut));
        }

        void Inspect() => RunAuthoring(() =>
        {
            var result = compiled.Model.InspectJoin(ChannelId(), BoundaryId(), [Optional(c0) ?? 0, Optional(c1) ?? 0, 0, 0]);
            status.Text = $"Left {Jet(result.Left)} · Right {Jet(result.Right)} · matching order {result.MatchingOrder}";
        }, status);

        string Jet(ScalarJet jet) => string.Join(", ", Enumerable.Range(0, jet.DerivativeOrder + 1)
            .Select(order => Number(order == 0 ? jet.Value : jet.Derivative(order))));

        void ApplyDisplay() => RunAuthoring(() =>
        {
            double[] x = Numbers(xRange.Text, 2), y = Numbers(yRange.Text, 2);
            Commit(authored, view with { Viewport = new(new(x[0], x[1]), new(y[0], y[1])), Position = Optional(marker),
                SharedRegionDisplay = new(xUnit.Text.Trim(), yUnit.Text.Trim(), grid.IsChecked, labels.IsChecked) }, false);
        }, status);
    }
}
