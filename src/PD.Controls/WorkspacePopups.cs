using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Themes;

namespace PD.Controls;

public sealed partial class ControlRoot
{
    private ImmutableArray<CommandBinding> _bindings = [];
    private MenuSession? _menuSession;
    private ToolTipRequest? _tip;
    private LayoutElement? _tipOverlay;
    private InputManager? _transientInput;

    public ImmutableArray<CommandBinding> CommandBindings
    {
        get { VerifyAccess(); return _bindings; }
        set
        {
            VerifyAccess();
            VerifyMutationAllowed();
            if (value.IsDefault) { throw new ArgumentException("Use an initialized binding array.", nameof(value)); }
            var gestures = new HashSet<KeyGesture>();
            foreach (var binding in value)
            {
                if (binding is null || binding.Command is null || !ApplicationGesture(binding.Gesture) ||
                    !gestures.Add(Normalize(binding.Gesture)))
                {
                    throw new ArgumentException("Bindings require unique ordinary Control or Control+Shift gestures.", nameof(value));
                }
            }
            _bindings = value;
        }
    }

    internal MenuSession? MenuSession => _menuSession;

    private void InitializeWorkspaceInput()
    {
        AddHandler(InputEvents.KeyPressed, RootKey);
        AddHandler(InputEvents.PointerReleased, ContextClick);
        AddHandler(InputEvents.PointerMoved, TipHover, handledEventsToo: true);
        AddHandler(InputEvents.PointerPressed, (_, _) => CloseTip(), RoutingPhase.Tunnel, handledEventsToo: true);
        AddHandler(InputEvents.PointerWheel, (_, _) => CloseTip(), RoutingPhase.Tunnel, handledEventsToo: true);
        AddHandler(InputEvents.PointerExited, (_, _) => CloseTip(), handledEventsToo: true);
    }

    private void StopWorkspaceInput()
    {
        InteractionDispatch.Current.Enqueue(CloseTransient);
    }

    internal bool OpenMenu(MenuBar? bar, ContextMenu? context, Visual owner, ImmutableArray<MenuItem> items, Point2D? local)
    {
        VerifyAccess();
        if (Tree is not { } tree || tree.Root != this || Input is not { IsKeyboardActive: true, PresentedSnapshot: { } snapshot } input ||
            !owner.IsInputEligible(tree) || !snapshot.IsCurrentInputPath(owner, tree) ||
            !snapshot.TryGetPlacement(owner, out var placement) || !TryPresentedAnchor(snapshot, owner))
        {
            return false;
        }
        Point2D point = local ?? new(0, placement.LocalBounds.Height);
        if (!snapshot.TryConvertPoint(owner, _layer, point, out _)) { return false; }
        CloseTransient();
        if (_owner is { } combo) { Close(combo); }
        if (!owner.IsInputEligible(tree) || Input != input) { return false; }

        var session = new MenuSession(this, bar, context, owner, input.FocusedVisual, local, items);
        _menuSession = session;
        _transientInput = input;
        try
        {
            _layer.ReplaceSingleChild(session.Overlay);
            input.InterceptPrimaryPress = DismissMenuPress;
            input.InterceptSecondaryPress = DismissMenuPress;
            input.PopupViewportLost = () => InteractionDispatch.Current.Enqueue(() => CloseMenu(session));
            session.Opened();
            return true;
        }
        catch
        {
            CloseMenu(session);
            throw;
        }
    }

    internal bool CloseMenu(MenuSession session, bool restoreFocus = true)
    {
        if (_menuSession != session) { return false; }
        InteractionDispatch.Current.Run(() =>
        {
            if (_menuSession != session) { return; }
            _menuSession = null;
            InputManager? input = _transientInput;
            _transientInput = null;
            if (input is not null)
            {
                input.InterceptPrimaryPress = null;
                input.InterceptSecondaryPress = null;
                input.PopupViewportLost = null;
            }
            try { _layer.ReplaceSingleChild(null); }
            finally
            {
                session.Closed();
                if (restoreFocus && Tree is not null && input == Input && input?.IsKeyboardActive == true)
                {
                    if (session.PreviousFocus is not { } previous || !input.TryFocus(previous))
                    {
                        if (!input.TryFocus(session.Owner)) { input.TryFocus(null); }
                    }
                }
            }
        });
        return true;
    }

    private void CloseTransient()
    {
        CloseTip();
        if (_menuSession is { } session) { CloseMenu(session); }
    }

    private bool DismissMenuPress(Visual? visual)
    {
        if (_menuSession is not { } session) { return false; }
        bool owner = false;
        for (Visual? node = visual; node is not null; node = node.Parent)
        {
            if (node == session.Overlay || node == session.Bar) { return false; }
            owner |= node == session.Owner;
        }
        InteractionDispatch.Current.Enqueue(() => CloseMenu(session));
        return !(owner && session.PassesOwnerPress);
    }

    private void RootKey(object? sender, KeyEventArgs e)
    {
        var input = e.Input;
        CloseTip();
        if (_menuSession is not null || _owner is not null) { return; }
        if (!input.IsRepeat && (input.LogicalKey == Key.ContextMenu ||
            input.LogicalKey == Key.F10 && (input.Modifiers & KeyModifiers.Shift) != 0 &&
                (input.Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) == 0))
        {
            for (Visual? target = e.OriginalSource; target is not null; target = target.Parent)
            {
                if (ContextMenu.GetMenu(target) is { } menu && menu.TryOpen(target))
                {
                    e.Handled = true;
                    return;
                }
            }
        }
        if (e.IsSystemKey) { return; }
        if (RouteShortcut(e, application: false)) { return; }
        if (input.IsRepeat) { _ = RouteShortcut(e, application: true); return; }
        var gesture = Normalize(new(input.LogicalKey, input.Modifiers));
        if (!ApplicationGesture(gesture)) { _ = RouteShortcut(e, application: true); return; }
        var binding = _bindings.FirstOrDefault(item => Normalize(item.Gesture) == gesture);
        if (binding is not null)
        {
            if (CanExecute(this, binding.Command, binding.Parameter))
            {
                e.Handled = true;
                Execute(this, binding.Command, binding.Parameter);
            }
            return;
        }

        MenuItem? candidate = null;
        foreach (Visual visual in Descendants())
        {
            if (visual is not MenuBar { IsEffectivelyEnabled: true } bar || bar.Visibility != Visibility.Visible) { continue; }
            foreach (MenuItem item in MenuItems(bar.Items))
            {
                if (item.Items.IsEmpty && item.Shortcut is { } shortcut && Normalize(shortcut) == gesture)
                {
                    if (candidate is not null) { return; }
                    candidate = item;
                }
            }
        }
        if (candidate is { IsMenuEnabled: true, Command: not null })
        {
            e.Handled = true;
            candidate.ActivateMenuLeaf(root: this);
            return;
        }
        _ = RouteShortcut(e, application: true);
    }

    private void ContextClick(object? sender, PointerEventArgs e)
    {
        if (e.ChangedButton != PointerButton.Secondary || _menuSession is not null) { return; }
        for (Visual? target = e.OriginalSource; target is not null; target = target.Parent)
        {
            if (ContextMenu.GetMenu(target) is { } menu && e.TryGetPosition(target, out var point) && menu.TryOpen(target, point))
            {
                e.Handled = true;
                return;
            }
        }
    }

    private void TipHover(object? sender, PointerEventArgs e)
    {
        if (_owner is not null || _menuSession is not null || e.Sample.Buttons != PointerButtons.None)
        {
            CloseTip();
            return;
        }
        Visual? owner = e.OriginalSource;
        while (owner is not null && ToolTipService.GetText(owner) is not { Length: > 0 }) { owner = owner.Parent; }
        if (owner is null || Tree is not { } tree || Input is not { IsKeyboardActive: true } input)
        {
            CloseTip();
            return;
        }
        if (_tip?.Owner == owner) { return; }
        CloseTip();
        _tip = new(owner, tree, new(e.Sample.X, e.Sample.Y));
        _transientInput = input;
        input.PopupViewportLost = CloseTip;
        ToolTipRequest request = _tip;
        request.Timer = new(_ =>
        {
            try { tree.Dispatcher.Post(() => ShowTip(request)); }
            catch (InvalidOperationException) { }
        }, null, ToolTipService.GetDelay(owner), Timeout.InfiniteTimeSpan);
    }

    private void ShowTip(ToolTipRequest request)
    {
        if (request != _tip) { return; }
        request.Timer?.Dispose();
        request.Timer = null;
        if (Tree != request.Tree || _owner is not null || _menuSession is not null ||
            Input is not { IsKeyboardActive: true, PresentedSnapshot: { } snapshot } input ||
            request.Owner.Tree != Tree || !snapshot.IsCurrentInputPath(request.Owner, request.Tree) ||
            ToolTipService.GetText(request.Owner) is not { Length: > 0 } value)
        {
            CloseTip();
            return;
        }
        var position = new MenuOverlay(new(request.Point.X + 10, request.Point.Y + 16)) { HitTestMode = HitTestMode.None };
        var label = new TextBlock { Text = value };
        Styling.SetClasses(label, ["popup"]);
        if (!Styling.TryFindResource(this, ReferenceControlThemes.Raised, out _))
        {
            label.Background = Background;
            label.Padding = new(5);
        }
        position.AddLevel(label, null);
        _tipOverlay = position;
        _layer.ReplaceSingleChild(position);
        _transientInput = input;
        input.PopupViewportLost = CloseTip;
    }

    private void CloseTip()
    {
        if (_tip is { } request) { request.Timer?.Dispose(); _tip = null; }
        if (_menuSession is null && _transientInput is { } input)
        {
            input.PopupViewportLost = null;
            _transientInput = null;
        }
        if (_tipOverlay is not null)
        {
            _tipOverlay = null;
            _layer.ReplaceSingleChild(null);
        }
    }

    private IEnumerable<Visual> Descendants()
    {
        var pending = new Stack<Visual>();
        if (Content is { } root) { pending.Push(root); }
        while (pending.TryPop(out var visual))
        {
            if (visual.Visibility != Visibility.Visible) { continue; }
            yield return visual;
            foreach (Visual child in visual.ChildNodes) { pending.Push(child); }
        }
    }

    private static IEnumerable<MenuItem> MenuItems(ImmutableArray<MenuItem> items)
    {
        var pending = new Stack<MenuItem>(items.Reverse());
        while (pending.TryPop(out var item))
        {
            if (!item.IsEnabled) { continue; }
            yield return item;
            foreach (var child in item.Items.Reverse()) { pending.Push(child); }
        }
    }

    private static KeyGesture Normalize(KeyGesture gesture) => new(gesture.Key,
        gesture.Modifiers & ~(KeyModifiers.CapsLock | KeyModifiers.NumLock | KeyModifiers.ScrollLock));

    private static bool ApplicationGesture(KeyGesture key) =>
        Normalize(key).Modifiers is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift) &&
        Enum.IsDefined(key.Key) && key.Key is not (Key.Unknown or Key.Control or Key.LeftControl or Key.RightControl or
            Key.Alt or Key.LeftAlt or Key.RightAlt or Key.Shift or Key.LeftShift or Key.RightShift or
            Key.LeftMeta or Key.RightMeta or Key.CapsLock or Key.NumLock or Key.ScrollLock);

    private sealed record ToolTipRequest(Visual Owner, VisualTree Tree, Point2D Point)
    {
        internal Timer? Timer;
    }
}

internal sealed class MenuSession
{
    private readonly ControlRoot _root;
    private readonly ContextMenu? _context;
    private readonly List<Level> _levels = [];
    internal MenuSession(ControlRoot root, MenuBar? bar, ContextMenu? context, Visual owner,
        Visual? previousFocus, Point2D? anchor, ImmutableArray<MenuItem> items)
    {
        _root = root;
        _context = context;
        Bar = bar;
        Owner = owner;
        PreviousFocus = previousFocus;
        Overlay = new(anchor, owner, () => Close()) { Focusable = true, IsTabStop = false, StyleParent = owner,
            HitTestMode = HitTestMode.ChildrenOnly };
        Overlay.AddHandler(InputEvents.KeyPressed, KeyPressed);
        Overlay.AddHandler(InputEvents.FocusLost, (_, _) => Close());
        AddLevel(items, null);
    }

    internal MenuOverlay Overlay { get; }
    internal bool PassesOwnerPress => _context?.PassOwnerPresses == true;
    internal MenuBar? Bar { get; }
    internal Visual Owner { get; }
    internal Visual? PreviousFocus { get; }

    internal void Opened()
    {
        _context?.SetSession(this);
        if (Owner is MenuItem item) { item.IsSubmenuOpen = true; item.InvalidateRender(); }
        _root.Input?.TryFocus(Overlay);
    }

    internal void Closed()
    {
        if (Owner is MenuItem item) { item.IsSubmenuOpen = false; item.InvalidateRender(); }
        _context?.SetSession(null);
        while (_levels.Count > 0) { RemoveLast(); }
        Overlay.StyleParent = null;
    }

    internal bool Close() => _root.CloseMenu(this);

    internal void Activate(MenuItem item, bool activationChecked = false, ActivationOrigin origin = ActivationOrigin.Keyboard)
    {
        if (_root.MenuSession != this || !item.IsMenuEnabled) { return; }
        int depth = _levels.FindIndex(level => level.Items.Contains(item));
        if (depth < 0) { return; }
        if (item.Items.IsEmpty)
        {
            InteractionDispatch.Current.Run(() =>
            {
                Close();
                item.ActivateMenuLeaf(activationChecked, origin, _root);
            });
            return;
        }
        while (_levels.Count > depth + 1) { RemoveLast(); }
        AddLevel(item.Items, item);
    }

    private void AddLevel(ImmutableArray<MenuItem> items, MenuItem? parent)
    {
        var panel = new StackPanel();
        var scroll = new ScrollViewer
        {
            Content = panel, Focusable = false, IsTabStop = false, MinWidth = 124,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Styling.SetClasses(scroll, ["popup"]);
        if (!Styling.TryFindResource(_root, ReferenceControlThemes.Raised, out _)) { scroll.Background = _root.Background; }
        foreach (MenuItem item in items)
        {
            item.Session = this;
            item.Focusable = false;
            panel.AddChild(item);
        }
        if (parent is not null) { parent.IsSubmenuOpen = true; parent.InvalidateRender(); }
        Overlay.AddLevel(scroll, parent);
        var level = new Level(items, panel, scroll, parent);
        _levels.Add(level);
        SetActive(level, items.FirstOrDefault(item => item.IsMenuEnabled));
    }

    private void RemoveLast()
    {
        Level level = _levels[^1];
        _levels.RemoveAt(_levels.Count - 1);
        Overlay.RemoveLevel(level.View);
        foreach (MenuItem item in level.Items)
        {
            level.Panel.RemoveChild(item);
            item.Highlight(false);
            item.Session = null;
        }
        if (level.Parent is { } parent) { parent.IsSubmenuOpen = false; parent.InvalidateRender(); }
    }

    private static void SetActive(Level level, MenuItem? next)
    {
        level.Active?.Highlight(false);
        level.Active = next;
        next?.Highlight(true);
        if (next is not null)
        {
            int index = level.Items.IndexOf(next);
            double row = index * next.MinHeight;
            double current = level.View.Metrics.Offset.Y;
            double height = level.View.Metrics.Viewport.Height;
            if (row < current) { level.View.ScrollTo(0, row); }
            else if (row + next.MinHeight > current + height) { level.View.ScrollTo(0, row + next.MinHeight - height); }
        }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (_levels.Count == 0 || e.IsSystemKey) { return; }
        var level = _levels[^1];
        var options = level.Items.Where(item => item.IsMenuEnabled).ToArray();
        int index = Array.IndexOf(options, level.Active);
        switch (e.Input.LogicalKey)
        {
            case Key.Escape:
            case Key.Left when _levels.Count > 1:
                if (_levels.Count > 1) { RemoveLast(); }
                else { Close(); }
                e.Handled = true;
                return;
            case Key.Tab: Close(); return;
            case Key.Enter:
            case Key.NumpadEnter:
            case Key.Space:
            case Key.Right:
                if (!e.Input.IsRepeat && level.Active is { } active &&
                    (e.Input.LogicalKey != Key.Right || !active.Items.IsEmpty)) { active.RequestActivation(); }
                e.Handled = true;
                return;
        }
        if (options.Length == 0) { return; }
        MenuItem? next = e.Input.LogicalKey switch
        {
            Key.Down => options[(index + 1) % options.Length],
            Key.Up => options[(index - 1 + options.Length) % options.Length],
            Key.Home => options[0],
            Key.End => options[^1],
            _ => null
        };
        if (next is null && e.Input.Modifiers == KeyModifiers.None)
        {
            var matches = options.Where(item => item.AccessKey == e.Input.LogicalKey).ToArray();
            if (matches.Length != 0)
            {
                next = matches[(Array.IndexOf(matches, level.Active) + 1) % matches.Length];
                if (matches.Length == 1 && !e.Input.IsRepeat) { next.RequestActivation(); }
            }
        }
        if (next is not null) { SetActive(level, next); e.Handled = true; }
    }

    private sealed record Level(ImmutableArray<MenuItem> Items, StackPanel Panel, ScrollViewer View, MenuItem? Parent)
    {
        internal MenuItem? Active;
    }
}

internal sealed class MenuOverlay(Point2D? anchor, Visual? owner = null, Action? invalidated = null) : LayoutElement
{
    private readonly List<(LayoutElement View, MenuItem? Parent)> _levels = [];
    internal override bool CanReuseArrangement => owner is null;
    internal void AddLevel(LayoutElement view, MenuItem? parent)
    {
        _levels.Add((view, parent));
        AddChild(view);
    }
    internal void RemoveLevel(LayoutElement view)
    {
        _levels.RemoveAll(level => level.View == view);
        RemoveChild(view);
    }
    protected override Size2D MeasureOverride(LayoutConstraint available)
    {
        foreach (var level in _levels) { _ = MeasureChild(level.View, available); }
        return default;
    }
    protected override void ArrangeOverride(Rect2D bounds)
    {
        Point2D position = anchor ?? default;
        if (owner is not null)
        {
            if (Tree is not { } tree || !owner.IsInputEligible(tree) ||
                !ControlRoot.TryWorld(owner, out var world, out var ownerBounds) ||
                !ControlRoot.TryWorld(this, out var local, out _) ||
                SnapshotTransform.Invert(local) is not { } inverse)
            {
                foreach (var level in _levels) { ArrangeChild(level.View, default); }
                if (invalidated is not null) { Tree?.AfterPreparation(invalidated); }
                return;
            }
            Point2D origin = anchor ?? new(0, ownerBounds.Height);
            position = SnapshotTransform.Map(inverse, SnapshotTransform.Map(world, origin));
        }
        Rect2D previous = default;
        foreach (var (view, parent) in _levels)
        {
            Size2D desired = GetChildDesiredSize(view);
            double width = Math.Min(bounds.Width, desired.Width), height = Math.Min(bounds.Height, desired.Height);
            double x = parent is null ? position.X : previous.Right;
            double y = parent is null ? position.Y : previous.Y;
            if (parent?.Parent is LayoutElement strip)
            {
                double offset = 0;
                foreach (var child in strip.ChildNodes)
                {
                    if (child == parent) { break; }
                    if (child is LayoutElement element && element.Visibility != Visibility.Collapsed)
                    {
                        offset += element.MinHeight;
                    }
                }
                y += offset;
                if (x + width > bounds.Right) { x = previous.X - width; }
            }
            else if (y + height > bounds.Bottom) { y -= height; }
            previous = new(Math.Clamp(x, bounds.X, bounds.Right - width),
                Math.Clamp(y, bounds.Y, bounds.Bottom - height), width, height);
            ArrangeChild(view, previous);
        }
    }
}

