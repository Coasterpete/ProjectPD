using System.Collections.Immutable;
using System.Globalization;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Vector;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Controls;

public sealed record PropertyRowDescriptor(string Id, string Name, Type ValueType, bool IsReadOnly,
    PropertyDefinition? Property = null);
public sealed record PropertyRow(PropertyRowDescriptor Descriptor, PropertyValueInspection Value);

public interface IPropertyInspectionSource
{
    event EventHandler? Changed;
    IReadOnlyList<PropertyRow> GetProperties();
    bool TrySetLocalValue(string id, object? value, out string? validationError);
    bool TryClearLocalValue(string id, out string? validationError);
}

internal interface IDocumentPropertyInspection : IPropertyInspectionSource
{
    bool TryEdit(string id, PropertyValueLayer value, out bool changed, out string? error);
    string? Describe(string id);
}

internal sealed record PropertyValueTransform(Func<object?, object?> Apply);

public sealed class PropertyObjectInspectionSource : IPropertyInspectionSource
{
    private readonly PropertyRowDescriptor[] _descriptors;
    private readonly Dictionary<string, PropertyDefinition> _byId;
    private EventHandler? _changed;

    public PropertyObjectInspectionSource(PropertyObject target)
    {
        Target = target ?? throw new ArgumentNullException(nameof(target));
        _descriptors = PropertyDefinition.GetRegisteredProperties(target.GetType()).Select(property =>
            new PropertyRowDescriptor(property.OwnerType.FullName + "." + property.Name, property.Name,
                property.ValueType, property.IsReadOnly, property)).ToArray();
        _byId = _descriptors.ToDictionary(descriptor => descriptor.Id, descriptor => descriptor.Property!, StringComparer.Ordinal);
    }

    public PropertyObject Target { get; }

    public event EventHandler? Changed
    {
        add
        {
            Target.VerifyAccess();
            if (_changed is null && value is not null) { Target.InspectionChanged += OnChanged; }
            _changed += value;
        }
        remove
        {
            Target.VerifyAccess();
            bool subscribed = _changed is not null;
            _changed -= value;
            if (subscribed && _changed is null) { Target.InspectionChanged -= OnChanged; }
        }
    }

    public IReadOnlyList<PropertyRow> GetProperties() =>
        Array.AsReadOnly(_descriptors.Select(descriptor => new PropertyRow(descriptor, Target.InspectValue(descriptor.Property!))).ToArray());

    public bool TrySetLocalValue(string id, object? value, out string? validationError)
    {
        if (_byId.TryGetValue(id, out var property)) { return Target.TrySetLocalValue(property, value, out validationError); }
        validationError = "Unknown property.";
        return false;
    }

    public bool TryClearLocalValue(string id, out string? validationError)
    {
        if (_byId.TryGetValue(id, out var property) && !property.IsReadOnly)
        {
            Target.ClearLocalValue(property);
            validationError = null;
            return true;
        }
        validationError = "The property is unavailable or read-only.";
        return false;
    }

    private void OnChanged(object? sender, EventArgs e) => _changed?.Invoke(this, EventArgs.Empty);
}

public sealed class PropertyEditorContext
{
    private readonly WeakReference<PropertyGrid> _owner;
    private readonly ulong _generation;
    internal PropertyEditorContext(PropertyGrid owner, PropertyRow row, ulong generation)
    {
        _owner = new(owner);
        Row = row;
        _generation = generation;
    }

    public PropertyRow Row { get; }
    public bool TryCommit(object? value, out string? validationError) => Apply(new(true, value), out validationError);
    public bool TryClear(out string? validationError) => Apply(default, out validationError);
    internal bool TryTransform(Func<object?, object?> transform, out string? error) =>
        Apply(new(true, new PropertyValueTransform(transform)), out error);

    private bool Apply(PropertyValueLayer layer, out string? validationError)
    {
        if (_owner.TryGetTarget(out var owner))
        {
            return owner.TryEdit(_generation, Row.Descriptor, layer, out validationError);
        }
        validationError = "This editor no longer has a property inspector.";
        return false;
    }
}

public delegate LayoutElement PropertyEditorFactory(PropertyEditorContext context);

public sealed class PropertyEditorRegistry
{
    private readonly Dictionary<Type, PropertyEditorFactory> _types = [];
    private readonly Dictionary<PropertyDefinition, PropertyEditorFactory> _descriptors = [];
    public PropertyEditorRegistry() { }
    public void Register(Type valueType, PropertyEditorFactory factory) =>
        _types[valueType ?? throw new ArgumentNullException(nameof(valueType))] = factory ?? throw new ArgumentNullException(nameof(factory));
    public void Register(PropertyDefinition property, PropertyEditorFactory factory) =>
        _descriptors[property ?? throw new ArgumentNullException(nameof(property))] = factory ?? throw new ArgumentNullException(nameof(factory));
    public bool Unregister(Type valueType) => _types.Remove(valueType);
    public bool Unregister(PropertyDefinition property) => _descriptors.Remove(property);
    internal PropertyEditorFactory? Resolve(PropertyRowDescriptor descriptor) =>
        descriptor.Property is { } property && _descriptors.TryGetValue(property, out var factory) ? factory :
        _types.GetValueOrDefault(descriptor.ValueType);
}

public sealed class PropertyGrid : Control
{
    public static readonly Property<NumericPresentation?> NumberPresentationProperty = Appearance<PropertyGrid, NumericPresentation?>(
        nameof(NumberPresentation), null, validate: value => value is null or { IsValid: true });
    internal static readonly Property<bool> CompactRowsProperty = Appearance<PropertyGrid, bool>("CompactRows", false);

    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly StackPanel _list = new() { Spacing = 3 };
    private readonly Dictionary<PropertyRowDescriptor, RowView> _views = [];
    private readonly Dictionary<string, ToggleButton> _headings = new(StringComparer.Ordinal);
    private IPropertyInspectionSource? _source;
    private PropertyEditorRegistry? _editors;
    private PropertyRow[] _rows = [];
    private ulong _generation;
    private bool _queued;
    private bool _forceRefresh;

    internal Func<PropertyRowDescriptor, string?>? Category { get; set; }
    internal Func<PropertyEditorContext, LayoutElement?>? SpecializedEditor { get; set; }
    internal void ResetEditors() => Rebuild(force: true);

    public PropertyGrid()
    {
        ProtectChildren = true;
        _scroll.Content = _list;
        AddFrameworkChild(_scroll);
    }

    public IPropertyInspectionSource? Source
    {
        get { VerifyAccess(); return _source; }
        set
        {
            VerifyAccess();
            Visual.VerifyStructureAllowed();
            if (_source == value) { return; }
            if (Tree is not null && _source is not null) { _source.Changed -= SourceChanged; }
            _source = value;
            _generation++;
            if (Tree is not null && _source is not null) { _source.Changed += SourceChanged; }
            Rebuild(force: true);
        }
    }

    public PropertyEditorRegistry? Editors
    {
        get { VerifyAccess(); return _editors; }
        set
        {
            VerifyAccess();
            Visual.VerifyStructureAllowed();
            if (_editors == value) { return; }
            _editors = value;
            Rebuild(force: true);
        }
    }

    public IEditSink? EditSink { get; set; }
    public NumericPresentation? NumberPresentation { get => GetValue(NumberPresentationProperty); set => SetValue(NumberPresentationProperty, value); }
    public event EventHandler<ValueChangedEventArgs<PropertyRow>>? PropertyEdited;
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.PropertyGrid;

    public override ImmutableArray<AccessibilityItem> GetAccessibilityItems() =>
        _rows.Select(row => new AccessibilityItem(row.Descriptor.Id, null,
            new(AccessibleRole.PropertyRow, row.Descriptor.Name,
                row.Descriptor.IsReadOnly ? StyleStates.Disabled : StyleStates.None, !row.Descriptor.IsReadOnly),
            null, PropertyValueText.Format(row.Value.EffectiveValue))).ToImmutableArray();

    protected override void OnAttachedToTree(VisualTree tree)
    {
        base.OnAttachedToTree(tree);
        if (_source is not null) { _source.Changed += SourceChanged; }
        QueueRefresh(force: true);
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == NumberPresentationProperty || change.Property == CompactRowsProperty) { QueueRefresh(force: true); }
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        if (_source is not null) { _source.Changed -= SourceChanged; }
        _views.Clear();
        base.OnDetachedFromTree(tree);
    }

    internal bool TryEdit(ulong generation, PropertyRowDescriptor descriptor, PropertyValueLayer next, out string? error)
    {
        VerifyAccess();
        error = null;
        if (_source is not { } source || !_views.TryGetValue(descriptor, out var view) || view.Generation != generation ||
            descriptor.IsReadOnly)
        {
            error = "The property editor is no longer active.";
            return false;
        }
        if (source is IDocumentPropertyInspection document)
        {
            bool accepted = document.TryEdit(descriptor.Id, next, out bool changed, out error);
            view.SetError(error);
            if (changed)
            {
                QueueRefresh();
                var after = source.GetProperties().FirstOrDefault(row => row.Descriptor == descriptor);
                if (after is not null) { WorkspaceEditing.Notify(PropertyEdited, this, view.Row, after); }
            }
            return accepted;
        }
        if (source.GetProperties().FirstOrDefault(row => row.Descriptor == descriptor) is not { } before)
        {
            error = "The property is no longer available.";
            return false;
        }
        if (next.HasValue)
        {
            Type raw = Nullable.GetUnderlyingType(descriptor.ValueType) ?? descriptor.ValueType;
            if (next.Value is null ? raw.IsValueType && raw == descriptor.ValueType : !raw.IsInstanceOfType(next.Value))
            {
                error = "The value does not match the property type.";
                return false;
            }
        }
        var weak = new WeakReference<PropertyGrid>(this);
        PropertyRow Read() => source.GetProperties().FirstOrDefault(row => row.Descriptor == descriptor)
            ?? throw new InvalidOperationException("The inspected property is no longer present.");

        void Write(PropertyValueLayer local)
        {
            string? validation;
            bool accepted = local.HasValue ? source.TrySetLocalValue(descriptor.Id, local.Value, out validation)
                : source.TryClearLocalValue(descriptor.Id, out validation);
            if (!accepted) { throw new RejectedEdit(validation ?? "The property rejected the proposed value."); }
            if (weak.TryGetTarget(out var inspector) && inspector._source == source) { inspector.QueueRefresh(); }
        }

        using var edit = WorkspaceEditing.Begin("Edit " + descriptor.Name, before.Value.Local,
            () => Read().Value.Local, Write, EditSink);
        string? rejection = null;
        InteractionDispatch.Current.Run(() =>
        {
            try { edit.Update(next); }
            catch (RejectedEdit rejected) { rejection = rejected.Message; return; }
            if (edit.Commit()) { WorkspaceEditing.Notify(PropertyEdited, this, before, Read()); }
        });
        error = rejection;
        view.SetError(error);
        return rejection is null;
    }

    private void SourceChanged(object? sender, EventArgs e) => QueueRefresh();

    private void QueueRefresh(bool force = false)
    {
        _forceRefresh |= force;
        if (_queued) { return; }
        _queued = true;
        InteractionDispatch.Current.Enqueue(() =>
        {
            _queued = false;
            bool rebuild = _forceRefresh;
            _forceRefresh = false;
            if (Tree is not null) { Rebuild(rebuild); }
        });
    }

    private void Rebuild(bool force)
    {
        PropertyRow[] rows = _source?.GetProperties().ToArray() ?? [];
        if (force) { _views.Clear(); }
        var visible = new List<Visual>(rows.Length);
        var present = new HashSet<PropertyRowDescriptor>();
        bool rebuilt = false;
        string? previousCategory = null;
        foreach (PropertyRow row in rows)
        {
            string? category = Category?.Invoke(row.Descriptor);
            if (category is not null && previousCategory != category) { visible.Add(Heading(category)); }
            previousCategory = category;
            present.Add(row.Descriptor);
            string? detail = (_source as IDocumentPropertyInspection)?.Describe(row.Descriptor.Id);
            if (!_views.TryGetValue(row.Descriptor, out var view) || view.Row != row || view.Detail != detail)
            {
                ulong generation = ++_generation;
                view = BuildRow(new(this, row, generation), generation, detail);
                _views[row.Descriptor] = view;
                rebuilt = true;
            }
            view.Element.Visibility = category is null || Heading(category).IsChecked ? Visibility.Visible : Visibility.Collapsed;
            visible.Add(view.Element);
        }
        foreach (var descriptor in _views.Keys.Where(descriptor => !present.Contains(descriptor)).ToArray())
        {
            _views.Remove(descriptor);
        }
        if (rebuilt && RealizationDiagnostics.Current is { } work) { work.InspectorRebuilds++; }
        _rows = rows;
        if (_list.Children.SequenceEqual(visible)) { return; }
        var retained = visible.ToHashSet();
        foreach (Visual old in _list.Children.Where(child => !retained.Contains(child)).ToArray()) { _list.RemoveChild(old); }
        for (int index = 0; index < visible.Count; index++)
        {
            Visual child = visible[index];
            if (child.Parent == _list) { child.Reparent(_list, index); }
            else { _list.InsertChild(index, child); }
        }
    }

    private ToggleButton Heading(string name)
    {
        if (_headings.TryGetValue(name, out var heading)) { return heading; }
        heading = new() { IsChecked = true, AccessibleName = name + " property category", Content = new TextBlock { Text = name } };
        Styling.SetClasses(heading, ["property-category"]);
        heading.CheckedChanged += (_, _) => QueueRefresh();
        _headings.Add(name, heading);
        return heading;
    }

    private RowView BuildRow(PropertyEditorContext context, ulong generation, string? detail)
    {
        PropertyRow row = context.Row;
        bool compact = GetValue(CompactRowsProperty);
        var line = new StackPanel { Spacing = compact ? 1 : 2 };
        var title = new TextBlock { Text = row.Descriptor.Name, Wrap = TextWrap.WordOrGrapheme, VerticalAlignment = LayoutAlignment.Center };
        string provenance = Provenance(row.Value);
        ToolTipService.SetText(title, detail is null ? provenance : $"{detail} · {provenance}");
        var error = new TextBlock { Wrap = TextWrap.WordOrGrapheme, Visibility = Visibility.Collapsed };
        var view = new RowView(row, generation, detail, line, error);
        Button? clear = null;
        if (!row.Descriptor.IsReadOnly)
        {
            clear = new Button { Content = compact ? new GlyphIcon(StrokeGlyph.Undo, 11) : new TextBlock { Text = "Reset" },
                AccessibleName = "Reset " + row.Descriptor.Name,
                IsEnabled = row.Value.Local.HasValue };
            clear.AddHandler(ButtonBase.ActivatedEvent, (_, _) => context.TryClear(out _));
            if (compact)
            {
                clear.Width = 23;
                clear.VerticalAlignment = LayoutAlignment.Center;
                clear.Visibility = row.Value.Local.HasValue ? Visibility.Visible : Visibility.Hidden;
                Styling.SetClasses(clear, ["icon-button"]);
                ToolTipService.SetText(clear, clear.AccessibleName);
            }
        }
        LayoutElement editor = row.Descriptor.IsReadOnly
            ? new TextBlock { Text = DisplayValue(row.Value.EffectiveValue), Wrap = TextWrap.WordOrGrapheme }
            : BuildEditor();
        if (compact && editor is TextBox { IsMultiline: false } or ComboBox or CheckBox or TextBlock or NumericUpDown)
        {
            var columns = new GridPanel { Columns = [new(GridUnit.Star, 4), new(GridUnit.Star, 6), new(GridUnit.Fixed, 25)] };
            title.Margin = new(0, 0, 6, 0);
            columns.AddChild(title);
            GridPanel.SetColumn(editor, 1);
            columns.AddChild(editor);
            if (clear is not null) { GridPanel.SetColumn(clear, 2); columns.AddChild(clear); }
            line.AddChild(columns);
        }
        else
        {
            var header = new DockPanel();
            if (clear is not null) { DockPanel.SetDock(clear, DockSide.Right); header.AddChild(clear); }
            if (!compact)
            {
                var source = new TextBlock { Text = detail ?? row.Value.EffectiveSource.ToString(), VerticalAlignment = LayoutAlignment.Center };
                ToolTipService.SetText(source, provenance);
                DockPanel.SetDock(source, DockSide.Right);
                header.AddChild(source);
            }
            header.AddChild(title);
            line.AddChild(header);
            line.AddChild(editor);
        }
        line.AddChild(error);
        return view;

        LayoutElement BuildEditor()
        {
            if (SpecializedEditor?.Invoke(context) is { } custom) { return custom; }
            if (_editors?.Resolve(row.Descriptor) is { } factory)
            {
                return factory(context) ?? throw new InvalidOperationException("An editor factory must return new content.");
            }

            Type type = Nullable.GetUnderlyingType(row.Descriptor.ValueType) ?? row.Descriptor.ValueType;
            if (type == typeof(bool) && row.Descriptor.ValueType == type)
            {
                var check = new CheckBox { IsChecked = row.Value.EffectiveValue is true, AccessibleName = row.Descriptor.Name };
                check.CheckedChanged += (sender, e) => context.TryCommit(e.NewValue, out _);
                return check;
            }
            else if (type.IsEnum && row.Descriptor.ValueType == type)
            {
                var values = Enum.GetValues(type).Cast<object>().ToArray();
                var choices = new ComboBox { Items = values.Select(value => new SelectionItem(value.ToString()!)).ToImmutableArray(),
                    SelectedIndex = Array.IndexOf(values, row.Value.EffectiveValue), AccessibleName = row.Descriptor.Name };
                choices.SelectionChanged += (sender, e) =>
                {
                    if (e.NewValue >= 0) { context.TryCommit(values[e.NewValue], out _); }
                };
                return choices;
            }
            else if (PropertyValueText.IsEditable(type, row.Value.EffectiveValue))
            {
                string initial = PropertyValueText.Format(row.Value.EffectiveValue);
                string display = DisplayValue(row.Value.EffectiveValue);
                var editor = new TextBox { Text = display, AccessibleName = row.Descriptor.Name };
                if (display != initial)
                {
                    editor.AddHandler(InputEvents.FocusGained, (_, _) =>
                    {
                        if (editor.Text == display) { editor.Text = initial; editor.SelectAll(); }
                    });
                    editor.AddHandler(InputEvents.FocusLost, (_, _) =>
                    {
                        if (editor.Text == initial) { editor.Text = display; }
                    });
                }
                editor.AddHandler(InputEvents.KeyPressed, (_, e) =>
                {
                    if (e.Input.LogicalKey is not (Key.Enter or Key.NumpadEnter) || e.Input.IsRepeat) { return; }
                    e.Handled = true;
                    if (type != typeof(string) && (editor.Text == initial || editor.Text == display)) { return; }
                    string? error;
                    if (PropertyValueText.TryParse(row.Descriptor.ValueType, editor.Text, out var value))
                    {
                        if (context.TryCommit(value, out error)) { error = null; }
                    }
                    else { error = "Enter a valid " + type.Name + " value."; }
                    view.SetError(error);
                    if (error is not null) { editor.SelectAll(); }
                }, RoutingPhase.Tunnel);
                return editor;
            }
            return new TextBlock { Text = PropertyValueText.Format(row.Value.EffectiveValue), Wrap = TextWrap.WordOrGrapheme };
        }
    }

    private string DisplayValue(object? value) => value is double number && NumberPresentation is { } formatting
        ? formatting.Format(number) : PropertyValueText.Format(value);

    private static string Provenance(PropertyValueInspection value) =>
        $"Local {Layer(value.Local)} · Style {Layer(value.Style)} · Theme {Layer(value.Theme)} · " +
        $"Inherited {Layer(value.Inherited)} · Default {PropertyValueText.Format(value.RegisteredDefault)}";

    private static string Layer(PropertyValueLayer layer) => layer.HasValue ? PropertyValueText.Format(layer.Value) : "absent";
    private sealed record RowView(PropertyRow Row, ulong Generation, string? Detail, LayoutElement Element, TextBlock Error)
    {
        internal void SetError(string? error)
        {
            Error.Text = error ?? "";
            Error.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    private sealed class RejectedEdit(string message) : Exception(message);
}

internal static class PropertyValueText
{
    internal static bool IsEditable(Type type, object? value) => type == typeof(string) || type == typeof(int) || type == typeof(double) ||
        type == typeof(bool) || type.IsEnum || type == typeof(ColorRgba32) || type == typeof(DrawingBrush) ||
        type == typeof(SolidBrush) || type == typeof(LinearGradientBrush) || type == typeof(RadialGradientBrush) ||
        type == typeof(Point2D) || type == typeof(Vector2D) || type == typeof(Size2D) || type == typeof(Rect2D) ||
        type == typeof(Thickness) || type == typeof(Affine2D) ||
        type == typeof(Path2D) && (value is null || value is Path2D path && OwnsEditableSegments(path));

    internal static string Format(object? value) => value switch
    {
        null => "null",
        ColorRgba32 c => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}{c.Alpha:X2}",
        SolidBrush solid => Format(solid.Color),
        LinearGradientBrush gradient => $"linear {Format(gradient.Start)}, {Format(gradient.End)}; {Stops(gradient.Stops)}",
        RadialGradientBrush gradient => $"radial {Format(gradient.Center)}, {Format(gradient.Radius)}; {Stops(gradient.Stops)}",
        Point2D p => Numbers(p.X, p.Y), Vector2D v => Numbers(v.X, v.Y), Size2D s => Numbers(s.Width, s.Height),
        Rect2D r => Numbers(r.X, r.Y, r.Width, r.Height), Thickness t => Numbers(t.Left, t.Top, t.Right, t.Bottom),
        Affine2D m => Numbers(m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY),
        Path2D p when OwnsEditableSegments(p) => FormatPath(p),
        Path2D p => FormattableString.Invariant($"Mathematical path · {p.Contours.Count} contours"),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    private static string Numbers(params double[] values) => string.Join(", ", values.Select(FormatNumber));
    private static string FormatNumber(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string Stops(IReadOnlyList<GradientStop> stops) =>
        string.Join("; ", stops.Select(stop => $"{FormatNumber(stop.Offset)} {Format(stop.Color)}"));

    internal static bool TryParse(Type type, string text, out object? value)
    {
        value = null;
        Type raw = Nullable.GetUnderlyingType(type) ?? type;
        if (type != typeof(string) && text.Trim() == "null" && (raw != type || !raw.IsValueType)) { return true; }
        if (type == typeof(string)) { value = text; return true; }
        text = text.Trim();
        if (raw == typeof(bool) && bool.TryParse(text, out bool boolean)) { value = boolean; return true; }
        if (raw.IsEnum && Enum.TryParse(raw, text, true, out value) && value is not null && Enum.IsDefined(raw, value)) { return true; }
        if (raw == typeof(int) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int integer))
        { value = integer; return true; }
        if (raw == typeof(double) && Number(text, out double real)) { value = real; return true; }
        if (Color(text, out var color))
        {
            if (raw == typeof(ColorRgba32)) { value = color; return true; }
            if (raw == typeof(DrawingBrush) || raw == typeof(SolidBrush)) { value = new SolidBrush(color); return true; }
        }
        try
        {
            if (raw == typeof(Path2D))
            {
                value = ParsePath(text);
                return value is not null;
            }
            if (text.StartsWith("linear ", StringComparison.Ordinal) || text.StartsWith("radial ", StringComparison.Ordinal))
            {
                value = Gradient(text);
                return value is not null && raw.IsInstanceOfType(value);
            }

            double[]? numbers = ParseNumbers(text);
            value = numbers switch
            {
                [var x, var y] when raw == typeof(Point2D) => new Point2D(x, y),
                [var x, var y] when raw == typeof(Vector2D) => new Vector2D(x, y),
                [var w, var h] when raw == typeof(Size2D) => new Size2D(w, h),
                [var x, var y, var w, var h] when raw == typeof(Rect2D) => new Rect2D(x, y, w, h),
                [var n] when raw == typeof(Thickness) => new Thickness(n),
                [var a, var b, var c, var d] when raw == typeof(Thickness) => new Thickness(a, b, c, d),
                [var a, var b, var c, var d, var x, var y] when raw == typeof(Affine2D) => new Affine2D(a, b, c, d, x, y),
                _ => null
            };
            return value is not null;
        }
        catch (ArgumentException) { value = null; return false; }
        catch (AssetException) { value = null; return false; }
    }

    private static bool OwnsEditableSegments(Path2D path) => path.Contours.All(contour =>
        contour.Segments.All(segment => segment is LinePathSegment2D or QuadraticBezierSegment2D or CubicBezierSegment2D));

    private static string FormatPath(Path2D path)
    {
        var text = new System.Text.StringBuilder(path.FillRule == FillRule.EvenOdd ? "evenodd " : "nonzero ");
        foreach (PathContour2D contour in path.Contours)
        {
            text.Append("M ").Append(Format(contour.Start)).Append(' ');
            foreach (PathSegment2D segment in contour.Segments)
            {
                text.Append(segment switch
                {
                    QuadraticBezierSegment2D q => "Q " + Format(q.Control) + " ",
                    CubicBezierSegment2D c => "C " + Format(c.Control1) + " " + Format(c.Control2) + " ",
                    _ => "L "
                }).Append(Format(segment.End)).Append(' ');
            }
            if (contour.IsClosed) { text.Append("Z "); }
        }
        return text.ToString().TrimEnd();
    }

    private static Path2D? ParsePath(string text)
    {
        int space = text.IndexOf(' ');
        string rule = space < 0 ? "nonzero" : text[..space];
        if (rule is not ("nonzero" or "evenodd")) { return null; }
        string commands = space < 0 ? "" : text[(space + 1)..];
        if (commands.Length == 0) { return new([], rule == "evenodd" ? FillRule.EvenOdd : FillRule.NonZero); }
        string escaped = System.Security.SecurityElement.Escape(commands) ?? "";
        string svg = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1 1'><path fill-rule='{rule}' d='{escaped}'/></svg>";
        var asset = SvgAssetCodec.Import(System.Text.Encoding.UTF8.GetBytes(svg));
        return asset.Root.Children.SingleOrDefault() is VectorShape { Geometry: VectorGeometry.Path path } &&
            OwnsEditableSegments(path.Shape) ? path.Shape : null;
    }

    private static DrawingBrush? Gradient(string text)
    {
        int space = text.IndexOf(' ');
        string[] parts = text[(space + 1)..].Split(';', StringSplitOptions.TrimEntries);
        if (parts.Length < 3 || ParseNumbers(parts[0]) is not { } coordinates) { return null; }
        var stops = new GradientStop[parts.Length - 1];
        for (int i = 1; i < parts.Length; i++)
        {
            string[] fields = parts[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 2 || !Number(fields[0], out var offset) || !Color(fields[1], out var color)) { return null; }
            stops[i - 1] = new(offset, color);
        }
        return coordinates switch
        {
            [var x1, var y1, var x2, var y2] when text.StartsWith("linear ", StringComparison.Ordinal) =>
                new LinearGradientBrush(new(x1, y1), new(x2, y2), stops),
            [var x, var y, var r] when text.StartsWith("radial ", StringComparison.Ordinal) =>
                new RadialGradientBrush(new(x, y), r, stops),
            _ => null
        };
    }

    private static double[]? ParseNumbers(string text)
    {
        var fields = text.Split(',', StringSplitOptions.TrimEntries);
        double[] values = new double[fields.Length];
        for (int i = 0; i < fields.Length; i++) { if (!Number(fields[i], out values[i])) { return null; } }
        return values;
    }

    private static bool Number(string text, out double number) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);

    private static bool Color(string text, out ColorRgba32 color)
    {
        color = default;
        if (text.Length is not (7 or 9) || text[0] != '#' ||
            !uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint parsed)) { return false; }
        if (text.Length == 7) { parsed = (parsed << 8) | 255; }
        color = new((byte)(parsed >> 24), (byte)(parsed >> 16), (byte)(parsed >> 8), (byte)parsed);
        return true;
    }
}

