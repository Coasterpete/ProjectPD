using System.Runtime.CompilerServices;
using PD.Core;
using PD.Geometry;

namespace PD.Layout;

internal sealed class LayoutPass
{
    [ThreadStatic] private static LayoutPass? _active;

    private readonly Dictionary<LayoutElement, Measurement> _recent = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LayoutElement, Arrangement> _arranged = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Visual, LayoutPlacement> _placements = new(ReferenceEqualityComparer.Instance);
    private Evaluation? _evaluation;
    private readonly LayoutCache? _previous;
    private readonly Size2D _viewport;
    private (LayoutElement Element, Rect2D Bounds)? _arranging;

    private LayoutPass(LayoutCache? previous, Size2D viewport) => (_previous, _viewport) = (previous, viewport);

    internal static LayoutState Prepare(LayoutElement root, Size2D viewport, LayoutState? previous)
    {
        LayoutCache? cache = previous?.Cache as LayoutCache;
        if (cache is not null && !ReferenceEquals(cache.Root, root)) { cache = null; }
        if (cache is not null && cache.Viewport == viewport && cache.Revision == root.ArrangeRevision)
        {
            return previous!;
        }

        var pass = new LayoutPass(cache, viewport);
        _active = pass;
        try
        {
            if (root.Visibility != Visibility.Collapsed)
            {
                Measurement measurement = pass.Measure(root, new(viewport.Width, viewport.Height));
                pass.Arrange(root, measurement, new(0, 0, viewport.Width, viewport.Height));
            }
            return new(pass._placements, new LayoutCache(root, viewport, root.ArrangeRevision, pass._arranged));
        }
        finally { _active = null; }
    }

    internal static Size2D MeasureChild(LayoutElement parent, LayoutElement child, LayoutConstraint available)
    {
        LayoutPass pass = RequireEvaluation(parent, child);
        Evaluation evaluation = pass._evaluation!;
        if (evaluation.Measurement is not null)
        {
            throw new InvalidOperationException("Measure children during MeasureOverride.");
        }
        if (child.Visibility == Visibility.Collapsed) { return default; }

        Measurement measured = pass.Measure(child, available);
        (evaluation.MeasuredChildren ??= new(ReferenceEqualityComparer.Instance))[child] = measured;
        return measured.Outer;
    }

    internal static Size2D GetChildDesiredSize(LayoutElement parent, LayoutElement child)
    {
        LayoutPass pass = RequireEvaluation(parent, child);
        if (child.Visibility == Visibility.Collapsed) { return default; }

        return pass.FindMeasurement(child).Outer;
    }

    internal static void ArrangeChild(LayoutElement parent, LayoutElement child, Rect2D slot)
    {
        LayoutPass pass = RequireEvaluation(parent, child);
        Evaluation evaluation = pass._evaluation!;
        if (evaluation.Measurement is null)
        {
            throw new InvalidOperationException("Arrange children during ArrangeOverride.");
        }
        if (child.Visibility == Visibility.Collapsed) { return; }

        Measurement measured = pass.FindMeasurement(child);
        if (!(evaluation.ArrangedChildren ??= new(ReferenceEqualityComparer.Instance)).Add(child))
        {
            throw new InvalidOperationException("A layout child can be arranged only once per pass.");
        }
        (evaluation.Slots ??= []).Add(new(child, measured, slot));
    }

    private Measurement Measure(LayoutElement element, LayoutConstraint available)
    {
        if (_recent.TryGetValue(element, out Measurement? recent) && recent.Matches(element, available))
        {
            return recent;
        }
        if (_previous is not null && _previous.Elements.TryGetValue(element, out Arrangement? arranged) &&
            arranged.Measurement.Matches(element, available))
        {
            return arranged.Measurement;
        }
        RuntimeHelpers.EnsureSufficientExecutionStack();

        Evaluation? outer = _evaluation;
        var current = new Evaluation(element);
        _evaluation = current;
        try
        {
            if (RealizationDiagnostics.Current is { } work) { work.Measures++; }
            var size = element.EvaluateMeasure(available);
            var result = new Measurement(element.MeasureRevision, available, size.Extent, size.Outer,
                current.MeasuredChildren);
            _recent[element] = result;
            return result;
        }
        finally { _evaluation = outer; }
    }

    private void Arrange(LayoutElement root, Measurement measurement, Rect2D rootSlot)
    {
        var pending = new Stack<ChildSlot>();
        pending.Push(new(root, measurement, rootSlot));
        while (pending.TryPop(out ChildSlot current))
        {
            LayoutElement element = current.Child;
            Arrangement result;
            if (element.CanReuseArrangement && _previous is not null &&
                _previous.Elements.TryGetValue(element, out Arrangement? prior) &&
                prior.Revision == element.ArrangeRevision && prior.Slot == current.Slot &&
                ReferenceEquals(prior.Measurement, current.Measurement))
            {
                result = prior;
            }
            else
            {
                Rect2D bounds = element.CalculateArrangement(current.Slot, current.Measurement.Extent);
                var evaluation = new Evaluation(element) { Measurement = current.Measurement };
                _evaluation = evaluation;
                _arranging = (element, bounds);
                if (RealizationDiagnostics.Current is { } work) { work.Arranges++; }
                try { element.EvaluateArrange(bounds); }
                finally { _evaluation = null; _arranging = null; }

                IReadOnlyList<Visual> children = element.ChildNodes;
                for (int index = 0; index < children.Count; index++)
                {
                    if (children[index] is LayoutElement child && child.Visibility != Visibility.Collapsed &&
                        !(evaluation.ArrangedChildren?.Contains(child) ?? false))
                    {
                        throw new InvalidOperationException("ArrangeOverride must arrange each non-collapsed layout child.");
                    }
                }
                result = new(current.Measurement, element.ArrangeRevision, current.Slot, bounds,
                    evaluation.Slots is { } slots ? slots.ToArray() : []);
            }

            _placements.Add(element, new(result.Bounds, result.Measurement.Outer));
            _arranged.Add(element, result);
            for (int index = result.Children.Length - 1; index >= 0; index--)
            {
                pending.Push(result.Children[index]);
            }
        }
    }

    internal static Size2D StagedViewport => _active?._viewport ??
        throw new InvalidOperationException("Viewport requires an active layout pass.");

    internal static bool TryGetStagedBounds(Visual visual, out Rect2D bounds)
    {
        if (_active?._arranging is { } current && current.Element == visual)
        {
            bounds = current.Bounds;
            return true;
        }
        if (_active is { } pass && pass._placements.TryGetValue(visual, out LayoutPlacement placement))
        {
            bounds = placement.Bounds;
            return true;
        }
        bounds = default;
        return false;
    }

    private Measurement FindMeasurement(LayoutElement child)
    {
        var children = _evaluation!.Measurement?.Children ?? _evaluation.MeasuredChildren;
        return children is not null && children.TryGetValue(child, out Measurement? measured)
            ? measured : throw new InvalidOperationException("Measure a layout child before using its desired size.");
    }

    private static LayoutPass RequireEvaluation(LayoutElement parent, LayoutElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        parent.VerifyAccess();
        if (_active is not { } pass || !ReferenceEquals(pass._evaluation?.Element, parent))
        {
            throw new InvalidOperationException("Child layout helpers require the current layout callback.");
        }
        parent.Tree!.VerifyPreparationCurrent();
        if (!ReferenceEquals(child.Parent, parent))
        {
            throw new ArgumentException("The visual is not a direct layout child.", nameof(child));
        }
        return pass;
    }

    private sealed class Evaluation(LayoutElement element)
    {
        internal readonly LayoutElement Element = element;
        internal Measurement? Measurement;
        internal Dictionary<LayoutElement, Measurement>? MeasuredChildren;
        internal HashSet<LayoutElement>? ArrangedChildren;
        internal List<ChildSlot>? Slots;
    }

    private sealed record LayoutCache(LayoutElement Root, Size2D Viewport, ulong Revision,
        Dictionary<LayoutElement, Arrangement> Elements);

    private sealed record Measurement(ulong Revision, LayoutConstraint Available, Size2D Extent, Size2D Outer,
        Dictionary<LayoutElement, Measurement>? Children)
    {
        internal bool Matches(LayoutElement element, LayoutConstraint available) =>
            Revision == element.MeasureRevision && Available == available;
    }

    private sealed record Arrangement(Measurement Measurement, ulong Revision, Rect2D Slot, Rect2D Bounds,
        ChildSlot[] Children);

    private readonly record struct ChildSlot(LayoutElement Child, Measurement Measurement, Rect2D Slot);
}
