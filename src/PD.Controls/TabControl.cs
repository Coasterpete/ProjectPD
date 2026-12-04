using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Themes;

namespace PD.Controls;

public sealed class TabItem : PropertyObject
{
    public static readonly Property<string> HeaderProperty = Property<string>.Register<TabItem>(nameof(Header),
        new("", validate: value => value is not null));
    public static readonly Property<bool> IsClosableProperty = Property<bool>.Register<TabItem>(nameof(IsClosable), new(false));

    public static readonly Property<ControlTemplate?> HeaderTemplateProperty =
        Property<ControlTemplate?>.Register<TabItem>(nameof(HeaderTemplate), new(null));

    public ControlTemplate? HeaderTemplate { get => GetValue(HeaderTemplateProperty); set => SetValue(HeaderTemplateProperty, value); }

    public TabItem(string id, string header, LayoutElement content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
        Header = header;
        Content = content ?? throw new ArgumentNullException(nameof(content));
    }

    public string Id { get; }
    public string Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public bool IsClosable { get => GetValue(IsClosableProperty); set => SetValue(IsClosableProperty, value); }
    public LayoutElement Content { get; }
    internal TabControl? Owner { get; set; }
}

public sealed class TabClosingEventArgs : EventArgs
{
    internal TabClosingEventArgs(TabItem item) => Item = item;
    public TabItem Item { get; }
    public bool Cancel { get; set; }
}

public sealed class TabControl : Control
{
    private readonly DockPanel _layout = new();
    private readonly StackPanel _headers = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly OverlayPanel _documents = new() { ClipToBounds = true };
    private readonly Dictionary<TabItem, TabVisuals> _views = new(ReferenceEqualityComparer.Instance);
    private ImmutableArray<TabItem> _items = [];
    private ImmutableArray<StackPanel> _strips = [];
    private string? _selected;
    private ulong _generation;

    public TabControl()
    {
        ProtectChildren = true;
        var headerScroll = new ScrollViewer
        {
            Content = _headers, Focusable = false, IsTabStop = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        DockPanel.SetDock(headerScroll, DockSide.Top);
        _layout.AddChild(headerScroll);
        _layout.AddChild(_documents);
        AddFrameworkChild(_layout);
        AddHandler(InputEvents.KeyPressed, KeyPressed);
    }

    public ImmutableArray<TabItem> Items
    {
        get { VerifyAccess(); return _items; }
        set => Replace(value, null, preserveSelection: true);
    }

    public string? SelectedId
    {
        get { VerifyAccess(); return _selected; }
        set
        {
            VerifyAccess();
            if (value is null ? !_items.IsEmpty : !_items.Any(item => item.Id == value))
            {
                throw new ArgumentException("Select a tab owned by this control.", nameof(value));
            }
            SetSelected(value);
        }
    }

    public event EventHandler<TabClosingEventArgs>? TabClosing;
    public event EventHandler<ValueChangedEventArgs<string?>>? SelectionChanged;
    internal Func<TabItem, bool>? CloseInWorkspace { get; set; }
    internal Action<TabControl, string, Point2D, bool>? WorkspaceDrag { get; set; }
    internal event Action? DragCanceled;

    public bool TryClose(string id)
    {
        VerifyAccess();
        int index = IndexOf(id);
        if (index < 0 || !_items[index].IsClosable) { return false; }
        TabItem item = _items[index];
        if (CloseInWorkspace is { } close) { return close(item); }
        var args = new TabClosingEventArgs(item);
        TabClosing?.Invoke(this, args);
        if (args.Cancel || item.Owner != this || (index = _items.IndexOf(item)) < 0) { return false; }
        var next = _items.RemoveAt(index);
        string? selection = _selected == id ? (next.IsEmpty ? null : next[Math.Min(index, next.Length - 1)].Id) : _selected;
        Replace(next, selection, preserveSelection: false);
        return true;
    }

    public bool TryMove(string id, int index)
    {
        VerifyAccess();
        int old = IndexOf(id);
        if (old < 0 || index < 0 || index >= _items.Length || index == old) { return false; }
        var item = _items[old];
        Replace(_items.RemoveAt(old).Insert(index, item), _selected, preserveSelection: false);
        return true;
    }

    public override ImmutableArray<AccessibilityItem> GetAccessibilityItems() => _items.Select(item =>
    {
        Rect2D? bounds = null;
        if (Input?.PresentedSnapshot is { } snapshot && snapshot.TryConvertPoint(_views[item].Header, this, default, out var at) &&
            snapshot.TryGetPlacement(_views[item].Header, out var header))
        {
            bounds = new(at.X, at.Y, header.LocalBounds.Width, header.LocalBounds.Height);
        }
        return new AccessibilityItem(item.Id, null, new(AccessibleRole.TabItem, item.Header,
            item.Id == _selected ? StyleStates.Selected : StyleStates.None, true), bounds, null);
    }).ToImmutableArray();

    internal bool FocusHeader(string id) =>
        _items.FirstOrDefault(item => item.Id == id) is { } tab && _views[tab].Header.TryFocus();

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.TabList;

    internal void Replace(ImmutableArray<TabItem> items, string? selection, bool preserveSelection,
        bool notifySelection = true)
    {
        VerifyAccess();
        Visual.VerifyStructureAllowed();
        if (items.IsDefault) { throw new ArgumentException("Use an initialized tab array.", nameof(items)); }
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var contents = new HashSet<Visual>(ReferenceEqualityComparer.Instance);
        foreach (TabItem item in items)
        {
            if (item is null || !identities.Add(item.Id) || !contents.Add(item.Content) ||
                (item.Owner is not null && item.Owner != this) ||
                (item.Owner is null && (item.Content.Parent is not null || item.Content.Tree is not null)))
            {
                throw new InvalidOperationException("Tab IDs and content ownership must be unique.");
            }
        }
        if (preserveSelection && _selected is { } current && identities.Contains(current)) { selection = current; }
        selection ??= items.IsEmpty ? null : items[0].Id;
        if (selection is not null && !identities.Contains(selection)) { throw new ArgumentException("Unknown selection.", nameof(selection)); }

        InteractionDispatch.Current.Run(() =>
        {
            _generation++;
            foreach (TabItem item in _items)
            {
                if (items.Contains(item)) { continue; }
                TabVisuals old = _views[item];
                old.DetachObservation();
                old.Document.ReplaceSingleChild(null);
                _documents.RemoveChild(old.Document);
                _views.Remove(item);
                item.Owner = null;
            }

            foreach (TabItem item in items)
            {
                if (_views.ContainsKey(item)) { continue; }
                var view = new TabVisuals(this, item);
                _views.Add(item, view);
                item.Owner = this;
                _documents.AddChild(view.Document);
                if (Tree is not null) { view.AttachObservation(); }
            }
            _items = items;
            BarItems.Replace(_headers, ref _strips, items.Select(item => _views[item].Strip).ToImmutableArray());
            SetSelected(selection, notifySelection);
        });
    }

    protected override void OnAttachedToTree(VisualTree tree)
    {
        base.OnAttachedToTree(tree);
        foreach (var view in _views.Values) { view.AttachObservation(); }
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        foreach (var view in _views.Values) { view.DetachObservation(); }
        base.OnDetachedFromTree(tree);
    }

    private int IndexOf(string id)
    {
        for (int index = 0; index < _items.Length; index++) { if (_items[index].Id == id) { return index; } }
        return -1;
    }

    private void SetSelected(string? id, bool notify = true)
    {
        InteractionDispatch.Current.Run(() =>
        {
            string? previous = _selected;
            Visual? focused = Input?.FocusedVisual;
            bool moveFocus = false;
            _selected = id;
            foreach (var pair in _views)
            {
                bool active = pair.Key.Id == id;
                TabVisuals view = pair.Value;
                if (!active && DocumentContains(view, focused))
                {
                    view.LastFocus = focused;
                    moveFocus = true;
                }
                view.Document.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                view.Header.Select(active);
            }
            if (moveFocus && id is not null && IndexOf(id) is int index && index >= 0)
            {
                var next = _views[_items[index]];
                if (next.LastFocus is not { } previousFocus || Input?.TryFocus(previousFocus) != true)
                {
                    next.Header.TryFocus();
                }
            }
            if (notify) { WorkspaceEditing.Notify(SelectionChanged, this, previous, id); }
        });
    }

    private static bool DocumentContains(TabVisuals view, Visual? candidate)
    {
        for (Visual? node = candidate; node is not null; node = node.Parent)
        {
            if (node == view.Document) { return true; }
        }
        return false;
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        int index = -1;
        for (int i = 0; i < _items.Length; i++)
        {
            if (e.OriginalSource == _views[_items[i]].Header) { index = i; break; }
        }
        if (index < 0 || _items.IsEmpty) { return; }
        if (e.Input.LogicalKey == Key.Delete)
        {
            e.Handled = TryClose(_items[index].Id);
            return;
        }
        bool reverse = (e.Input.Modifiers & KeyModifiers.Shift) != 0;
        int? next = e.Input.LogicalKey switch
        {
            Key.Left => index - 1, Key.Right => index + 1, Key.Home => 0, Key.End => _items.Length - 1,
            Key.Tab when (e.Input.Modifiers & KeyModifiers.Control) != 0 => index + (reverse ? -1 : 1),
            _ => null
        };
        if (next is not int target) { return; }
        var item = _items[(target + _items.Length) % _items.Length];
        SetSelected(item.Id);
        _views[item].Header.TryFocus();
        e.Handled = true;
    }

    private void Drag(TabItem item, ulong generation, Point2D point, bool commit)
    {
        if (generation != _generation || item.Owner != this) { DragCanceled?.Invoke(); return; }
        if (WorkspaceDrag is { } dock) { dock(this, item.Id, point, commit); return; }
        if (!commit || Input?.PresentedSnapshot is not { } snapshot) { return; }
        for (int index = 0; index < _items.Length; index++)
        {
            var header = _views[_items[index]].Strip;
            if (snapshot.TryConvertPoint(null, header, point, out var local) &&
                snapshot.TryGetPlacement(header, out var place) && local.X >= 0 && local.X < place.LocalBounds.Width)
            {
                TryMove(item.Id, index);
                return;
            }
        }
    }

    private sealed class TabHeader : ButtonBase
    {
        internal void Select(bool selected) => SetSelected(selected);
        protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.TabItem;
    }

    private sealed class TabVisuals
    {
        private readonly TabControl _owner;
        private readonly TabItem _item;
        private readonly Button _close;
        private readonly TextBlock _title;
        private bool _observing;
        private bool _dragged;
        private ulong _generation;
        private PointerId? _pointer;

        internal TabVisuals(TabControl owner, TabItem item)
        {
            (_owner, _item) = (owner, item);
            Document = new() { Visibility = Visibility.Collapsed };
            Document.ReplaceSingleChild(item.Content);
            _title = new() { Text = item.Header, VerticalAlignment = LayoutAlignment.Center, Padding = new(6, 0, 6, 0) };
            Header = new() { Content = _title, MinHeight = 25, Template = item.HeaderTemplate };
            Styling.SetClasses(Header, ["tab"]);
            _close = new() { Width = 24, Content = new TextBlock { Text = "×" }, IsTabStop = false,
                AccessibleName = "Close " + item.Header, Visibility = item.IsClosable ? Visibility.Visible : Visibility.Collapsed };
            Styling.SetClasses(_close, ["compact"]);
            _close.AddHandler(ButtonBase.ActivatedEvent, (_, _) => owner.TryClose(item.Id));
            Header.AddHandler(ButtonBase.ActivatedEvent, (_, _) => owner.SetSelected(item.Id));
            Header.AddHandler(InputEvents.PointerPressed, Press, RoutingPhase.Tunnel);
            Header.AddHandler(InputEvents.DragUpdated, (_, e) => Update(e, false));
            Header.AddHandler(InputEvents.DragCompleted, (_, e) => Update(e, true));
            Header.AddHandler(InputEvents.DragCanceled, (_, _) => { _pointer = null; owner.DragCanceled?.Invoke(); });
            Header.AddHandler(InputEvents.KeyPressed, (_, e) =>
            {
                if (e.Input.LogicalKey == Key.Escape && _pointer is { } pointer)
                {
                    _ = Header.Input?.CancelDrag(pointer, Header);
                    e.Handled = true;
                }
            });
            Strip = new() { Orientation = Orientation.Horizontal };
            Strip.AddChild(Header);
            Strip.AddChild(_close);
        }

        internal ContentPresenter Document { get; }
        internal StackPanel Strip { get; }
        internal TabHeader Header { get; }
        internal Visual? LastFocus { get; set; }

        internal void AttachObservation()
        {
            if (_observing) { return; }
            _item.PropertyChanged += Refresh;
            _observing = true;
            Refresh(_item, default);
        }

        internal void DetachObservation()
        {
            if (!_observing) { return; }
            _item.PropertyChanged -= Refresh;
            _observing = false;
        }

        private void Refresh(PropertyObject _, PropertyChange change)
        {
            Header.Template = _item.HeaderTemplate;
            _title.Text = _item.Header;
            _close.AccessibleName = "Close " + _item.Header;
            _close.Visibility = _item.IsClosable ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Press(object? sender, PointerEventArgs e)
        {
            if (e.ChangedButton != PointerButton.Primary || Header.Input is not { } input ||
                !input.TryBeginDrag(e.Sample.Id, Header, e.ChangedButton)) { return; }
            _pointer = e.Sample.Id;
            _generation = _owner._generation;
            _dragged = false;
            _ = Header.TryFocus();
            e.Handled = true;
        }

        private void Update(DragEventArgs e, bool commit)
        {
            if (_pointer != e.PointerId) { return; }
            _dragged |= PlotFrame.Distance(e.StartPosition, e.Position) >= 6;
            if (commit) { _pointer = null; }
            if (_dragged) { _owner.Drag(_item, _generation, e.Position, commit); }
            else if (commit && _generation == _owner._generation) { _owner.SetSelected(_item.Id); }
        }
    }
}

