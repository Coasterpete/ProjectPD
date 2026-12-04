using System.Collections.Immutable;
using System.Globalization;
using PD.Controls;
using PD.Core;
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
    private void OpenAppearanceWorkspace(DesignResource entry)
    {
        var draft = (DesignAppearance)entry.Value.LiteralValue!;
        var layout = new DockPanel();
        var options = new StackPanel { Spacing = 5 };
        var preview = new StackPanel { Spacing = 8, Padding = new(20) };
        var status = new TextBlock { Wrap = TextWrap.Word };
        Dock(layout, DockSide.Left, new ScrollViewer { Content = options, Width = 370,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Dock(layout, DockSide.Bottom, status);
        layout.AddChild(preview);
        int activations = 0;
        var count = Label("Activations: 0");
        var sample = new Button { Content = Label("Preview button"), Width = 210, Height = 52, AccessibleName = "Appearance preview button" };
        var small = new ToggleButton { Content = Label("Preview toggle"), Width = 125, Height = 33 };
        var matched = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        var modes = new (string Name, StyleStates? States)[]
        {
            ("Interactive", null), ("Normal", StyleStates.None), ("Hovered", StyleStates.Hovered),
            ("Pressed", StyleStates.Pressed), ("Focused", StyleStates.Focused), ("Disabled", StyleStates.Disabled),
            ("Checked", StyleStates.Checked), ("Selected", StyleStates.Selected)
        };
        var mode = new ComboBox { Items = [.. modes.Select(item => new SelectionItem(item.Name))], SelectedIndex = 0,
            AccessibleName = "Appearance preview state" };
        var bounds = new ToggleButton { Content = Label("Show bounds"), AccessibleName = "Show preview bounds" };
        bounds.CheckedChanged += (_, _) => UpdatePreviewMode();
        var sampleWidth = Field("Preview width", "210");
        var sampleHeight = Field("Preview height", "52");
        var contentAlignment = EnumChoices(LayoutAlignment.Start);
        var artEntries = _session.Document.ResourceLibrary.Values.Where(resource =>
            resource.Kind is DesignResourceKind.VectorArtwork or DesignResourceKind.Icon)
            .OrderBy(resource => resource.Name, StringComparer.Ordinal).ToArray();
        var art = new ComboBox { Items = [new("None"), .. artEntries.Select(resource => new SelectionItem(resource.Name))],
            SelectedIndex = 0, AccessibleName = "Vector artwork" };
        sample.AddHandler(ButtonBase.ActivatedEvent, (_, _) => count.Text = $"Activations: {++activations}");
        small.AddHandler(ButtonBase.ActivatedEvent, (_, _) => count.Text = $"Activations: {++activations}");
        preview.AddChild(sample); preview.AddChild(small); preview.AddChild(count);
        preview.AddChild(matched);
        preview.AddChild(mode);
        preview.AddChild(bounds);
        var boundsLegend = Label("Bounds colors: interactive blue, content green, target orange, artwork viewport purple.");
        boundsLegend.Wrap = TextWrap.Word;
        preview.AddChild(boundsLegend);
        preview.AddChild(Label("Sample width"));
        preview.AddChild(sampleWidth);
        preview.AddChild(Label("Sample height"));
        preview.AddChild(sampleHeight);
        preview.AddChild(ActionButton("Resize sample", new(() => RunAuthoring(ResizeSample, status))));
        preview.AddChild(Label("Preview content alignment"));
        preview.AddChild(contentAlignment.Control);
        preview.AddChild(Toggle("Disable sample buttons", false, disabled => sample.IsEnabled = small.IsEnabled = !disabled));
        mode.SelectionChanged += (_, _) => UpdatePreviewMode();
        contentAlignment.Control.SelectionChanged += (_, _) =>
        {
            if (sample.Content is LayoutElement content) { content.HorizontalAlignment = contentAlignment.Selected(); }
            if (small.Content is LayoutElement toggleContent) { toggleContent.HorizontalAlignment = contentAlignment.Selected(); }
        };
        foreach (Control control in new Control[] { sample, small })
        {
            control.PropertyChanged += (_, _) => UpdatePreviewSummary();
            control.AddHandler(InputEvents.PointerEntered, (_, _) => UpdatePreviewSummary());
            control.AddHandler(InputEvents.PointerExited, (_, _) => UpdatePreviewSummary());
        }

        var variant = new ComboBox { AccessibleName = "Appearance state variant" };
        var layer = new ComboBox { AccessibleName = "Appearance layer" };
        var required = Field("Required states", "None");
        var excluded = Field("Excluded states", "None");
        var slot = EnumChoices(AppearanceSlot.Background);
        var target = EnumChoices(AppearanceTarget.ControlBounds);
        var scale = EnumChoices(AppearanceScale.Stretch);
        var horizontal = EnumChoices(LayoutAlignment.Center);
        var vertical = EnumChoices(LayoutAlignment.Center);
        var insets = Field("Content insets", Csv(draft.ContentInsets.Left, draft.ContentInsets.Top, draft.ContentInsets.Right, draft.ContentInsets.Bottom));
        var replaceBackground = Toggle("Replace default background", draft.ReplaceDefaultBackground, _ => { });
        var replaceFocus = Toggle("Replace default focus ring", draft.ReplaceDefaultFocus, _ => { });
        var clip = Toggle("Clip layer to target", true, _ => { });
        AddField("Variant in paint priority order", variant);
        AddField("Required state flags, comma separated", required);
        AddField("Excluded state flags, comma separated", excluded);
        options.AddChild(Commands(("Add variant", () => Variants(false)), ("Update flags", () => Variants(true)),
            ("Move later", () => MoveVariant(1)), ("Remove", RemoveVariant)));
        AddField("Layer in drawing order", layer);
        AddField("Vector artwork", art);
        AddField("Layer", slot.Control);
        AddField("Coordinates", target.Control);
        AddField("Scaling", scale.Control);
        AddField("Horizontal anchor", horizontal.Control);
        AddField("Vertical anchor", vertical.Control);
        options.AddChild(clip);
        options.AddChild(Commands(("Add layer", () => Layers(false)), ("Replace", () => Layers(true)), ("Remove", RemoveLayer)));
        AddField("Insets (left, top, right, bottom)", insets);
        options.AddChild(replaceBackground); options.AddChild(replaceFocus);
        options.AddChild(ActionButton("Preview layout settings", new(() => RunAuthoring(RefreshPreview, status))));
        variant.SelectionChanged += (_, _) => LoadVariant();
        layer.SelectionChanged += (_, _) => LoadLayer();
        LoadChoices(0);
        RunAuthoring(RefreshPreview, status);
        ShowPanel("Control appearance — " + entry.Name, new(860, 705), layout,
            ("Save", () => Save(false)), ("Save and apply", () => Save(true)), ("Cancel", null));

        void AddField(string label, LayoutElement element) { options.AddChild(Label(label)); options.AddChild(element); }

        DesignAppearance Reading()
        {
            double[] values = Numbers(insets.Text, 4);
            return draft with
            {
                ContentInsets = new(values[0], values[1], values[2], values[3]),
                ReplaceDefaultBackground = replaceBackground.IsChecked, ReplaceDefaultFocus = replaceFocus.IsChecked
            };
        }

        void RefreshPreview()
        {
            var candidate = entry with { Value = new DesignLiteral<DesignAppearance>(Reading()) };
            var resource = (ControlTemplate)ResolveDraft(candidate);
            sample.Template = small.Template = resource;
            UpdatePreviewMode();
            status.Text = "Later matching variants take priority.";
        }

        void ResizeSample()
        {
            double width = ReadNumber(sampleWidth.Text), height = ReadNumber(sampleHeight.Text);
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Preview dimensions must be positive.");
            }
            sample.Width = width;
            sample.Height = height;
        }

        void UpdatePreviewMode()
        {
            var states = modes[Math.Max(0, mode.SelectedIndex)].States;
            sample.SetAppearancePreview(states, bounds.IsChecked);
            small.SetAppearancePreview(states, bounds.IsChecked);
            UpdatePreviewSummary();
        }

        void UpdatePreviewSummary()
        {
            matched.Text = $"Button: {Describe(sample)} · Toggle: {Describe(small)}";
            static string Describe(Control control) => control.MatchedAppearanceVariant is int index && index >= 0
                ? $"variant {index + 1}" : "default chrome";
        }

        void LoadChoices(int index)
        {
            variant.Items = [.. draft.Variants.Select(item => new SelectionItem($"{item.Required} / excludes {item.Excluded}"))];
            variant.SelectedIndex = draft.Variants.IsEmpty ? -1 : Math.Clamp(index, 0, draft.Variants.Length - 1);
            LoadVariant();
        }

        void LoadVariant()
        {
            var current = variant.SelectedIndex;
            if (current < 0 || current >= draft.Variants.Length)
            {
                layer.Items = [];
                art.SelectedIndex = 0;
                return;
            }
            var item = draft.Variants[current];
            required.Text = item.Required.ToString();
            excluded.Text = item.Excluded.ToString();
            layer.Items = [.. item.Layers.Select(value => new SelectionItem($"{value.Slot} · {value.Scale}"))];
            layer.SelectedIndex = item.Layers.IsEmpty ? -1 : 0;
            LoadLayer();
        }

        void LoadLayer()
        {
            int variantIndex = variant.SelectedIndex;
            int layerIndex = layer.SelectedIndex;
            if ((uint)variantIndex >= (uint)draft.Variants.Length ||
                (uint)layerIndex >= (uint)draft.Variants[variantIndex].Layers.Length) { return; }
            DesignAppearanceLayer selected = draft.Variants[variantIndex].Layers[layerIndex];
            art.SelectedIndex = selected.Artwork is DesignResourceIdReference reference
                ? Array.FindIndex(artEntries, item => item.Id == reference.Id) + 1 : 0;
            slot.Control.SelectedIndex = Array.IndexOf(Enum.GetValues<AppearanceSlot>(), selected.Slot);
            target.Control.SelectedIndex = Array.IndexOf(Enum.GetValues<AppearanceTarget>(), selected.Target);
            scale.Control.SelectedIndex = Array.IndexOf(Enum.GetValues<AppearanceScale>(), selected.Scale);
            horizontal.Control.SelectedIndex = Array.IndexOf(Enum.GetValues<LayoutAlignment>(), selected.HorizontalAnchor);
            vertical.Control.SelectedIndex = Array.IndexOf(Enum.GetValues<LayoutAlignment>(), selected.VerticalAnchor);
            clip.IsChecked = selected.ClipToTarget;
        }

        void Variants(bool update) => RunAuthoring(() =>
        {
            int index = variant.SelectedIndex;
            var layers = update && index >= 0 ? draft.Variants[index].Layers : [];
            var next = new DesignAppearanceVariant(ReadStates(required.Text), ReadStates(excluded.Text), layers);
            var values = update && index >= 0 ? draft.Variants.SetItem(index, next) : draft.Variants.Add(next);
            TryDraft(draft with { Variants = values }, update ? index : values.Length - 1);
        }, status);

        void MoveVariant(int direction) => RunAuthoring(() =>
        {
            int start = variant.SelectedIndex, end = start + direction;
            if (start < 0 || end < 0 || end >= draft.Variants.Length) { return; }
            TryDraft(draft with { Variants = draft.Variants.RemoveAt(start).Insert(end, draft.Variants[start]) }, end);
        }, status);

        void RemoveVariant() => RunAuthoring(() =>
        {
            int index = variant.SelectedIndex;
            if (index >= 0) { TryDraft(draft with { Variants = draft.Variants.RemoveAt(index) }, index); }
        }, status);

        void Layers(bool replace) => RunAuthoring(() =>
        {
            int index = variant.SelectedIndex;
            int previous = layer.SelectedIndex;
            if (index < 0 || art.SelectedIndex <= 0 || replace && previous < 0)
            {
                throw new InvalidOperationException("Select an existing layer to replace it, or choose artwork and add a layer.");
            }
            var item = draft.Variants[index];
            var added = new DesignAppearanceLayer(slot.Selected(), new DesignResourceIdReference(artEntries[art.SelectedIndex - 1].Id),
                target.Selected(), scale.Selected(),
                horizontal.Selected(), vertical.Selected(), clip.IsChecked);
            var layers = replace && previous >= 0 ? item.Layers.SetItem(previous, added) : item.Layers.Add(added);
            TryDraft(draft with { Variants = draft.Variants.SetItem(index, item with { Layers = layers }) }, index);
            layer.SelectedIndex = replace && previous >= 0 ? previous : layers.Length - 1;
        }, status);

        void RemoveLayer() => RunAuthoring(() =>
        {
            int index = variant.SelectedIndex, at = layer.SelectedIndex;
            if (index < 0 || at < 0) { return; }
            var item = draft.Variants[index];
            TryDraft(draft with { Variants = draft.Variants.SetItem(index, item with { Layers = item.Layers.RemoveAt(at) }) }, index);
        }, status);

        void TryDraft(DesignAppearance next, int index)
        {
            var previous = draft;
            draft = next;
            try { RefreshPreview(); }
            catch { draft = previous; throw; }
            LoadChoices(index);
        }

        void Save(bool apply) => RunAuthoring(() =>
        {
            var result = entry with { Value = new DesignLiteral<DesignAppearance>(Reading()) };
            var save = new DesignEdit.SetResourceEntry(result);
            if (!apply) { Apply(save); return; }
            var targets = ResourceAssignmentEdits(result);
            if (targets.IsEmpty) { Report("Select a compatible control before using Save and apply."); return; }
            Apply(new DesignEdit.Batch("Save and apply appearance", [save, .. targets]));
        });
    }

    private void OpenThemeWorkspace(DesignResource entry)
    {
        if (entry.Value.LiteralValue is DesignStyle style) { OpenStyleEditor(entry, style); return; }

        var draft = (DesignTheme)entry.Value.LiteralValue!;
        var fields = new StackPanel { Spacing = 6, Width = 380 };
        var preview = new StackPanel { Spacing = 7, Padding = new(15) };
        var layout = new DockPanel();
        Dock(layout, DockSide.Left, fields);
        var previewSurface = new Border { Child = preview };
        layout.AddChild(previewSurface);
        preview.AddChild(new Button { Content = Label("Preview button"), Height = 38 });
        preview.AddChild(new ToggleButton { Content = Label("Toggle"), Height = 38 });
        preview.AddChild(new TextBox { Text = "Sample text", Height = 32 });
        preview.AddChild(new TextBlock { Text = "Typography preview" });
        var status = new TextBlock { Wrap = TextWrap.Word };
        preview.AddChild(status);
        var palette = new ListBox { Height = 122, AccessibleName = "Theme palette" };
        var styles = new ListBox { Height = 161, AccessibleName = "Theme style cascade" };
        var addPalette = ResourceChoices(resource => resource.Kind is not
            (DesignResourceKind.Style or DesignResourceKind.Theme or DesignResourceKind.Graph or DesignResourceKind.Timeline));
        var addStyle = ResourceChoices(resource => resource.Kind == DesignResourceKind.Style);
        var foundation = new ComboBox { AccessibleName = "Application reference theme",
            Items = [new("Custom theme"), new("Light reference"), new("Dark reference")],
            SelectedIndex = draft.ReferenceDark is bool dark ? dark ? 2 : 1 : 0 };
        foundation.SelectionChanged += (_, e) => Change(draft with
            { ReferenceDark = e.NewValue == 0 ? null : e.NewValue == 2 });
        fields.AddChild(Label("Base appearance"));
        fields.AddChild(foundation);
        fields.AddChild(Label("Palette resources"));
        fields.AddChild(addPalette.Control);
        fields.AddChild(palette);
        fields.AddChild(Commands(("Add palette entry", () =>
        {
            if (addPalette.Selected() is Guid id && !draft.PaletteIds.Contains(id)) { Change(draft with { PaletteIds = draft.PaletteIds.Add(id) }); }
        }), ("Remove", () =>
        {
            if (palette.SelectedIndex >= 0) { Change(draft with { PaletteIds = draft.PaletteIds.RemoveAt(palette.SelectedIndex) }); }
        })));
        fields.AddChild(Label("Ordered styles"));
        fields.AddChild(addStyle.Control);
        fields.AddChild(styles);
        fields.AddChild(Commands(("Add style", () =>
        {
            if (addStyle.Selected() is Guid id && !draft.StyleIds.Contains(id)) { Change(draft with { StyleIds = draft.StyleIds.Add(id) }); }
        }), ("Remove", () =>
        {
            if (styles.SelectedIndex >= 0) { Change(draft with { StyleIds = draft.StyleIds.RemoveAt(styles.SelectedIndex) }); }
        }), ("Earlier", () => Move(-1)), ("Later", () => Move(1))));
        Change(draft);
        ShowPanel("Theme — " + entry.Name, new(885, 530), layout, ("Save", () => Save(false)),
            ("Apply theme", () => Save(true)), ("Cancel", null));

        void Move(int direction)
        {
            int from = styles.SelectedIndex, to = from + direction;
            if (from < 0 || to < 0 || to >= draft.StyleIds.Length) { return; }
            Change(draft with { StyleIds = draft.StyleIds.RemoveAt(from).Insert(to, draft.StyleIds[from]) });
            styles.SelectedIndex = to;
        }

        void Change(DesignTheme next) => RunAuthoring(() =>
        {
            var theme = (ControlTheme)ResolveDraft(entry with { Value = new DesignLiteral<DesignTheme>(next) });
            Styling.SetTheme(preview, theme);
            previewSurface.Background = theme.Resources.TryGet(ReferenceControlThemes.Window, out var brush) ? brush : null;
            draft = next;
            palette.Items = [.. draft.PaletteIds.Select(id => new SelectionItem(_session.Document.ResourceLibrary[id].Name))];
            styles.Items = [.. draft.StyleIds.Select(id => new SelectionItem(_session.Document.ResourceLibrary[id].Name))];
            status.Text = "Changes update this preview until the theme is saved or applied.";
        }, status);

        void Save(bool apply)
        {
            var edit = new DesignEdit.SetResourceEntry(entry with { Value = new DesignLiteral<DesignTheme>(draft) });
            Apply(apply ? new DesignEdit.Batch("Save and apply theme", [edit, new DesignEdit.SetTheme(entry.Id)]) : edit);
        }
    }

    private void OpenStyleEditor(DesignResource entry, DesignStyle draft)
    {
        var panel = new StackPanel { Spacing = 5 };
        var options = _registry.Search().Select(item => (Id: item.TypeId, Text: item.DisplayName))
            .Append((Id: "pd.menu-item", Text: "MenuItem")).ToArray();
        var target = new ComboBox { Items = [.. options.Select(item => new SelectionItem(item.Text))],
            SelectedIndex = Math.Max(0, Array.FindIndex(options, item => item.Id == draft.TargetTypeId)) };
        var styleClass = Editor("Optional style class", draft.StyleClass ?? "", panel);
        var required = Editor("Required state flags", draft.Required.ToString(), panel);
        var excluded = Editor("Excluded state flags", draft.Excluded.ToString(), panel);
        var properties = new ComboBox { AccessibleName = "Styleable property" };
        var references = ResourceChoices(resource => resource.Kind is not
            (DesignResourceKind.Style or DesignResourceKind.Theme or DesignResourceKind.Graph or DesignResourceKind.Timeline));
        var value = Field("Typed literal or null");
        var setters = new ListBox { Height = 118, AccessibleName = "Authored style setters" };
        var status = new TextBlock { Wrap = TextWrap.WordOrGrapheme };
        DesignPropertyDescriptor[] applicable = [];

        panel.AddChild(Label("Control selector")); panel.AddChild(target);
        panel.AddChild(Label("Property")); panel.AddChild(properties);
        panel.AddChild(Label("Value resource")); panel.AddChild(references.Control);
        panel.AddChild(Label("Or local typed value (for example 3, null, #2067B1)")); panel.AddChild(value);
        panel.AddChild(setters);
        panel.AddChild(Commands(("Set property", Add), ("Remove setter", Remove)));
        panel.AddChild(status);
        target.SelectionChanged += (_, _) => RefreshProperties();
        RefreshProperties();
        RefreshSetters();
        ShowPanel("Style — " + entry.Name, new(700, 645), new ScrollViewer { Content = panel },
            ("Save", () => RunAuthoring(() => Apply(new DesignEdit.SetResourceEntry(entry with
            {
                Value = new DesignLiteral<DesignStyle>(ReadSettings())
            })))), ("Cancel", null));

        void RefreshProperties()
        {
            string id = options[Math.Max(0, target.SelectedIndex)].Id;
            var candidates = id == "pd.menu-item" ? _registry.Get("pd.button").Properties.Concat(
                [new("header", "Header", MenuItem.HeaderProperty), new("icon", "Icon", MenuItem.IconProperty)])
                : _registry.Get(id).Properties;
            applicable = candidates.Where(item => (item.Property.ValueOptions & PropertyValueOptions.Styleable) != 0)
                .OrderBy(item => item.DisplayName, StringComparer.Ordinal).ToArray();
            properties.Items = [.. applicable.Select(item => new SelectionItem(item.DisplayName))];
            properties.SelectedIndex = applicable.Length > 0 ? 0 : -1;
        }

        DesignStyle ReadSettings() => draft with
        {
            TargetTypeId = options[Math.Max(0, target.SelectedIndex)].Id,
            StyleClass = string.IsNullOrWhiteSpace(styleClass.Text) ? null : styleClass.Text.Trim(),
            Required = ReadStates(required.Text), Excluded = ReadStates(excluded.Text)
        };

        void Add() => RunAuthoring(() =>
        {
            if (properties.SelectedIndex < 0) { return; }
            var property = applicable[properties.SelectedIndex];
            var valueEntry = references.Selected() is Guid id ? (DesignValue)new DesignResourceIdReference(id)
                : ParseStyleValue(property.Property.ValueType, value.Text);
            var next = ReadSettings();
            int at = Array.FindIndex(next.Setters.ToArray(), item => item.PropertyId == property.Id);
            var setter = new DesignStyleSetter(property.Id, valueEntry);
            next = next with { Setters = at < 0 ? next.Setters.Add(setter) : next.Setters.SetItem(at, setter) };
            _ = ResolveDraft(entry with { Value = new DesignLiteral<DesignStyle>(next) });
            draft = next;
            RefreshSetters();
        }, status);

        void Remove()
        {
            if (setters.SelectedIndex < 0) { return; }
            draft = draft with { Setters = draft.Setters.RemoveAt(setters.SelectedIndex) };
            RefreshSetters();
        }

        void RefreshSetters()
        {
            setters.Items = [.. draft.Setters.Select(setter => new SelectionItem(setter.PropertyId + (setter.Value is DesignResourceIdReference reference
                ? " · " + _session.Document.ResourceLibrary[reference.Id].Name : "")))];
            status.Text = "Use a brush or typography resource for shared styling. State rules accept paint-only properties.";
        }
    }

    private static DesignValue ParseStyleValue(Type type, string text)
    {
        var raw = Nullable.GetUnderlyingType(type) ?? type;
        object? value;
        if (text == "null") { value = null; }
        else if (raw == typeof(string)) { value = text; }
        else if (raw == typeof(double)) { value = ReadNumber(text); }
        else if (raw == typeof(bool)) { value = bool.Parse(text); }
        else if (raw.IsEnum) { value = Enum.Parse(raw, text); }
        else if (raw == typeof(Thickness))
        {
            var numbers = Numbers(text);
            value = numbers.Length == 1 ? new Thickness(numbers[0]) : numbers.Length == 4
                ? new Thickness(numbers[0], numbers[1], numbers[2], numbers[3]) :
                throw new FormatException("Use one inset or four comma-separated insets.");
        }
        else if (raw == typeof(DrawingBrush) && text.StartsWith('#') && text.Length == 7 &&
            uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            value = new SolidBrush(new((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        }
        else { throw new FormatException("Choose a compatible named resource for this property."); }

        return DesignValues.Box(type, value);
    }

    private object ResolveDraft(DesignResource entry)
    {
        var document = _session.Document;
        return new DesignResources(document with { ResourceLibrary = document.ResourceLibrary.SetItem(entry.Id, entry) }, _registry)
            .Get(entry.Id);
    }

    private static StyleStates ReadStates(string text) =>
        string.IsNullOrWhiteSpace(text) ? StyleStates.None : Enum.Parse<StyleStates>(text, ignoreCase: true);

    private static StackPanel Commands(params (string Text, Action Invoke)[] commands)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var command in commands) { row.AddChild(ActionButton(command.Text, new(command.Invoke))); }
        return row;
    }
}
