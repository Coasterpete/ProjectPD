using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using PD.Controls;
using PD.Geometry;
using PD.Serialization;

namespace PD.Designer.App;

internal sealed partial class DesignerWindow
{
    private sealed record FunctionChoice(FunctionDefinition Definition, Guid? Id = null)
    {
        internal DesignScalarFunction Scalar => Id is Guid id
            ? new DesignScalarFunction.Resource(id) : new DesignScalarFunction.Mathematical(Definition);
    }

    private FunctionDefinition FunctionPreset(DesignScalarFunction? function) => function switch
    {
        DesignScalarFunction.Mathematical local => local.Value,
        DesignScalarFunction.Resource shared => _session.Realization.Model.Resources.Resolve<FunctionDefinition>(new DesignResourceIdReference(shared.Id)),
        DesignScalarFunction.Easing easing when easing.Value.Kind != EasingKind.Custom => ToDefinition(easing.Value),
        _ => FunctionDefinition.Default(FunctionKind.Linear)
    };

    private static FunctionDefinition ToDefinition(EasingFunction easing)
    {
        var value = FunctionDefinition.Default((FunctionKind)easing.Kind) with { Direction = easing.Direction };
        return easing.Kind == EasingKind.Plateau
            ? value with { Parameters = [easing.HoldStart, easing.HoldEnd, easing.HoldValue] } : value;
    }

    private static (string Label, int Channel, int Index)[] PlotFunctionTargets(DesignSharedRegions? shared,
        ImmutableArray<DesignGraphSeries> series) => shared is null
        ? [("Add scalar series", -1, -1), .. series.Select((item, index) => (item, index))
            .Where(entry => entry.item is DesignGraphSeries.Scalar).Select(entry => (entry.item.Id, -1, entry.index))]
        : [.. shared.Channels.SelectMany((channel, index) => channel.Functions.Select((_, region) =>
            ($"{channel.Name} · {shared.Boundaries[region].Id} – {shared.Boundaries[region + 1].Id}", index, region)))];

    private static DesignSharedRegions ReplaceRegionFunction(DesignSharedRegions shared, int channel, int index, DesignScalarFunction function)
    {
        var selected = shared.Channels[channel];
        return shared with { Channels = shared.Channels.SetItem(channel, selected with { Functions = selected.Functions.SetItem(index, function) }) };
    }

    private void PreviewPlot<T>(PdControl editor, DesignResource resource, T next)
    {
        var entries = EditingResources(resource.Id).Entries.ToImmutableDictionary();
        var document = _session.Document with { ResourceLibrary = entries.SetItem(resource.Id, resource with { Value = new DesignLiteral<T>(next) }) };
        var draft = new DesignResources(document, _registry);
        _ = draft.Get(resource.Id);
        var viewport = editor is GraphEditor graph ? graph.Viewport : ((TimelineEditor)editor).Viewport;
        draft.ApplyPlot(editor, resource.Id);
        if (editor is GraphEditor graphEditor) { graphEditor.Viewport = viewport; }
        else { ((TimelineEditor)editor).Viewport = viewport; }
    }

    private async Task<FunctionChoice?> ChooseFunction(Window owner, FunctionDefinition initial, bool allowLinks,
        string accept = "Use local definition", bool normalized = false)
    {
        var dialog = Dialog("Function Library", out var panel);
        dialog.Width = 920;
        var picker = new FunctionPicker { Definition = initial, Height = 520 };
        var feedback = new TextBlock();
        var stored = _session.Realization.Model.Resources.Entries.Values
            .Where(resource => resource.Kind == DesignResourceKind.Function).OrderBy(resource => resource.Name).ToArray();
        var presets = new ComboBox { PlaceholderText = "Resource presets", ItemsSource = stored.Select(resource => resource.Name).ToArray() };
        var favorites = new ComboBox { PlaceholderText = "Favorites" };
        var recent = new ComboBox { PlaceholderText = "Recently used" };
        var favoriteValues = ReadKinds("functionFavorites").ToHashSet();
        favorites.ItemsSource = favoriteValues.Order().ToArray();
        recent.ItemsSource = ReadKinds("functionRecent");
        favorites.SelectionChanged += (_, _) => UseKind(favorites);
        recent.SelectionChanged += (_, _) => UseKind(recent);
        presets.SelectionChanged += (_, _) =>
        {
            if (presets.SelectedIndex >= 0)
            {
                picker.Definition = _session.Realization.Model.Resources.Resolve<FunctionDefinition>(
                    new DesignResourceIdReference(stored[presets.SelectedIndex].Id));
            }
        };
        var shortcuts = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { presets, favorites, recent } };
        Action favorite = () =>
        {
            if (!favoriteValues.Add(picker.Definition.Kind)) { favoriteValues.Remove(picker.Definition.Kind); }
            favorites.ItemsSource = favoriteValues.Order().ToArray();
            SaveKinds("functionFavorites", favoriteValues.Order());
            feedback.Text = favoriteValues.Contains(picker.Definition.Kind) ? "Added to favorites." : "Removed from favorites.";
        };
        BindLocal(dialog, "resource.functionFavorite", favorite);
        shortcuts.Children.Add(CommandButton("resource.functionFavorite", "Toggle favorite", favorite));
        if (allowLinks)
        {
            Action assign = () =>
            {
                if (presets.SelectedIndex < 0) { feedback.Text = "Select a resource preset to assign."; return; }
                var id = stored[presets.SelectedIndex].Id;
                Finish(_session.Realization.Model.Resources.Resolve<FunctionDefinition>(new DesignResourceIdReference(id)), id);
            };
            BindLocal(dialog, "resource.functionLink", assign);
            shortcuts.Children.Add(CommandButton("resource.functionLink", "Assign resource", assign));
        }
        panel.Children.Add(shortcuts);
        panel.Children.Add(picker);
        panel.Children.Add(feedback);
        panel.Children.Add(DialogButtons(dialog, accept, () => Finish(picker.Definition, null)));
        return await dialog.ShowDialog<FunctionChoice?>(owner);

        void UseKind(ComboBox box)
        {
            if (box.SelectedItem is not FunctionKind kind) { return; }
            picker.Definition = FunctionDefinition.Default(kind);
            box.SelectedIndex = -1;
        }

        void Finish(FunctionDefinition definition, Guid? id)
        {
            try
            {
                if (normalized)
                {
                    _ = FunctionSegment.Transition(new(0, 1), 0, 1, new MathematicalScalarFunction(definition.Create()));
                }
                SaveKinds("functionRecent", ReadKinds("functionRecent").Prepend(definition.Kind).Distinct().Take(12));
                dialog.Close(new FunctionChoice(definition, id));
            }
            catch (Exception error) when (Recoverable(error)) { feedback.Text = error.Message; }
        }
    }

    private FunctionKind[] ReadKinds(string key)
    {
        if (!_settings.TryGet(key, out var stored) || stored is not JsonArray list) { return []; }
        return [.. list.OfType<JsonValue>().Where(value => value.TryGetValue<string>(out _))
            .Select(value => Enum.TryParse(value.GetValue<string>(), out FunctionKind kind) && Enum.IsDefined(kind) ? kind : (FunctionKind?)null)
            .OfType<FunctionKind>().Distinct()];
    }

    private void SaveKinds(string key, IEnumerable<FunctionKind> values) =>
        SavePreference(key, new JsonArray(values.Select(kind => (JsonNode?)JsonValue.Create(kind.ToString())).ToArray()));

    private ImmutableArray<DesignPropertyDescriptor> TransitionProperties(Guid id)
    {
        var descriptor = _registry.Get(_session.Realization.Model.Get(id).Element.TypeId);
        return [.. descriptor.Properties.Where(property => property.IsAnimatable &&
            property.Target is DesignPropertyTarget.Member member &&
            AvaloniaRealization.FindAvaloniaProperty(descriptor.RuntimeType, member.Name) is { } styled &&
            (styled.PropertyType == typeof(double) || styled.PropertyType == typeof(Avalonia.Thickness) ||
                styled.PropertyType == typeof(Avalonia.CornerRadius) || styled.PropertyType == typeof(Avalonia.Media.IBrush)))];
    }

    internal async Task EditTransitions(Guid id)
    {
        var properties = TransitionProperties(id);
        if (properties.IsEmpty) { return; }
        var dialog = Dialog("Control transitions", out var panel);
        var original = _session.Document.Features;
        var selector = new ComboBox { ItemsSource = properties.Select(property => property.DisplayName).ToArray() };
        var duration = new TextBox { PlaceholderText = "Duration in milliseconds" };
        var details = new TextBlock();
        var status = new TextBlock();
        var transitions = original.Transitions;
        DesignTransition? Current() => selector.SelectedIndex < 0 ? null : transitions.FirstOrDefault(item =>
            item.TargetId == id && item.PropertyId == properties[selector.SelectedIndex].Id);
        var drafts = new Dictionary<int, string?>();
        int index = -1;
        void Show()
        {
            index = selector.SelectedIndex;
            var current = Current();
            duration.Text = drafts.GetValueOrDefault(index,
                ((current?.Options.Duration.Ticks ?? 2000000) / 10000m).ToString(CultureInfo.InvariantCulture));
            details.Text = current?.Function is DesignScalarFunction.Resource link
                ? $"Linked · {_session.Realization.Model.Resources.Entries[link.Id].Name}"
                : current is null ? "No transition for this property." : $"Function · {FunctionPreset(current.Function).Kind}";
        }
        selector.SelectionChanged += (_, _) =>
        {
            if (index >= 0) { drafts[index] = duration.Text; }
            Show();
        };
        selector.SelectedIndex = 0;
        Action choose = () => RunResourceEditor(async () =>
        {
            var existing = Current();
            drafts[index] = duration.Text;
            if (!TryDuration(duration.Text, out var interval))
            {
                status.Text = "Enter a positive duration in milliseconds.";
                return;
            }
            var definition = existing?.Function is { } function ? FunctionPreset(function) : existing?.Options.Easing is { } easing
                ? ToDefinition(easing) : FunctionDefinition.Default(FunctionKind.Linear);
            if (await ChooseFunction(dialog, definition, true, normalized: true) is not { } selected) { return; }
            var next = new DesignTransition(id, properties[selector.SelectedIndex].Id,
                new(interval, existing?.Options.Triggers ?? TransitionTriggers.Hover)) { Function = selected.Scalar };
            if (existing is not null) { transitions = transitions.Replace(existing, next); }
            else { transitions = transitions.Add(next); }
            Show();
        });
        Action remove = () =>
        {
            if (Current() is { } transition) { transitions = transitions.Remove(transition); drafts.Remove(index); Show(); }
        };
        BindLocal(dialog, "resource.functionEdit", choose);
        BindLocal(dialog, "animation.removeTransition", remove);
        panel.Children.Add(selector);
        panel.Children.Add(duration);
        panel.Children.Add(details);
        panel.Children.Add(status);
        panel.Children.Add(CommandButton("resource.functionEdit", "Choose or disconnect function…", choose));
        panel.Children.Add(CommandButton("animation.removeTransition", "Remove transition", remove));
        panel.Children.Add(DialogButtons(dialog, "Apply", () =>
        {
            drafts[index] = duration.Text;
            foreach (var (propertyIndex, text) in drafts)
            {
                var item = transitions.FirstOrDefault(t => t.TargetId == id && t.PropertyId == properties[propertyIndex].Id);
                if (item is null) { continue; }
                if (!TryDuration(text, out var interval))
                {
                    status.Text = $"Enter a positive duration for {properties[propertyIndex].DisplayName}.";
                    return;
                }
                if (item.Options.Duration != interval)
                {
                    transitions = transitions.Replace(item, item with { Options = item.Options with { Duration = interval } });
                }
            }
            if (transitions == original.Transitions || Apply(new DesignEdit.SetFormFeatures(original with { Transitions = transitions }))) { dialog.Close(); }
        }));
        await dialog.ShowDialog(this);
    }

    private Task NewFunctionResource() => NewFunctionResource(this);

    private async Task NewFunctionResource(Window owner)
    {
        if (!Designing || await ChooseFunction(owner, FunctionDefinition.Default(FunctionKind.Linear), false, "Create preset") is not { } result) { return; }
        var entry = new DesignResource(Guid.NewGuid(), UniqueResourceName(result.Definition.Kind.ToString()), DesignResourceKind.Function,
            new DesignLiteral<FunctionDefinition>(result.Definition));
        Apply(new DesignEdit.SetResourceEntry(entry));
    }

    private static readonly FilePickerFileType ResourceForms = new("ProjectPD resource library") { Patterns = ["*.pdform"] };

    private async Task OpenResourceManager()
    {
        if (!Designing) { return; }
        var dialog = Dialog("Resource Manager", out var panel);
        dialog.Width = 670;
        var search = new TextBox { PlaceholderText = "Search names, types and categories" };
        var filter = new ComboBox { ItemsSource = ResourceCatalog.Filters, SelectedIndex = 0 };
        var list = new ListBox { Height = 250 };
        var preview = new FunctionPreview { Height = 125, IsVisible = false };
        var details = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 5 };
        ResourceCatalog.Row? Selected() => (list.SelectedItem as ListBoxItem)?.Tag as ResourceCatalog.Row;
        void UseShared()
        {
            if (Selected()?.Resource is not { } resource || _project?.Library?.ResourceLibrary.ContainsKey(resource.Id) != true) { return; }
            var features = _session.Document.Features;
            if (!features.SharedResourceIds.Contains(resource.Id) &&
                Apply(new DesignEdit.SetFormFeatures(features with { SharedResourceIds = features.SharedResourceIds.Add(resource.Id) })))
            {
                Refresh();
            }
        }
        void Refresh()
        {
            Guid? id = Selected()?.Resource?.Id;
            string category = filter.SelectedItem as string ?? ResourceCatalog.AllFilter;
            var rows = ResourceCatalog.Query(_session.Document, _session.GetResourceUses, search.Text, category, _session.SelectedIds);
            if (_project?.Library is { } library)
            {
                rows = rows.AddRange(ResourceCatalog.Query(library, _session.GetResourceUses, search.Text, category, _session.SelectedIds)
                    .Where(row => row.Resource is not null).Select(row => row with { Text = "Project · " + row.Text }));
            }
            var items = rows
                .Select(row => new ListBoxItem { Content = row.Text, Tag = row }).ToArray();
            list.ItemsSource = items;
            list.SelectedItem = items.FirstOrDefault(item => id is not null && ((ResourceCatalog.Row)item.Tag!).Resource?.Id == id);
        }
        async Task Edit()
        {
            if (Selected()?.Resource is not { } resource) { return; }
            if (resource.Kind == DesignResourceKind.Function)
            {
                if (_project?.Library?.ResourceLibrary.ContainsKey(resource.Id) == true && resource.Value.LiteralValue is FunctionDefinition initial)
                {
                    var selection = await ChooseFunction(dialog, initial, false, "Apply to project library");
                    if (selection is { } selected && selected.Definition != initial)
                    {
                        InstallProjectResource(resource with { Value = new DesignLiteral<FunctionDefinition>(selected.Definition) });
                    }
                }
                else { await EditResource(resource.Id, dialog); }
                Refresh();
            }
            else { dialog.Close(); await EditResource(resource.Id); }
        }
        Action edit = () => RunResourceEditor(Edit);
        Action create = () => RunResourceEditor(async () => { await NewFunctionResource(dialog); Refresh(); });
        Action import = () => { dialog.Close(); RunResourceEditor(ImportResource); };
        Action transferIn = () => { dialog.Close(); RunResourceEditor(ImportResourceDefinitions); };
        Action transferOut = () => { dialog.Close(); RunResourceEditor(ExportResourceDefinitions); };
        Action copyToProject = () =>
        {
            if (_project is not { } project || Selected()?.Resource is not { } resource ||
                !_session.Document.ResourceLibrary.ContainsKey(resource.Id)) { return; }
            string name = resource.Name + " (project)";
            if (project.Library?.ResourceLibrary.Values.Any(entry => entry.Name == name) == true)
            {
                Report("A project resource already has this name.");
                return;
            }
            try
            {
                CopyProjectResource(resource, name);
                Refresh();
            }
            catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
        };
        list.SelectionChanged += (_, _) =>
        {
            var resource = Selected()?.Resource;
            details.Text = resource is null ? "" : ResourceCatalog.Describe(resource.Kind);
            preview.IsVisible = resource?.Value.LiteralValue is FunctionDefinition;
            if (resource?.Value.LiteralValue is FunctionDefinition function) { preview.SetFunction(function.Create()); }
        };
        list.DoubleTapped += (_, _) => edit();
        search.TextChanged += (_, _) => Refresh();
        filter.SelectionChanged += (_, _) => Refresh();
        foreach (var (id, title, action) in new[]
        {
            ("resource.managerEdit", "Edit", edit), ("resource.functionLibrary", "New function…", create),
            ("resource.import", "Import asset…", import), ("resource.importLibrary", "Import library…", transferIn),
            ("resource.exportLibrary", "Export library…", transferOut),
            ("resource.useShared", "Use project resource", (Action)UseShared),
            ("resource.copyToProject", "Copy to project library", copyToProject)
        })
        {
            if (_project is null && id is "resource.useShared" or "resource.copyToProject") { continue; }
            BindLocal(dialog, id, action);
            actions.Children.Add(CommandButton(id, title, action));
        }
        panel.Children.Add(search);
        panel.Children.Add(filter);
        panel.Children.Add(list);
        panel.Children.Add(details);
        panel.Children.Add(preview);
        panel.Children.Add(actions);
        Refresh();
        await dialog.ShowDialog(this);
    }

    internal static bool TryDuration(string? text, out TimeSpan interval)
    {
        interval = default;
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal ms) ||
            ms < .0001m || ms > long.MaxValue / 10000m || ms * 10000m % 1 != 0) { return false; }
        interval = TimeSpan.FromTicks((long)(ms * 10000m));
        return true;
    }

    private string? _lastLibraryPath;
    private readonly EditHistory _projectHistory = new();

    private void ReplayForm(DesignerSession session, bool undo)
    {
        bool changed = undo ? session.TryUndo(out var error) : session.TryRedo(out error);
        if (!changed) { throw new InvalidOperationException(error ?? "Form history is unavailable."); }
        SwitchForm(session.Document.Id);
    }

    private void ReplayProject(bool undo)
    {
        if (!Designing || _cancelResourceDraft is not null) { return; }
        _surface.CancelGesture();
        try
        {
            if (undo) { _projectHistory.Undo(); }
            else { _projectHistory.Redo(); }
        }
        catch (Exception error) when (Recoverable(error)) { Report(error.Message); }
    }

    internal static DesignDocument ResourceDocument(DesignDocument source) => source with
    {
        Id = Guid.NewGuid(),
        Window = new(Guid.NewGuid(), "ResourceLibrary", new(320, 240), null, BuiltInDesignControls.EmptyValues),
        Features = new()
    };

    internal void CopyProjectResource(DesignResource resource, string name)
    {
        var source = _session.Document;
        var library = _project!.Library ?? ResourceDocument(NewDocument("ResourceLibrary"));
        var links = new Dictionary<Guid, HashSet<Guid>>();
        DesignResourceEdits.Rewrite(source, v => v, (target, use) =>
        {
            if (use.OwnerKind == DesignResourceOwnerKind.Resource)
            {
                if (!links.TryGetValue(use.OwnerId, out var ids)) { links.Add(use.OwnerId, ids = []); }
                ids.Add(target);
            }
            return target;
        });
        var map = new Dictionary<Guid, Guid>();
        void Include(Guid id)
        {
            if (!source.ResourceLibrary.ContainsKey(id) || !map.TryAdd(id, Guid.NewGuid())) { return; }
            if (links.TryGetValue(id, out var dependencies)) { foreach (var dependency in dependencies) { Include(dependency); } }
        }
        Include(resource.Id);
        var rewritten = DesignResourceEdits.Rewrite(source, v => v, (id, _) => map.GetValueOrDefault(id, id));
        var candidate = library;
        foreach (var (old, replacement) in map)
        {
            var item = rewritten.ResourceLibrary[old];
            var entry = item with { Id = replacement, Name = old == resource.Id ? name : item.Name + " (project)" };
            candidate = candidate with { ResourceLibrary = candidate.ResourceLibrary.Add(replacement, entry) };
            foreach (string hash in DesignResourceSemantics.AssetHashes(item))
            {
                if (!source.AssetLicenses.TryGetValue(hash, out var license)) { continue; }
                if (candidate.AssetLicenses.TryGetValue(hash, out var existing) && existing != license)
                { throw new InvalidOperationException("The project has a different license for this asset."); }
                candidate = candidate with { AssetLicenses = candidate.AssetLicenses.SetItem(hash, license) };
            }
        }
        RecordLibrary(candidate);
    }

    internal void InstallProjectResource(DesignResource resource)
    {
        if (_project is not { } project) { return; }
        var previous = project.Library;
        var existing = previous ?? ResourceDocument(NewDocument("ResourceLibrary"));
        var candidate = existing with { ResourceLibrary = existing.ResourceLibrary.SetItem(resource.Id, resource) };
        RecordLibrary(candidate);
    }

    private void RecordLibrary(DesignDocument candidate)
    {
        var project = _project!;
        var previous = project.Library;
        var oldPath = project.Manifest.SharedLibraryPath;
        var path = oldPath ?? $"Resources/{candidate.Id:N}.pdform";
        PublishLibrary(candidate, path, () => _projectHistory.Record(new("Edit project resource",
            () => PublishLibrary(previous, oldPath), () => PublishLibrary(candidate, path))));
    }

    private void PublishLibrary(DesignDocument? candidate, string? path, Action? record = null)
    {
        var project = _project!;
        if (candidate is not null) { FormatRules.ValidateModel(candidate, _registry); }
        foreach (var doc in project.Documents.Where(item => !_projectTabs.ContainsKey(item.Key)))
        {
            FormatRules.ValidateModel(doc.Value, _registry, candidate);
        }
        var prepared = new List<(DesignerSession Session, DesignRealization Draft)>();
        try
        {
            foreach (var tab in _projectTabs.Values)
            {
                prepared.Add((tab.Session, tab.Session.PrepareSharedLibrary(candidate)));
            }
        }
        catch
        {
            foreach (var (_, draft) in prepared) { draft.Dispose(); }
            throw;
        }
        if (path is not null && project.Manifest.SharedLibraryPath is null &&
            project.LibraryHash is not null && path != _lastLibraryPath)
        {
            project.LibraryHash = null;
        }
        if (path is not null) { _lastLibraryPath = path; }
        project.Library = candidate;
        project.LibraryDirty = candidate is not null;
        project.Manifest = project.Manifest with { SharedLibraryPath = path };
        UpdateApplicationMap();
        MarkActive(_session.Document.Id);
        _projectDirty = true;
        foreach (var (session, draft) in prepared) { session.InstallSharedLibrary(candidate, draft); }
        record?.Invoke();
        foreach (var (session, _) in prepared)
        {
            try { session.PublishSharedLibrary(); }
            catch (Exception error) { Report($"Library installed. Observer failed: {error.Message}"); }
        }
    }

    private async Task ExportResourceDefinitions()
    {
        if (!Designing) { return; }
        string? path = await PickSave("Export resource library", ResourceForms, "Resources", "pdform");
        if (path is null) { return; }
        var source = DesignApplicationFeatures.WithLibrary(_session.Document, _project?.Library);
        var library = ResourceDocument(source);
        var codec = new DesignDocumentCodec(_registry, _assets);
        using var bytes = new MemoryStream();
        codec.Write(bytes, library);
        FilePublication.WriteNew(path, bytes.ToArray());
        Report($"Exported {library.ResourceLibrary.Count} resource definitions.");
    }

    private async Task ImportResourceDefinitions()
    {
        if (!Designing) { return; }
        string? path = await PickFile("Import resource library", [ResourceForms]);
        if (path is null) { return; }
        using var input = File.OpenRead(path);
        ImportDefinitions(new DesignDocumentCodec(_registry, _assets).Read(input));
    }

    internal void ImportDefinitions(DesignDocument library)
    {
        var document = _session.Document;
        if (library.ResourceLibrary.Keys.Any(id => _session.Realization.Model.Resources.Entries.ContainsKey(id)) ||
            library.ResourceLibrary.Values.Any(item => document.Resources.ContainsKey(item.Name) ||
                _session.Realization.Model.Resources.FindResourceId(item.Name) is not null) ||
            library.Resources.Keys.Any(key => document.Resources.ContainsKey(key) || _session.Realization.Model.Resources.FindResourceId(key) is not null))
        {
            Report("Import would overwrite a resource identity or name. Resolve the conflict before importing.");
            return;
        }
        if (library.AssetLicenses.Any(entry => document.AssetLicenses.TryGetValue(entry.Key, out var existing) && existing != entry.Value))
        {
            Report("Import would overwrite an existing asset license.");
            return;
        }
        var edits = library.ResourceLibrary.Values.OrderBy(item => item.Id).Select(item => (DesignEdit)new DesignEdit.SetResourceEntry(item))
            .Concat(library.Resources.Select(entry => (DesignEdit)new DesignEdit.SetResource(entry.Key, entry.Value)))
            .Concat(library.AssetLicenses.OrderBy(entry => entry.Key).Select(entry => (DesignEdit)new DesignEdit.SetAssetLicense(entry.Key, entry.Value)))
            .ToImmutableArray();
        if (!edits.IsEmpty) { Apply(new DesignEdit.Batch("Import resource library", edits)); }
    }

    private async void RunResourceEditor(Func<Task> edit)
    {
        try { await edit(); }
        catch (Exception error) when (Recoverable(error) || error is ArithmeticException) { Report(error.Message); }
    }
}
