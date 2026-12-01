using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Text;
using PD.Themes;

namespace PD.Controls;

public sealed record TreeItem(string Id, string Text, ImmutableArray<TreeItem> Children = default,
    ControlIcon? Icon = null, object? Data = null);

public readonly record struct TreeRow(TreeItem Item, int Depth, bool IsExpanded, bool IsSelected);
public delegate void TreeRowRenderer(DrawingContext context, Rect2D bounds, TreeRow row);

public sealed class TreeView : Control
{
    public static readonly Property<double> ItemHeightProperty = Appearance<TreeView, double>(
        nameof(ItemHeight), 24, PropertyEffects.Measure, IsPositive);
    public static readonly Property<double> IndentationProperty = Appearance<TreeView, double>(
        nameof(Indentation), 16, validate: IsExtent);

    private readonly ScrollBar _bar = new() { Focusable = false, IsTabStop = false };
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Name, ControlTextServices? Services, TextFormat? Format), TextLayout?> _labels = [];
    private ImmutableArray<TreeItem> _items = [];
    private Dictionary<string, Node> _nodes = new(StringComparer.Ordinal);
    private List<Node> _rows = [];
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);
    private string? _selected;
    private TreeRowRenderer? _renderer;
    private double _offset;
    private RowFrame _arranged;
    private ulong _generation;
    private bool _updatingBar;

    public TreeView()
    {
        ProtectChildren = true;
        ClipToBounds = true;
        Focusable = true;
        AddFrameworkChild(_bar);
        _bar.ValueChanged += (_, e) => { if (!_updatingBar) { Scroll(e.NewValue); } };
        AddHandler(InputEvents.PointerPressed, Press);
        AddHandler(InputEvents.PointerWheel, (_, e) =>
        {
            if (Scroll(_offset - e.WheelDeltaY * ItemHeight * 3)) { e.Handled = true; }
        });
        AddHandler(InputEvents.KeyPressed, KeyPressed);
    }

    public ImmutableArray<TreeItem> Items
    {
        get { VerifyAccess(); return _items; }
        set
        {
            VerifyAccess();
            if (value.IsDefault) { throw new ArgumentException("Use an initialized item array.", nameof(value)); }
            var index = new Dictionary<string, Node>(StringComparer.Ordinal);
            var pending = new Stack<(TreeItem Item, Node? Parent, int Depth)>();
            Push(value, null, 0, pending);
            while (pending.TryPop(out var next))
            {
                TreeItem item = next.Item;
                if (item is null || string.IsNullOrWhiteSpace(item.Id) || item.Text is null ||
                    !index.TryAdd(item.Id, new(item, next.Parent, next.Depth)))
                {
                    throw new ArgumentException("Tree items require unique IDs and non-null text.", nameof(value));
                }
                Push(item.Children, index[item.Id], next.Depth + 1, pending);
            }
            InteractionDispatch.Current.Run(() =>
            {
                _items = value;
                _nodes = index;
                _expanded.RemoveWhere(id => !index.ContainsKey(id));
                Rebuild();
                if (_selected is not null && !_indices.ContainsKey(_selected)) { Select(null); }
            });
        }
    }

    public string? SelectedId
    {
        get { VerifyAccess(); return _selected; }
        set
        {
            VerifyAccess();
            if (value is not null && !TryReveal(value)) { throw new ArgumentException("Unknown tree item.", nameof(value)); }
            Select(value);
        }
    }
    public double ItemHeight { get => GetValue(ItemHeightProperty); set => SetValue(ItemHeightProperty, value); }
    public double Indentation { get => GetValue(IndentationProperty); set => SetValue(IndentationProperty, value); }
    public TreeRowRenderer? RowRenderer { get => _renderer; set { VerifyAccess(); _renderer = value; InvalidateRender(); } }
    public event EventHandler<ValueChangedEventArgs<string?>>? SelectionChanged;
    public event EventHandler<ValueChangedEventArgs<TreeRow>>? ExpansionChanged;

    public bool IsExpanded(string id) { VerifyAccess(); return _expanded.Contains(id); }

    public bool TrySetExpanded(string id, bool expanded)
    {
        VerifyAccess();
        if (!_nodes.TryGetValue(id, out Node? node) || node.Item.Children.IsDefaultOrEmpty || _expanded.Contains(id) == expanded)
        {
            return false;
        }

        InteractionDispatch.Current.Run(() =>
        {
            TreeRow old = Row(node);
            if (expanded) { _expanded.Add(id); }
            else { _expanded.Remove(id); }
            Rebuild();
            if (_selected is not null && !_indices.ContainsKey(_selected)) { Select(id); }
            WorkspaceEditing.Notify(ExpansionChanged, this, old, Row(node));
        });
        return true;
    }

    public bool TryReveal(string id)
    {
        VerifyAccess();
        if (!_nodes.TryGetValue(id, out Node? node)) { return false; }
        bool changed = false;
        for (Node? parent = node.Parent; parent is not null; parent = parent.Parent) { changed |= _expanded.Add(parent.Item.Id); }
        if (changed) { Rebuild(); }
        RevealIndex(_indices[id]);
        return true;
    }

    public override ImmutableArray<AccessibilityItem> GetAccessibilityItems()
    {
        VerifyAccess();
        bool presented = Input?.PresentedSnapshot?.Find(this)?.InteractionState is RowFrame frame && frame.Generation == _generation;
        return _rows.Select(node =>
        {
            TreeRow row = Row(node);
            double y = _arranged.View.Y + _indices[node.Item.Id] * ItemHeight - _arranged.Offset;
            Rect2D? bounds = presented && y + ItemHeight > _arranged.View.Y && y < _arranged.View.Bottom
                ? new(_arranged.View.X, y, _arranged.View.Width, ItemHeight) : null;
            return new AccessibilityItem(node.Item.Id, node.Parent?.Item.Id,
                new(AccessibleRole.TreeItem, node.Item.Text, (row.IsExpanded ? StyleStates.Expanded : StyleStates.None) |
                    (row.IsSelected ? StyleStates.Selected : StyleStates.None), true), bounds, null);
        }).ToImmutableArray();
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Tree;
    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        _ = MeasureChild(_bar, available);
        return new(120, Math.Min(available.Height ?? 240, Math.Max(ItemHeight, _rows.Count * ItemHeight)));
    }

    protected override void ArrangeContent(Rect2D bounds)
    {
        double maximum = Math.Max(0, _rows.Count * ItemHeight - bounds.Height);
        double width = maximum > 0 ? Math.Min(14, bounds.Width) : 0;
        double offset = Math.Clamp(_offset, 0, maximum);
        ArrangeChild(_bar, new(bounds.Right - width, bounds.Y, width, bounds.Height));
        _bar.StageViewport(bounds.Height, maximum, offset);
        RowFrame next = new(new(bounds.X, bounds.Y, bounds.Width - width, bounds.Height), offset, ItemHeight, _generation);
        if (_arranged != next) { RefreshArrangedRecording(); }
        _arranged = next;
        Tree!.AfterPreparation(() =>
        {
            if (_arranged != next || next.Generation != _generation) { return; }
            var edits = new List<PropertyEdit>();
            _bar.AddViewportEdits(edits, next.View.Height, maximum, offset);
            _updatingBar = true;
            try { ApplyEdits(edits); }
            finally { _updatingBar = false; _bar.ClearStagedViewport(); }
        });
    }

    internal override object? CaptureInteractionState() => _arranged;

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        RowFrame frame = _arranged;
        if (frame.View.Width <= 0 || frame.Height <= 0) { return; }
        context.PushClip(frame.View);
        int first = (int)Math.Min(_rows.Count, frame.Offset / frame.Height);
        for (int index = first; index < _rows.Count; index++)
        {
            double y = frame.View.Y + index * frame.Height - frame.Offset;
            if (y >= frame.View.Bottom) { break; }
            var row = Row(_rows[index]);
            var slot = new Rect2D(frame.View.X, y, frame.View.Width, frame.Height);
            if (_renderer is { } draw) { draw(context, slot, row); }
            else { DrawRow(context, slot, row); }
        }
        context.Pop();
    }

    private void DrawRow(DrawingContext context, Rect2D bounds, TreeRow row)
    {
        if (row.IsSelected && IndicatorBrush is { } highlight)
        {
            context.FillRectangle(new(bounds.X, bounds.Y, 2, bounds.Height), highlight);
        }
        if (Foreground is not { } ink) { return; }
        double x = bounds.X + 4 + row.Depth * Indentation;
        if (!row.Item.Children.IsDefaultOrEmpty)
        {
            var center = new Point2D(x + 4, bounds.Y + bounds.Height / 2);
            context.DrawLine(new(new(center.X - 3, center.Y), new(center.X + 3, center.Y)), ink, new(1));
            if (!row.IsExpanded) { context.DrawLine(new(new(center.X, center.Y - 3), new(center.X, center.Y + 3)), ink, new(1)); }
        }
        x += 14;
        if (row.Item.Icon is { } icon)
        {
            MenuItem.DrawIcon(context, icon, new(x, bounds.Y + 3, 16, Math.Max(0, bounds.Height - 6)));
            x += 20;
        }
        var key = (row.Item.Text, TextServices, TextFormat);
        if (!_labels.TryGetValue(key, out var text))
        {
            if (_labels.Count >= 256) { _labels.Clear(); }
            _labels[key] = text = LayoutText(row.Item.Text);
        }
        if (text is not null)
        {
            context.DrawText(text, new(x, bounds.Y + Math.Max(0, (bounds.Height - text.Measurement.LogicalBounds.Height) / 2)), ink);
        }
    }

    private void Press(object? sender, PointerEventArgs e)
    {
        if (e.ChangedButton != PointerButton.Primary || e.Snapshot?.Find(this)?.InteractionState is not RowFrame frame ||
            frame.Generation != _generation || !e.TryGetPosition(this, out var point) ||
            point.X < frame.View.X || point.X >= frame.View.Right || point.Y < frame.View.Y || point.Y >= frame.View.Bottom) { return; }
        int index = (int)((point.Y - frame.View.Y + frame.Offset) / frame.Height);
        if (index < 0 || index >= _rows.Count) { return; }
        Node node = _rows[index];
        _ = TryFocus();
        if (point.X < frame.View.X + 18 + node.Depth * Indentation && !node.Item.Children.IsDefaultOrEmpty)
        {
            TrySetExpanded(node.Item.Id, !_expanded.Contains(node.Item.Id));
        }
        else { Select(node.Item.Id); }
        e.Handled = true;
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (_rows.Count == 0) { return; }
        int current = _selected is { } selected && _indices.TryGetValue(selected, out int i) ? i : -1;
        int page = Math.Max(1, (int)(_arranged.View.Height / ItemHeight));
        int next = e.Input.LogicalKey switch
        {
            Key.Down => current + 1, Key.Up => current - 1, Key.Home => 0, Key.End => _rows.Count - 1,
            Key.PageDown => current + page, Key.PageUp => current - page, _ => int.MinValue
        };
        if (next == int.MinValue && current >= 0)
        {
            Node node = _rows[current];
            if (e.Input.LogicalKey == Key.Right)
            {
                if (!TrySetExpanded(node.Item.Id, true) && _expanded.Contains(node.Item.Id)) { next = current + 1; }
                else { e.Handled = true; return; }
            }
            if (e.Input.LogicalKey == Key.Left)
            {
                if (!TrySetExpanded(node.Item.Id, false) && node.Parent is { } parent) { next = _indices[parent.Item.Id]; }
                else { e.Handled = true; return; }
            }
        }
        if (next == int.MinValue) { return; }
        next = Math.Clamp(next, 0, _rows.Count - 1);
        RevealIndex(next);
        Select(_rows[next].Item.Id);
        e.Handled = true;
    }

    private void Rebuild()
    {
        _generation++;
        _rows = [];
        _indices.Clear();
        var pending = new Stack<(TreeItem Item, Node? Parent, int Depth)>();
        Push(_items, null, 0, pending);
        while (pending.TryPop(out var next))
        {
            Node node = _nodes[next.Item.Id];
            _indices.Add(next.Item.Id, _rows.Count);
            _rows.Add(node);
            if (_expanded.Contains(next.Item.Id)) { Push(next.Item.Children, node, node.Depth + 1, pending); }
        }
        InvalidateMeasure();
    }

    private static void Push(ImmutableArray<TreeItem> items, Node? parent, int depth,
        Stack<(TreeItem Item, Node? Parent, int Depth)> pending)
    {
        if (items.IsDefault) { return; }
        for (int index = items.Length - 1; index >= 0; index--) { pending.Push((items[index], parent, depth)); }
    }
    private TreeRow Row(Node node) => new(node.Item, node.Depth, _expanded.Contains(node.Item.Id), _selected == node.Item.Id);
    private void Select(string? id)
    {
        var previous = _selected;
        if (previous == id) { return; }
        _selected = id;
        InvalidateRender();
        WorkspaceEditing.Notify(SelectionChanged, this, previous, id);
    }
    private void RevealIndex(int index)
    {
        double y = index * ItemHeight;
        if (y < _offset) { Scroll(y); }
        else if (y + ItemHeight > _offset + _arranged.View.Height) { Scroll(y + ItemHeight - _arranged.View.Height); }
    }
    private bool Scroll(double offset)
    {
        offset = Math.Clamp(offset, 0, Math.Max(0, _rows.Count * ItemHeight - _arranged.View.Height));
        if (_offset == offset) { return false; }
        _offset = offset;
        InvalidateArrange();
        return true;
    }
    private sealed record Node(TreeItem Item, Node? Parent, int Depth);
    private readonly record struct RowFrame(Rect2D View, double Offset, double Height, ulong Generation);
}

