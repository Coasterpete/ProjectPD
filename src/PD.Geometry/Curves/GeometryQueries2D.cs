using QuantumDynamix.Mathematics;

namespace PD.Geometry;

public sealed record GeometryQueryOptions(double DistanceTolerance, int MaximumDepth = 24, int MaximumNodes = 65536);
public readonly record struct CurveClosestPoint(double Parameter, Point2D Point, double DistanceLowerBound, double DistanceUpperBound);
public readonly record struct PathClosestPoint(int ContourIndex, int SegmentIndex, CurveClosestPoint Closest);
public enum FillClassification { Outside, Inside, BoundaryBand, Indeterminate }
public enum HorizontalIntersectionKind { Isolated, Overlap, Unresolved }
public readonly record struct HorizontalIntersection(ParameterInterval Parameters, HorizontalIntersectionKind Kind);

public static class GeometryQueries2D
{
    public static Rect2D GetConservativeBounds(Curve2D curve, Affine2D? geometryToQuery = null)
    {
        ArgumentNullException.ThrowIfNull(curve);
        return Bounds([new(curve, 0, 0)], curve.Start, geometryToQuery ?? Affine2D.Identity);
    }

    public static Rect2D GetConservativeBounds(Path2D path, Affine2D? geometryToQuery = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Contours.Count == 0 ? default : Bounds(PathCurves(path, false), path.Contours[0].Start,
            geometryToQuery ?? Affine2D.Identity);
    }

    public static CurveClosestPoint ClosestPoint(Curve2D curve, Point2D query, GeometryQueryOptions options,
        Affine2D? geometryToQuery = null)
    {
        ArgumentNullException.ThrowIfNull(curve);
        Validate(options);
        QueryFrame frame = new(curve.Start, query, geometryToQuery ?? Affine2D.Identity);
        return FindClosest([new(curve, 0, 0)], frame, options).Closest;
    }

    public static PathClosestPoint ClosestPoint(Path2D path, Point2D query, GeometryQueryOptions options,
        Affine2D? geometryToQuery = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        Validate(options);
        Point2D origin = path.Contours.Count == 0 ? default : path.Contours[0].Start;
        return FindClosest(PathCurves(path, false), new(origin, query, geometryToQuery ?? Affine2D.Identity), options);
    }

    public static int? PickControlPoint(IReadOnlyList<Point2D> points, Point2D query, double radius,
        Affine2D? geometryToQuery = null)
    {
        ArgumentNullException.ThrowIfNull(points);
        GeometryValue.RequireExtent(radius, nameof(radius));
        Affine2D map = geometryToQuery ?? Affine2D.Identity;
        ExactBinary best = (ExactBinary)radius * radius;
        int? selected = null;
        for (int i = 0; i < points.Count; i++)
        {
            Point2D point = points[i];
            ExactBinary x = (ExactBinary)map.M11 * point.X + (ExactBinary)map.M12 * point.Y + map.OffsetX - query.X;
            ExactBinary y = (ExactBinary)map.M21 * point.X + (ExactBinary)map.M22 * point.Y + map.OffsetY - query.Y;
            ExactBinary squared = x * x + y * y;
            if (squared < best || (selected is null && !(squared > best)))
            {
                best = squared;
                selected = i;
            }
        }

        return selected;
    }

    public static FillClassification ClassifyFill(Path2D path, Point2D query, GeometryQueryOptions options,
        Affine2D? geometryToQuery = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        Validate(options);
        Affine2D map = geometryToQuery ?? Affine2D.Identity;
        if (((ExactBinary)map.M11 * map.M22 - (ExactBinary)map.M12 * map.M21).Sign == 0)
        {
            return FillClassification.Outside;
        }
        CurveEntry[] entries = PathCurves(path, true).ToArray();
        if (entries.Length == 0)
        {
            return FillClassification.Outside;
        }

        QueryFrame frame = new(entries[0].Curve.Start, query, map);
        try
        {
            if (!JoinsAreResolved(path, frame.Origin))
            {
                return FillClassification.Indeterminate;
            }
            CurveClosestPoint distance = FindClosest(entries, frame, options).Closest;
            if (distance.DistanceUpperBound <= options.DistanceTolerance)
            {
                return FillClassification.BoundaryBand;
            }
            if (distance.DistanceLowerBound <= options.DistanceTolerance)
            {
                return FillClassification.Indeterminate;
            }

            int work = 0;
            // A ray through a numerically uncertain join is avoidable. Rotation of
            // the ray keeps the query and winding rule the same.
            foreach (double slope in new[] { 0d, 0.5, -0.5, 1d, -1d })
            {
                Affine2D ray = new(1, slope, -slope, 1, 0, 0);
                int? winding = Winding(entries, frame, ray, options, ref work);
                if (winding is int count)
                {
                    bool inside = path.FillRule == FillRule.EvenOdd ? (count & 1) != 0 : count != 0;
                    return inside ? FillClassification.Inside : FillClassification.Outside;
                }
                if (work >= options.MaximumNodes) { break; }
            }
        }
        catch (GeometryConvergenceException)
        {
            return FillClassification.Indeterminate;
        }
        catch (ArithmeticException)
        {
            return FillClassification.Indeterminate;
        }

        return FillClassification.Indeterminate;
    }

    public static IReadOnlyList<HorizontalIntersection> FindParametersAtX(Curve2D curve, double x,
        double parameterTolerance, int maximumNodes = 65536)
    {
        ArgumentNullException.ThrowIfNull(curve);
        GeometryValue.RequireFinite(x, nameof(x));
        GeometryValue.RequireFinite(parameterTolerance, nameof(parameterTolerance));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parameterTolerance);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumNodes);

        int examined = 0;
        List<HorizontalIntersection> intersections = new();
        Point2D origin = new(x, curve.Start.Y);
        foreach (CertifiedSpan root in CertifiedSpans.For(curve, origin))
        {
            if (examined >= maximumNodes)
            {
                intersections.Add(new(new(root.Domain.Minimum, curve.Domain.Maximum), HorizontalIntersectionKind.Unresolved));
                break;
            }
            Visit(root, 0);
        }

        return intersections
            .OrderBy(hit => hit.Parameters.Minimum).ThenBy(hit => hit.Parameters.Maximum)
            .Distinct().ToList().AsReadOnly();

        void Visit(CertifiedSpan span, int depth)
        {
            if (++examined > maximumNodes)
            {
                intersections.Add(new(span.Domain, HorizontalIntersectionKind.Unresolved));
                return;
            }
            (double min, double max) = span.Project(new(1, 0));
            if (min > 0 || max < 0) { return; }

            if (span.HasExactConstantX(0))
            {
                intersections.Add(new(span.Domain, HorizontalIntersectionKind.Overlap));
                return;
            }

            SpanPoint start = span.Start;
            SpanPoint end = span.End;
            bool rootAtStart = start.MinX == 0 && start.MaxX == 0;
            bool rootAtEnd = end.MinX == 0 && end.MaxX == 0;
            bool opposite = (start.MaxX < 0 && end.MinX > 0) || (start.MinX > 0 && end.MaxX < 0);
            bool monotone = span.Increases(new(1, 0)) || span.Increases(new(-1, 0));
            if (monotone && (rootAtStart || rootAtEnd))
            {
                double parameter = rootAtStart ? span.Domain.Minimum : span.Domain.Maximum;
                intersections.Add(new(new(parameter, parameter), HorizontalIntersectionKind.Isolated));
                return;
            }
            if (monotone && opposite && span.Domain.Width <= parameterTolerance)
            {
                intersections.Add(new(span.Domain, HorizontalIntersectionKind.Isolated));
                return;
            }
            if (depth >= 24 || span.Domain.Width <= parameterTolerance)
            {
                intersections.Add(new(span.Domain, HorizontalIntersectionKind.Unresolved));
                return;
            }

            try
            {
                var (left, right) = span.Bisect();
                if (left.End.MinX <= 0 && left.End.MaxX >= 0)
                {
                    // If a dyadic midpoint is itself the root, keep a bracket
                    // spanning it. Subdividing into two separate searches would
                    // turn this simple crossing into two uncertain endpoint cases.
                    double quarter = left.Bisect().Left.Domain.Maximum;
                    double threeQuarters = right.Bisect().Left.Domain.Maximum;
                    CertifiedSpan middle = span.Trim(new(quarter, threeQuarters));
                    SpanPoint a = middle.Start;
                    SpanPoint b = middle.End;
                    if (((a.MaxX < 0 && b.MinX > 0) || (a.MinX > 0 && b.MaxX < 0)) &&
                        (middle.Increases(new(1, 0)) || middle.Increases(new(-1, 0))))
                    {
                        if (!monotone || !opposite)
                        {
                            Visit(left.Trim(new(span.Domain.Minimum, quarter)), depth + 1);
                            Visit(right.Trim(new(threeQuarters, span.Domain.Maximum)), depth + 1);
                        }
                        Visit(middle, depth + 1);
                        return;
                    }
                }
                Visit(left, depth + 1);
                Visit(right, depth + 1);
            }
            catch (ArithmeticException)
            {
                intersections.Add(new(span.Domain, HorizontalIntersectionKind.Unresolved));
            }
        }
    }

    private static PathClosestPoint FindClosest(IEnumerable<CurveEntry> entries, QueryFrame frame, GeometryQueryOptions options)
    {
        PriorityQueue<SearchNode, double> pending = new();
        SearchNode? best = null;
        double bestParameter = 0;
        EvaluationSide bestSide = EvaluationSide.Right;
        double upper = double.PositiveInfinity;
        int work = 0;
        foreach (CurveEntry entry in entries)
        {
            foreach (CertifiedSpan span in Spans(entry, frame.Origin))
            {
                Enqueue(new(entry, span, 0));
            }
        }
        if (best is null)
        {
            throw new InvalidOperationException("An empty path has no closest point.");
        }
        while (pending.TryPeek(out SearchNode next, out double lower))
        {
            if ((Interval.Point(upper) - Interval.Point(lower)).High <= options.DistanceTolerance)
            {
                CurveEntry chosen = best.Value.Entry;
                Point2D point = chosen.Curve.Evaluate(bestParameter, side: bestSide).Position;
                return new(chosen.Contour, chosen.Segment, new(bestParameter, point, Math.Min(lower, upper), upper));
            }
            if (next.Depth >= options.MaximumDepth || work >= options.MaximumNodes - 1)
            {
                throw Exhausted(next.Span.Domain, upper - lower);
            }
            pending.Dequeue();
            var (a, b) = next.Span.Bisect();
            Enqueue(new(next.Entry, a, next.Depth + 1));
            Enqueue(new(next.Entry, b, next.Depth + 1));
        }

        CurveEntry exact = best.Value.Entry;
        return new(exact.Contour, exact.Segment, new(bestParameter,
            exact.Curve.Evaluate(bestParameter, side: bestSide).Position, upper, upper));

        void Enqueue(SearchNode node)
        {
            if (++work > options.MaximumNodes)
            {
                throw Exhausted(node.Span.Domain, double.PositiveInfinity);
            }
            SpanBounds bounds = frame.Bounds(node.Span);
            double lower = DistanceBounds(bounds).Low;
            Candidate(node.Span.Start, node.Span.Domain.Minimum, EvaluationSide.Right);
            Candidate(node.Span.End, node.Span.Domain.Maximum, EvaluationSide.Left);
            if (lower <= upper)
            {
                pending.Enqueue(node, lower);
            }

            void Candidate(SpanPoint endpoint, double parameter, EvaluationSide side)
            {
                double value = DistanceBounds(SpanBounds.At(frame.Point(endpoint))).High;
                if (value < upper)
                {
                    upper = value;
                    best = node;
                    bestParameter = parameter;
                    bestSide = side;
                }
            }
        }

        GeometryConvergenceException Exhausted(ParameterInterval interval, double gap) => new(
            "Closest-point search exhausted its subdivision budget.", interval, work, gap, options.DistanceTolerance);
    }

    private static int? Winding(CurveEntry[] entries, QueryFrame frame, Affine2D ray, GeometryQueryOptions options, ref int work)
    {
        int winding = 0;
        Stack<(CertifiedSpan Span, int Depth)> pending = new();
        foreach (CurveEntry entry in entries)
        {
            foreach (CertifiedSpan original in Spans(entry, frame.Origin))
            {
                pending.Push((original, 0));
                while (pending.TryPop(out var item))
                {
                    if (++work > options.MaximumNodes) { return null; }
                    SpanBounds bounds = frame.Bounds(item.Span);
                    if (bounds.Left > 0 || bounds.Right < 0 || bounds.Top > 0 || bounds.Bottom < 0)
                    {
                        // The whole curve and its endpoint chord lie in the same
                        // convex hull avoiding the query. Replacing it preserves winding.
                        SpanPoint a = frame.Point(item.Span.Start).MapVector(ray);
                        SpanPoint b = frame.Point(item.Span.End).MapVector(ray);
                        int aSide = a.MaxY <= 0 ? -1 : a.MinY > 0 ? 1 : 0;
                        int bSide = b.MaxY <= 0 ? -1 : b.MinY > 0 ? 1 : 0;
                        if (aSide == 0 || bSide == 0) { return null; }
                        if (aSide == bSide) { continue; }
                        Interval cross = a.X * b.Y - a.Y * b.X;
                        if (aSide < bSide)
                        {
                            if (cross.Low > 0) { winding++; }
                            else if (cross.High >= 0) { return null; }
                        }
                        else
                        {
                            if (cross.High < 0) { winding--; }
                            else if (cross.Low <= 0) { return null; }
                        }
                    }
                    else
                    {
                        if (item.Depth >= options.MaximumDepth) { return null; }
                        var (left, right) = item.Span.Bisect();
                        pending.Push((right, item.Depth + 1));
                        pending.Push((left, item.Depth + 1));
                    }
                }
            }
        }
        return winding;
    }

    private static Interval DistanceBounds(SpanBounds bounds)
    {
        double minX = bounds.Left > 0 ? bounds.Left : bounds.Right < 0 ? -bounds.Right : 0;
        double minY = bounds.Top > 0 ? bounds.Top : bounds.Bottom < 0 ? -bounds.Bottom : 0;
        double maxX = Math.Max(Math.Abs(bounds.Left), Math.Abs(bounds.Right));
        double maxY = Math.Max(Math.Abs(bounds.Top), Math.Abs(bounds.Bottom));
        return new(ScaledHypot(minX, minY).Low, ScaledHypot(maxX, maxY).High);

        static Interval ScaledHypot(double x, double y)
        {
            double max = Math.Max(x, y);
            double min = Math.Min(x, y);
            if (min == 0) { return Interval.Point(max); }
            Interval scale = Interval.Point(max);
            Interval relative = Interval.Point(min).DividePositive(scale);
            return scale * (Interval.One + relative * relative).SquareRoot();
        }
    }

    private static Rect2D Bounds(IEnumerable<CurveEntry> entries, Point2D origin, Affine2D map)
    {
        QueryFrame frame = new(origin, default, map);
        SpanBounds? total = null;
        foreach (CurveEntry entry in entries)
        {
            foreach (CertifiedSpan span in Spans(entry, origin))
            {
                SpanBounds bounds = frame.Bounds(span);
                total = total is SpanBounds previous ? previous.Union(bounds) : bounds;
            }
        }
        if (total is not SpanBounds box) { return default; }
        double width = UpperDifference(box.Right, box.Left);
        double height = UpperDifference(box.Bottom, box.Top);
        if (box.Left + width < box.Right) { width = Math.BitIncrement(width); }
        if (box.Top + height < box.Bottom) { height = Math.BitIncrement(height); }
        return new(box.Left, box.Top, width, height);

        static double UpperDifference(double a, double b) => IntervalInput.Difference(a, b).High;
    }

    private static IEnumerable<CurveEntry> PathCurves(Path2D path, bool forFill)
    {
        for (int contourIndex = 0; contourIndex < path.Contours.Count; contourIndex++)
        {
            PathContour2D contour = path.Contours[contourIndex];
            Point2D current = contour.Start;
            Curve2D? first = null;
            Curve2D? last = null;
            for (int segmentIndex = 0; segmentIndex < contour.Segments.Count; segmentIndex++)
            {
                PathSegment2D segment = contour.Segments[segmentIndex];
                Curve2D curve = segment is CurvePathSegment2D advanced ? advanced.Curve : new SegmentCurve2D(current, segment);
                yield return new(curve, contourIndex, segmentIndex);
                first ??= curve;
                last = curve;
                current = segment.End;
            }
            if ((forFill || contour.IsClosed) && last is not null &&
                (current != contour.Start || (first != last && contour.Segments.Any(s => s is CurvePathSegment2D))))
            {
                yield return new(new SegmentCurve2D(current, new LinePathSegment2D(contour.Start)),
                    contourIndex, contour.Segments.Count, last, first);
            }
        }
    }

    private static IEnumerable<CertifiedSpan> Spans(CurveEntry entry, Point2D origin)
    {
        if (entry.ClosingFrom is null || entry.ClosingTo is null)
        {
            return CertifiedSpans.For(entry.Curve, origin);
        }
        SpanPoint from = CertifiedSpans.For(entry.ClosingFrom, origin).Last().End;
        SpanPoint to = CertifiedSpans.For(entry.ClosingTo, origin).First().Start;
        return [CertifiedSpan.Line(from, to)];
    }

    private static bool JoinsAreResolved(Path2D path, Point2D origin)
    {
        foreach (PathContour2D contour in path.Contours)
        {
            if (!contour.Segments.Any(s => s is CurvePathSegment2D or EllipticalArcSegment2D)) { continue; }
            SpanPoint? previousEnd = null;
            Point2D current = contour.Start;
            foreach (PathSegment2D segment in contour.Segments)
            {
                Curve2D curve = segment is CurvePathSegment2D advanced ? advanced.Curve : new SegmentCurve2D(current, segment);
                CertifiedSpan[] spans = CertifiedSpans.For(curve, origin).ToArray();
                if (previousEnd is SpanPoint end && (!end.IsPoint || end != spans[0].Start))
                {
                    return false;
                }
                previousEnd = spans[^1].End;
                current = segment.End;
            }
        }
        return true;
    }

    private static void Validate(GeometryQueryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        GeometryValue.RequireFinite(options.DistanceTolerance, nameof(options));
        if (options.DistanceTolerance <= 0 || options.MaximumDepth < 1 || options.MaximumNodes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(options));
        }
    }

    private readonly record struct CurveEntry(Curve2D Curve, int Contour, int Segment,
        Curve2D? ClosingFrom = null, Curve2D? ClosingTo = null);
    private readonly record struct SearchNode(CurveEntry Entry, CertifiedSpan Span, int Depth);

    private readonly struct QueryFrame
    {
        private readonly Affine2D _map;
        private readonly SpanPoint _offset;

        internal QueryFrame(Point2D origin, Point2D query, Affine2D map)
        {
            _map = map;
            Origin = origin;
            _offset = new(SpanPoint.Enclose((ExactBinary)map.M11 * origin.X + (ExactBinary)map.M12 * origin.Y + map.OffsetX - query.X),
                SpanPoint.Enclose((ExactBinary)map.M21 * origin.X + (ExactBinary)map.M22 * origin.Y + map.OffsetY - query.Y));
        }

        internal Point2D Origin { get; }
        internal SpanPoint Point(SpanPoint relative) => relative.MapVector(_map) + _offset;

        internal SpanBounds Bounds(CertifiedSpan span)
        {
            SpanBounds bounds = span.GetBounds(_map);
            SpanPoint minimum = new(Interval.Point(bounds.Left), Interval.Point(bounds.Top));
            SpanPoint maximum = new(Interval.Point(bounds.Right), Interval.Point(bounds.Bottom));
            return SpanBounds.At(minimum + _offset).Union(SpanBounds.At(maximum + _offset));
        }
    }
}
