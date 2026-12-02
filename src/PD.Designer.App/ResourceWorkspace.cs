using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using PD.Serialization;
using PD.Themes;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private void ShowResourceLibrary()
    {
        if (!Designing) { Report("Open a design in Design mode."); return; }
        var page = new DockPanel();
        var choices = new ComboBox { AccessibleName = "New resource category" };
        DesignResourceKind[] kinds =
        [
            DesignResourceKind.Color, DesignResourceKind.Brush, DesignResourceKind.Typography,
            DesignResourceKind.VectorArtwork, DesignResourceKind.Icon, DesignResourceKind.Appearance,
            DesignResourceKind.Style, DesignResourceKind.Theme, DesignResourceKind.Graph, DesignResourceKind.Timeline
        ];
        choices.Items = [.. kinds.Select(kind => new SelectionItem(kind.ToString()))];
        choices.SelectedIndex = 0;
        var resources = new ListBox { MinWidth = 300, AccessibleName = "Authored resources" };
        var details = new DockPanel { Padding = new(8) };
        var description = new TextBlock { Wrap = TextWrap.Word, AccessibleName = "Resource information" };
        var preview = new Border { Padding = new(12), ClipToBounds = true, Height = 200 };
        var notice = new TextBlock { Wrap = TextWrap.Word };
        var list = new StackPanel { Spacing = 4 };
        list.AddChild(choices);
        list.AddChild(resources);
        Dock(page, DockSide.Left, list);
        Dock(details, DockSide.Top, description);
        Dock(details, DockSide.Bottom, notice);
        details.AddChild(preview);
        page.AddChild(details);
        DesignResource[] rows = [];
        string[] legacy = [];
        Guid? picked = null;
        string? pickedLegacy = null;
        bool refreshing = false;

        resources.SelectionChanged += (_, _) => { if (!refreshing) { Select(); } };
        Refresh();
        ShowPanel("ProjectPD resources", new(820, 540), page,
            ("New", () => CreateResource(kinds[Math.Max(0, choices.SelectedIndex)])),
            ("Edit", () =>
            {
                if (picked is Guid id) { EditResource(id); }
                else if (pickedLegacy is { } key) { PromoteResource(key); }
            }),
            ("Apply", () => { if (picked is Guid id) { ApplyResource(id); } }),
            ("Manage", () => { if (picked is Guid id) { ManageResource(id); } }),
            ("Close", null));

        void Refresh()
        {
            refreshing = true;
            try
            {
                rows = [.. _session.Document.ResourceLibrary.Values.OrderBy(entry => entry.Kind).ThenBy(entry => entry.Name, StringComparer.Ordinal)];
                legacy = [.. _session.Document.Resources.Keys.Order(StringComparer.Ordinal)];
                resources.Items = [.. rows.Select(entry => new SelectionItem($"{entry.Kind} · {entry.Name}")),
                    .. legacy.Select(key => new SelectionItem($"Legacy · {key}"))];
                resources.SelectedIndex = resources.Items.IsEmpty ? -1 : 0;
            }
            finally { refreshing = false; }
            Select();
        }

        void Select()
        {
            int index = resources.SelectedIndex;
            picked = index >= 0 && index < rows.Length ? rows[index].Id : null;
            pickedLegacy = index >= rows.Length && index < rows.Length + legacy.Length ? legacy[index - rows.Length] : null;
            preview.Child = null;
            if (picked is not Guid resourceId)
            {
                description.Text = pickedLegacy is null ? "No resources in this design." : "Edit promotes this legacy resource to a stable identity.";
                notice.Text = "";
                return;
            }
            var entry = _session.Document.ResourceLibrary[resourceId];
            var uses = _session.GetResourceUses(resourceId);
            description.Text = $"{entry.Name} · {uses.Length} references";
            notice.Text = string.Join(Environment.NewLine, uses.Take(8).Select(use => $"{use.OwnerKind} {use.OwnerId:D} {use.Path}"));
            preview.Child = ResourcePreview(entry);
        }
    }

    private LayoutElement? ResourcePreview(DesignResource entry)
    {
        object value = _session.Realization.Model.Resources.Get(entry.Id);
        switch (value)
        {
            case ColorRgba32 color: return new Border { Background = new SolidBrush(color) };
            case DrawingBrush brush: return new Border { Background = brush };
            case VectorAsset vector: return new VectorView { Source = vector };
            case RasterImage image: return new ImageView { Source = image };
            case TextFormat format: return new TextBlock { Text = "Typography preview", TextFormat = format };
            case FontDescription font: return new TextBlock { Text = font.Family, TextFormat = new TextFormat(font) };
            case FontFace face: return new TextBlock { Text = face.Family, TextFormat = new TextFormat(new FontDescription(face, 18)) };
            case ControlTemplate appearance: return new Button { Template = appearance, Content = Label("Preview button"), Height = 45 };
            case ControlTheme theme:
                var sample = new StackPanel { Spacing = 6 };
                sample.AddChild(new Button { Content = Label("Preview button"), Height = 38 });
                sample.AddChild(new ToggleButton { Content = Label("Toggle"), Height = 38 });
                sample.AddChild(new TextBox { Text = "Text box", Height = 34 });
                Styling.SetTheme(sample, theme);
                return sample;
            case CompiledGraph:
                var graph = new GraphEditor();
                _session.Realization.Model.Resources.ApplyPlot(graph, entry.Id);
                return graph;
            case CompiledTimeline:
                var timeline = new TimelineEditor();
                _session.Realization.Model.Resources.ApplyPlot(timeline, entry.Id);
                return timeline;
            default: return Label(entry.Kind.ToString());
        }
    }

    private void CreateResource(DesignResourceKind kind)
    {
        var id = Guid.NewGuid();
        string name = UniqueResourceName(kind.ToString());
        DesignValue value = kind switch
        {
            DesignResourceKind.Color => new DesignLiteral<ColorRgba32>(new(38, 103, 163)),
            DesignResourceKind.Brush => new DesignLiteral<DesignSolidBrush>(new(new DesignLiteral<ColorRgba32>(new(38, 103, 163)))),
            DesignResourceKind.Typography => new DesignLiteral<TextFormat>(_appearance.Text.DefaultFormat),
            DesignResourceKind.VectorArtwork or DesignResourceKind.Icon => new DesignLiteral<DesignVectorArtwork>(
                new(new(0, 0, 480, 340), new(Guid.NewGuid(), Affine2D.Identity, 1, null, []))),
            DesignResourceKind.Appearance => new DesignLiteral<DesignAppearance>(new(new Thickness(3), [], true, false)),
            DesignResourceKind.Style => new DesignLiteral<DesignStyle>(new("pd.button", null, StyleStates.None, StyleStates.None, [])),
            DesignResourceKind.Theme => new DesignLiteral<DesignTheme>(new([], [])),
            DesignResourceKind.Graph => new DesignLiteral<DesignGraph>(new(DefaultPlot(), [])),
            DesignResourceKind.Timeline => new DesignLiteral<DesignTimeline>(new(DefaultPlot(), [])),
            _ => throw new InvalidOperationException("Use a local file to import this resource.")
        };
        if (Apply(new DesignEdit.SetResourceEntry(new(id, name, kind, value)))) { EditResource(id); }
    }

    private static DesignPlotView DefaultPlot() => new(new(new(0, 10), new(-2, 10)), null, null, null, null);

    private string UniqueResourceName(string prefix)
    {
        var names = _session.Document.Resources.Keys.Concat(_session.Document.ResourceLibrary.Values.Select(resource => resource.Name))
            .ToHashSet(StringComparer.Ordinal);
        string name = prefix;
        for (int suffix = 2; names.Contains(name); suffix++) { name = $"{prefix} {suffix}"; }
        return name;
    }

    private void PromoteResource(string key)
    {
        Guid id = Guid.NewGuid();
        if (Apply(new DesignEdit.PromoteResource(key, id, key))) { EditResource(id); }
    }

    private void EditResource(Guid id)
    {
        var entry = _session.Document.ResourceLibrary[id];
        switch (entry.Kind)
        {
            case DesignResourceKind.VectorArtwork:
            case DesignResourceKind.Icon:
                OpenVectorWorkspace(entry);
                break;
            case DesignResourceKind.Color:
            case DesignResourceKind.Brush:
            case DesignResourceKind.Typography:
                EditPaintOrType(entry);
                break;
            case DesignResourceKind.Appearance:
                OpenAppearanceWorkspace(entry);
                break;
            case DesignResourceKind.Style:
            case DesignResourceKind.Theme:
                OpenThemeWorkspace(entry);
                break;
            case DesignResourceKind.Graph:
            case DesignResourceKind.Timeline:
                OpenPlotWorkspace(entry);
                break;
            default:
                ShowPanel(entry.Name, new(510, 370), ResourcePreview(entry) ?? Label(entry.Name), ("Close", null));
                break;
        }
    }

    private void EditPaintOrType(DesignResource entry)
    {
        var panel = new StackPanel { Spacing = 5 };
        DesignValue? pending = null;
        switch (_session.Realization.Model.Resources.Get(entry.Id))
        {
            case ColorRgba32 color:
                var picker = new ColorEditor { Color = color, ShowPicker = true };
                picker.EditCommitted += (_, e) =>
                {
                    pending = new DesignLiteral<ColorRgba32>(e.NewValue);
                    RememberColor(e.NewValue);
                };
                panel.AddChild(ColorChoices(picker.ChooseColor));
                panel.AddChild(picker);
                break;
            case DrawingBrush brush:
                var editor = new BrushEditor { Brush = brush, ShowPickers = true };
                editor.EditCommitted += (_, e) => pending = e.NewValue is { } next
                    ? WithEditedBrush(pending ?? entry.Value, e.OldValue, next) : null;
                panel.AddChild(ColorChoices(editor.ChooseColor));
                panel.AddChild(editor);
                var colors = ResourceChoices(resource => resource.Kind == DesignResourceKind.Color);
                panel.AddChild(Label("Link the solid brush or selected gradient stop to a palette color"));
                panel.AddChild(colors.Control);
                colors.Control.SelectionChanged += (_, _) =>
                {
                    if (colors.Selected() is not Guid palette) { return; }
                    var chosen = (ColorRgba32)_session.Realization.Model.Resources.Get(palette);
                    editor.ChooseColor(chosen);
                    var reference = new DesignResourceIdReference(palette);
                    var value = (pending ?? entry.Value).LiteralValue;
                    int index = editor.SelectedStop;
                    if (editor.Brush is LinearGradientBrush linear && index >= 0)
                    {
                        var stops = value is DesignLinearBrush authored ? authored.Stops : LiteralStops(linear.Stops);
                        pending = new DesignLiteral<DesignLinearBrush>(new(linear.Start, linear.End,
                            stops.SetItem(index, stops[index] with { Color = reference })));
                    }
                    else if (editor.Brush is RadialGradientBrush radial && index >= 0)
                    {
                        var stops = value is DesignRadialBrush authored ? authored.Stops : LiteralStops(radial.Stops);
                        pending = new DesignLiteral<DesignRadialBrush>(new(radial.Center, radial.Radius,
                            stops.SetItem(index, stops[index] with { Color = reference })));
                    }
                    else { pending = new DesignLiteral<DesignSolidBrush>(new(reference)); }

                    static ImmutableArray<DesignGradientStop> LiteralStops(IReadOnlyList<GradientStop> stops) =>
                        [.. stops.Select(stop => new DesignGradientStop(stop.Offset, new DesignLiteral<ColorRgba32>(stop.Color)))];
                };
                break;
            case TextFormat format:
                var family = Field("Font family", format.Font.Family);
                var size = Field("Font size", Number(format.Font.Size));
                var fonts = ResourceChoices(resource => resource.Kind == DesignResourceKind.Font &&
                    _session.Realization.Model.Resources.Get(resource.Id) is FontDescription);
                panel.AddChild(Label("Font family")); panel.AddChild(family);
                panel.AddChild(Label("Font size")); panel.AddChild(size);
                panel.AddChild(Label("Or choose a named font")); panel.AddChild(fonts.Control);
                var sample = new TextBlock { Text = "The quick brown fox", TextFormat = format };
                panel.AddChild(sample);
                void Read()
                {
                    var font = new FontDescription(family.Text, ReadNumber(size.Text), format.Font.Style);
                    pending = new DesignLiteral<DesignTypography>(new(
                        fonts.Selected() is Guid id ? new DesignResourceIdReference(id) : new DesignLiteral<FontDescription>(font),
                        [.. format.FallbackFamilies], format.Direction, format.Alignment, format.Language, format.LineSpacingMultiplier,
                        format.Kerning, format.StandardLigatures));
                    sample.TextFormat = new TextFormat(font);
                }
                BindEnter(family, () => RunAuthoring(Read));
                BindEnter(size, () => RunAuthoring(Read));
                fonts.Control.SelectionChanged += (_, _) => RunAuthoring(Read);
                break;
        }
        ShowPanel(entry.Name, new(570, 620), new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            ("Apply", () => { if (pending is not null) { Apply(new DesignEdit.SetResourceEntry(entry with { Value = pending })); } }),
            ("Cancel", null));
    }

    private static DesignValue WithEditedBrush(DesignValue previous, DrawingBrush? oldBrush, DrawingBrush newBrush)
    {
        ImmutableArray<DesignGradientStop> authored = previous.LiteralValue switch
        {
            DesignLinearBrush linear => linear.Stops,
            DesignRadialBrush radial => radial.Stops,
            _ => []
        };
        IReadOnlyList<GradientStop> oldStops = Stops(oldBrush);
        IReadOnlyList<GradientStop> newStops = Stops(newBrush);
        if (authored.Length == 0 || authored.Length != oldStops.Count || newStops.Count == 0)
        {
            return new DesignLiteral<DrawingBrush>(newBrush);
        }

        var updated = ImmutableArray.CreateBuilder<DesignGradientStop>(newStops.Count);
        // A stop cannot cross its neighbors. Insertion and removal preserve the other offsets.
        var byStop = oldStops.Select((stop, index) => (stop, index)).ToDictionary(pair => pair.stop, pair => pair.index);
        for (int i = 0; i < newStops.Count; i++)
        {
            var stop = newStops[i];
            int index = oldStops.Count == newStops.Count ? i : byStop.GetValueOrDefault(stop, -1);
            DesignValue color = index >= 0 && oldStops[index].Color == stop.Color
                ? authored[index].Color : new DesignLiteral<ColorRgba32>(stop.Color);
            updated.Add(new(stop.Offset, color));
        }
        var stops = updated.MoveToImmutable();
        return newBrush is LinearGradientBrush linearBrush
            ? new DesignLiteral<DesignLinearBrush>(new(linearBrush.Start, linearBrush.End, stops))
            : new DesignLiteral<DesignRadialBrush>(new(((RadialGradientBrush)newBrush).Center, ((RadialGradientBrush)newBrush).Radius, stops));

        static IReadOnlyList<GradientStop> Stops(DrawingBrush? brush) => brush switch
        {
            LinearGradientBrush line => line.Stops,
            RadialGradientBrush radial => radial.Stops,
            _ => []
        };
    }

    private void ManageResource(Guid id)
    {
        var entry = _session.Document.ResourceLibrary[id];
        var panel = new StackPanel { Spacing = 6 };
        var name = Field("Resource name", entry.Name);
        var use = _session.GetResourceUses(id);
        var replacements = ResourceChoices(resource => resource.Id != id && resource.Kind == entry.Kind);
        panel.AddChild(Label("Resource name")); panel.AddChild(name);
        panel.AddChild(Label($"{use.Length} references"));
        panel.AddChild(Label("Replacement for deletion")); panel.AddChild(replacements.Control);
        if (entry.Kind is DesignResourceKind.Icon or DesignResourceKind.VectorArtwork)
        {
            panel.AddChild(ActionButton("Export edited SVG", new(() => RunAuthoring(() => ExportSvg(entry, _owner)))));
        }
        ShowPanel("Manage resource", new(620, 235), panel,
            ("Rename", () => Apply(new DesignEdit.SetResourceEntry(entry with { Name = name.Text.Trim() }))),
            ("Duplicate", () => Apply(new DesignEdit.DuplicateResourceEntry(id, Guid.NewGuid(), UniqueResourceName(name.Text.Trim() + " copy")))),
            ("Delete", () => Apply(new DesignEdit.RemoveResourceEntry(id, replacements.Selected()))),
            ("Export library", () => RunAuthoring(() => ExportResourceLibrary(id))),
            ("Cancel", null));
    }

    private void ApplyResource(Guid id)
    {
        var entry = _session.Document.ResourceLibrary[id];
        var edits = ResourceAssignmentEdits(entry);
        if (edits.IsEmpty) { Report("Select a compatible control on the artboard first."); return; }
        Apply(new DesignEdit.Batch("Apply library resource", edits));
    }

    private ImmutableArray<DesignEdit> ResourceAssignmentEdits(DesignResource entry)
    {
        Guid id = entry.Id;
        if (entry.Kind == DesignResourceKind.Theme) { return [new DesignEdit.SetTheme(id)]; }
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        foreach (Guid element in _session.SelectedIds)
        {
            if (!_session.Realization.Model.Nodes.TryGetValue(element, out var node)) { continue; }
            var reference = new DesignResourceIdReference(id);
            switch (entry.Kind)
            {
                case DesignResourceKind.Graph when node.Element.TypeId == "pd.graph-editor":
                case DesignResourceKind.Timeline when node.Element.TypeId == "pd.timeline-editor":
                    edits.Add(new DesignEdit.SetPlotResource(element, id));
                    break;
                case DesignResourceKind.Appearance when node.Edge?.SlotId == "tabs":
                    edits.Add(new DesignEdit.SetSlotProperty(element, BuiltInDesignControls.TabHeaderTemplate, reference));
                    break;
                case DesignResourceKind.Appearance:
                    edits.Add(new DesignEdit.SetProperty(element, "template", reference));
                    break;
                case DesignResourceKind.VectorArtwork or DesignResourceKind.Icon when node.Element.TypeId == "pd.vector-view":
                case DesignResourceKind.RasterImage when node.Element.TypeId == "pd.image-view":
                    edits.Add(new DesignEdit.SetProperty(element, "source", reference));
                    break;
                case DesignResourceKind.Brush:
                    edits.Add(new DesignEdit.SetProperty(element, "background", reference));
                    break;
                case DesignResourceKind.Typography:
                    edits.Add(new DesignEdit.SetProperty(element, "text-format", reference));
                    break;
            }
        }
        return edits.ToImmutable();
    }

    private void ImportSvg()
    {
        if (!Designing || _owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowOpenFile(_owner, new("Import editable SVG", InitialDirectory(),
            Filters: [new("SVG artwork", "*.svg")]));
        if (path is null) { return; }
        byte[] bytes = ReadAsset(path, 4 * 1024 * 1024);
        var art = VectorAuthoring.FromAsset(SvgAssetCodec.Import(bytes));
        Guid id = Guid.NewGuid();
        string name = UniqueResourceName(Path.GetFileNameWithoutExtension(path));
        if (Apply(new DesignEdit.SetResourceEntry(new(id, name, DesignResourceKind.VectorArtwork,
            new DesignLiteral<DesignVectorArtwork>(art), [.. bytes]))))
        {
            EditResource(id);
        }
    }

    private void ImportFont()
    {
        if (!Designing || _owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowOpenFile(_owner, new("Import a font face", InitialDirectory(),
            Filters: [new("TrueType and OpenType fonts", "*.ttf;*.otf;*.ttc;*.otc")]));
        if (path is null) { return; }
        byte[] bytes = ReadAsset(path, 16 * 1024 * 1024);
        var fields = new StackPanel { Spacing = 5 };
        var index = Field("Collection face index", "0");
        fields.AddChild(Label("Collection face index (0 for a single font)"));
        fields.AddChild(index);
        ShowPanel("Import font", new(507, 133), fields, ("Import", () => RunAuthoring(() =>
        {
            int faceIndex = int.Parse(index.Text, NumberStyles.None, CultureInfo.InvariantCulture);
            var face = _appearance.Assets.Fonts.Load(bytes, faceIndex);
            var name = UniqueResourceName(face.Family);
            Apply(new DesignEdit.Batch("Import font",
                [new DesignEdit.SetResourceEntry(new(Guid.NewGuid(), name, DesignResourceKind.Font, new DesignLiteral<FontFace>(face))),
                 new DesignEdit.SetResourceEntry(new(Guid.NewGuid(), UniqueResourceName(name + " 16"), DesignResourceKind.Font,
                     new DesignLiteral<FontDescription>(new(face, 16))))]));
        })), ("Cancel", null));
    }

    private void ImportResourceLibrary()
    {
        if (!Designing || _owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowOpenFile(_owner, new("Import library or theme", InitialDirectory(),
            Filters: [new("ProjectPD forms", "*.pdform")]));
        if (path is null) { return; }
        using var source = File.OpenRead(path);
        var imported = new DesignDocumentCodec(_registry, _appearance.Assets).Read(source);
        var document = _session.Document;
        var edits = ImmutableArray.CreateBuilder<DesignEdit>();
        foreach (var entry in imported.ResourceLibrary.Values)
        {
            if (document.ResourceLibrary.ContainsKey(entry.Id))
            {
                throw new IOException($"The destination already has resource '{entry.Name}' with the same identity.");
            }
            edits.Add(new DesignEdit.SetResourceEntry(entry));
        }
        foreach (var entry in imported.Resources)
        {
            if (document.Resources.ContainsKey(entry.Key))
            {
                throw new IOException($"The destination already has legacy resource '{entry.Key}'.");
            }
            edits.Add(new DesignEdit.SetResource(entry.Key, entry.Value));
        }
        foreach (var entry in imported.AssetLicenses)
        {
            if (document.AssetLicenses.TryGetValue(entry.Key, out var existing) && existing != entry.Value)
            {
                throw new IOException($"The destination has different license data for asset '{entry.Key}'.");
            }
            edits.Add(new DesignEdit.SetAssetLicense(entry.Key, entry.Value));
        }
        Apply(new DesignEdit.Batch("Import resource library", edits.ToImmutable()));
    }

    private void ExportResourceLibrary(Guid id)
    {
        var source = _session.Document;
        var included = new HashSet<Guid> { id };
        bool changed;
        do
        {
            changed = false;
            foreach (Guid resource in source.ResourceLibrary.Keys)
            {
                if (!included.Contains(resource) && _session.GetResourceUses(resource).Any(use =>
                    use.OwnerKind == DesignResourceOwnerKind.Resource && included.Contains(use.OwnerId)))
                {
                    changed |= included.Add(resource);
                }
            }
        } while (changed);

        var library = source with
        {
            Window = new(source.Window.Id, source.Window.Name, source.Window.ClientSize, null, BuiltInDesignControls.EmptyValues),
            ThemeId = source.ResourceLibrary[id].Kind == DesignResourceKind.Theme ? id : null,
            ResourceLibrary = source.ResourceLibrary.RemoveRange(source.ResourceLibrary.Keys.Where(key => !included.Contains(key))),
            AssetLicenses = ImmutableDictionary<string, DesignAssetLicense>.Empty
        };
        var legacyReferences = new HashSet<string>(StringComparer.Ordinal);
        DesignResourceEdits.Rewrite(library, value =>
        {
            if (value is DesignResourceReference reference) { legacyReferences.Add(reference.Key); }
            return value;
        }, (resource, _) => resource);
        library = library with { Resources = library.Resources.RemoveRange(library.Resources.Keys.Where(key => !legacyReferences.Contains(key))) };

        var codec = new DesignDocumentCodec(_registry, _appearance.Assets);
        using var probe = new MemoryStream();
        codec.Write(probe, library, DesignDocumentFormatVersion.Version2);
        using var json = JsonDocument.Parse(probe.ToArray());
        var licenses = ImmutableDictionary.CreateBuilder<string, DesignAssetLicense>(StringComparer.Ordinal);
        foreach (var asset in json.RootElement.GetProperty("assets").EnumerateObject())
        {
            licenses.Add(asset.Name, RequirePermission(asset.Name));
        }
        if (_dialogs is null || _owner is null) { return; }
        string? path = _dialogs.ShowSaveFile(_owner, new("Export library resource", InitialDirectory(), "Library.pdform",
            "pdform", [new("ProjectPD forms", "*.pdform")]));
        if (path is null) { return; }
        using var output = new MemoryStream();
        codec.Write(output, library with { AssetLicenses = licenses.ToImmutable() }, DesignDocumentFormatVersion.Version2);
        FilePublication.WriteNew(path, output.GetBuffer().AsSpan(0, (int)output.Length));
        Report("Exported library resource " + source.ResourceLibrary[id].Name);
    }

    private void ExportSvg(DesignResource entry, IPlatformWindow? owner)
    {
        if (_dialogs is null || owner is null) { return; }
        string? notice = entry.OriginalSvg.IsDefaultOrEmpty ? null : RequirePermission(BinaryAssets.Hash(entry.OriginalSvg.AsSpan())).Notice;
        var value = (VectorAsset)_session.Realization.Model.Resources.Get(entry.Id);
        var result = SvgAssetCodec.Export(value);
        string? path = _dialogs.ShowSaveFile(owner, new("Export compatible SVG", InitialDirectory(), entry.Name + ".svg", "svg",
            [new("SVG artwork", "*.svg")]));
        if (path is null) { return; }
        if (notice is not null)
        {
            FilePublication.WriteNew(path + ".notice.txt", System.Text.Encoding.UTF8.GetBytes(notice));
        }
        FilePublication.WriteNew(path, System.Text.Encoding.UTF8.GetBytes(result.Svg));
        Report(FormattableString.Invariant($"SVG exported · {result.ApproximatedSegmentCount} approximated segments · deviation {result.MaximumGeometryDeviation:R}"));
    }

    private DesignAssetLicense RequirePermission(string hash) =>
        _session.Document.AssetLicenses.TryGetValue(hash, out var license) && license.AllowRedistribution &&
        !string.IsNullOrWhiteSpace(license.Notice) ? license :
        throw new IOException("Record redistribution permission and a notice before exporting this asset.");

    private static byte[] ReadAsset(string path, int budget)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < 1 || stream.Length > budget) { throw new IOException("The file exceeds the asset size limit."); }
        byte[] bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private (ComboBox Control, Func<Guid?> Selected) ResourceChoices(Func<DesignResource, bool> filter)
    {
        var rows = _session.Document.ResourceLibrary.Values.Where(filter).OrderBy(resource => resource.Name, StringComparer.Ordinal).ToArray();
        var control = new ComboBox { Items = [new("None"), .. rows.Select(resource => new SelectionItem(resource.Name))], SelectedIndex = 0 };
        return (control, () => control.SelectedIndex > 0 ? rows[control.SelectedIndex - 1].Id : null);
    }

    private static TextBox Field(string name, string text = "") => new() { AccessibleName = name, Text = text, Height = 29 };
    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static double ReadNumber(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value : throw new FormatException("Enter a finite number.");

    private static void BindEnter(TextBox field, Action apply) => field.AddHandler(InputEvents.KeyPressed, (_, e) =>
    {
        if (e.Input.LogicalKey == Key.Enter) { apply(); e.Handled = true; }
    });

    private void RunAuthoring(Action work, TextBlock? status = null)
    {
        try { work(); }
        catch (Exception error) when (error is ArgumentException or FormatException or ArithmeticException or IOException or
            AssetException or DesignRejection or InvalidOperationException)
        {
            if (status is null) { Report(error.GetBaseException().Message); }
            else { status.Text = error.GetBaseException().Message; }
        }
    }
}
