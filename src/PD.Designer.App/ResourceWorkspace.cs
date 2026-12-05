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
        var choices = new ComboBox { AccessibleName = "New resource type", MinHeight = 28 };
        var kinds = ResourceCatalog.Creatable;
        choices.Items = [.. kinds.Select(kind => new SelectionItem(ResourceCatalog.DisplayName(kind))),
            new("Image from file…"), new("Vector artwork from SVG…"), new("Font from file…")];
        choices.SelectedIndex = 0;
        var search = new TextBox { AccessibleName = "Search resources", MinHeight = 28 };
        var filter = new ComboBox { AccessibleName = "Resource category filter", MinHeight = 28,
            Items = [.. ResourceCatalog.Filters.Select(item => new SelectionItem(item))], SelectedIndex = 0 };
        var resources = new ListBox { MinWidth = 320, AccessibleName = "Authored resources" };
        var details = new DockPanel { Padding = new(8) };
        var title = Label("");
        Styling.SetClasses(title, ["heading"]);
        var description = new TextBlock { Wrap = TextWrap.Word, AccessibleName = "Resource information" };
        var preview = new Border { Padding = new(12), ClipToBounds = true, Height = 200 };
        var notice = new TextBlock { Wrap = TextWrap.Word };
        var list = new DockPanel { Width = 340, Margin = new(0, 0, 6, 0) };
        var create = new DockPanel { Margin = new(0, 4, 0, 0) };
        Dock(create, DockSide.Left, Label("New"));
        create.AddChild(choices);
        Dock(list, DockSide.Top, search);
        Dock(list, DockSide.Top, filter);
        Dock(list, DockSide.Bottom, create);
        list.AddChild(resources);
        Dock(page, DockSide.Left, list);
        Dock(details, DockSide.Top, title);
        Dock(details, DockSide.Top, description);
        Dock(details, DockSide.Bottom, notice);
        details.AddChild(preview);
        page.AddChild(details);
        ToolTipService.SetText(search, "Search by name, type, or category.");
        ImmutableArray<ResourceCatalog.Row> rows = [];
        bool refreshing = false, editOnClose = false;

        resources.SelectionChanged += (_, _) => { if (!refreshing) { Select(); } };
        search.TextChanged += (_, _) => Refresh();
        filter.SelectionChanged += (_, _) => Refresh();
        resources.AddHandler(InputEvents.PointerPressed, (_, args) =>
        {
            if (args.ChangedButton == PointerButton.Primary && args.ClickCount == 2 && Picked() is not null)
            {
                editOnClose = true;
                _dialogWindow?.Close();
            }
        }, RoutingPhase.Bubble, handledEventsToo: true);
        Refresh();
        ShowOwnedPanel("ProjectPD resources", new(860, 560), page, () => { if (editOnClose) { Edit(); } }, search,
            ("New", Create, true), ("Edit", Edit, true),
            ("Assign to selection", () => { if (Picked()?.Resource is { } entry) { ApplyResource(entry.Id); } }, true),
            ("Manage", () => { if (Picked()?.Resource is { } entry) { ManageResource(entry.Id); } }, true),
            ("Close", null, true));

        ResourceCatalog.Row? Picked() => (uint)resources.SelectedIndex < (uint)rows.Length ? rows[resources.SelectedIndex] : null;

        void Create()
        {
            int index = choices.SelectedIndex;
            if ((uint)index < (uint)kinds.Length) { CreateResource(kinds[index]); }
            else if (index == kinds.Length) { CreateResource(DesignResourceKind.RasterImage); }
            else if (index == kinds.Length + 1) { FileCommand(() => ImportSvg(EmptySelectedSlot(DesignResourceKind.VectorArtwork))); }
            else if (index == kinds.Length + 2) { CreateResource(DesignResourceKind.Font); }
        }

        void Edit()
        {
            if (Picked() is { Resource: { } entry }) { OpenResource(entry.Id); }
            else if (Picked() is { LegacyKey: { } key }) { EditNamedResource(key); }
        }

        void Refresh()
        {
            refreshing = true;
            try
            {
                string selected = ResourceCatalog.Filters[Math.Clamp(filter.SelectedIndex, 0, ResourceCatalog.Filters.Length - 1)];
                rows = ResourceCatalog.Query(_session.Document, _session.GetResourceUses, search.Text, selected, _session.SelectedIds);
                resources.Items = [.. rows.Select(row => new SelectionItem(row.Text))];
                resources.SelectedIndex = rows.IsEmpty ? -1 : 0;
            }
            finally { refreshing = false; }
            Select();
        }

        void Select()
        {
            preview.Child = null;
            switch (Picked())
            {
                case { Resource: { } entry }:
                    var uses = _session.GetResourceUses(entry.Id);
                    title.Text = entry.Name;
                    description.Text = $"{ResourceCatalog.DisplayName(entry.Kind)} · {ResourceCatalog.Category(entry.Kind)}" +
                        $"{ResourceCatalog.UseText(uses.Length)}{Environment.NewLine}{ResourceCatalog.Describe(entry.Kind)}";
                    notice.Text = string.Join(Environment.NewLine, uses.Take(8).Select(use => $"{use.OwnerKind} · {OwnerLabel(use)} · {use.Path}"));
                    preview.Child = ResourcePreview(entry);
                    break;
                case { LegacyKey: { } key }:
                    title.Text = key;
                    description.Text = "Legacy resource. Edit promotes it to a stable identity in the resource library.";
                    notice.Text = "";
                    break;
                default:
                    title.Text = "";
                    description.Text = _session.Document.ResourceLibrary.IsEmpty && _session.Document.Resources.IsEmpty
                        ? "No resources in this design yet. Choose a type under New, then select New."
                        : "No resources match the search and filter.";
                    notice.Text = "";
                    break;
            }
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
            case GridAppearance grid: return new GridLayer { GridAppearance = grid, Background = DesignerAppearance.Paper };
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
        if (_editorResource == id && !_editorWindowOnce && DockedEditors)
        {
            RevealPane(EditorPane);
            return;
        }
        switch (entry.Kind)
        {
            case DesignResourceKind.VectorArtwork:
            case DesignResourceKind.Icon:
                OpenVectorWorkspace(entry);
                break;
            case DesignResourceKind.Color:
            case DesignResourceKind.Brush:
                EditPaintOrType(entry);
                break;
            case DesignResourceKind.Font:
            case DesignResourceKind.Typography:
                EditTypography(entry);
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
            case DesignResourceKind.GridAppearance:
                var (gridFields, readGrid) = AppearanceEditors.Grid((GridAppearance)entry.Value.LiteralValue!);
                ShowPanel(entry.Name, new(480, 570), new ScrollViewer { Content = gridFields,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                    ("Apply", () => RunAuthoring(() => Apply(new DesignEdit.SetResourceEntry(entry with
                    { Value = new DesignLiteral<GridAppearance>(readGrid()) })))), ("Cancel", null));
                break;
            default:
                ShowPanel(entry.Name, new(510, 370), ResourcePreview(entry) ?? Label(entry.Name), ("Close", null));
                break;
        }
    }

    private void EditPaintOrType(DesignResource entry)
    {
        var value = _session.Realization.Model.Resources.Get(entry.Id);
        if (value is DrawingBrush)
        {
            // Shared brushes edit live. Each completed gesture is one Undo step, so the window needs no Apply.
            var brushes = new BrushPanel(this, ResourceBrushBinding(entry.Id));
            ShowOwnedPanel(entry.Name, new(560, 720), new ScrollViewer { Content = brushes.Element,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, brushes.Release, null, ("Done", null, true));
            return;
        }
        if (value is not ColorRgba32 color) { return; }
        var panel = new StackPanel { Spacing = 5 };
        var live = new LiveEdit(this, () => "Edit color " + entry.Name);
        var picker = new ColorEditor { Color = color, ShowPicker = true };
        picker.PreviewChanged += next => Report(live.Preview(ColorEdit(next)) ?? "");
        picker.PreviewEnded += () => live.End();
        picker.EditCommitted += (_, e) =>
        {
            RememberColor(e.NewValue);
            Report(live.Commit(ColorEdit(e.NewValue)) ?? "Updated color " + entry.Name);
        };
        var note = new TextBlock { Wrap = TextWrap.Word,
            Text = $"Shared color. Changes apply everywhere it is used ({ResourceCatalog.UseText(_session.GetResourceUses(entry.Id).Length).TrimStart(' ', '·')})." };
        Styling.SetClasses(note, ["secondary"]);
        panel.AddChild(note);
        panel.AddChild(ColorChoices(picker.ChooseColor));
        panel.AddChild(picker);
        ShowOwnedPanel(entry.Name, new(570, 620), new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            () => live.End(), null, ("Done", null, true));

        DesignEdit? ColorEdit(ColorRgba32 next) => _session.Document.ResourceLibrary.TryGetValue(entry.Id, out var current)
            ? new DesignEdit.SetResourceEntry(current with { Value = new DesignLiteral<ColorRgba32>(next) }) : null;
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
                case DesignResourceKind.GridAppearance when node.Element.TypeId is "pd.grid-layer" or "pd.graph-editor" or "pd.timeline-editor":
                    edits.Add(new DesignEdit.SetProperty(element, "grid-appearance", reference));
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

    private void ImportSvg() => ImportSvg(null);

    private void ImportSvg(ResourceSlot? connect)
    {
        if (!Designing || _owner is null || _dialogs is null) { return; }
        string? path = _dialogs.ShowOpenFile(_owner, new("Import editable SVG", InitialDirectory(),
            Filters: [new("SVG artwork", "*.svg")]));
        if (path is null) { return; }
        byte[] bytes = ReadAsset(path, 4 * 1024 * 1024);
        var art = VectorAuthoring.FromAsset(SvgAssetCodec.Import(bytes));
        Guid id = Guid.NewGuid();
        string name = UniqueResourceName(Path.GetFileNameWithoutExtension(path));
        DesignEdit edit = new DesignEdit.SetResourceEntry(new(id, name, DesignResourceKind.VectorArtwork,
            new DesignLiteral<DesignVectorArtwork>(art), [.. bytes]));
        if (connect is not null) { edit = new DesignEdit.Batch("Import editable SVG", [edit, AssignResourceEdit(connect, id, null)]); }
        if (Apply(edit))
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
        codec.Write(probe, library, FormatRules.LibraryVersion(library));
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
        codec.Write(output, library with { AssetLicenses = licenses.ToImmutable() }, FormatRules.LibraryVersion(library));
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
