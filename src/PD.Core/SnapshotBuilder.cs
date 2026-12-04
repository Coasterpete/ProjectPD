using PD.Geometry;
using PD.Rendering;

namespace PD.Core;

internal sealed class SnapshotBuilder(LayoutState? layout, VisualSnapshot? previous, bool compose)
{
    private readonly List<SnapshotNode> _nodes = new(previous?.NodeCount ?? 0);
    private readonly Dictionary<Visual, int> _indices = new(previous?.NodeCount ?? 0, ReferenceEqualityComparer.Instance);
    private readonly DrawingContext? _drawing = compose ? new() : null;
    private List<(Visual Visual, VisualRecording Recording)>? _recordings;

    internal void Capture(Visual? root)
    {
        if (root is null) { return; }

        var pending = new Stack<Visit>();
        pending.Push(new(root, -1));
        while (pending.TryPop(out Visit visit))
        {
            if (visit.Visual is not { } visual)
            {
                for (int state = 0; state < visit.DrawingStates; state++) { _drawing!.Pop(); }
                continue;
            }

            if (visual.Visibility == Visibility.Collapsed) { continue; }

            SnapshotNode? parent = visit.Parent < 0 ? null : _nodes[visit.Parent];
            bool visible = (parent?.Placement.IsVisible ?? true) && visual.Visibility == Visibility.Visible;
            Rect2D localBounds;
            Rect2D arrangedBounds;
            Size2D? desired = null;
            Affine2D translation = Affine2D.Identity;
            if (layout is not null && layout.Placements.TryGetValue(visual, out LayoutPlacement placement))
            {
                arrangedBounds = placement.Bounds;
                localBounds = new(0, 0, arrangedBounds.Width, arrangedBounds.Height);
                desired = placement.Desired;
                if (arrangedBounds.X != 0 || arrangedBounds.Y != 0)
                {
                    translation = Affine2D.CreateTranslation(arrangedBounds.X, arrangedBounds.Y);
                }
            }
            else
            {
                localBounds = visual.ReadLocalBounds();
                visual.Tree!.VerifyPreparationCurrent();
                arrangedBounds = localBounds;
            }

            Affine2D local = visual.ReadPresentationTransform();
            Affine2D translated = SnapshotTransform.Compose(translation,
                parent?.Placement.LocalToViewport ?? Affine2D.Identity);
            Affine2D world = SnapshotTransform.Compose(local, translated);
            Affine2D? inverse = Invert(visual, world);
            bool clipToBounds = visual.ClipToBounds;
            Path2D? clip = visual.Clip;
            var node = new SnapshotNode(visual, new(localBounds, arrangedBounds, desired, world, visible), inverse,
                visit.Parent, parent?.LastChild ?? -1, visual.HitTestMode, clipToBounds, clip, visual.HitGeometry);
            int index = _nodes.Count;
            _nodes.Add(node);
            _indices.Add(visual, index);
            if (parent is not null) { parent.LastChild = index; }

            if (visible && _drawing is not null)
            {
                int drawingStates = Record(node, local, translation, translated);
                if (drawingStates != 0) { pending.Push(new(null, -1, drawingStates)); }
            }
            else if (visible) { node.InteractionState = previous?.Find(visual)?.InteractionState; }

            IReadOnlyList<Visual> children = DrawingOrder(visual.ChildNodes);
            for (int child = children.Count - 1; child >= 0; child--)
            {
                pending.Push(new(children[child], index));
            }
        }
    }

    internal VisualSnapshot Finish(long version, Size2D viewport) =>
        new(version, viewport, _drawing?.Finish() ?? previous!.Commands, _nodes.ToArray(), _indices);

    internal void CommitRecordings()
    {
        if (_recordings is null) { return; }
        foreach (var entry in _recordings) { entry.Visual.Recording = entry.Recording; }
    }

    private Affine2D? Invert(Visual visual, Affine2D world)
    {
        if (world == Affine2D.Identity) { return Affine2D.Identity; }
        if (previous?.Find(visual) is { } prior && prior.Placement.LocalToViewport == world)
        {
            return prior.Inverse;
        }
        return SnapshotTransform.Invert(world);
    }

    private int Record(SnapshotNode node, Affine2D local, Affine2D translation, Affine2D translated)
    {
        DrawingContext drawing = _drawing!;
        int states = 0;
        if (translation != Affine2D.Identity)
        {
            drawing.PushRetainedTransform(translation, translated);
            states++;
        }
        if (local != Affine2D.Identity)
        {
            drawing.PushRetainedTransform(local, node.Placement.LocalToViewport);
            states++;
        }
        if (node.ClipToBounds) { drawing.PushClip(node.Placement.LocalBounds); states++; }
        if (node.Clip is { } clip) { drawing.PushClip(clip); states++; }

        Visual visual = node.Visual;
        if (visual.PresentationOpacity != 1) { drawing.PushOpacity(visual.PresentationOpacity); states++; }
        Rect2D bounds = node.Placement.LocalBounds;
        if (visual.Recording is not { } recording || recording.Revision != visual.RecordingRevision ||
            recording.Bounds != bounds)
        {
            if (RealizationDiagnostics.Current is { } work)
            {
                work.Recordings++;
                work.Probe?.Invoke("recording");
            }
            DrawingCommandList commands = visual.Record(bounds);
            recording = new(visual.RecordingRevision, bounds, commands, visual.CaptureInteractionState());
            (_recordings ??= []).Add((visual, recording));
        }
        drawing.Append(recording.Commands);
        node.InteractionState = recording.InteractionState;
        return states;
    }

    private static IReadOnlyList<Visual> DrawingOrder(IReadOnlyList<Visual> children)
    {
        for (int index = 1; index < children.Count; index++)
        {
            if (children[index - 1].ZIndex > children[index].ZIndex)
            {
                return children.OrderBy(child => child.ZIndex).ToArray();
            }
        }
        return children;
    }

    private readonly record struct Visit(Visual? Visual, int Parent, int DrawingStates = 0);
}
