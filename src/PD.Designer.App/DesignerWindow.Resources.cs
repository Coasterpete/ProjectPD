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
    private void RefreshResources()
    {
        _resources.Children.Clear();
        var menu = new ComboBox { ItemsSource = ResourceCatalog.Creatable, SelectedIndex = 0 };
        var actions = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(menu);
        actions.Children.Add(ActionButton("New", () => Run(async () =>
        {
            if (!Designing || menu.SelectedItem is not DesignResourceKind kind) { return; }
            var entry = new DesignResource(Guid.NewGuid(), UniqueResourceName(ResourceCatalog.DisplayName(kind)), kind, DefaultResource(kind));
            Apply(new DesignEdit.SetResourceEntry(entry));
            if (_session.Document.ResourceLibrary.ContainsKey(entry.Id)) { await EditResource(entry.Id); }
        })));
        actions.Children.Add(ActionButton("Import…", () => Run(ImportResource)));
        _resources.Children.Add(actions);

        foreach (var row in ResourceCatalog.Query(_session.Document, _session.GetResourceUses, null,
            ResourceCatalog.AllFilter, _session.SelectedIds))
        {
            if (row.Resource is { } resource)
            {
                var layout = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                var edit = ActionButton(row.Text, () => Run(() => EditResource(resource.Id)));
                ToolTip.SetTip(edit, ResourceCatalog.Describe(resource.Kind));
                Add(layout, edit, 0, 0);
                var options = new Button { Content = "⋯" };
                options.ContextMenu = new ContextMenu
                {
                    ItemsSource = new[]
                    {
                        Command("Rename…", () => Run(() => RenameResource(resource))),
                        Command("Asset license…", () => Run(() => EditAssetLicense(resource))),
                        Command("Duplicate", () => Apply(new DesignEdit.DuplicateResourceEntry(resource.Id, Guid.NewGuid(), UniqueResourceName(resource.Name)))),
                        Command("Delete", () => Run(async () =>
                        {
                            if (await Confirm("Remove resource", $"Remove {resource.Name} from this form?", "Remove"))
                            {
                                Apply(new DesignEdit.RemoveResourceEntry(resource.Id));
                            }
                        })),
                    }
                };
                options.Click += (_, _) => options.ContextMenu.Open(options);
                Add(layout, options, 1, 0);
                _resources.Children.Add(layout);
            }
            else if (row.LegacyKey is { } key)
            {
                _resources.Children.Add(ActionButton(row.Text, () => Run(() =>
                    EditJson(key, typeof(DesignValue), _session.Document.Resources[key], value =>
                        Apply(new DesignEdit.SetResource(key, (DesignValue)value!))))));
            }
        }
        if (_project?.Library is { } library)
        {
            _resources.Children.Add(Heading("Shared project resources"));
            foreach (var item in library.ResourceLibrary.Values.OrderBy(resource => resource.Name, StringComparer.OrdinalIgnoreCase))
            {
                _resources.Children.Add(new TextBlock { Text = $"{item.Name} ({item.Kind})" });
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
        if (element.PlotResourceId is Guid id && _session.Document.ResourceLibrary.ContainsKey(id))
        {
            panel.Children.Add(ActionButton("Open editor…", () => Run(() => EditResource(id))));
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
            _ => throw new InvalidOperationException("Import this resource from a file.")
        };
    }

    private async Task EditResource(Guid id)
    {
        if (!Designing || !_session.Document.ResourceLibrary.TryGetValue(id, out var resource)) { return; }
        switch (resource.Value.LiteralValue)
        {
            case DesignGraph graph:
                await EditGraph(resource, graph);
                break;
            case DesignTimeline timeline:
                await EditTimeline(resource, timeline);
                break;
            case DesignVectorArtwork art:
                await EditVector(resource, art);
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

    private void SetResource<T>(DesignResource resource, T value) =>
        Apply(new DesignEdit.SetResourceEntry(resource with { Value = new DesignLiteral<T>(value) }));

    private async Task EditGraph(DesignResource resource, DesignGraph graph)
    {
        var editor = new GraphEditor();
        ConfigurePlot(editor);
        _session.Realization.Model.Resources.ApplyPlot(editor, resource.Id);
        var model = graph;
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
        };
        editor.SharedRegionEditCommitted += (_, e) =>
        {
            if (model.SharedRegions is { } shared && e.NewValue is { } updated)
            {
                model = model with { SharedRegions = shared with { Boundaries = updated.Boundaries } };
            }
        };
        await ShowResourceEditor(resource, editor, () =>
        {
            if (model != graph) { SetResource(resource, model); }
        });
    }

    private async Task EditTimeline(DesignResource resource, DesignTimeline timeline)
    {
        var editor = new TimelineEditor();
        ConfigurePlot(editor);
        _session.Realization.Model.Resources.ApplyPlot(editor, resource.Id);
        var model = timeline;
        editor.EditCommitted += (_, e) =>
        {
            model = model with { Channels = [.. model.Channels.Select(channel =>
                e.NewValue.FirstOrDefault(updated => updated.Id == channel.Id) is { } updated
                    ? channel with { Keys = updated.Keys, Regions = updated.Regions } : channel)] };
        };
        editor.SharedRegionEditCommitted += (_, e) =>
        {
            if (model.SharedRegions is { } shared && e.NewValue is { } updated)
            {
                model = model with { SharedRegions = shared with { Boundaries = updated.Boundaries } };
            }
        };
        await ShowResourceEditor(resource, editor, () =>
        {
            if (model != timeline) { SetResource(resource, model); }
        });
    }

    private static void ConfigurePlot(PdControl editor)
    {
        editor.Background = Brushes.White;
        editor.Foreground = Brushes.Black;
        editor.IndicatorBrush = Brushes.RoyalBlue;
        editor.Height = 420;
    }

    private async Task ShowResourceEditor(DesignResource resource, Control editor, Action commit, Control? tools = null)
    {
        var dialog = Dialog(resource.Name, out var panel);
        dialog.Width = 780;
        if (tools is not null) { panel.Children.Add(tools); }
        panel.Children.Add(editor);
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(ActionButton("Edit definition…", async () =>
        {
            dialog.Close();
            try { await EditResourceDefinition(resource); }
            catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
        }));
        buttons.Children.Add(DialogButtons(dialog, "Apply", () => { commit(); dialog.Close(); }));
        panel.Children.Add(buttons);
        await dialog.ShowDialog(this);
    }

    private async Task EditVector(DesignResource resource, DesignVectorArtwork artwork)
    {
        var editor = new VectorView
        {
            Height = 420, Source = _session.Realization.Model.Resources.Get(resource.Id) as VectorAsset, Background = Brushes.White
        };
        var drawing = artwork;
        var options = new ComboBox { ItemsSource = Enum.GetValues<VectorTool>(), SelectedItem = VectorTool.Rectangle };
        Point2D? start = null;
        editor.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(editor).Properties.IsLeftButtonPressed && PointAt(e) is { } point)
            {
                start = point;
                e.Pointer.Capture(editor);
            }
        };
        editor.PointerCaptureLost += (_, _) => start = null;
        editor.PointerReleased += (_, e) =>
        {
            Point2D? first = start;
            start = null;
            e.Pointer.Capture(null);
            if (first is not { } begin || PointAt(e) is not { } end || begin == end ||
                options.SelectedItem is not VectorTool tool || tool == VectorTool.Select) { return; }
            var shape = VectorAuthoring.Create(Guid.NewGuid(), tool, begin, end);
            drawing = drawing with { Root = drawing.Root with { Children = drawing.Root.Children.Add(shape) } };
            var entry = resource with { Value = new DesignLiteral<DesignVectorArtwork>(drawing) };
            var document = _session.Document with { ResourceLibrary = _session.Document.ResourceLibrary.SetItem(resource.Id, entry) };
            editor.Source = DesignModel.Read(document, _registry, sharedLibrary: _project?.Library).Resources.Get(resource.Id) as VectorAsset;
        };
        await ShowResourceEditor(resource, editor, () =>
        {
            if (drawing != artwork) { SetResource(resource, drawing); }
        }, options);

        Point2D? PointAt(PointerEventArgs e)
        {
            Point point = e.GetPosition(editor);
            var viewport = drawing.Viewport;
            double scale = Math.Min(editor.Bounds.Width / viewport.Width, editor.Bounds.Height / viewport.Height);
            if (!(scale > 0)) { return null; }
            double x = (point.X - (editor.Bounds.Width - viewport.Width * scale) / 2) / scale + viewport.X;
            double y = (point.Y - (editor.Bounds.Height - viewport.Height * scale) / 2) / scale + viewport.Y;
            return x >= viewport.X && x <= viewport.Right && y >= viewport.Y && y <= viewport.Bottom ? new Point2D(x, y) : null;
        }
    }
}
