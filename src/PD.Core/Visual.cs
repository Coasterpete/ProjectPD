using System.Collections;
using PD.Geometry;
using PD.Rendering;

namespace PD.Core;

public enum Visibility { Visible, Hidden, Collapsed }

public enum HitTestMode { Bounds, Geometry, ChildrenOnly, None }

/// <summary>A thread-owned node in the retained drawing tree.</summary>
public partial class Visual : PropertyObject
{
    public static readonly Property<int> ZIndexProperty = Property<int>.Register<Visual>(
        nameof(ZIndex), new(0, PropertyEffects.Render | PropertyEffects.HitTest));
    public static readonly Property<Visibility> VisibilityProperty = Property<Visibility>.Register<Visual>(
        nameof(Visibility), new(Visibility.Visible,
            PropertyEffects.Measure | PropertyEffects.Render | PropertyEffects.HitTest, Enum.IsDefined));
    public static readonly Property<Affine2D> LocalTransformProperty = Property<Affine2D>.Register<Visual>(
        nameof(LocalTransform), new(Affine2D.Identity, PropertyEffects.Render | PropertyEffects.HitTest));
    public static readonly Property<bool> ClipToBoundsProperty = Property<bool>.Register<Visual>(
        nameof(ClipToBounds), new(false, PropertyEffects.Render | PropertyEffects.HitTest));
    public static readonly Property<Path2D?> ClipProperty = Property<Path2D?>.Register<Visual>(
        nameof(Clip), new(null, PropertyEffects.Render | PropertyEffects.HitTest));
    public static readonly Property<HitTestMode> HitTestModeProperty = Property<HitTestMode>.Register<Visual>(
        nameof(HitTestMode), new(HitTestMode.Bounds, PropertyEffects.HitTest, Enum.IsDefined));
    public static readonly Property<Path2D?> HitGeometryProperty = Property<Path2D?>.Register<Visual>(
        nameof(HitGeometry), new(null, PropertyEffects.HitTest));

    [ThreadStatic] private static bool _deliveringLifecycle;

    private Visual? _parent;
    private List<Visual>? _children;
    private ChildrenView? _childrenView;
    private VisualTree? _tree;

    public Visual() { }

    public Visual? Parent { get { VerifyAccess(); return _parent; } }
    public IReadOnlyList<Visual> Children { get { VerifyAccess(); return _childrenView ??= new(this); } }
    public VisualTree? Tree { get { VerifyAccess(); return _tree; } }

    public int ZIndex { get => GetValue(ZIndexProperty); set => SetValue(ZIndexProperty, value); }
    public Visibility Visibility { get => GetValue(VisibilityProperty); set => SetValue(VisibilityProperty, value); }
    public Affine2D LocalTransform { get => GetValue(LocalTransformProperty); set => SetValue(LocalTransformProperty, value); }
    public bool ClipToBounds { get => GetValue(ClipToBoundsProperty); set => SetValue(ClipToBoundsProperty, value); }
    public Path2D? Clip { get => GetValue(ClipProperty); set => SetValue(ClipProperty, value); }
    public HitTestMode HitTestMode { get => GetValue(HitTestModeProperty); set => SetValue(HitTestModeProperty, value); }
    public Path2D? HitGeometry { get => GetValue(HitGeometryProperty); set => SetValue(HitGeometryProperty, value); }

    internal IReadOnlyList<Visual> ChildNodes => _children is null ? Array.Empty<Visual>() : _children;
    internal ulong MeasureRevision { get; private set; }
    internal ulong ArrangeRevision { get; private set; }
    internal ulong RecordingRevision { get; private set; }
    internal VisualRecording? Recording { get; set; }

    public void AddChild(Visual child)
    {
        VerifyAccess();
        InsertChild(ChildNodes.Count, child);
    }

    public void InsertChild(int index, Visual child)
        => InsertChildCore(index, child, framework: false);

    internal void AddFrameworkChild(Visual child) => InsertChildCore(ChildNodes.Count, child, framework: true);

    private void InsertChildCore(int index, Visual child, bool framework)
    {
        VerifyStructuralEdit();
        if (!framework) { VerifyChildrenAccessible(); }
        ArgumentNullException.ThrowIfNull(child);
        child.VerifyAccess();
        if (child._parent is not null || child._tree is not null)
        {
            throw new InvalidOperationException("The child already has a parent or belongs to a tree.");
        }

        VerifyInsertion(index, child, ChildNodes.Count, ChildNodes.Count + 1);
        var values = new PropertyBatch();
        values.Prepare([], child, this);
        List<Visual>? attaching = _tree is null ? null : CollectSubtree(child);
        (_children ??= []).Insert(index, child);
        child._parent = this;
        CommitOwnership(attaching, _tree);
        CompleteEdit(this, null, attaching, null, values);
    }

    public bool RemoveChild(Visual child)
    {
        VerifyStructuralEdit();
        ArgumentNullException.ThrowIfNull(child);
        child.VerifyAccess();
        if (!ReferenceEquals(child._parent, this)) { return false; }
        VerifyChildrenAccessible();
        var values = new PropertyBatch();
        values.Prepare([], child);

        List<Visual>? detaching = _tree is null ? null : CollectSubtree(child);
        _children!.RemoveAt(IndexOfChild(child));
        child._parent = null;
        CommitOwnership(detaching, null);
        CompleteEdit(this, detaching, null, _tree, values);
        return true;
    }

    public void MoveChild(int oldIndex, int newIndex)
    {
        VerifyStructuralEdit();
        VerifyChildrenAccessible();
        int count = ChildNodes.Count;
        if ((uint)oldIndex >= (uint)count) { throw new ArgumentOutOfRangeException(nameof(oldIndex)); }
        if ((uint)newIndex >= (uint)count) { throw new ArgumentOutOfRangeException(nameof(newIndex)); }
        if (oldIndex == newIndex) { return; }

        List<Visual> children = _children!;
        Visual child = children[oldIndex];
        children.RemoveAt(oldIndex);
        children.Insert(newIndex, child);
        InvalidateLayout(measure: true);
    }

    public void Reparent(Visual newParent, int index)
    {
        VerifyStructuralEdit();
        ArgumentNullException.ThrowIfNull(newParent);
        newParent.VerifyAccess();
        Visual oldParent = _parent ?? throw new InvalidOperationException("Only an existing child can be reparented.");
        oldParent.VerifyChildrenAccessible();
        newParent.VerifyChildrenAccessible();
        if (ReferenceEquals(oldParent, newParent))
        {
            newParent.MoveChild(newParent.IndexOfChild(this), index);
            return;
        }

        if (!ReferenceEquals(_tree, newParent._tree))
        {
            throw new InvalidOperationException("Detach the visual before moving it to a different tree.");
        }

        int count = newParent.ChildNodes.Count;
        newParent.VerifyInsertion(index, this, count, count + 1);
        var values = new PropertyBatch();
        values.Prepare([], this, newParent);
        List<Visual> newChildren = newParent._children ??= [];
        newChildren.EnsureCapacity(count + 1);
        oldParent._children!.RemoveAt(oldParent.IndexOfChild(this));
        newChildren.Insert(index, this);
        _parent = newParent;
        TopologyVersion++;
        oldParent.MarkLayoutDirty(measure: true);
        newParent.MarkLayoutDirty(measure: true);
        InteractionDispatch.Current.Run(() => values.Commit(beforeNotifications: () =>
        {
            if (_tree is { } tree)
            {
                try { tree.Invalidate(composition: true); }
                finally { tree.InteractionChanged?.Invoke(); }
            }
        }));
    }

    public void InvalidateRender()
    {
        VerifyAccess();
        VerifyMutationAllowed();
        RecordingRevision++;
        _tree?.Invalidate(composition: true);
    }

    protected virtual Rect2D GetLocalBounds() => default;
    protected virtual void OnRender(DrawingContext context, Rect2D localBounds) { }
    protected virtual void OnAttachedToTree(VisualTree tree) { }
    protected virtual void OnDetachedFromTree(VisualTree tree) { }
    internal virtual object? CaptureInteractionState() => null;
    internal void RefreshArrangedRecording()
    {
        if (!VisualTree.IsPreparingOnThread) { throw new InvalidOperationException("No snapshot is being prepared."); }
        RecordingRevision++;
    }

    internal virtual void ValidateChild(Visual child, int newCount)
    {
        if (child is ILayoutRoot)
        {
            throw new InvalidOperationException("A layout element requires a layout parent.");
        }
    }

    internal void ReplaceSingleChild(Visual? child)
    {
        VerifyStructuralEdit();
        Visual? previous = ChildNodes.Count == 0 ? null : ChildNodes[0];
        if (ReferenceEquals(previous, child)) { return; }

        if (child is not null)
        {
            child.VerifyAccess();
            if (child._parent is not null || child._tree is not null)
            {
                throw new InvalidOperationException("The child already has a parent or belongs to a tree.");
            }
            VerifyInsertion(0, child, ChildNodes.Count, 1);
            (_children ??= []).EnsureCapacity(1);
        }

        List<Visual>? detaching = _tree is not null && previous is not null ? CollectSubtree(previous) : null;
        List<Visual>? attaching = _tree is not null && child is not null ? CollectSubtree(child) : null;
        var values = new PropertyBatch();
        values.Prepare([], child, this, detaching: previous);
        _children?.Clear();
        if (previous is not null) { previous._parent = null; }
        if (child is not null)
        {
            _children!.Add(child);
            child._parent = this;
        }
        CommitOwnership(detaching, null);
        CommitOwnership(attaching, _tree);
        CompleteEdit(this, detaching, attaching, _tree, values);
    }

    internal static bool IsDeliveringLifecycle => _deliveringLifecycle;

    internal static void VerifyStructureAllowed()
    {
        VerifyMutationAllowed();
        if (_deliveringLifecycle || VisualTree.IsPreparingOnThread)
        {
            throw new InvalidOperationException("Visual structure cannot change during lifecycle delivery or snapshot preparation.");
        }
    }

    internal static List<Visual>? GetSubtree(Visual? root) => root is null ? null : CollectSubtree(root);

    internal static void CommitOwnership(List<Visual>? nodes, VisualTree? tree)
    {
        if (nodes is null) { return; }
        foreach (Visual node in nodes)
        {
            node._tree = tree;
            node.TopologyVersion++;
            node.Recording = null;
        }
    }

    internal static void DeliverLifecycle(List<Visual>? detaching, List<Visual>? attaching,
        VisualTree tree, ref Exception? failure)
    {
        _deliveringLifecycle = true;
        try
        {
            if (detaching is not null)
            {
                for (int index = detaching.Count - 1; index >= 0; index--)
                {
                    try { detaching[index].UpdateBindingAttachment(attached: false); }
                    catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                    try { detaching[index].OnDetachedFromTree(tree); }
                    catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                    try { detaching[index].RuntimeAttachmentChanged?.Invoke(false); }
                    catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                }
            }
            if (attaching is not null)
            {
                foreach (Visual visual in attaching)
                {
                    try { visual.OnAttachedToTree(tree); }
                    catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                    try { visual.UpdateBindingAttachment(attached: true); }
                    catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                    try { visual.RuntimeAttachmentChanged?.Invoke(true); }
                    catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                }
            }
        }
        finally { _deliveringLifecycle = false; }
    }

    internal Rect2D ReadLocalBounds() => GetLocalBounds();

    internal DrawingCommandList Record(Rect2D localBounds)
    {
        var context = new DrawingContext();
        OnRender(context, localBounds);
        _tree!.VerifyPreparationCurrent();
        return context.Finish();
    }

    internal void InvalidateLayout(bool measure)
    {
        VerifyAccess();
        VerifyMutationAllowed();
        MarkLayoutDirty(measure);
        _tree?.Invalidate(composition: true);
    }

    internal override void OnEffectivePropertyChanged(PropertyDefinition property)
    {
        PropertyEffects effects = property.Effects;
        if (property == OpacityProperty) { PresentationOpacity = Opacity; }
        if (property == TranslationProperty || property == ScaleProperty || property == RotationRadiansProperty)
        {
            UpdatePresentationComponents();
        }
        bool compose = property == VisibilityProperty || property == ZIndexProperty ||
            property == LocalTransformProperty || property == ClipProperty || property == ClipToBoundsProperty ||
            property == OpacityProperty || property == TranslationProperty || property == ScaleProperty ||
            property == RotationRadiansProperty;
        if (!compose && (effects & PropertyEffects.Render) != 0)
        {
            RecordingRevision++;
            compose = true;
        }
        if ((effects & (PropertyEffects.Measure | PropertyEffects.Arrange)) != 0)
        {
            MarkLayoutDirty((effects & PropertyEffects.Measure) != 0);
            compose = true;
        }
        if (_tree is not { } tree) { return; }
        try
        {
            if (compose || (effects & PropertyEffects.HitTest) != 0) { tree.Invalidate(compose); }
        }
        finally
        {
            if (property == VisibilityProperty || property == FocusableProperty || property == CursorProperty ||
                property == IsEnabledProperty)
            {
                tree.InteractionChanged?.Invoke();
            }
            if (compose || (effects & PropertyEffects.HitTest) != 0) { tree.GeometryChanged?.Invoke(property); }
        }
    }

    private static void CompleteEdit(Visual parent, List<Visual>? detaching,
        List<Visual>? attaching, VisualTree? previousTree, PropertyBatch values)
    {
        InteractionDispatch.Current.Run(() => values.Commit(beforeNotifications: () =>
        {
            Exception? failure = null;
            try { parent.InvalidateLayout(measure: true); }
            catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }

            if ((previousTree ?? parent._tree) is { } tree)
            {
                try { tree.InteractionChanged?.Invoke(); }
                catch (Exception exception) { CallbackFailures.Record(ref failure, exception); }
                DeliverLifecycle(detaching, attaching, tree, ref failure);
            }
            CallbackFailures.Throw(failure);
        }));
    }

    private void MarkLayoutDirty(bool measure)
    {
        for (Visual? current = this; current is not null; current = current._parent)
        {
            current.ArrangeRevision++;
            if (measure) { current.MeasureRevision++; }
        }
    }

    private void VerifyStructuralEdit()
    {
        VerifyAccess();
        VerifyStructureAllowed();
    }

    private void VerifyChildrenAccessible()
    {
        if (ProtectChildren) { throw new InvalidOperationException("These visual children belong to their control."); }
    }

    private void VerifyInsertion(int index, Visual child, int count, int newCount)
    {
        if ((uint)index > (uint)count) { throw new ArgumentOutOfRangeException(nameof(index)); }
        for (Visual? ancestor = this; ancestor is not null; ancestor = ancestor._parent)
        {
            if (ReferenceEquals(ancestor, child))
            {
                throw new InvalidOperationException("The insertion would create a visual cycle.");
            }
        }
        ValidateChild(child, newCount);
    }

    private int IndexOfChild(Visual child)
    {
        for (int index = 0; index < _children!.Count; index++)
        {
            if (ReferenceEquals(_children[index], child)) { return index; }
        }
        throw new InvalidOperationException("The child is missing from its parent.");
    }

    private static List<Visual> CollectSubtree(Visual root)
    {
        List<Visual> nodes = [];
        var pending = new Stack<Visual>();
        pending.Push(root);
        while (pending.TryPop(out Visual? visual))
        {
            nodes.Add(visual);
            IReadOnlyList<Visual> children = visual.ChildNodes;
            for (int index = children.Count - 1; index >= 0; index--) { pending.Push(children[index]); }
        }
        return nodes;
    }

    private sealed class ChildrenView(Visual owner) : IReadOnlyList<Visual>
    {
        public int Count { get { owner.VerifyAccess(); return owner.ChildNodes.Count; } }
        public Visual this[int index] { get { owner.VerifyAccess(); return owner.ChildNodes[index]; } }

        public IEnumerator<Visual> GetEnumerator()
        {
            owner.VerifyAccess();
            if (owner._children is null) { yield break; }

            foreach (Visual child in owner._children)
            {
                owner.VerifyAccess();
                yield return child;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

internal readonly record struct VisualRecording(ulong Revision, Rect2D Bounds, DrawingCommandList Commands,
    object? InteractionState);
