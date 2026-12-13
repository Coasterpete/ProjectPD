using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PD.Controls;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using DrawingBrush = PD.Rendering.DrawingBrush;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private readonly StackPanel _resourceRows = new() { Spacing = 6 };
    private readonly TextBox _resourceSearch = new() { PlaceholderText = "Search resources" };
    private readonly ComboBox _resourceFilter = new() { ItemsSource = ResourceCatalog.Filters, SelectedIndex = 0 };

    private void RefreshResources()
    {
        if (_resources.Children.Count == 0)
        {
            _resources.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 5, Children =
            {
                _resourceKind, CommandButton("resource.new", "New"), CommandButton("resource.import", "Import…")
            } });
            _resources.Children.Add(_resourceSearch);
            _resources.Children.Add(_resourceFilter);
            _resources.Children.Add(_resourceRows);
            _resourceSearch.TextChanged += (_, _) => RefreshResources();
            _resourceFilter.SelectionChanged += (_, _) => RefreshResources();
        }
        _resourceRows.Children.Clear();

        string filter = _resourceFilter.SelectedItem as string ?? ResourceCatalog.AllFilter;
        foreach (var row in ResourceCatalog.Query(_session.Document, _session.GetResourceUses, _resourceSearch.Text,
            filter, _session.SelectedIds))
        {
            if (row.Resource is { } resource)
            {
                var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                var commands = new Dictionary<string, Action>
                {
                    ["resource.edit"] = () => Run(() => EditResource(resource.Id)),
                    ["resource.rename"] = () => Run(() => RenameResource(resource)),
                    ["resource.license"] = () => Run(() => EditAssetLicense(resource)),
                    ["resource.duplicate"] = () => Apply(new DesignEdit.DuplicateResourceEntry(resource.Id, Guid.NewGuid(), UniqueResourceName(resource.Name))),
                    ["resource.delete"] = () => Run(async () =>
                    {
                        if (await Confirm("Remove resource", $"Remove {resource.Name} from this form?", "Remove"))
                        {
                            Apply(new DesignEdit.RemoveResourceEntry(resource.Id));
                        }
                    })
                };
                foreach (var (id, action) in commands) { BindLocal(layout, id, action); }
                var edit = CommandButton("resource.edit", row.Text, commands["resource.edit"], ResourceCatalog.Describe(resource.Kind));
                edit.HorizontalAlignment = HorizontalAlignment.Stretch;
                Add(layout, edit, 0, 0);
                var options = new Button { Content = "⋯", ContextMenu = new ContextMenu
                {
                    ItemsSource = commands.Select(pair => Command(pair.Key, pair.Value, ShortcutScope.Resources)).ToArray()
                } };
                options.Click += (_, _) => options.ContextMenu.Open(options);
                Add(layout, options, 1, 0);
                _resourceRows.Children.Add(layout);
            }
            else if (row.LegacyKey is { } key)
            {
                Action edit = () => Run(() =>
                    EditJson(key, typeof(DesignValue), _session.Document.Resources[key], value =>
                        Apply(new DesignEdit.SetResource(key, (DesignValue)value!))));
                var button = CommandButton("resource.edit", row.Text, edit);
                BindLocal(button, "resource.edit", edit);
                _resourceRows.Children.Add(button);
            }
        }
        if (_project?.Library is { } library)
        {
            var rows = ResourceCatalog.Query(library, _session.GetResourceUses, _resourceSearch.Text, filter, _session.SelectedIds);
            if (!rows.IsEmpty) { _resourceRows.Children.Add(Heading("Shared project resources")); }
            foreach (var row in rows)
            {
                _resourceRows.Children.Add(new TextBlock { Text = row.Text });
            }
        }
    }

    private Control PlotResourcePicker(DesignElement element)
    {
        bool graph = element.TypeId == "pd.graph-editor";
        var entries = _session.Realization.Model.Resources.Entries.Values
            .Where(item => item.Kind == (graph ? DesignResourceKind.Graph : DesignResourceKind.Timeline)).OrderBy(item => item.Name).ToList();
        var options = new ComboBox { ItemsSource = new[] { "(No resource)" }.Concat(entries.Select(item => item.Name)).ToArray(),
            SelectedIndex = entries.FindIndex(item => item.Id == element.PlotResourceId) + 1 };
        options.SelectionChanged += (_, _) =>
        {
            int index = options.SelectedIndex;
            if (index >= 0) { Apply(new DesignEdit.SetPlotResource(element.Id, index == 0 ? null : entries[index - 1].Id)); }
        };
        var panel = new StackPanel { Spacing = 5 };
        panel.Children.Add(Heading(graph ? "Graph resource" : "Timeline resource"));
        panel.Children.Add(options);
        Action addResource = () => Run(async () =>
        {
            var kind = graph ? DesignResourceKind.Graph : DesignResourceKind.Timeline;
            var entry = new DesignResource(Guid.NewGuid(), UniqueResourceName(ResourceCatalog.DisplayName(kind)), kind, DefaultResource(kind));
            if (Apply(new DesignEdit.Batch("Create and assign plot", [new DesignEdit.SetResourceEntry(entry),
                new DesignEdit.SetPlotResource(element.Id, entry.Id)]))) { await EditResource(entry.Id); }
        });
        var create = CommandButton("resource.newPlot", "Create and assign…", addResource);
        BindLocal(create, "resource.newPlot", addResource);
        panel.Children.Add(create);
        if (element.PlotResourceId is Guid id && _session.Document.ResourceLibrary.ContainsKey(id))
        {
            panel.Children.Add(CommandButton("resource.editAssigned", "Open editor…"));
        }
        return panel;
    }

    private async Task RenameResource(DesignResource resource)
    {
        string? name = await Prompt("Rename resource", "Name", resource.Name);
        if (!string.IsNullOrWhiteSpace(name) && name.Trim() != resource.Name)
        {
            Apply(new DesignEdit.SetResourceEntry(resource with { Name = name.Trim() }));
        }
    }

    private string UniqueResourceName(string stem)
    {
        var names = _session.Realization.Model.Resources.Entries.Values.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(stem)) { return stem; }
        int index = 2;
        while (names.Contains($"{stem} {index}")) { index++; }
        return $"{stem} {index}";
    }

    private async Task ImportResource()
    {
        if (!Designing) { return; }
        string? path = await PickFile("Import resource", [new FilePickerFileType("Artwork and fonts") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.svg", "*.ttf", "*.otf", "*.ttc"] }]);
        if (path is null) { return; }
        using var stream = File.OpenRead(path);
        string name = UniqueResourceName(Path.GetFileNameWithoutExtension(path));
        var id = Guid.NewGuid();
        DesignResource resource = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".ttf" or ".otf" or ".ttc" => new(id, name, DesignResourceKind.Font, new DesignLiteral<FontFace>(_assets.Fonts.Load(stream))),
            ".svg" => ReadSvg(),
            _ => new(id, name, DesignResourceKind.RasterImage, new DesignLiteral<RasterImage>(_assets.Images.DecodeForAuthoring(ReadBytes())))
        };
        Apply(new DesignEdit.SetResourceEntry(resource));

        DesignResource ReadSvg()
        {
            var art = VectorAuthoring.FromAsset(SvgAssetCodec.Import(stream));
            stream.Position = 0;
            byte[] originals = ReadBytes();
            return new(id, name, DesignResourceKind.VectorArtwork, new DesignLiteral<DesignVectorArtwork>(art), [.. originals]);
        }

        byte[] ReadBytes()
        {
            if (stream.Length > 16 * 1024 * 1024) { throw new IOException("The encoded asset exceeds 16 MiB."); }
            byte[] bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            return bytes;
        }
    }

    private async Task EditAssetLicense(DesignResource resource)
    {
        string? hash = resource.Value.LiteralValue switch
        {
            RasterImage image when !image.EncodedSource.IsEmpty => Hash(image.EncodedSource),
            FontFace font => Hash(font.SourceData),
            _ when !resource.OriginalSvg.IsDefaultOrEmpty => Hash(resource.OriginalSvg.AsSpan()),
            _ => null
        };
        if (hash is null)
        {
            Report("This resource does not contain an imported image, font, or SVG.");
            return;
        }
        string initial = _session.Document.AssetLicenses.GetValueOrDefault(hash)?.Notice ?? "";
        string? notice = await Prompt("Asset redistribution notice", "Enter the notice that accompanies this asset.", initial);
        if (string.IsNullOrWhiteSpace(notice)) { return; }
        bool allow = await Confirm("Asset redistribution", "Does this asset's license permit redistribution with the generated application?", "Allow redistribution");
        if (allow) { Apply(new DesignEdit.SetAssetLicense(hash, new(notice, true))); }

        static string Hash(ReadOnlySpan<byte> bytes) =>
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    private DesignValue DefaultResource(DesignResourceKind kind)
    {
        var color = new DesignLiteral<ColorRgba32>(new(38, 103, 163));
        var view = new DesignPlotView(new(new(0, 10), new(-1, 5)), null, null, null, null);
        var stroke = new DesignPlotStroke(new DesignLiteral<DrawingBrush>(new PD.Rendering.SolidBrush(color.Value)), new StrokeStyle(2))
        {
            WidthMode = PlotStrokeWidthMode.Fixed
        };
        return kind switch
        {
            DesignResourceKind.Color => color,
            DesignResourceKind.Brush => new DesignLiteral<DesignSolidBrush>(new(color)),
            DesignResourceKind.Typography => new DesignLiteral<TextFormat>(ControlTextServices.Default.DefaultFormat),
            DesignResourceKind.VectorArtwork or DesignResourceKind.Icon => new DesignLiteral<DesignVectorArtwork>(
                new(new(0, 0, 480, 340), new(Guid.NewGuid(), Affine2D.Identity, 1, null, []))),
            DesignResourceKind.Appearance => new DesignLiteral<DesignAppearance>(new(new PD.Designer.Thickness(3), [], true, false)),
            DesignResourceKind.Style => new DesignLiteral<DesignStyle>(new("pd.button", null, StyleStates.None, StyleStates.None, [])),
            DesignResourceKind.Theme => new DesignLiteral<DesignTheme>(new([], [])),
            DesignResourceKind.Graph => new DesignLiteral<DesignGraph>(new(view,
                [new DesignGraphSeries.Parametric("curve", stroke, new SegmentCurve2D(new(1, 0), new CubicBezierSegment2D(new(3, 4), new(7, 1), new(9, 3))))])),
            DesignResourceKind.Timeline => new DesignLiteral<DesignTimeline>(new(view,
                [new DesignTimelineChannel("channel", "Channel", [new("start", new(0, 0)), new("mid", new(5, 3)), new("end", new(10, 1))], [], stroke)])),
            DesignResourceKind.GridAppearance => new DesignLiteral<GridAppearance>(new()),
            DesignResourceKind.Function => new DesignLiteral<FunctionDefinition>(FunctionDefinition.Default(FunctionKind.Linear)),
            _ => throw new InvalidOperationException("Import this resource from a file.")
        };
    }

    internal async Task EditResource(Guid id, Window? owner = null)
    {
        if (!Designing || !_session.Document.ResourceLibrary.TryGetValue(id, out var resource)) { return; }
        switch (resource.Value.LiteralValue)
        {
            case FunctionDefinition definition:
                if (await ChooseFunction(owner ?? this, definition, allowLinks: false) is { } selected && selected.Definition != definition)
                {
                    SetResource(resource, selected.Definition);
                }
                break;
            case DesignGraph graph:
                await EditGraph(resource, graph);
                break;
            case DesignTimeline timeline:
                await EditTimeline(resource, timeline);
                break;
            case DesignVectorArtwork art:
                await EditVector(resource, art);
                break;
            case DesignSolidBrush brush:
                await EditBrush(resource, brush);
                break;
            case DesignLinearBrush or DesignRadialBrush or DrawingBrush:
                await EditBrush(resource, resource.Value.LiteralValue);
                break;
            case ColorRgba32 color:
                string? draft = await Prompt(resource.Name, "RGB or RGBA hex", $"#{color.Red:X2}{color.Green:X2}{color.Blue:X2}{color.Alpha:X2}");
                if (draft is not null)
                {
                    if (TryColor(draft, out var next)) { SetResource(resource, next); }
                    else { Report("Enter a valid RGB or RGBA hex color."); }
                }
                break;
            default:
                await EditResourceDefinition(resource);
                break;
        }
    }

    private Task EditResourceDefinition(DesignResource resource) => EditJson(resource.Name, typeof(DesignValue), resource.Value, value =>
        Apply(new DesignEdit.SetResourceEntry(resource with { Value = (DesignValue)value! })));

    private bool SetResource<T>(DesignResource resource, T value) =>
        Apply(new DesignEdit.SetResourceEntry(resource with { Value = new DesignLiteral<T>(value) }));

    private sealed class ResourceDraftHistory<T>(T initial) where T : class
    {
        private readonly List<T> _undo = [];
        private readonly List<T> _redo = [];
        internal T Initial { get; } = initial;
        internal T Current { get; private set; } = initial;

        internal void Record(T value)
        {
            if (EqualityComparer<T>.Default.Equals(Current, value)) { return; }
            if (_undo.Count == 100) { _undo.RemoveAt(0); }
            _undo.Add(Current);
            _redo.Clear();
            Current = value;
        }

        internal void Bind(Dictionary<string, Action> commands, Action<T> show, Func<bool> cancelGesture)
        {
            commands.Add("resource.undoDraft", () => Restore(_undo, _redo));
            commands.Add("resource.redoDraft", () => Restore(_redo, _undo));
            void Restore(List<T> source, List<T> destination)
            {
                if (cancelGesture() || source.Count == 0) { return; }
                var next = source[^1];
                show(next);
                source.RemoveAt(source.Count - 1);
                destination.Add(Current);
                Current = next;
            }
        }
    }

    private async Task EditGraph(DesignResource resource, DesignGraph graph)
    {
        var editor = new GraphEditor { UseDesignerKeymap = true, SelectionRadius = _interaction.PlotRadius };
        editor.SharedPlot.SelectionRadius = _interaction.PlotRadius;
        ConfigurePlot(editor);
        _session.Realization.Model.Resources.ApplyPlot(editor, resource.Id);
        var model = graph;
        var history = new ResourceDraftHistory<DesignGraph>(graph);
        editor.EditCommitted += (_, e) =>
        {
            var series = model.Series.Select<DesignGraphSeries, DesignGraphSeries>(authored =>
                (authored, e.NewValue.FirstOrDefault(current => current.Id == authored.Id)) switch
                {
                    (DesignGraphSeries.Parametric original, ParametricGraphSeries plotted) => original with { Curve = plotted.Curve },
                    (DesignGraphSeries.Scalar { Function: DesignScalarFunction.Spline spline } original, ScalarGraphSeries { Function: ScalarSpline plotted })
                        => original with { Function = spline with { Coefficients = [.. plotted.Coefficients] } },
                    _ => authored
                });
            model = model with { Series = [.. series] };
            history.Record(model);
        };
        editor.SharedRegionEditCommitted += (_, e) =>
        {
            if (model.SharedRegions is { } shared && e.NewValue is { } updated)
            {
                model = model with { SharedRegions = shared with { Boundaries = updated.Boundaries } };
                history.Record(model);
            }
        };
        var choices = new ComboBox { MinWidth = 190 };
        var targets = PlotFunctionTargets(graph.SharedRegions, graph.Series);
        choices.ItemsSource = targets.Select(target => target.Label).ToArray();
        choices.SelectedIndex = targets.Length > 0 ? 0 : -1;
        var tools = new WrapPanel { ItemSpacing = 8, Children = { choices } };
        Action function = () => RunResourceEditor(async () =>
        {
            if (TopLevel.GetTopLevel(editor) is not Window owner || choices.SelectedIndex < 0) { return; }
            var (_, channel, index) = targets[choices.SelectedIndex];
            var current = model.SharedRegions is { } shared ? shared.Channels[channel].Functions[index] :
                index >= 0 ? ((DesignGraphSeries.Scalar)model.Series[index]).Function : null;
            if (await ChooseFunction(owner, FunctionPreset(current), true) is not { } result) { return; }
            if (current == result.Scalar) { return; }
            DesignGraph next;
            if (model.SharedRegions is { } regions)
            {
                next = model with { SharedRegions = ReplaceRegionFunction(regions, channel, index, result.Scalar) };
            }
            else if (index >= 0)
            {
                var series = (DesignGraphSeries.Scalar)model.Series[index];
                next = model with { Series = model.Series.SetItem(index, series with { Function = result.Scalar }) };
            }
            else
            {
                var appearance = model.Series.FirstOrDefault()?.Appearance ??
                    ((DesignGraph)DefaultResource(DesignResourceKind.Graph).LiteralValue!).Series[0].Appearance;
                next = model with { Series = model.Series.Add(new DesignGraphSeries.Scalar(Guid.NewGuid().ToString("N"), appearance, result.Scalar)) };
            }
            Show(next);
            history.Record(next);
            choices.SelectedIndex = index < 0 ? 1 : Array.FindIndex(targets, target => target.Channel == channel && target.Index == index);
        });
        BindLocal(editor, "resource.functionEdit", function);
        tools.Children.Add(CommandButton("resource.functionEdit", "Function Library…", function));
        var commands = PlotCommands("graph", editor.Frame, editor.ZoomPlot, editor.NudgePoint, editor.DeleteInterpolationPoint, editor.CancelGesture, editor.SharedPlot);
        history.Bind(commands, Show, editor.CancelGesture);
        await ShowResourceEditor(resource, editor, editor, commands,
            () => model == graph || SetResource(resource, model), () => model != history.Initial, tools);

        void Show(DesignGraph next)
        {
            PreviewPlot(editor, resource, next);
            model = next;
            targets = PlotFunctionTargets(model.SharedRegions, model.Series);
            choices.ItemsSource = targets.Select(target => target.Label).ToArray();
            choices.SelectedIndex = targets.Length == 0 ? -1 : 0;
        }
    }

    private async Task EditTimeline(DesignResource resource, DesignTimeline timeline)
    {
        var editor = new TimelineEditor { UseDesignerKeymap = true, SelectionRadius = _interaction.PlotRadius };
        editor.SharedPlot.SelectionRadius = _interaction.PlotRadius;
        ConfigurePlot(editor);
        _session.Realization.Model.Resources.ApplyPlot(editor, resource.Id);
        var model = timeline;
        var history = new ResourceDraftHistory<DesignTimeline>(timeline);
        editor.EditCommitted += (_, e) =>
        {
            model = model with { Channels = [.. model.Channels.Select(channel =>
                e.NewValue.FirstOrDefault(updated => updated.Id == channel.Id) is { } updated
                    ? channel with
                    {
                        Keys = [.. updated.Keys.Select(key => key with { TransitionFunction = null })],
                        Regions = [.. updated.Regions.Select(region => region with { Function = null })],
                        Functions = channel.Functions is { } functions ? [.. functions.Where(function => function.IsRegion
                            ? updated.Regions.Any(region => region.Id == function.ItemId)
                            : updated.Keys.Take(updated.Keys.Length - 1).Any(key => key.Id == function.ItemId))] : null
                    } : channel)] };
            history.Record(model);
        };
        editor.SharedRegionEditCommitted += (_, e) =>
        {
            if (model.SharedRegions is { } shared && e.NewValue is { } updated)
            {
                model = model with { SharedRegions = shared with { Boundaries = updated.Boundaries } };
                history.Record(model);
            }
        };
        var choices = new ComboBox { MinWidth = 190 };
        (string Label, int Channel, int Region, string? Key)[] targets = [];
        RefreshTargets();
        var tools = new WrapPanel { ItemSpacing = 8, Children = { choices } };
        Action function = () => RunResourceEditor(async () =>
        {
            if (TopLevel.GetTopLevel(editor) is not Window owner || choices.SelectedIndex < 0) { return; }
            var (_, channel, region, key) = targets[choices.SelectedIndex];
            DesignScalarFunction? current;
            bool isShared = model.SharedRegions is not null;
            bool isRegion = !isShared && key is null;
            var track = isShared ? null : model.Channels[channel];
            string? itemId = isRegion ? track!.Regions[region].Id : key;
            if (model.SharedRegions is { } shared) { current = shared.Channels[channel].Functions[region]; }
            else
            {
                current = (track!.Functions ?? []).FirstOrDefault(item => item.ItemId == itemId && item.IsRegion == isRegion)?.Function;
                if (current is null && key is not null && track.Keys.First(item => item.Id == key).Easing is { } easing)
                {
                    current = new DesignScalarFunction.Easing(easing);
                }
            }
            if (await ChooseFunction(owner, FunctionPreset(current), true, normalized: key is not null) is not { } result) { return; }
            if (current == result.Scalar) { return; }
            DesignTimeline next = model.SharedRegions is { } regions
                ? model with { SharedRegions = ReplaceRegionFunction(regions, channel, region, result.Scalar) }
                : model with { Channels = model.Channels.SetItem(channel, track! with
                {
                    Functions = [.. (track.Functions ?? []).Where(item => item.ItemId != itemId || item.IsRegion != isRegion),
                        new DesignTimelineFunction(itemId!, isRegion, result.Scalar)]
                }) };
            Show(next);
            history.Record(next);
        });
        BindLocal(editor, "resource.functionEdit", function);
        tools.Children.Add(CommandButton("resource.functionEdit", "Function Library…", function));
        editor.EditCommitted += (_, _) => RefreshTargets();
        var commands = PlotCommands("timeline", editor.Frame, editor.ZoomPlot, editor.NudgeSelection, editor.DeleteKeyframe, editor.CancelGesture, editor.SharedPlot);
        history.Bind(commands, Show, editor.CancelGesture);
        await ShowResourceEditor(resource, editor, editor, commands,
            () => model == timeline || SetResource(resource, model), () => model != history.Initial, tools);

        void Show(DesignTimeline next)
        {
            PreviewPlot(editor, resource, next);
            model = next;
            RefreshTargets();
        }

        void RefreshTargets()
        {
            int selected = choices.SelectedIndex;
            targets = model.SharedRegions is { } shared
                ? [.. PlotFunctionTargets(shared, []).Select(item => (item.Label, item.Channel, item.Index, (string?)null))]
                : [.. model.Channels.SelectMany((channel, index) => channel.Keys.Take(channel.Keys.Length - 1)
                    .Select(key => ($"{channel.Name} · after {key.Id}", index, -1, (string?)key.Id))
                    .Concat(channel.Regions.Select((region, r) => ($"{channel.Name} · {region.Name}", index, r, (string?)null))))];
            choices.ItemsSource = targets.Select(target => target.Label).ToArray();
            choices.SelectedIndex = targets.Length == 0 ? -1 : Math.Clamp(selected, 0, targets.Length - 1);
        }
    }

    private static void ConfigurePlot(PdControl editor)
    {
        editor.Background = Brushes.White;
        editor.Foreground = Brushes.Black;
        editor.IndicatorBrush = Brushes.RoyalBlue;
        editor.Height = 420;
    }

    private Action? _cancelResourceDraft;
    private Func<bool>? _draftModified;

    private async Task ShowResourceEditor(DesignResource resource, Control content, Control editor,
        Dictionary<string, Action> commands, Func<bool> commit, Func<bool> modified, Control? tools = null)
    {
        var panel = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(12) };
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        panel.Children.Add(Heading(resource.Name));
        if (tools is not null) { panel.Children.Add(tools); }
        ShortcutScope scope = editor is GraphEditor ? ShortcutScope.Graph : editor is TimelineEditor ? ShortcutScope.Timeline : ShortcutScope.Vector;
        foreach (var (id, action) in commands) { BindLocal(editor, id, action); }
        editor.ContextMenu = new ContextMenu { ItemsSource = commands.Select(pair => Command(pair.Key, pair.Value, scope)).ToArray() };
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        foreach (string id in new[] { "resource.undoDraft", "resource.redoDraft" })
        {
            if (commands.TryGetValue(id, out var action)) { buttons.Children.Add(CommandButton(id, target: action)); }
        }
        Action palette = () => OpenCommandPalette(this, editor);
        BindLocal(panel, "editor.palette", palette);
        buttons.Children.Add(CommandButton("editor.palette", "Command palette…", palette));
        async void EditDefinition()
        {
            if (modified() && !await Confirm("Resource draft", "Discard changes before editing the definition?", "Discard")) { return; }
            CloseEditor();
            try { await EditResourceDefinition(resource); }
            catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
        }
        BindLocal(panel, "resource.definition", EditDefinition);
        buttons.Children.Add(CommandButton("resource.definition", "Edit definition…", EditDefinition));
        Action accept = () => { if (commit()) { CloseEditor(); } };
        buttons.Children.Add(CommandButton("resource.applyDraft", "Apply", accept));
        buttons.Children.Add(CommandButton("resource.cancelDraft", "Cancel", CloseEditor));
        BindLocal(panel, "resource.applyDraft", accept);
        BindLocal(panel, "resource.cancelDraft", CloseEditor);
        panel.Children.Add(buttons);
        panel.Children.Add(content);
        _artboardScale.IsVisible = false;
        _dockedResourceEditor.Content = Scroll(panel);
        _dockedResourceEditor.IsVisible = true;
        _cancelResourceDraft = CloseEditor;
        _draftModified = modified;
        Closed += FinishOnClose;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => editor.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
        await completed.Task;

        void FinishOnClose(object? sender, EventArgs e) => CloseEditor();
        void CloseEditor()
        {
            Closed -= FinishOnClose;
            _dockedResourceEditor.IsVisible = false;
            _cancelResourceDraft = null;
            _draftModified = null;
            _dockedResourceEditor.Content = null;
            _artboardScale.IsVisible = true;
            _surface.Focus();
            completed.TrySetResult();
        }
    }

    private async Task EditVector(DesignResource resource, DesignVectorArtwork artwork)
    {
        var editor = new VectorView
        {
            Height = 420, Source = _session.Realization.Model.Resources.Get(resource.Id) as VectorAsset, Background = Brushes.White,
            Focusable = true
        };
        var drawing = artwork;
        var history = new ResourceDraftHistory<DesignVectorArtwork>(artwork);
        var options = new ComboBox { ItemsSource = Enum.GetValues<VectorTool>(), SelectedItem = VectorTool.Select };
        var markers = new VectorMarkers { Height = editor.Height, IsHitTestVisible = false };
        var view = new Grid { ClipToBounds = true, Children = { editor, markers } };
        Point2D? start = null;
        VectorGrab? grab = null;
        Guid? selectedShape = null;
        IPointer? pointer = null;
        options.SelectionChanged += (_, _) => Highlight();
        Highlight();
        editor.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(editor).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed || PointAt(e) is not { } point) { return; }
            editor.Focus();
            if (options.SelectedItem is VectorTool.Select)
            {
                var candidate = Markers(drawing.Root, Affine2D.Identity).Take(4096)
                    .Select(handle => (Handle: handle, Distance: Distance(handle.World.Transform(handle.Point.Position), point)))
                    .Where(entry => entry.Distance <= _interaction.PlotRadius / Scale()).OrderBy(entry => entry.Distance).FirstOrDefault();
                if (candidate.Handle is not { } hit || !hit.World.TryInvert(out var inverse))
                {
                    selectedShape = null;
                    Highlight();
                    return;
                }
                selectedShape = hit.Shape.Id;
                Highlight();
                grab = new(hit, inverse, hit.Point.Position - inverse.Transform(point));
            }
            start = point;
            pointer = e.Pointer;
            pointer.Capture(editor);
            e.Handled = true;
        };
        editor.PointerCaptureLost += (_, _) => Clear();
        editor.PointerReleased += (_, e) =>
        {
            if (!ReferenceEquals(pointer, e.Pointer) ||
                e.GetCurrentPoint(editor).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased) { return; }
            e.Handled = true;
            var first = start;
            var held = grab;
            Clear();
            e.Pointer.Capture(null);
            if (first is not { } begin || PointAt(e) is not { } end || begin == end || options.SelectedItem is not VectorTool tool) { return; }
            try
            {
                var root = drawing.Root;
                if (held is { } point)
                {
                    var local = point.Inverse.Transform(end) + point.GrabOffset;
                    var moved = VectorAuthoring.MovePoint(point.Handle.Shape, point.Handle.Point, local, VectorTangentLink.Independent);
                    root = Replace(root, moved);
                }
                else if (tool != VectorTool.Select)
                {
                    var shape = VectorAuthoring.Create(Guid.NewGuid(), tool, begin, end);
                    root = root with { Children = root.Children.Add(shape) };
                }
                else { return; }

                UpdateDrawing(root);
            }
            catch (Exception error) when (Recoverable(error) || error is DesignRejection or ArithmeticException)
            {
                Report(error.Message);
            }
        };
        var commands = Enum.GetValues<VectorTool>().ToDictionary(tool => "vector.tool." + tool,
            tool => (Action)(() => options.SelectedItem = tool));
        commands.Add("vector.delete", () =>
        {
            if (selectedShape is not { } id || pointer is not null) { return; }
            selectedShape = null;
            UpdateDrawing(Remove(drawing.Root, id));
        });
        commands.Add("vector.clear", () =>
        {
            var captured = pointer;
            Clear();
            captured?.Capture(null);
            selectedShape = null;
            Highlight();
        });
        history.Bind(commands, Show, () =>
        {
            if (pointer is not { } captured) { return false; }
            Clear();
            captured.Capture(null);
            return true;
        });
        await ShowResourceEditor(resource, view, editor, commands, () => drawing == artwork || SetResource(resource, drawing), () => drawing != artwork, options);

        void UpdateDrawing(DesignVectorGroup root)
        {
            var next = drawing with { Root = root };
            Show(next);
            history.Record(next);
        }

        void Show(DesignVectorArtwork next)
        {
            var entry = resource with { Value = new DesignLiteral<DesignVectorArtwork>(next) };
            var document = _session.Document with { ResourceLibrary = _session.Document.ResourceLibrary.SetItem(resource.Id, entry) };
            editor.Source = (VectorAsset)DesignModel.Read(document, _registry, sharedLibrary: _project?.Library).Resources.Get(resource.Id);
            drawing = next;
            Highlight();
        }

        void Clear()
        {
            start = null;
            grab = null;
            pointer = null;
        }

        void Highlight() => markers.Update(drawing.Viewport, options.SelectedItem is VectorTool.Select
            ? Markers(drawing.Root, Affine2D.Identity).Take(4096)
                .Select(handle => (handle.World.Transform(handle.Point.Position), handle.Shape.Id == selectedShape)).ToArray()
            : []);

        double Scale() => Math.Min(editor.Bounds.Width / drawing.Viewport.Width, editor.Bounds.Height / drawing.Viewport.Height);

        Point2D? PointAt(PointerEventArgs e)
        {
            Point point = e.GetPosition(editor);
            var viewport = drawing.Viewport;
            double scale = Scale();
            if (!(scale > 0)) { return null; }
            double x = (point.X - (editor.Bounds.Width - viewport.Width * scale) / 2) / scale + viewport.X;
            double y = (point.Y - (editor.Bounds.Height - viewport.Height * scale) / 2) / scale + viewport.Y;
            return x >= viewport.X && x <= viewport.Right && y >= viewport.Y && y <= viewport.Bottom ? new Point2D(x, y) : null;
        }
    }

    private sealed record VectorHandle(DesignVectorShape Shape, VectorPoint Point, Affine2D World);
    private sealed record VectorGrab(VectorHandle Handle, Affine2D Inverse, Vector2D GrabOffset);

    private static IEnumerable<VectorHandle> Markers(DesignVectorNode node, Affine2D parent)
    {
        if (!node.IsVisible || node.IsLocked || node.Opacity == 0) { yield break; }
        var world = node.Transform.Then(parent);
        if (node is DesignVectorGroup group)
        {
            foreach (var child in group.Children.Reverse())
            {
                foreach (var handle in Markers(child, world)) { yield return handle; }
            }
        }
        else if (node is DesignVectorShape shape)
        {
            foreach (var point in VectorAuthoring.Points(shape))
            {
                if (point.Kind != VectorPointKind.Evaluated) { yield return new(shape, point, world); }
            }
        }
    }

    private static DesignVectorGroup Replace(DesignVectorGroup group, DesignVectorShape replacement) => group with
    {
        Children = [.. group.Children.Select(child => child.Id == replacement.Id ? replacement :
            child is DesignVectorGroup nested ? Replace(nested, replacement) : child)]
    };

    private static DesignVectorGroup Remove(DesignVectorGroup group, Guid shape) => group with
    {
        Children = [.. group.Children.Where(child => child.Id != shape)
            .Select(child => child is DesignVectorGroup nested ? Remove(nested, shape) : child)]
    };

    private static double Distance(Point2D a, Point2D b) => double.Hypot(a.X - b.X, a.Y - b.Y);

    private sealed class VectorMarkers : Control
    {
        private Rect2D _viewport;
        private (Point2D Position, bool Selected)[] _points = [];
        private static readonly Pen Outline = new(Brushes.RoyalBlue, 1);

        internal void Update(Rect2D viewport, (Point2D Position, bool Selected)[] points)
        {
            _viewport = viewport;
            _points = points;
            InvalidateVisual();
        }

        public override void Render(Avalonia.Media.DrawingContext context)
        {
            if (_points.Length == 0) { return; }
            double scale = Math.Min(Bounds.Width / _viewport.Width, Bounds.Height / _viewport.Height);
            double left = (Bounds.Width - _viewport.Width * scale) / 2;
            double top = (Bounds.Height - _viewport.Height * scale) / 2;
            foreach (var (point, selected) in _points)
            {
                var center = new Point(left + (point.X - _viewport.X) * scale, top + (point.Y - _viewport.Y) * scale);
                context.DrawEllipse(selected ? Brushes.RoyalBlue : Brushes.White, Outline, center, 3.5, 3.5);
            }
        }
    }
}
