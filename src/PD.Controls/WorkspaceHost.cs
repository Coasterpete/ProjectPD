using System.Collections.Immutable;
using PD.Core;
using PD.Geometry;
using PD.Layout;
using PD.Rendering;

namespace PD.Controls;

public enum DockRole { Document, Tool }
public enum DockDropPosition { Center, Left, Top, Right, Bottom }
public abstract record DockNode(string Id);
public sealed record DockGroup(string Id, DockRole Role, ImmutableArray<string> PaneIds,
    string? SelectedPaneId = null) : DockNode(Id);
public sealed record DockSplit(string Id, SplitDefinition Definition, DockNode First, DockNode Second) : DockNode(Id);
public sealed record WorkspaceLayout(DockNode Root, ImmutableArray<string> HiddenPaneIds);
public sealed record DockPane(DockRole Role, TabItem Tab);
public readonly record struct DockTarget(string GroupId, DockDropPosition Position, int Index = -1);

public sealed class WorkspaceHost : Control
{
    private readonly ContentPresenter _presenter = new();
    private readonly PreviewLayer _previewVisual;
    private readonly Dictionary<string, TabControl> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SplitView> _splits = new(StringComparer.Ordinal);
    private ImmutableArray<DockPane> _panes = [];
    private WorkspaceLayout? _layout;
    private IEditSink? _sink;
    private Preview? _preview;
    private bool _reconciling;

    public WorkspaceHost()
    {
        ProtectChildren = true;
        AddFrameworkChild(_presenter);
        _previewVisual = new(this) { HitTestMode = HitTestMode.None, ZIndex = int.MaxValue };
        AddFrameworkChild(_previewVisual);
    }

    public ImmutableArray<DockPane> Panes { get { VerifyAccess(); return _panes; } }
    public WorkspaceLayout? Layout { get { VerifyAccess(); return _layout; } }
    public IEditSink? EditSink
    {
        get { VerifyAccess(); return _sink; }
        set
        {
            VerifyAccess();
            _sink = value;
            foreach (var view in _splits.Values) { view.EditSink = value; }
        }
    }

    public event EventHandler<TabClosingEventArgs>? TabClosing;
    public event EventHandler<ValueChangedEventArgs<WorkspaceLayout?>>? LayoutChanged;

    public void SetWorkspace(ImmutableArray<DockPane> panes, WorkspaceLayout layout)
    {
        VerifyAccess();
        Visual.VerifyStructureAllowed();
        if (_reconciling) { throw new InvalidOperationException("Workspace ownership is being updated."); }
        ArgumentNullException.ThrowIfNull(layout);
        Validate(panes, layout);
        SetLayout(panes, layout);
    }

    public bool TryDock(string paneId, DockTarget target, string? newGroupId = null, string? newSplitId = null)
    {
        VerifyAccess();
        Visual.VerifyStructureAllowed();
        if (_layout is not { } layout || !Enum.IsDefined(target.Position) || target.Index < -1 ||
            layout.HiddenPaneIds.Contains(paneId)) { return false; }
        var groups = Nodes(layout.Root).OfType<DockGroup>().ToDictionary(group => group.Id, StringComparer.Ordinal);
        DockGroup? source = groups.Values.FirstOrDefault(group => group.PaneIds.Contains(paneId));
        if (source is null || !groups.TryGetValue(target.GroupId, out var destination)) { return false; }

        DockNode root;
        if (target.Position == DockDropPosition.Center)
        {
            if (destination.Role != source.Role) { return false; }
            int targetCount = destination.PaneIds.Length - (destination == source ? 1 : 0);
            int insert = target.Index < 0 ? targetCount : target.Index;
            if (insert > targetCount) { return false; }
            if (source == destination && insert == source.PaneIds.IndexOf(paneId)) { return false; }
            root = Rewrite(layout.Root, source.Id, RemovePane(source, paneId, layout.HiddenPaneIds));
            var newDestination = source == destination ? RemovePane(destination, paneId, layout.HiddenPaneIds) : destination;
            newDestination = newDestination with { PaneIds = newDestination.PaneIds.Insert(insert, paneId), SelectedPaneId = paneId };
            root = Rewrite(root, destination.Id, newDestination);
        }
        else
        {
            if (target.Index >= 0 || (source == destination && source.PaneIds.Length == 1)) { return false; }
            var ids = Nodes(layout.Root).Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
            newGroupId ??= NextId(ids, "group");
            if (string.IsNullOrWhiteSpace(newGroupId) || !ids.Add(newGroupId)) { return false; }
            newSplitId ??= NextId(ids, "split");
            if (string.IsNullOrWhiteSpace(newSplitId) || !ids.Add(newSplitId)) { return false; }

            var newSource = RemovePane(source, paneId, layout.HiddenPaneIds);
            var group = new DockGroup(newGroupId, source.Role, [paneId], paneId);
            var track = new GridTrack(GridUnit.Star, 1, 50);
            bool horizontal = target.Position is DockDropPosition.Left or DockDropPosition.Right;
            bool first = target.Position is DockDropPosition.Left or DockDropPosition.Top;
            DockGroup sibling = source == destination ? newSource : destination;
            var split = new DockSplit(newSplitId, new(horizontal ? Orientation.Horizontal : Orientation.Vertical, track, track),
                first ? group : sibling, first ? sibling : group);
            root = Rewrite(layout.Root, source.Id, newSource);
            root = Rewrite(root, destination.Id, split);
        }
        return Apply("Dock pane", layout with { Root = root });
    }

    public bool TrySetPaneVisible(string paneId, bool visible)
    {
        VerifyAccess();
        Visual.VerifyStructureAllowed();
        if (_layout is not { } layout || layout.HiddenPaneIds.Contains(paneId) != visible) { return false; }
        DockGroup? group = Nodes(layout.Root).OfType<DockGroup>().FirstOrDefault(item => item.PaneIds.Contains(paneId));
        if (group is null) { return false; }
        var hidden = visible ? layout.HiddenPaneIds.Remove(paneId) : layout.HiddenPaneIds.Add(paneId);
        string? selected = visible ? group.SelectedPaneId ?? paneId :
            group.SelectedPaneId != paneId ? group.SelectedPaneId : ChooseNext(group.PaneIds, group.PaneIds.IndexOf(paneId), hidden);
        return Apply(visible ? "Show workspace pane" : "Hide workspace pane",
            new(Rewrite(layout.Root, group.Id, group with { SelectedPaneId = selected }), hidden));
    }

    protected override AccessibleRole DefaultAccessibleRole => AccessibleRole.Group;

    protected override void OnDetachedFromTree(VisualTree tree)
    {
        ClearPreview();
        base.OnDetachedFromTree(tree);
    }

    private bool Apply(string description, WorkspaceLayout next)
    {
        Validate(_panes, next);
        using var edit = WorkspaceEditing.Begin(description, _layout, () => _layout,
            value => SetLayout(_panes, value!), EditSink);
        bool committed = false;
        InteractionDispatch.Current.Run(() => committed = edit.Update(next) && edit.Commit());
        return committed;
    }

    private void SetLayout(ImmutableArray<DockPane> panes, WorkspaceLayout layout)
    {
        if (_reconciling) { throw new InvalidOperationException("Workspace ownership is being updated."); }
        InteractionDispatch.Current.Run(() =>
        {
            WorkspaceLayout? previous = _layout;
            ClearPreview();
            _reconciling = true;
            try
            {
                Reconcile(panes, layout);
                _panes = panes;
                _layout = layout;
            }
            finally { _reconciling = false; }
            WorkspaceEditing.Notify(LayoutChanged, this, previous, layout);
        });
    }

    private void Reconcile(ImmutableArray<DockPane> panes, WorkspaceLayout state)
    {
        var byPane = panes.ToDictionary(pane => pane.Tab.Id, StringComparer.Ordinal);
        var hidden = state.HiddenPaneIds.ToHashSet(StringComparer.Ordinal);
        var nodes = Nodes(state.Root).ToDictionary(item => item.Id, StringComparer.Ordinal);
        var assigned = new Dictionary<TabControl, ImmutableArray<TabItem>>();
        foreach (DockGroup group in nodes.Values.OfType<DockGroup>())
        {
            if (!_groups.TryGetValue(group.Id, out var view))
            {
                view = CreateGroup(group.Id);
                _groups.Add(group.Id, view);
            }
            assigned[view] = group.PaneIds.Where(id => !hidden.Contains(id)).Select(id => byPane[id].Tab).ToImmutableArray();
        }

        // Release departing content first so moves between groups reuse the authored controls.
        foreach (TabControl view in _groups.Values)
        {
            ImmutableArray<TabItem> next = assigned.GetValueOrDefault(view, []);
            var retained = view.Items.Where(next.Contains).ToImmutableArray();
            if (retained.Length != view.Items.Length) { view.Replace(retained, null, preserveSelection: true, notifySelection: false); }
        }

        foreach (DockSplit split in nodes.Values.OfType<DockSplit>())
        {
            if (!_splits.ContainsKey(split.Id)) { _splits.Add(split.Id, CreateSplit(split.Id)); }
        }

        LayoutElement View(DockNode node) => node is DockGroup group ? _groups[group.Id] : _splits[node.Id];
        LayoutElement root = View(state.Root);
        if (_presenter.Content != root) { _presenter.ReplaceSingleChild(null); }
        foreach ((string id, var visual) in _splits)
        {
            DockSplit? split = nodes.GetValueOrDefault(id) as DockSplit;
            if (split is null || visual.FirstContent != View(split.First)) { visual.FirstContent = null; }
            if (split is null || visual.SecondContent != View(split.Second)) { visual.SecondContent = null; }
        }
        var visible = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (DockNode node in Nodes(state.Root).Reverse())
        {
            if (node is DockGroup group)
            {
                TabControl view = _groups[node.Id];
                var items = assigned[view];
                visible[node.Id] = !items.IsEmpty;
                if (!view.Items.SequenceEqual(items) || view.SelectedId != (group.SelectedPaneId ?? items.FirstOrDefault()?.Id))
                {
                    view.Replace(items, group.SelectedPaneId, preserveSelection: false, notifySelection: false);
                }
            }
            else if (node is DockSplit split)
            {
                var view = _splits[split.Id];
                view.FirstContent = View(split.First);
                view.SecondContent = View(split.Second);
                bool first = visible[split.First.Id], second = visible[split.Second.Id];
                visible[node.Id] = first || second;
                SplitPane collapsed = !first ? SplitPane.First : !second ? SplitPane.Second : split.Definition.CollapsedPane;
                view.Definition = split.Definition with { CollapsedPane = collapsed };
            }
            View(node).Visibility = visible[node.Id] ? Visibility.Visible : Visibility.Collapsed;
        }
        _presenter.ReplaceSingleChild(root);
        foreach (string id in _groups.Keys.Where(id => nodes.GetValueOrDefault(id) is not DockGroup).ToArray()) { _groups.Remove(id); }
        foreach (string id in _splits.Keys.Where(id => nodes.GetValueOrDefault(id) is not DockSplit).ToArray()) { _splits.Remove(id); }
    }

    private TabControl CreateGroup(string id)
    {
        var view = new TabControl { WorkspaceDrag = Drag };
        view.CloseInWorkspace = item =>
        {
            var args = new TabClosingEventArgs(item);
            TabClosing?.Invoke(this, args);
            return !args.Cancel && item.Owner == view && TrySetPaneVisible(item.Id, false);
        };
        view.DragCanceled += ClearPreview;
        view.SelectionChanged += (_, e) =>
        {
            if (_layout is not { } layout || _groups.GetValueOrDefault(id) != view ||
                view.SelectedId != e.NewValue || e.NewValue is not { } selected ||
                Nodes(layout.Root).FirstOrDefault(node => node.Id == id) is not DockGroup group ||
                group.SelectedPaneId == selected || !group.PaneIds.Contains(selected) || layout.HiddenPaneIds.Contains(selected)) { return; }
            _layout = layout with { Root = Rewrite(layout.Root, id, group with { SelectedPaneId = selected }) };
            WorkspaceEditing.Notify(LayoutChanged, this, layout, _layout);
        };
        return view;
    }

    private SplitView CreateSplit(string id)
    {
        var view = new SplitView { EditSink = _sink };
        view.DefinitionChanged += (_, e) =>
        {
            if (_layout is not { } layout || _splits.GetValueOrDefault(id) != view || view.Definition != e.NewValue ||
                Nodes(layout.Root).FirstOrDefault(node => node.Id == id) is not DockSplit split) { return; }
            var definition = e.NewValue with { CollapsedPane = split.Definition.CollapsedPane };
            if (definition == split.Definition) { return; }
            _layout = layout with { Root = Rewrite(layout.Root, id, split with { Definition = definition }) };
            WorkspaceEditing.Notify(LayoutChanged, this, layout, _layout);
        };
        return view;
    }

    private void Drag(TabControl from, string id, Point2D viewport, bool commit)
    {
        if (_layout is not { } model || Input?.PresentedSnapshot is not { } snapshot)
        {
            ClearPreview();
            return;
        }
        foreach ((string groupId, TabControl view) in _groups)
        {
            if (!snapshot.TryConvertPoint(null, view, viewport, out var local) ||
                !snapshot.TryGetPlacement(view, out var place) || !place.IsVisible || local.X < 0 ||
                local.Y < 0 || local.X >= place.LocalBounds.Width || local.Y >= place.LocalBounds.Height) { continue; }
            double width = place.LocalBounds.Width, height = place.LocalBounds.Height;
            DockDropPosition position = local.Y < 32 ? DockDropPosition.Center :
                local.X < width * 0.23 ? DockDropPosition.Left : local.X > width * 0.77 ? DockDropPosition.Right :
                local.Y < height * 0.27 ? DockDropPosition.Top : local.Y > height * 0.73 ? DockDropPosition.Bottom : DockDropPosition.Center;
            var roles = Nodes(model.Root).OfType<DockGroup>();
            if (position == DockDropPosition.Center && roles.First(item => item.Id == groupId).Role !=
                roles.First(item => item.PaneIds.Contains(id)).Role) { break; }
            var target = new DockTarget(groupId, position, position == DockDropPosition.Center && local.Y < 32
                ? Math.Clamp((int)(local.X / Math.Max(width / Math.Max(1, view.Items.Length), 1)), 0,
                    Math.Max(0, view.Items.Length - (view == from ? 1 : 0))) : -1);
            if (commit)
            {
                bool valid = _preview is { } preview && preview.Model == model && preview.Target == target;
                ClearPreview();
                if (valid) { TryDock(id, target); }
            }
            else if (snapshot.TryConvertPoint(view, this, default, out var origin))
            {
                _preview = new(model, target);
                _previewVisual.Area = PreviewBounds(origin, width, height, position);
                _previewVisual.InvalidateRender();
            }
            return;
        }
        ClearPreview();
    }

    private void ClearPreview()
    {
        _preview = null;
        if (_previewVisual.Area is not null) { _previewVisual.Area = null; _previewVisual.InvalidateRender(); }
    }

    private static Rect2D PreviewBounds(Point2D origin, double width, double height, DockDropPosition position) =>
        position switch
        {
            DockDropPosition.Left => new(origin.X, origin.Y, width * 0.33, height),
            DockDropPosition.Right => new(origin.X + width * 0.67, origin.Y, width * 0.33, height),
            DockDropPosition.Top => new(origin.X, origin.Y, width, height * 0.33),
            DockDropPosition.Bottom => new(origin.X, origin.Y + height * 0.67, width, height * 0.33),
            _ => new(origin.X + width * 0.25, origin.Y + height * 0.25, width * 0.5, height * 0.5)
        };

    private void Validate(ImmutableArray<DockPane> panes, WorkspaceLayout layout)
    {
        if (panes.IsDefault || layout.HiddenPaneIds.IsDefault || layout.Root is null)
        {
            throw new ArgumentException("Workspace arrays and root must be initialized.");
        }
        var byPane = new Dictionary<string, DockPane>(StringComparer.Ordinal);
        var contents = new HashSet<Visual>(ReferenceEqualityComparer.Instance);
        foreach (DockPane pane in panes)
        {
            if (pane?.Tab is not { } tab || !Enum.IsDefined(pane.Role) || !byPane.TryAdd(tab.Id, pane) ||
                !contents.Add(tab.Content) || (tab.Owner is { } other && !_groups.ContainsValue(other)) ||
                (tab.Owner is null && (tab.Content.Parent is not null || tab.Content.Tree is not null)) ||
                IsWorkspaceAncestor(tab.Content))
            {
                throw new ArgumentException("Each pane requires a unique tab and available content.", nameof(panes));
            }
        }
        var hidden = layout.HiddenPaneIds.ToHashSet(StringComparer.Ordinal);
        if (hidden.Count != layout.HiddenPaneIds.Length || hidden.Any(id => id is null || !byPane.ContainsKey(id)))
        {
            throw new ArgumentException("Hidden IDs must name distinct workspace panes.", nameof(layout));
        }
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        foreach (DockNode node in Nodes(layout.Root))
        {
            if (node is null || string.IsNullOrWhiteSpace(node.Id) || !nodes.Add(node.Id))
            {
                throw new ArgumentException("All docking nodes need distinct IDs.", nameof(layout));
            }
            switch (node)
            {
                case DockGroup group when Enum.IsDefined(group.Role) && !group.PaneIds.IsDefault:
                    foreach (string id in group.PaneIds)
                    {
                        if (id is null || !byPane.TryGetValue(id, out var pane) || pane.Role != group.Role || !assigned.Add(id))
                        {
                            throw new ArgumentException("A pane must occur in exactly one group matching its role.", nameof(layout));
                        }
                    }
                    if (group.SelectedPaneId is { } chosen && (!group.PaneIds.Contains(chosen) || hidden.Contains(chosen)))
                    {
                        throw new ArgumentException("The selected pane must be visible and belong to the group.", nameof(layout));
                    }
                    break;
                case DockSplit split when split.First is not null && split.Second is not null &&
                    Enum.IsDefined(split.Definition.Orientation) && Enum.IsDefined(split.Definition.CollapsedPane): break;
                default: throw new ArgumentException("Invalid docking node.", nameof(layout));
            }
        }
        if (assigned.Count != panes.Length) { throw new ArgumentException("Each pane needs a group.", nameof(layout)); }
    }

    private bool IsWorkspaceAncestor(Visual content)
    {
        for (Visual? visual = this; visual is not null; visual = visual.Parent)
        {
            if (visual == content) { return true; }
        }
        return false;
    }

    private static DockGroup RemovePane(DockGroup group, string id, ImmutableArray<string> hidden)
    {
        int index = group.PaneIds.IndexOf(id);
        var panes = group.PaneIds.RemoveAt(index);
        return group with { PaneIds = panes, SelectedPaneId = group.SelectedPaneId == id
            ? ChooseNext(panes, index, hidden) : group.SelectedPaneId };
    }

    private static string? ChooseNext(ImmutableArray<string> ids, int index, ImmutableArray<string> hidden)
    {
        for (int i = index; i < ids.Length; i++) { if (!hidden.Contains(ids[i])) { return ids[i]; } }
        for (int i = Math.Min(index - 1, ids.Length - 1); i >= 0; i--) { if (!hidden.Contains(ids[i])) { return ids[i]; } }
        return null;
    }

    private static string NextId(HashSet<string> used, string prefix)
    {
        int ordinal = 1;
        while (used.Contains(FormattableString.Invariant($"{prefix}-{ordinal}"))) { ordinal++; }
        return FormattableString.Invariant($"{prefix}-{ordinal}");
    }

    private static IEnumerable<DockNode> Nodes(DockNode node)
    {
        var pending = new Stack<DockNode>();
        pending.Push(node);
        while (pending.TryPop(out var current))
        {
            yield return current;
            if (current is DockSplit split) { pending.Push(split.Second); pending.Push(split.First); }
        }
    }

    private static DockNode Rewrite(DockNode node, string id, DockNode replacement)
    {
        if (node.Id == id) { return replacement; }
        if (node is not DockSplit split) { return node; }
        System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
        DockNode first = Rewrite(split.First, id, replacement), second = Rewrite(split.Second, id, replacement);
        return first == split.First && second == split.Second ? node : split with { First = first, Second = second };
    }

    private sealed record Preview(WorkspaceLayout Model, DockTarget Target);
    private sealed class PreviewLayer(WorkspaceHost owner) : LayoutElement
    {
        internal Rect2D? Area;
        protected override void OnRender(DrawingContext context, Rect2D bounds)
        {
            if (Area is { } area && owner.IndicatorBrush is { } brush) { context.StrokeRectangle(area, brush, new(2)); }
        }
    }
}

