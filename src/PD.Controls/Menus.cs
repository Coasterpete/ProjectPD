using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Vector;
using PD.Themes;

namespace PD.Controls;

public readonly record struct KeyGesture(Key Key, KeyModifiers Modifiers);
public sealed record CommandBinding(KeyGesture Gesture, IControlCommand Command, object? Parameter = null);

public abstract record ControlIcon;
public sealed record RasterControlIcon(RasterImage Source) : ControlIcon;
public sealed record VectorControlIcon(VectorAsset Source) : ControlIcon;
public enum MenuItemKind { Command, Check, Radio, Separator }

public sealed class MenuItem : ButtonBase
{
    public static readonly Property<string> HeaderProperty = Appearance<MenuItem, string>(nameof(Header), "",
        PropertyEffects.Measure, value => value is not null);
    public static readonly Property<ControlIcon?> IconProperty = Appearance<MenuItem, ControlIcon?>(nameof(Icon), null,
        PropertyEffects.Measure);
    public static readonly Property<MenuItemKind> KindProperty = Property<MenuItemKind>.Register<MenuItem>(
        nameof(Kind), new(MenuItemKind.Command, PropertyEffects.Measure, Enum.IsDefined));
    public static readonly Property<bool> IsCheckedProperty = Property<bool>.Register<MenuItem>(nameof(IsChecked), new(false));
    public static readonly Property<Key?> AccessKeyProperty = Property<Key?>.Register<MenuItem>(nameof(AccessKey), new(null));
    public static readonly Property<KeyGesture?> ShortcutProperty = Property<KeyGesture?>.Register<MenuItem>(nameof(Shortcut), new(null));
    private ImmutableArray<MenuItem> _items = [];
    private string? _shortcutDisplayText;

    public MenuItem()
    {
        MinHeight = 24;
        ClipToBounds = true;
    }

    public string Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public ControlIcon? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public MenuItemKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public bool IsChecked { get => GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }
    public string? RadioGroup { get; set; }
    public Key? AccessKey { get => GetValue(AccessKeyProperty); set => SetValue(AccessKeyProperty, value); }
    public KeyGesture? Shortcut { get => GetValue(ShortcutProperty); set => SetValue(ShortcutProperty, value); }
    public string? ShortcutDisplayText
    {
        get { VerifyAccess(); return _shortcutDisplayText; }
        set { VerifyAccess(); _shortcutDisplayText = value; InvalidateMeasure(); }
    }
    private string? ShortcutLabel => ShortcutDisplayText ?? (Shortcut is { } gesture ? MenuOwnership.Format(gesture) : null);
    public ImmutableArray<MenuItem> Items
    {
        get { VerifyAccess(); return _items; }
        set
        {
            Session?.Close();
            MenuOwnership.Replace(this, ref _items, value);
            InvalidateMeasure();
        }
    }

    public bool IsSubmenuOpen { get; internal set; }
    internal object? MenuOwner { get; set; }
    internal MenuSession? Session { get; set; }
    internal bool IsMenuEnabled => Kind != MenuItemKind.Separator && CanActivate();

    protected override AccessibleRole DefaultAccessibleRole => Kind == MenuItemKind.Separator ? AccessibleRole.Separator : AccessibleRole.MenuItem;
    protected override string? GetDefaultAccessibleName() => Header;
    internal override StyleStates ControlStates =>
        base.ControlStates | (IsSubmenuOpen ? StyleStates.Expanded : StyleStates.None);

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        Size2D content = base.MeasureContent(available);
        Size2D header = TextSize(LayoutText(Header));
        Size2D shortcut = ShortcutLabel is { } label ? TextSize(LayoutText(label)) : default;
        double adornments = (Icon is null && Kind == MenuItemKind.Command ? 0 : 22) + (_items.IsEmpty ? 0 : 16);
        return new(Math.Max(content.Width, header.Width + shortcut.Width + adornments + (shortcut.Width > 0 ? 26 : 12)),
            Math.Max(content.Height, Math.Max(24, header.Height + 4)));
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        if (Foreground is not { } brush) { return; }
        if (Kind == MenuItemKind.Separator)
        {
            context.DrawLine(new(new(bounds.X + 4, bounds.Y + bounds.Height / 2),
                new(bounds.Right - 4, bounds.Y + bounds.Height / 2)), brush, new(1));
            return;
        }
        if (IsSelected && IndicatorBrush is { } marker)
        {
            context.FillRectangle(new(bounds.X, bounds.Y, Math.Min(2, bounds.Width), bounds.Height), marker);
        }
        double left = bounds.X + 6;
        if (Icon is { } icon)
        {
            DrawIcon(context, icon, new(left, bounds.Y + (bounds.Height - 16) / 2, 16, 16));
            left += 22;
        }
        else if (Kind is MenuItemKind.Check or MenuItemKind.Radio)
        {
            if (IsChecked) { context.FillEllipse(new(new(left + 1, bounds.Y + bounds.Height / 2 - 3, 6, 6)), brush); }
            left += 22;
        }
        Label(Header, left);
        if (ShortcutLabel is { } label)
        {
            Label(label, bounds.Right - TextSize(LayoutText(label)).Width - (_items.IsEmpty ? 6 : 18));
        }
        if (!_items.IsEmpty && MenuOwner is not MenuBar) { Label("›", bounds.Right - 12); }

        void Label(string value, double x)
        {
            if (LayoutText(value) is { } text)
            {
                context.DrawText(text, new(x, bounds.Y + (bounds.Height - text.Measurement.LogicalBounds.Height) / 2), brush);
            }
        }
    }

    internal static void DrawIcon(DrawingContext context, ControlIcon icon, Rect2D slot)
    {
        if (slot.Width <= 0 || slot.Height <= 0) { return; }
        if (icon is RasterControlIcon raster) { context.DrawImage(raster.Source, raster.Source.FitWithin(slot)); }
        if (icon is VectorControlIcon vector) { context.DrawVectorAsset(vector.Source, slot); }
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCheckedProperty) { SetCheckedState(IsChecked); InvalidateRender(); }
        if (change.Property == KindProperty) { Focusable = Kind != MenuItemKind.Separator && MenuOwner is MenuBar; }
        if (change.Property == ShortcutProperty) { InvalidateMeasure(); }
    }

    internal void Highlight(bool value) { SetSelected(value); InvalidateRender(); }

    internal override bool TryHandleActivation(ActivationOrigin origin)
    {
        if (!IsMenuEnabled) { return true; }
        if (Session is { } session) { session.Activate(this, activationChecked: true, origin); return true; }
        if (MenuOwner is MenuBar bar) { bar.Open(this); return true; }
        if (MenuOwner is MenuItem or ContextMenu) { return true; }
        return false;
    }

    internal void ActivateMenuLeaf(bool activationChecked = false, ActivationOrigin origin = ActivationOrigin.Keyboard,
        ControlRoot? root = null)
    {
        if (!IsMenuEnabled) { return; }
        object? owner = MenuOwner;
        if (!activationChecked)
        {
            var args = new ActivatingEventArgs(origin);
            if (!DeliverInput(ActivatingEvent, args, requireVisible: false, () => MenuOwner == owner) || args.Cancel ||
                !IsMenuEnabled) { return; }
        }
        if (Kind == MenuItemKind.Check) { _ = EditValue(IsCheckedProperty, !IsChecked, BindingEditStage.Commit, out _); }
        if (Kind == MenuItemKind.Radio)
        {
            ImmutableArray<MenuItem> siblings = MenuOwner switch
            {
                MenuItem parent => parent.Items,
                MenuBar bar => bar.Items,
                ContextMenu context => context.Items,
                _ => []
            };
            List<PropertyEdit> edits = [PropertyEdit.Write(this, IsCheckedProperty, true)];
            foreach (MenuItem sibling in siblings)
            {
                if (sibling != this && sibling.Kind == MenuItemKind.Radio && sibling.RadioGroup == RadioGroup)
                {
                    edits.Add(PropertyEdit.Write(sibling, IsCheckedProperty, false));
                }
            }
            ApplyEdits(edits);
        }
        if (MenuOwner != owner || !IsMenuEnabled) { return; }
        if (Command is { } command) { ControlRoot.Execute(root ?? Root, command, CommandParameter); }
        if (MenuOwner == owner) { RaiseEvent(ActivatedEvent, new ActivationEventArgs(origin)); }
    }
}

public sealed class MenuBar : Control
{
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
    private ImmutableArray<MenuItem> _items = [], _visuals = [];

    public MenuBar()
    {
        ProtectChildren = true;
        AddFrameworkChild(_strip);
        AddHandler(InputEvents.KeyPressed, (_, e) =>
        {
            int index = e.OriginalSource is MenuItem item ? _items.IndexOf(item) : -1;
            if (index < 0 || e.IsSystemKey) { return; }
            if (e.Input.LogicalKey == Key.Down) { e.Handled = Open(_items[index]); }
            if (e.Input.LogicalKey is Key.Left or Key.Right)
            {
                int direction = e.Input.LogicalKey == Key.Right ? 1 : -1;
                for (int i = 0; i < _items.Length; i++)
                {
                    index = (index + direction + _items.Length) % _items.Length;
                    if (_items[index].IsMenuEnabled) { e.Handled = _items[index].TryFocus(); break; }
                }
            }
        });
    }
    public ImmutableArray<MenuItem> Items
    {
        get { VerifyAccess(); return _items; }
        set
        {
            Close();
            MenuOwnership.Replace(this, ref _items, value);
            BarItems.Replace(_strip, ref _visuals, value);
            foreach (var item in _items) { item.Focusable = item.Kind != MenuItemKind.Separator; }
        }
    }

    public bool IsMenuOpen => Root?.MenuSession?.Bar == this;
    public bool TryOpen() => !IsMenuOpen && Open(Input?.FocusedVisual as MenuItem is { } focused && _items.Contains(focused)
        ? focused : _items.FirstOrDefault(item => item.IsMenuEnabled));
    public bool Close() => Root?.MenuSession is { } session && session.Bar == this && session.Close();
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.MenuBar;
    internal bool Open(MenuItem? item)
    {
        if (item is null || !item.IsMenuEnabled || item.Tree != Tree) { return false; }
        if (item.Items.IsEmpty) { item.ActivateMenuLeaf(); return true; }
        if (Root?.MenuSession is { } session && session.Owner == item) { return session.Close(); }
        return Root?.OpenMenu(this, null, item, item.Items, null) == true;
    }
}

public sealed class ContextMenu : Control
{
    public static readonly Property<ContextMenu?> MenuProperty = Property<ContextMenu?>.RegisterAttached<ContextMenu, Visual>(
        "ContextMenu", new(null));
    private ImmutableArray<MenuItem> _items = [];
    private MenuSession? _session;
    public static ContextMenu? GetMenu(Visual visual) => visual.GetValue(MenuProperty);
    public static void SetMenu(Visual visual, ContextMenu? value) => visual.SetValue(MenuProperty, value);
    public ImmutableArray<MenuItem> Items
    {
        get { VerifyAccess(); return _items; }
        set { Close(); MenuOwnership.Replace(this, ref _items, value); }
    }
    public bool IsOpen => _session is not null;
    /// <summary>
    /// When set, a press on the owner closes the menu and still reaches the owner, so a double-click on the
    /// owner is not consumed by the menu's light dismissal. Other outside presses dismiss as usual.
    /// </summary>
    internal bool PassOwnerPresses { get; set; }
    public bool TryOpen(Visual owner, Point2D? ownerLocalAnchor = null)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(owner);
        return _session is null && !_items.IsEmpty && owner.Tree?.Root is ControlRoot root &&
            root.OpenMenu(null, this, owner, _items, ownerLocalAnchor);
    }
    public bool Close() => _session?.Close() == true;
    internal void SetSession(MenuSession? session) => _session = session;
    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Menu;
}

internal static class MenuOwnership
{
    internal static void Replace(object owner, ref ImmutableArray<MenuItem> previous, ImmutableArray<MenuItem> next)
    {
        Visual.VerifyStructureAllowed();
        if (next.IsDefault) { throw new ArgumentException("Use an initialized menu array.", nameof(next)); }
        var incoming = new HashSet<MenuItem>(ReferenceEqualityComparer.Instance);
        foreach (MenuItem item in next)
        {
            if (item is null || !incoming.Add(item) || (item.MenuOwner is not null && item.MenuOwner != owner) ||
                (item.MenuOwner is null && (item.Parent is not null || item.Tree is not null)))
            {
                throw new InvalidOperationException("A menu item needs a single owner.");
            }
            for (object? ancestor = owner; ancestor is MenuItem parent; ancestor = parent.MenuOwner)
            {
                if (parent == item) { throw new InvalidOperationException("A menu cannot contain itself."); }
            }
        }
        foreach (var item in previous) { if (!incoming.Contains(item)) { item.MenuOwner = null; } }
        foreach (var item in next) { item.MenuOwner = owner; }
        previous = next;
    }

    internal static string Format(KeyGesture gesture) =>
        ((gesture.Modifiers & KeyModifiers.Control) != 0 ? "Ctrl+" : "") +
        ((gesture.Modifiers & KeyModifiers.Shift) != 0 ? "Shift+" : "") + gesture.Key;
}

