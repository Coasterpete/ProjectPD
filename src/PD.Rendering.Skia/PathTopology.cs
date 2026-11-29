using PD.Geometry;
using SkiaSharp;

namespace PD.Rendering.Skia;

internal static class PathTopology
{
    internal static IEnumerable<Point2D> Points(PathContour2D contour)
    {
        yield return contour.Start;
        foreach (PathSegment2D segment in contour.Segments)
        {
            switch (segment)
            {
                case QuadraticBezierSegment2D quad:
                    yield return quad.Control;
                    break;
                case CubicBezierSegment2D cubic:
                    yield return cubic.Control1;
                    yield return cubic.Control2;
                    break;
                case RationalQuadraticBezierSegment2D conic:
                    yield return conic.Control;
                    break;
            }

            yield return segment.End;
        }
    }

    internal static bool IsCollinear(PathContour2D contour)
    {
        using IEnumerator<Point2D> points = Points(contour).GetEnumerator();
        Point2D first = contour.Start;
        while (points.MoveNext())
        {
            if (points.Current == first)
            {
                continue;
            }

            Point2D second = points.Current;
            while (points.MoveNext())
            {
                if (Side(first, second, points.Current) != 0)
                {
                    return false;
                }
            }

            return true;
        }

        return true;
    }

    // Exact local points and weights already preserve any topology under an invertible map.
    // With lossy inputs admit simple cases with independently established winding.
    internal static bool PreservesSimpleContour(PathContour2D contour, Dictionary<SKPoint, Point2D> submitted)
    {
        if (contour.Segments.Count > 64)
        {
            return false;
        }

        var authored = Points(contour).ToList();
        var lookup = new Dictionary<Point2D, Point2D>(submitted.Count);
        foreach ((SKPoint native, Point2D source) in submitted)
        {
            lookup.Add(source, new(native.X, native.Y));
        }

        if (contour.Segments.Count == 1)
        {
            Point2D[] native = authored.Select(point => lookup[point]).ToArray();
            int side = CurveChordSide(authored);
            return side != 0 && side == CurveChordSide(native);
        }

        if (contour.Segments.Any(segment => segment is not LinePathSegment2D))
        {
            return false;
        }

        for (int i = authored.Count - 1; i > 0; i--)
        {
            if (authored[i] == authored[i - 1] || (i == authored.Count - 1 && authored[i] == authored[0]))
            {
                authored.RemoveAt(i);
            }
        }

        int winding = ConvexWinding(authored);
        return winding != 0 && winding == ConvexWinding(authored.Select(point => lookup[point]).ToArray());
    }

    private static int ConvexWinding(IReadOnlyList<Point2D> points)
    {
        if (points.Count < 3)
        {
            return 0;
        }

        int side = Side(points[0], points[1], points[2]);
        for (int i = 0; i < points.Count; i++)
        {
            int next = (i + 1) % points.Count;
            for (int j = 0; j < points.Count; j++)
            {
                if (i != j && next != j && Side(points[i], points[next], points[j]) != side)
                {
                    return 0;
                }
            }
        }

        return side;
    }

    private static int CurveChordSide(IReadOnlyList<Point2D> points)
    {
        if (points.Count < 3)
        {
            return 0;
        }

        Point2D start = points[0];
        Point2D end = points[^1];
        int side = Side(start, end, points[1]);
        if (points.Count == 3 || side == 0)
        {
            // Noncollinear positive rational quadratics and polynomial quadratics
            // follow a simple arc on one side of their closing chord.
            return side;
        }

        ExactBinary dx = (ExactBinary)end.X - start.X;
        ExactBinary dy = (ExactBinary)end.Y - start.Y;
        ExactBinary previous = default;
        for (int i = 1; i < points.Count; i++)
        {
            Point2D point = points[i];
            ExactBinary along = dx * ((ExactBinary)point.X - start.X) + dy * ((ExactBinary)point.Y - start.Y);
            if (along < previous || (i < points.Count - 1 && Side(start, end, point) != side))
            {
                return 0;
            }

            previous = along;
        }

        return side;
    }

    private static int Side(Point2D a, Point2D b, Point2D c) =>
        (((ExactBinary)b.X - a.X) * ((ExactBinary)c.Y - a.Y) -
         ((ExactBinary)b.Y - a.Y) * ((ExactBinary)c.X - a.X)).Sign;
}
