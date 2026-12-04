using System.Collections.Immutable;
using System.Text.Json;
using PD.Controls;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Serialization;

namespace PD.Designer.App;

internal sealed partial class DesignerWorkspace
{
    private void EditBinding()
    {
        var (node, descriptor) = SelectedDeclarationTarget();
        var codec = new ValueCodec(new BinaryAssets(), advanced: true, phaseB: true, phaseD: true);
        var properties = descriptor.Properties.Where(property => !property.Property.IsReadOnly &&
            ModelPropertyTag(codec, property.Property.ValueType) is not null).ToArray();
        if (properties.Length == 0) { throw new InvalidOperationException("This control has no supported binding properties."); }
        var features = _session.Document.Features;
        DesignBinding? original = features.Bindings.FirstOrDefault(binding => binding.TargetId == node.Element.Id);
        var select = Picker(properties.Select(property => property.DisplayName), Math.Max(0,
            Array.FindIndex(properties, property => property.Id == original?.PropertyId)));
        var source = new TextBox { Text = original?.SourceId ?? "" };
        var tag = new TextBox { Text = features.Sources.FirstOrDefault(item => item.Id == original?.SourceId)?.ValueTag ?? "" };
        var converter = new TextBox { Text = original?.ConverterId ?? "" };
        var modes = Enum.GetValues<BindingMode>();
        var triggers = Enum.GetValues<BindingUpdateTrigger>();
        var mode = Picker(modes.Select(value => value.ToString()), (int)(original?.Mode ?? BindingMode.OneWay));
        var trigger = Picker(triggers.Select(value => value.ToString()), (int)(original?.UpdateTrigger ?? BindingUpdateTrigger.PropertyChanged));
        var sample = new TextBox();
        var fallback = new TextBox();
        var nullValue = new TextBox();
        var content = Fields(("Property", select), ("Source ID", source), ("Source value tag (optional)", tag),
            ("Converter ID (optional)", converter), ("Mode", mode), ("Update trigger", trigger),
            ("Sample value as JSON", sample), ("Fallback value as JSON", fallback), ("Null substitute as JSON", nullValue));
        ShowPanel("Typed binding", new(590, 535), content, ("Apply", () => FileCommand(() =>
        {
            var property = properties[select.SelectedIndex];
            string id = source.Text.Trim();
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            string targetTag = codec.Tag(property.Property.ValueType, "$.target");
            string sourceTag = string.IsNullOrWhiteSpace(tag.Text) ? targetTag : tag.Text.Trim();
            _ = codec.ResolveTag(sourceTag, "$.source");
            var selectedMode = modes[mode.SelectedIndex];
            bool write = selectedMode is BindingMode.TwoWay or BindingMode.OneWayToSource;
            var declared = features.Sources.FirstOrDefault(item => item.Id == id);
            if (declared is not null && declared.ValueTag != sourceTag)
            {
                throw new InvalidOperationException($"Source '{id}' is already declared as '{declared.ValueTag}'.");
            }
            var sources = declared is null ? features.Sources.Add(new(id, sourceTag, write))
                : features.Sources.Replace(declared, declared with { CanWrite = declared.CanWrite || write });
            string? converterId = string.IsNullOrWhiteSpace(converter.Text) ? null : converter.Text.Trim();
            if (converterId is null && sourceTag != targetTag)
            {
                throw new InvalidOperationException("Choose a typed converter for distinct source and target types.");
            }
            var converters = features.Converters;
            if (converterId is not null && converters.All(item => item.Id != converterId))
            {
                converters = converters.Add(new(converterId, sourceTag, targetTag, write));
            }
            var prior = features.Bindings.FirstOrDefault(item => item.TargetId == node.Element.Id && item.PropertyId == property.Id);
            var declaration = new DesignBinding(node.Element.Id, property.Id, id, selectedMode, triggers[trigger.SelectedIndex],
                converterId, Parse(fallback.Text) ?? prior?.FallbackValue, Parse(nullValue.Text) ?? prior?.NullValue,
                Parse(sample.Text) ?? prior?.SampleValue);
            var bindings = features.Bindings.RemoveAll(item => item.TargetId == node.Element.Id && item.PropertyId == property.Id)
                .Add(declaration);
            SetDeclarations(features with { Sources = sources, Converters = converters, Bindings = bindings });

            DesignValue? Parse(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) { return null; }
                using var json = JsonDocument.Parse(text);
                return DesignValues.Box(property.Property.ValueType, codec.Read(property.Property.ValueType, json.RootElement, "$.value"));
            }
        })), ("Remove selected binding", () => FileCommand(() => SetDeclarations(features with
        {
            Bindings = features.Bindings.RemoveAll(item => item.TargetId == node.Element.Id &&
                item.PropertyId == properties[select.SelectedIndex].Id)
        }))), ("Cancel", null));
    }

    private void EditCommand()
    {
        var (node, descriptor) = SelectedDeclarationTarget();
        if (!typeof(ButtonBase).IsAssignableFrom(descriptor.RuntimeType))
        {
            throw new InvalidOperationException("Select a button or menu leaf.");
        }
        var features = _session.Document.Features;
        var declaration = features.Commands.FirstOrDefault(item => item.TargetId == node.Element.Id);
        var shortcut = declaration is null ? null : features.Shortcuts.FirstOrDefault(item => item.CommandId == declaration.CommandId);
        var id = new TextBox { Text = declaration?.CommandId ?? "" };
        var parameter = new TextBox { Text = declaration?.Parameter?.LiteralValue as string ?? "" };
        var key = new TextBox { Text = shortcut?.Gesture.Key.ToString() ?? "" };
        var modifiers = Picker(["None", "Ctrl", "Ctrl+Shift"], shortcut?.Gesture.Modifiers switch
        {
            KeyModifiers.Control => 1, KeyModifiers.Control | KeyModifiers.Shift => 2, _ => 0
        });
        var physical = new CheckBox { IsChecked = shortcut?.Gesture.KeyKind == ShortcutKeyKind.Physical };
        var editor = new CheckBox { IsChecked = shortcut?.AllowInTextEditor == true };
        var scope = new CheckBox();
        ShowPanel("Command and keyboard shortcut", new(540, 405),
            Fields(("Command ID", id), ("Parameter (text)", parameter), ("Shortcut key, such as F6 or R", key),
                ("Modifiers", modifiers), ("Physical key", physical), ("Available in text editors", editor),
                ("Limit shortcut to selected control", scope)),
            ("Apply", () => FileCommand(() =>
            {
                string commandId = id.Text.Trim();
                ArgumentException.ThrowIfNullOrWhiteSpace(commandId);
                var value = parameter.Text.Length == 0 ? null : new DesignLiteral<string>(parameter.Text);
                var shortcuts = features.Shortcuts.RemoveAll(item => item == shortcut);
                if (!string.IsNullOrWhiteSpace(key.Text))
                {
                    if (!Enum.TryParse<Key>(key.Text.Trim(), ignoreCase: true, out Key selected))
                    {
                        throw new InvalidOperationException("Enter a supported shortcut key.");
                    }
                    var flags = modifiers.SelectedIndex switch { 1 => KeyModifiers.Control, 2 => KeyModifiers.Control | KeyModifiers.Shift, _ => KeyModifiers.None };
                    shortcuts = shortcuts.Add(new(scope.IsChecked ? node.Element.Id : null, commandId,
                        new(selected, flags, physical.IsChecked ? ShortcutKeyKind.Physical : ShortcutKeyKind.Logical),
                        value, AllowInTextEditor: editor.IsChecked));
                }
                SetDeclarations(features with
                {
                    Commands = features.Commands.RemoveAll(item => item.TargetId == node.Element.Id)
                        .Add(new(node.Element.Id, commandId, value)),
                    Shortcuts = shortcuts
                });
            })), ("Remove command", () => FileCommand(() => SetDeclarations(features with
            {
                Commands = features.Commands.RemoveAll(item => item.TargetId == node.Element.Id)
            }))), ("Cancel", null));
    }

    private void EditTransition()
    {
        var (node, descriptor) = SelectedDeclarationTarget();
        var properties = descriptor.Properties.Where(item => item.Property.IsAnimatable).ToArray();
        if (properties.Length == 0) { throw new InvalidOperationException("This control has no animatable properties."); }
        var features = _session.Document.Features;
        var original = features.Transitions.FirstOrDefault(item => item.TargetId == node.Element.Id);
        var property = Picker(properties.Select(item => item.DisplayName), Math.Max(0,
            Array.FindIndex(properties, item => item.Id == original?.PropertyId)));
        var kinds = Enum.GetValues<EasingKind>().Where(kind => kind != EasingKind.Custom).ToArray();
        var easing = Picker(kinds.Select(value => value.ToString()), (int)(original?.Options.Easing?.Kind ?? EasingKind.Cubic));
        var direction = Picker(Enum.GetNames<EasingDirection>(), (int)(original?.Options.Easing?.Direction ?? EasingDirection.InOut));
        var duration = new NumericUpDown();
        duration.SetRange(1, 60000);
        duration.Value = original?.Options.Duration.TotalMilliseconds ?? 220;
        var states = Enum.GetValues<TransitionTriggers>();
        var state = Picker(states.Select(item => item.ToString()));
        var graph = new GraphEditor { Height = 150 };
        void Preview()
        {
            graph.Series = [new ScalarGraphSeries("easing", Function(), new(new SolidBrush(new(43, 113, 180)), new(0.008)))];
        }
        EasingFunction Function() => new(kinds[easing.SelectedIndex], (EasingDirection)direction.SelectedIndex);
        easing.SelectionChanged += (_, _) => Preview();
        direction.SelectionChanged += (_, _) => Preview();
        Preview();
        ShowPanel("Property transition", new(580, 530), Fields(("Property", property), ("State", state),
            ("Duration in milliseconds", duration), ("Easing", easing), ("Direction", direction), ("Easing preview", graph)),
            ("Apply", () => FileCommand(() =>
            {
                if (!duration.CommitEdit()) { throw new InvalidOperationException("Enter a valid duration."); }
                string id = properties[property.SelectedIndex].Id;
                SetDeclarations(features with
                {
                    Transitions = features.Transitions.RemoveAll(item => item.TargetId == node.Element.Id && item.PropertyId == id)
                        .Add(new(node.Element.Id, id, new(TimeSpan.FromMilliseconds(duration.Value), states[state.SelectedIndex])
                        { Easing = Function() }))
                });
            })), ("Cancel", null));
    }

    private void EditWindowBehavior()
    {
        var features = _session.Document.Features;
        var placement = Picker(Enum.GetNames<WindowStartupPlacement>(), (int)features.StartupPlacement);
        var icons = _session.Document.ResourceLibrary.Values.Where(item => item.Kind == DesignResourceKind.RasterImage)
            .OrderBy(item => item.Name, StringComparer.Ordinal).ToArray();
        var icon = Picker(new[] { "Default" }.Concat(icons.Select(item => item.Name)), Math.Max(0,
            1 + Array.FindIndex(icons, item => item.Id == features.IconResourceId)));
        var project = _applicationProject;
        Guid active = _session.Document.Id;
        var form = project?.Manifest.Forms.FirstOrDefault(item => item.FormId == active);
        var possibleOwners = project?.Manifest.Forms.Where(item => item.FormId != active).ToArray() ?? [];
        var kind = Picker(Enum.GetNames<DesignWindowKind>(), (int)(form?.WindowKind ?? DesignWindowKind.Independent));
        var owner = Picker(new[] { "None" }.Concat(possibleOwners.Select(item => item.DisplayName)), Math.Max(0,
            1 + Array.FindIndex(possibleOwners, item => item.FormId == form?.OwnerFormId)));
        var fields = form is null ? Fields(("Startup placement", placement), ("Window icon", icon))
            : Fields(("Startup placement", placement), ("Window icon", icon), ("Window kind", kind), ("Owner form", owner));
        ShowPanel("Window behavior", new(465, form is null ? 220 : 310), fields,
            ("Apply", () => FileCommand(() =>
            {
                DesignProjectDocument? updated = null;
                if (project is not null && form is not null)
                {
                    var behavior = (DesignWindowKind)kind.SelectedIndex;
                    Guid? ownerId = behavior == DesignWindowKind.Independent || owner.SelectedIndex <= 0
                        ? null : possibleOwners[owner.SelectedIndex - 1].FormId;
                    updated = project.Manifest with
                    {
                        Forms = project.Manifest.Forms.Replace(form, form with { WindowKind = behavior, OwnerFormId = ownerId })
                    };
                    DesignProjectCodec.Validate(updated);
                }
                SetDeclarations(features with
                {
                    StartupPlacement = (WindowStartupPlacement)placement.SelectedIndex,
                    IconResourceId = icon.SelectedIndex <= 0 ? null : icons[icon.SelectedIndex - 1].Id
                });
                if (updated is not null) { project!.Manifest = updated; }
            })), ("Cancel", null));
    }

    private void EditCaptionAction()
    {
        var (node, descriptor) = SelectedDeclarationTarget();
        if (!typeof(ButtonBase).IsAssignableFrom(descriptor.RuntimeType)) { throw new InvalidOperationException("Select a caption button."); }
        var features = _session.Document.Features;
        var actions = Enum.GetValues<WindowCaptionAction>();
        var choice = Picker(new[] { "None" }.Concat(actions.Select(action => action.ToString())));
        ShowPanel("Caption action", new(460, 135), choice, ("Apply", () => FileCommand(() =>
        {
            var entries = features.CaptionButtons.RemoveAll(item => item.TargetId == node.Element.Id);
            if (choice.SelectedIndex > 0) { entries = entries.Add(new(node.Element.Id, actions[choice.SelectedIndex - 1])); }
            SetDeclarations(features with { CaptionButtons = entries });
        })), ("Cancel", null));
    }

    private void EditInspectionSource()
    {
        var (node, descriptor) = SelectedDeclarationTarget();
        if (descriptor.RuntimeType != typeof(PropertyGrid)) { throw new InvalidOperationException("Select a PropertyGrid."); }
        var features = _session.Document.Features;
        var original = features.Inspections.FirstOrDefault(item => item.TargetId == node.Element.Id);
        var sourceId = new TextBox { Text = original?.SourceId ?? "" };
        var rows = new TextBox { IsMultiline = true, Height = 135, Text = original is null ? "" :
            string.Join("\n", original.SampleRows.Select(row => $"{row.Id}|{row.Label}|{row.SampleValue.LiteralValue}")) };
        ShowPanel("Inspection source", new(525, 294), Fields(("Source ID", sourceId), ("Sample rows (ID|Label|Value)", rows)),
            ("Apply", () => FileCommand(() =>
            {
                string id = sourceId.Text.Trim();
                ArgumentException.ThrowIfNullOrWhiteSpace(id);
                var samples = rows.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
                {
                    string[] values = line.Split('|', 3);
                    if (values.Length != 3) { throw new InvalidOperationException("Use ID|Label|Value for each sample row."); }
                    return new DesignInspectionRow(values[0], values[1], new DesignLiteral<string>(values[2]));
                }).ToImmutableArray();
                SetDeclarations(features with
                {
                    Inspections = features.Inspections.RemoveAll(item => item.TargetId == node.Element.Id)
                        .Add(new(node.Element.Id, id, samples))
                });
            })), ("Cancel", null));
    }

    private void EditWorkspaceLayout()
    {
        var (node, _) = SelectedDeclarationTarget();
        if (_session.Realization.Visuals[node.Element.Id] is not WorkspaceHost { Layout: { } layout } source)
        {
            throw new InvalidOperationException("Select a WorkspaceHost.");
        }
        var preview = new WorkspaceHost();
        preview.SetWorkspace([.. source.Panes.Select(pane => new DockPane(pane.Role,
            new TabItem(pane.Tab.Id, pane.Tab.Header, Label(pane.Tab.Header)) { IsClosable = pane.Tab.IsClosable }))], layout);
        var features = _session.Document.Features;
        ShowPanel("Workspace layout", new(760, 480), preview, ("Apply layout", () => FileCommand(() =>
            SetDeclarations(features with
            {
                Workspaces = features.Workspaces.RemoveAll(item => item.TargetId == node.Element.Id)
                    .Add(new(node.Element.Id, preview.Layout!))
            }))), ("Cancel", null));
    }

    private void EditMenuTree()
    {
        var (selected, descriptor) = SelectedDeclarationTarget();
        if (descriptor.RuntimeType is not { } type ||
            type != typeof(MenuBar) && type != typeof(ContextMenu) && type != typeof(MenuItem))
        {
            throw new InvalidOperationException("Select a MenuBar, ContextMenu, or MenuItem.");
        }
        Guid root = selected.Element.Id;
        while (_session.Realization.Model.Get(root).Edge is { SlotId: "items" } &&
            _session.Realization.Model.Nodes.TryGetValue(_session.Realization.Model.Get(root).ParentId, out var parent) &&
            parent.Element.TypeId is "pd.menu-bar" or "pd.menu-item" or "pd.context-menu")
        {
            root = parent.Element.Id;
        }
        var tree = new TreeView { AccessibleName = "Authored menu tree" };
        var panel = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Height = 34 };
        Dock(panel, DockSide.Bottom, actions);
        panel.AddChild(tree);
        Add("Add item", () => AddEntry(MenuItemKind.Command));
        Add("Separator", () => AddEntry(MenuItemKind.Separator));
        Add("Up", () => Move(-1));
        Add("Down", () => Move(1));
        Add("Indent", Indent);
        Add("Outdent", Outdent);
        Add("Remove", () =>
        {
            Guid id = Picked();
            if (id != root) { Apply(new DesignEdit.Delete([id]), root); }
        });
        Refresh(selected.Element.Id);
        ShowPanel("Menu tree", new(680, 410), panel, ("Inspect selected item", () => FileCommand(() =>
        {
            _session.TrySelect([Picked()]);
        })), ("Close", null));

        void Add(string text, Action run) => actions.AddChild(ActionButton(text, new(() =>
        {
            try { run(); }
            catch (Exception error) when (IsFileFailure(error) || error is DesignRejection) { Report(error.Message); }
        })));

        Guid Picked() => Guid.TryParseExact(tree.SelectedId, "N", out Guid id) ? id : root;
        DesignNode Node(Guid id) => _session.Realization.Model.Get(id);
        DesignChild[] Children(Guid id) => Node(id).Element.Children.Where(child => child.SlotId == "items").ToArray();

        void AddEntry(MenuItemKind kind)
        {
            Guid id = Picked();
            if (kind == MenuItemKind.Separator && id != root) { id = Node(id).ParentId; }
            Apply(new DesignEdit.Place("pd.menu-item", new(id, "items", Children(id).Length),
                BuiltInDesignControls.Values(("header", new DesignLiteral<string>(kind == MenuItemKind.Separator ? "" : "Menu item")),
                    ("kind", new DesignLiteral<MenuItemKind>(kind)))), null);
        }

        void Move(int delta)
        {
            Guid id = Picked();
            if (id == root) { return; }
            Guid parent = Node(id).ParentId;
            var siblings = Children(parent);
            int index = Array.FindIndex(siblings, child => child.Element.Id == id) + delta;
            if (index >= 0 && index < siblings.Length)
            {
                Apply(new DesignEdit.MoveTo(id, new(parent, "items", index)), id);
            }
        }

        void Indent()
        {
            Guid id = Picked();
            if (id == root) { return; }
            var siblings = Children(Node(id).ParentId);
            int index = Array.FindIndex(siblings, child => child.Element.Id == id);
            if (index <= 0) { return; }
            Guid parent = siblings[index - 1].Element.Id;
            Apply(new DesignEdit.MoveTo(id, new(parent, "items", Children(parent).Length)), id);
        }

        void Outdent()
        {
            Guid id = Picked();
            if (id == root || Node(id).ParentId == root) { return; }
            Guid current = Node(id).ParentId;
            Guid parent = Node(current).ParentId;
            int position = Array.FindIndex(Children(parent), child => child.Element.Id == current) + 1;
            Apply(new DesignEdit.MoveTo(id, new(parent, "items", position)), id);
        }

        void Apply(DesignEdit edit, Guid? selection)
        {
            if (!_session.TryApply(edit, out string? error) && error is not null) { throw new IOException(error); }
            Refresh(selection ?? _session.SelectedIds.FirstOrDefault());
        }

        void Refresh(Guid selection)
        {
            tree.Items = [Row(root)];
            tree.SelectedId = (selection == Guid.Empty ? root : selection).ToString("N");
        }

        TreeItem Row(Guid id)
        {
            var item = Node(id).Element;
            string title = DesignApplicationFeatures.Read(item.Properties, "kind", MenuItemKind.Command) == MenuItemKind.Separator
                ? "Separator" : DesignApplicationFeatures.Read(item.Properties, "header", _registry.Get(item.TypeId).DisplayName);
            return new(id.ToString("N"), title, [.. Children(id).Select(child => Row(child.Element.Id))]);
        }
    }

    private void EditSampleTree()
    {
        var (node, descriptor) = SelectedDeclarationTarget();
        if (descriptor.RuntimeType != typeof(TreeView)) { throw new InvalidOperationException("Select a TreeView."); }
        var features = _session.Document.Features;
        var previous = features.Trees.FirstOrDefault(item => item.TargetId == node.Element.Id);
        var rows = new TextBox { IsMultiline = true, Height = 245,
            Text = previous is null ? "" : string.Join("\n", Lines(previous.Roots, 0)) };
        ShowPanel("Sample tree", new(520, 345), Fields(("Items (indent children with two spaces)", rows)),
            ("Apply", () => FileCommand(() =>
            {
                string[] lines = rows.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                int cursor = 0;
                var roots = Parse(0, previous?.Roots ?? []);
                if (cursor != lines.Length) { throw new InvalidOperationException("Indent children by exactly two spaces."); }
                SetDeclarations(features with
                {
                    Trees = features.Trees.RemoveAll(item => item.TargetId == node.Element.Id).Add(new(node.Element.Id, roots))
                });

                ImmutableArray<DesignTreeItem> Parse(int indent, ImmutableArray<DesignTreeItem> old)
                {
                    if (indent > 126) { throw new InvalidOperationException("The sample tree is nested too deeply."); }
                    var items = ImmutableArray.CreateBuilder<DesignTreeItem>();
                    while (cursor < lines.Length && lines[cursor].Length - lines[cursor].TrimStart(' ').Length == indent)
                    {
                        string text = lines[cursor++].Trim();
                        var match = old.FirstOrDefault(item => item.Text == text && !items.Any(next => next.Id == item.Id));
                        items.Add(new(match?.Id ?? Guid.NewGuid().ToString("N"), text, Parse(indent + 2, match?.Children ?? []),
                            match?.IconResourceId));
                    }
                    return items.ToImmutable();
                }
            })), ("Cancel", null));

        static IEnumerable<string> Lines(ImmutableArray<DesignTreeItem> items, int depth)
        {
            foreach (var item in items)
            {
                yield return new string(' ', depth * 2) + item.Text;
                foreach (var line in Lines(item.Children, depth + 1)) { yield return line; }
            }
        }
    }

    private (DesignNode Node, DesignControlDescriptor Descriptor) SelectedDeclarationTarget()
    {
        if (!Designing || _session.SelectedIds.Length != 1)
        {
            throw new InvalidOperationException("Select one authored control in Design mode.");
        }
        var node = _session.Realization.Model.Get(_session.SelectedIds[0]);
        return (node, _registry.Get(node.Element.TypeId));
    }

    private void SetDeclarations(DesignFormFeatures features)
    {
        if (!_session.TryApply(new DesignEdit.SetFormFeatures(features), out string? error) && error is not null)
        {
            throw new InvalidOperationException(error);
        }
    }

    private static ComboBox Picker(IEnumerable<string> values, int selected = 0) =>
        new() { Items = [.. values.Select(value => new SelectionItem(value))], SelectedIndex = selected };

    private static StackPanel Fields(params (string Label, LayoutElement Editor)[] entries)
    {
        var form = new StackPanel { Spacing = 5 };
        foreach (var (label, editor) in entries)
        {
            if (editor is Control control && control.AccessibleName is null) { control.AccessibleName = label; }
            form.AddChild(Label(label));
            form.AddChild(editor);
        }
        return form;
    }

    private static string? ModelPropertyTag(ValueCodec codec, Type type)
    {
        try { return codec.Tag(type, "$.property"); }
        catch (DesignAuthoringException) { return null; }
    }
}
