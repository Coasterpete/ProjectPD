using PD.Core;
using PD.Geometry;
using PD.Input;
using PD.Layout;
using PD.Platform;
using PD.Rendering;
using PD.Themes;

namespace PD.Controls;

public sealed class ComboBox : ItemsControl
{
    public static readonly Property<double> MaxDropDownHeightProperty =
        Appearance<ComboBox, double>(nameof(MaxDropDownHeight), 240, PropertyEffects.Measure, IsPositive);
    private static readonly PropertyKey<bool> DropDownKey =
        Property<bool>.RegisterReadOnly<ComboBox>(nameof(IsDropDownOpen), new(false, PropertyEffects.Render));
    public static readonly Property<bool> IsDropDownOpenProperty = DropDownKey.Property;

    private ControlRoot? _dropDownRoot;
    private ItemViewport? _popup;
    private int _active = -1;
    private PointerId? _pressed;

    public ComboBox()
    {
        AddHandler(InputEvents.KeyPressed, KeyPressed);
        AddHandler(InputEvents.PointerPressed, Press);
        AddHandler(InputEvents.PointerReleased, Release);
        AddHandler(InputEvents.PointerCanceled, (_, e) =>
        {
            if (_pressed == e.Sample.Id) { ResetPress(); }
        }, handledEventsToo: true);
        AddHandler(InputEvents.PointerCaptureChanged, (_, e) =>
        {
            if (_pressed == e.PointerId && e.Current != this) { ResetPress(); }
        }, handledEventsToo: true);
        AddHandler(InputEvents.FocusLost, (_, _) =>
        {
            try { _ = CloseDropDown(); }
            finally { CancelPress(); }
        }, handledEventsToo: true);
    }

    public double MaxDropDownHeight { get => GetValue(MaxDropDownHeightProperty); set => SetValue(MaxDropDownHeightProperty, value); }
    public bool IsDropDownOpen => GetValue(IsDropDownOpenProperty);
    public event EventHandler<ValueChangedEventArgs<bool>>? DropDownChanged;

    public bool TryOpenDropDown()
    {
        VerifyStructureAllowed();
        if (IsDropDownOpen || Items.Length == 0 || Tree is not { } tree || !IsInputEligible(tree) ||
            Root is not { } root || Input is not { IsKeyboardActive: true } input ||
            input.FocusedVisual != this || input.PresentedSnapshot is not { } snapshot ||
            !snapshot.IsCurrentInputPath(this, tree) || !ControlRoot.TryPresentedAnchor(snapshot, this)) { return false; }
        return root.Open(this, input);
    }

    public bool CloseDropDown()
    {
        VerifyAccess();
        VerifyStructureAllowed();
        return _dropDownRoot?.Close(this) == true;
    }

    internal ItemViewport CreatePopup(ControlRoot root)
    {
        _dropDownRoot = root;
        _active = SelectedIndex >= 0 ? SelectedIndex : 0;
        var popup = new ItemViewport(this, index => Commit(index), () => _active) { StyleParent = this };
        _popup = popup;
        StyleChild = popup;
        popup.Reveal(_active);
        return popup;
    }

    internal void PublishOpen() => SetValue(DropDownKey, true);

    internal void PublishClosed()
    {
        StyleChild = null;
        _dropDownRoot = null;
        _popup = null;
        _active = -1;
        if (IsDropDownOpen) { SetValue(DropDownKey, false); }
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.ComboBox;
    internal override StyleStates ControlStates =>
        base.ControlStates | (IsDropDownOpen ? StyleStates.Expanded : StyleStates.None);
    internal override bool AffectsValueCascade(PropertyDefinition property) =>
        property == IsDropDownOpenProperty || base.AffectsValueCascade(property);

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        var sample = ItemRenderer is null ? GetRowText("Ag") : null;
        if (sample is null) { return new(18, ItemHeight); }
        return new(18, Math.Max(sample.Measurement.LogicalBounds.Height, sample.Measurement.InkBounds.Height));
    }

    protected override void OnRenderContent(DrawingContext context, Rect2D bounds)
    {
        double markerWidth = Math.Min(bounds.Width, 14);
        DrawRow(context, SelectedIndex, new(bounds.X, bounds.Y, bounds.Width - markerWidth, bounds.Height),
            active: false, markSelected: false);
        if (IndicatorBrush is { } brush)
        {
            StrokeGlyph.ChevronDown.Draw(context, new(bounds.Right - markerWidth, bounds.Y, markerWidth, bounds.Height), brush, 8);
        }
    }

    internal override void InvalidateRows(bool measure)
    {
        if (_popup is not { } popup) { return; }
        if (measure) { popup.InvalidateMeasure(); }
        else { popup.InvalidateRender(); }
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        InteractionDispatch.Current.Enqueue(() => { _ = CloseDropDown(); });
        _pressed = null;
        base.OnDetachedFromTree(tree);
    }

    protected override void OnPropertyChanged(PropertyChange change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty && IsDropDownOpen) { _ = CloseDropDown(); }
        if (change.Property == IsDropDownOpenProperty)
        {
            ControlEvents.Notify(DropDownChanged, this, (bool)change.OldValue!, (bool)change.NewValue!);
        }
    }

    private void KeyPressed(object? sender, KeyEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this) ||
            (e.Input.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0) { return; }
        Key key = e.Input.LogicalKey;
        bool alt = (e.Input.Modifiers & KeyModifiers.Alt) != 0;
        if (alt && key != Key.Down) { return; }
        if (IsDropDownOpen)
        {
            switch (key)
            {
                case Key.Tab: _ = CloseDropDown(); return;
                case Key.Escape: case Key.F4: _ = CloseDropDown(); break;
                case Key.Enter: case Key.NumpadEnter: case Key.Space:
                    if (!e.Input.IsRepeat) { Commit(_active); }
                    break;
                case Key.Up: case Key.Down: case Key.PageUp: case Key.PageDown: case Key.Home: case Key.End:
                    _active = MoveIndex(key, _active, _popup?.CommittedHeight ?? MaxDropDownHeight);
                    if (_active >= 0) { _popup?.Reveal(_active); }
                    _popup?.InvalidateRender();
                    break;
                default: return;
            }
        }
        else if (key is Key.Space or Key.Enter or Key.NumpadEnter or Key.F4 || (key == Key.Down && alt))
        {
            if (!e.Input.IsRepeat) { _ = TryOpenDropDown(); }
        }
        else if (key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            int next = MoveIndex(key, SelectedIndex, ItemHeight);
            if (next >= 0) { SelectedIndex = next; }
        }
        else { return; }
        e.Handled = true;
    }

    private void Press(object? sender, PointerEventArgs e)
    {
        if (_pressed is not null || e.ChangedButton != PointerButton.Primary || Items.Length == 0 ||
            !IsOwnedInput(e.OriginalSource)) { return; }
        _ = TryFocus();
        if (Input?.TryCapturePointer(e.Sample.Id, this) != true) { return; }
        _pressed = e.Sample.Id;
        e.Handled = true;
        SetPressed(true);
    }

    private void Release(object? sender, PointerEventArgs e)
    {
        if (_pressed != e.Sample.Id || e.ChangedButton != PointerButton.Primary) { return; }
        bool over = Input?.GetPointerState(e.Sample.Id) is { Captured: var captured, Over: var hit } &&
            captured == this && IsOwnedInput(hit);
        e.Handled = true;
        ResetPress();
        if (!over) { return; }
        if (!CloseDropDown()) { _ = TryOpenDropDown(); }
    }

    private void ResetPress()
    {
        _pressed = null;
        SetPressed(false);
    }

    private void CancelPress()
    {
        PointerId? pointer = _pressed;
        try { ResetPress(); }
        finally
        {
            if (pointer is PointerId id && Input?.GetPointerState(id)?.Captured == this)
            {
                _ = Input.ReleasePointerCapture(id, this);
            }
        }
    }

    private void Commit(int index)
    {
        if ((uint)index >= (uint)Items.Length || !IsDropDownOpen) { return; }
        ControlRoot? root = _dropDownRoot;
        ItemViewport? popup = _popup;
        InteractionDispatch.Current.Run(() =>
        {
            try { SelectedIndex = index; }
            finally { if (_dropDownRoot == root && _popup == popup) { _ = CloseDropDown(); } }
        });
    }
}

public sealed partial class ControlRoot : ContentControl
{
    private readonly PopupLayer _layer;
    private ComboBox? _owner;
    private ItemViewport? _popup;
    private InputManager? _popupInput;
    private ITextClipboard? _clipboard;
    private double _contentScale = 1;

    internal double ContentScale
    {
        get => _contentScale;
        set
        {
            VerifyAccess();
            VerifyMutationAllowed();
            if (!double.IsFinite(value) || value is < 0.75 or > 2) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (_contentScale == value) { return; }
            _contentScale = value;
            Presenter.LocalTransform = _layer.LocalTransform = new(value, 0, 0, value, 0, 0);
            InvalidateMeasure();
        }
    }

    public ControlRoot()
    {
        _layer = new(this);
        AddFrameworkChild(_layer);
        ClipToBounds = true;
        InitializeWorkspaceInput();
    }

    public ITextClipboard? Clipboard
    {
        get { VerifyAccess(); return _clipboard; }
        set { VerifyAccess(); VerifyMutationAllowed(); _clipboard = value; }
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Group;

    protected override Size2D MeasureContent(LayoutConstraint available)
    {
        var scaled = new LayoutConstraint(available.Width / _contentScale, available.Height / _contentScale);
        Size2D desired = base.MeasureContent(scaled);
        _ = MeasureChild(_layer, scaled);
        return new(desired.Width * _contentScale, desired.Height * _contentScale);
    }

    protected override void ArrangeContent(Rect2D bounds)
    {
        var scaled = new Rect2D(bounds.X, bounds.Y, bounds.Width / _contentScale, bounds.Height / _contentScale);
        base.ArrangeContent(scaled);
        ArrangeChild(_layer, scaled);
    }

    protected override void OnAttachedToTree(VisualTree tree)
    {
        base.OnAttachedToTree(tree);
        tree.GeometryChanged += GeometryChanged;
    }

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        tree.GeometryChanged -= GeometryChanged;
        StopWorkspaceInput();
        if (_owner is { } owner) { InteractionDispatch.Current.Enqueue(() => Close(owner)); }
        base.OnDetachedFromTree(tree);
    }

    internal bool Open(ComboBox owner, InputManager input)
    {
        if (Tree is not { } tree || tree.Root != this || owner.Tree != tree || owner == _owner) { return false; }
        bool opened = false;
        InteractionDispatch.Current.Run(() =>
        {
            CloseTransient();
            if (_owner is { } previous) { _ = Close(previous); }
            if (Tree != tree || owner.Tree != tree || input.FocusedVisual != owner || !owner.IsEffectivelyEnabled) { return; }
            ItemViewport popup = owner.CreatePopup(this);
            try
            {
                _layer.ReplaceSingleChild(popup);
                _owner = owner;
                _popup = popup;
                _popupInput = input;
                input.InterceptPrimaryPress = OutsidePress;
                input.PopupViewportLost = () => QueueDismiss(owner, popup);
                opened = true;
                owner.PublishOpen();
            }
            catch
            {
                if (!opened)
                {
                    popup.StyleParent = null;
                    _layer.ReplaceSingleChild(null);
                    owner.PublishClosed();
                }
                throw;
            }
        });
        return opened;
    }

    internal bool Close(ComboBox owner)
    {
        if (_owner != owner) { return false; }
        InteractionDispatch.Current.Run(() =>
        {
            ItemViewport? popup = _popup;
            InputManager? input = _popupInput;
            _owner = null;
            _popup = null;
            _popupInput = null;
            if (input is not null)
            {
                input.InterceptPrimaryPress = null;
                input.PopupViewportLost = null;
            }
            if (popup is not null) { popup.StyleParent = null; }
            try { _layer.ReplaceSingleChild(null); }
            finally { owner.PublishClosed(); }
        });
        return true;
    }

    private bool OutsidePress(Visual? hit)
    {
        if (_owner is not { } owner || _popup is not { } popup) { return false; }
        for (Visual? visual = hit; visual is not null; visual = visual.Parent)
        {
            if (visual == owner || visual == popup) { return false; }
        }
        QueueDismiss(owner, popup);
        return true;
    }

    private void QueueDismiss(ComboBox owner, ItemViewport popup) =>
        InteractionDispatch.Current.Enqueue(() => { if (_popup == popup) { _ = Close(owner); } });

    private void GeometryChanged(PropertyDefinition property)
    {
        if ((_owner is not null || _menuSession is not null) && (property == LocalTransformProperty || property == ClipProperty ||
            property == ClipToBoundsProperty || property == VisibilityProperty)) { _layer.InvalidateArrange(); }
    }

    internal static bool TryPresentedAnchor(VisualSnapshot snapshot, Visual owner)
    {
        if (snapshot.Find(owner) is not { Placement.IsVisible: true, Inverse: not null } node) { return false; }
        try
        {
            Rect2D bounds = node.Placement.LocalBounds;
            Point2D viewport = SnapshotTransform.Map(node.Placement.LocalToViewport, Center(bounds));
            var visible = new Rect2D(0, 0, snapshot.ViewportSize.Width, snapshot.ViewportSize.Height);
            if (bounds.Width == 0 || bounds.Height == 0 || !Contains(visible, viewport)) { return false; }
            for (Visual? visual = owner; visual is not null; visual = visual.Parent)
            {
                if (snapshot.Find(visual) is not { Inverse: { } inverse } parent ||
                    !WithinClip(parent.ClipToBounds, parent.Placement.LocalBounds, parent.Clip,
                        SnapshotTransform.Map(inverse, viewport))) { return false; }
            }
            return true;
        }
        catch (OverflowException) { return false; }
    }

    private sealed class PopupLayer : LayoutElement
    {
        private readonly ControlRoot _root;
        internal PopupLayer(ControlRoot root)
        {
            _root = root;
            ZIndex = int.MaxValue;
            ClipToBounds = true;
            HitTestMode = HitTestMode.ChildrenOnly;
            ProtectChildren = true;
        }

        internal override bool CanReuseArrangement => ChildNodes.Count == 0;

        protected override Size2D MeasureOverride(LayoutConstraint available)
        {
            if (_root._owner is { } owner && ChildNodes.FirstOrDefault() is ItemViewport viewport)
            {
                _ = MeasureChild(viewport, new(available.Width, Math.Min(available.Height ?? double.MaxValue, owner.MaxDropDownHeight)));
            }
            else if (ChildNodes.FirstOrDefault() is ItemViewport opening)
            {
                _ = MeasureChild(opening, available);
            }
            else if (ChildNodes.FirstOrDefault() is LayoutElement overlay) { _ = MeasureChild(overlay, available); }
            return default;
        }

        protected override void ArrangeOverride(Rect2D content)
        {
            if (ChildNodes.FirstOrDefault() is not ItemViewport popup)
            {
                if (ChildNodes.FirstOrDefault() is LayoutElement overlay) { ArrangeChild(overlay, content); }
                return;
            }
            ComboBox? owner = _root._owner;
            if (owner is not null && Placement(owner, GetChildDesiredSize(popup).Height, content) is Rect2D slot)
            {
                ArrangeChild(popup, slot);
                return;
            }
            ArrangeChild(popup, default);
            if (owner is not null)
            {
                Tree!.AfterPreparation(() =>
                {
                    if (_root._popup == popup) { _ = _root.Close(owner); }
                });
            }
        }

        private Rect2D? Placement(ComboBox owner, double desiredHeight, Rect2D content)
        {
            try
            {
                if (!TryWorld(owner, out Affine2D world, out Rect2D local) ||
                    !TryWorld(this, out Affine2D layer, out _) ||
                    SnapshotTransform.Invert(world) is null ||
                    SnapshotTransform.Invert(layer) is not Affine2D inverse ||
                    local.Width == 0 || local.Height == 0) { return null; }
                Point2D center = SnapshotTransform.Map(world, Center(local));
                Size2D viewport = LayoutPass.StagedViewport;
                if (!Contains(new(0, 0, viewport.Width, viewport.Height), center)) { return null; }
                for (Visual? node = owner; node is not null; node = node.Parent)
                {
                    if (!TryWorld(node, out Affine2D transform, out Rect2D bounds) ||
                        SnapshotTransform.Invert(transform) is not Affine2D toLocal ||
                        !WithinClip(node.ClipToBounds, bounds, node.Clip, SnapshotTransform.Map(toLocal, center)))
                    {
                        return null;
                    }
                }
                Affine2D map = SnapshotTransform.Compose(world, inverse);
                Point2D[] corners = [new(0, 0), new(local.Width, 0), new(0, local.Height), new(local.Width, local.Height)];
                Point2D[] anchor = corners.Select(point => SnapshotTransform.Map(map, point)).ToArray();
                double left = anchor.Min(point => point.X);
                double bottom = anchor.Max(point => point.Y);
                double top = anchor.Min(point => point.Y);
                double below = Math.Max(0, content.Bottom - Math.Clamp(bottom, content.Y, content.Bottom));
                double above = Math.Max(0, Math.Clamp(top, content.Y, content.Bottom) - content.Y);
                double targetHeight = Math.Min(owner.MaxDropDownHeight, desiredHeight);
                bool down = below >= targetHeight || below >= above;
                double height = Math.Min(targetHeight, down ? below : above);
                double width = Math.Min(content.Width, Math.Max(1, anchor.Max(point => point.X) - left));
                if (width <= 0 || height <= 0) { return null; }
                return new(Math.Clamp(left, content.X, content.Right - width),
                    down ? Math.Clamp(bottom, content.Y, content.Bottom - height) :
                        Math.Clamp(top - height, content.Y, content.Bottom - height), width, height);
            }
            catch (OverflowException) { return null; }
        }
    }

    internal static bool TryWorld(Visual visual, out Affine2D world, out Rect2D local)
    {
        world = Affine2D.Identity;
        local = default;
        if (!LayoutPass.TryGetStagedBounds(visual, out Rect2D initial)) { return false; }
        local = new(0, 0, initial.Width, initial.Height);
        for (Visual? node = visual; node is not null; node = node.Parent)
        {
            if (node.Visibility != Visibility.Visible || !LayoutPass.TryGetStagedBounds(node, out Rect2D arranged))
            {
                return false;
            }
            Affine2D nodeMap = SnapshotTransform.Compose(node.LocalTransform, Affine2D.CreateTranslation(arranged.X, arranged.Y));
            world = SnapshotTransform.Compose(world, nodeMap);
        }
        return true;
    }

    private static Point2D Center(Rect2D bounds) => new(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
    private static bool WithinClip(bool clipToBounds, Rect2D bounds, Path2D? clip, Point2D point) =>
        (!clipToBounds || Contains(bounds, point)) &&
        (clip is null || GeometryQueries2D.ClassifyFill(clip, point, new(1e-6)) == FillClassification.Inside);
    private static bool Contains(Rect2D bounds, Point2D point) =>
        point.X >= bounds.X && point.X < bounds.Right && point.Y >= bounds.Y && point.Y < bounds.Bottom;
}
