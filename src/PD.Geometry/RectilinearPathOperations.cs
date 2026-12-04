using QuantumDynamix.Mathematics;

namespace PD.Geometry;

public enum PathBooleanOperation { Union, Intersection, Subtraction, ExclusiveOr }

/// <summary>Boolean operations on closed, axis-aligned line contours in a common coordinate system.</summary>
public static class RectilinearPathOperations
{
    public static Path2D OutlineStraightStroke(LineSegment2D segment, double width, bool squareCaps, out double maximumError)
    {
        if (!(width > 0) || !double.IsFinite(width) || segment.Start == segment.End)
        {
            throw new ArgumentException("A straight outline requires a nonzero line and a positive finite width.");
        }
        Interval dx = IntervalInput.Difference(segment.End.X, segment.Start.X);
        Interval dy = IntervalInput.Difference(segment.End.Y, segment.Start.Y);
        double scale = Math.Max(dx.AbsoluteMaximum, dy.AbsoluteMaximum);
        if (!double.IsFinite(scale) || scale == 0) { throw new ArithmeticException("The line direction cannot be resolved."); }
        dx = dx.DividePositive(scale.AsInterval());
        dy = dy.DividePositive(scale.AsInterval());
        Interval square = dx * dx + dy * dy;
        Interval length = new(Math.BitDecrement(Math.Sqrt(Math.Max(0, square.Low))), Math.BitIncrement(Math.Sqrt(square.High)));
        Interval half = width.AsInterval() * Interval.Half;
        Interval tx = dx.DividePositive(length) * half, ty = dy.DividePositive(length) * half;
        var normal = new SpanPoint(Interval.Point(0) - ty, tx);
        var tangent = squareCaps ? new SpanPoint(tx, ty) : new SpanPoint(Interval.Point(0), Interval.Point(0));
        var a = Point(segment.Start) - tangent;
        var b = Point(segment.End) + tangent;
        SpanPoint[] corners = [a + normal, b + normal, b - normal, a - normal];
        Point2D[] points = [.. corners.Select(point => point.Representative)];
        double error = 0, extent = Math.Max(1, width);
        for (int i = 0; i < points.Length; i++)
        {
            var difference = corners[i] - Point(points[i]);
            error = Math.Max(error, Math.Max(difference.X.AbsoluteMaximum, difference.Y.AbsoluteMaximum));
            extent = Math.Max(extent, Math.Max(Math.Abs(points[i].X), Math.Abs(points[i].Y)));
        }
        if (!double.IsFinite(error) || error > Math.ScaleB(extent, -44) || Math.Min(width, scale) <= 8 * error)
        {
            throw new ArithmeticException("The stroke is too narrow to resolve its outline at this coordinate scale.");
        }
        maximumError = error;
        return new([new(points[0], [.. points.Skip(1).Select(point => new LinePathSegment2D(point))], true)]);

        static SpanPoint Point(Point2D value) => new(value.X.AsInterval(), value.Y.AsInterval());
    }

    public static Path2D Combine(Path2D first, Path2D second, PathBooleanOperation operation)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        if (!Enum.IsDefined(operation)) { throw new ArgumentOutOfRangeException(nameof(operation)); }
        var xs = new SortedSet<double>();
        var ys = new SortedSet<double>();
        var a = Edges(first);
        var b = Edges(second);
        if (xs.Count < 2 || ys.Count < 2) { return new([]); }
        double[] x = [.. xs], y = [.. ys];
        int width = x.Length - 1, height = y.Length - 1;
        var filled = new bool[width, height];
        var firstCrossings = new int[x.Length];
        var secondCrossings = new int[x.Length];
        for (int row = 0; row < height; row++)
        {
            Array.Clear(firstCrossings);
            Array.Clear(secondCrossings);
            Crossings(a, y[row], firstCrossings);
            Crossings(b, y[row], secondCrossings);
            int windingA = 0, windingB = 0;
            for (int column = 0; column < width; column++)
            {
                windingA += firstCrossings[column];
                windingB += secondCrossings[column];
                bool inA = Inside(windingA, first.FillRule), inB = Inside(windingB, second.FillRule);
                filled[column, row] = operation switch
                {
                    PathBooleanOperation.Union => inA || inB,
                    PathBooleanOperation.Intersection => inA && inB,
                    PathBooleanOperation.Subtraction => inA && !inB,
                    _ => inA != inB
                };
            }
        }

        // Boundary edges are directed with the occupied cell on the right in screen coordinates.
        var perimeter = new HashSet<(int X, int Y, int Direction)>();
        for (int row = 0; row < height; row++)
        {
            for (int column = 0; column < width; column++)
            {
                if (!filled[column, row]) { continue; }
                if (row == 0 || !filled[column, row - 1]) { perimeter.Add((column, row, 0)); }
                if (column == width - 1 || !filled[column + 1, row]) { perimeter.Add((column + 1, row, 1)); }
                if (row == height - 1 || !filled[column, row + 1]) { perimeter.Add((column + 1, row + 1, 2)); }
                if (column == 0 || !filled[column - 1, row]) { perimeter.Add((column, row + 1, 3)); }
            }
        }

        var contours = new List<PathContour2D>();
        int resultSegments = 0;
        foreach (var start in perimeter.OrderBy(edge => edge.Y).ThenBy(edge => edge.X).ThenBy(edge => edge.Direction).ToArray())
        {
            if (!perimeter.Remove(start)) { continue; }
            var segments = new List<PathSegment2D>();
            var current = start;
            while (true)
            {
                (int endX, int endY) = current.Direction switch
                {
                    0 => (current.X + 1, current.Y), 1 => (current.X, current.Y + 1),
                    2 => (current.X - 1, current.Y), _ => (current.X, current.Y - 1)
                };
                // At a point contact, prefer a right turn to keep the two interiors separate.
                int next = (current.Direction + 1) % 4;
                int turns = 0;
                for (; turns < 4; turns++, next = (next + 3) % 4)
                {
                    if ((endX, endY, next) == start || perimeter.Remove((endX, endY, next))) { break; }
                }
                if (turns == 4) { throw new InvalidOperationException("The rectilinear boundary was incomplete."); }
                if ((endX, endY, next) == start) { break; }
                if (next != current.Direction)
                {
                    if (++resultSegments > 8192) { throw new ArgumentException("The Boolean result exceeds the contour budget."); }
                    segments.Add(new LinePathSegment2D(new(x[endX], y[endY])));
                }
                current = (endX, endY, next);
            }
            contours.Add(new(new(x[start.X], y[start.Y]), [.. segments], true));
        }
        return new([.. contours]);

        List<(double X, double MinY, double MaxY, int Winding)> Edges(Path2D path)
        {
            var vertical = new List<(double, double, double, int)>();
            int count = 0;
            foreach (var contour in path.Contours)
            {
                if (!contour.IsClosed) { throw new ArgumentException("Boolean operands must have closed contours."); }
                Point2D from = contour.Start;
                foreach (var segment in contour.Segments)
                {
                    if (segment is not LinePathSegment2D) { throw new ArgumentException("Boolean operands must contain straight, axis-aligned edges."); }
                    Add(from, segment.End);
                    from = segment.End;
                }
                Add(from, contour.Start);
            }
            return vertical;

            void Add(Point2D from, Point2D to)
            {
                if (++count > 8192) { throw new ArgumentException("A Boolean operand exceeds the edge budget."); }
                if (from.X != to.X && from.Y != to.Y) { throw new ArgumentException("Boolean operands must contain axis-aligned edges."); }
                xs.Add(from.X);
                ys.Add(from.Y);
                if (xs.Count > 257 || ys.Count > 257) { throw new ArgumentException("The Boolean operation exceeds the coordinate budget."); }
                if (from.Y != to.Y) { vertical.Add((from.X, Math.Min(from.Y, to.Y), Math.Max(from.Y, to.Y), from.Y < to.Y ? 1 : -1)); }
            }
        }

        void Crossings(List<(double X, double MinY, double MaxY, int Winding)> edges, double row, int[] crossings)
        {
            foreach (var edge in edges)
            {
                if (row >= edge.MinY && row < edge.MaxY) { crossings[Array.BinarySearch(x, edge.X)] += edge.Winding; }
            }
        }

        static bool Inside(int winding, FillRule rule) => rule == FillRule.EvenOdd ? (winding & 1) != 0 : winding != 0;
    }
}
