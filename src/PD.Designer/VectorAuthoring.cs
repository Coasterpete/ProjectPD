using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Vector;

namespace PD.Designer;

internal enum VectorTool
{
    Select, Line, Polyline, Rectangle, RoundedRectangle, Circle, Ellipse, Polygon, CircularArc,
    EllipticalArc, Quadratic, Cubic, RationalQuadratic, BSpline, Nurbs, CatmullRom
}

internal enum VectorPointKind { Endpoint, Control, Interpolation, Evaluated }
internal enum VectorTangentLink { Independent, Aligned, Mirrored }
internal readonly record struct VectorPoint(int Contour, int Segment, int Index, VectorPointKind Kind, Point2D Position);

internal static class VectorAuthoring
{
    internal static DesignVectorArtwork FromAsset(VectorAsset asset) =>
        new(asset.Viewport, (DesignVectorGroup)Node(asset.Root));

    private static DesignVectorNode Node(VectorNode source) => source switch
    {
        VectorGroup group => new DesignVectorGroup(Guid.NewGuid(), group.Transform, group.Opacity, group.Clip,
            [.. group.Children.Select(Node)]),
        VectorShape shape => new DesignVectorShape(Guid.NewGuid(), shape.Transform, shape.Opacity, shape.Clip,
            shape.Geometry, Paint(shape.Fill), Paint(shape.Stroke), shape.StrokeStyle),
        _ => throw new DesignRejection("Unknown vector node.")
    };

    private static DesignVectorPaint? Paint(VectorPaint? paint) => paint is null ? null :
        new(new DesignLiteral<DrawingBrush>(paint.Brush), paint.BrushToLocal, paint.Opacity, paint.Interpolation);

    internal static DesignVectorShape Create(Guid id, VectorTool tool, Point2D start, Point2D finish)
    {
        double x = Math.Min(start.X, finish.X), y = Math.Min(start.Y, finish.Y);
        double w = Math.Abs(finish.X - start.X), h = Math.Abs(finish.Y - start.Y);
        var box = new Rect2D(x, y, w, h);
        var center = new Point2D(x + w / 2, y + h / 2);
        Point2D P(double u, double v) => new(x + u * w, y + v * h);
        Point2D[] spline = [P(0, .7), P(.25, 0), P(.75, 1), P(1, .3)];
        VectorGeometry geometry = tool switch
        {
            VectorTool.Line => new VectorGeometry.Line(new(start, finish)),
            VectorTool.Rectangle => new VectorGeometry.Rectangle(box),
            VectorTool.RoundedRectangle => new VectorGeometry.RoundedRectangle(
                new(box, new(Math.Min(w, h) / 5, Math.Min(w, h) / 5))),
            VectorTool.Ellipse => new VectorGeometry.Ellipse(new(box)),
            VectorTool.Circle => new VectorGeometry.Ellipse(new(new(x, y, Math.Min(w, h), Math.Min(w, h)))),
            VectorTool.Polygon => Lines([P(.5, 0), P(1, .65), P(.8, 1), P(.2, 1), P(0, .65)], true),
            VectorTool.Polyline => Lines([P(0, .8), P(.5, 0), P(1, .65)], false),
            VectorTool.Quadratic => Path(P(0, 1), [new QuadraticBezierSegment2D(P(.5, 0), P(1, 1))]),
            VectorTool.Cubic => Path(spline[0], [new CubicBezierSegment2D(spline[1], spline[2], spline[3])]),
            VectorTool.RationalQuadratic => Path(P(0, 1), [new RationalQuadraticBezierSegment2D(P(.5, 0), P(1, 1), 0.75)]),
            VectorTool.CircularArc => CurvePath(new CircularArc2D(center, Math.Min(w, h) / 2, 0, 0.75)),
            VectorTool.EllipticalArc => CurvePath(new EllipticalArc2D(center, w / 2, h / 2, 0, 0, 0.75)),
            VectorTool.BSpline => CurvePath(new SplineCurve2D(SplineDefinition.Clamped(4, 3), spline)),
            VectorTool.Nurbs => CurvePath(new SplineCurve2D(SplineDefinition.Clamped(4, 3, [1, .65, 1.4, 1]), spline)),
            VectorTool.CatmullRom => CurvePath(new CatmullRomCurve2D(spline)),
            _ => throw new DesignRejection("Choose a shape tool.")
        };
        var brush = new DesignVectorPaint(new DesignLiteral<DrawingBrush>(new SolidBrush(new(32, 98, 155))),
            Affine2D.Identity, 1, VectorGradientInterpolation.PremultipliedSrgb);
        bool filled = tool is VectorTool.Rectangle or VectorTool.RoundedRectangle or VectorTool.Circle or
            VectorTool.Ellipse or VectorTool.Polygon;
        var fill = filled ? brush with { Opacity = .2 } : null;
        return new(id, Affine2D.Identity, 1, null, geometry, fill, brush, new(2, StrokeCap.Round, StrokeJoin.Round));
    }

    private static VectorGeometry.Path Lines(Point2D[] points, bool closed) =>
        Path(points[0], points.Skip(1).Select(point => (PathSegment2D)new LinePathSegment2D(point)).ToArray(), closed);

    private static VectorGeometry.Path Path(Point2D start, PathSegment2D[] segments, bool closed = false) =>
        new(new Path2D([new(start, segments, closed)]));

    internal static VectorGeometry.Path CurvePath(Curve2D curve) =>
        Path(curve.Start, [new CurvePathSegment2D(curve)], curve.IsClosed);

    internal static IEnumerable<VectorPoint> Points(DesignVectorShape shape)
    {
        if (shape.Geometry is VectorGeometry.Line line)
        {
            yield return new(0, -1, 0, VectorPointKind.Endpoint, line.Shape.Start);
            yield return new(0, -1, 1, VectorPointKind.Endpoint, line.Shape.End);
            yield break;
        }
        if (shape.Geometry is not VectorGeometry.Path path) { yield break; }
        for (int contourIndex = 0; contourIndex < path.Shape.Contours.Count; contourIndex++)
        {
            var contour = path.Shape.Contours[contourIndex];
            if (contour.Segments.FirstOrDefault() is not CurvePathSegment2D)
            {
                yield return new(contourIndex, -1, 0, VectorPointKind.Endpoint, contour.Start);
            }
            for (int segmentIndex = 0; segmentIndex < contour.Segments.Count; segmentIndex++)
            {
                var segment = contour.Segments[segmentIndex];
                if (segment is CurvePathSegment2D advanced)
                {
                    IReadOnlyList<Point2D>? points = advanced.Curve switch
                    {
                        SplineCurve2D spline => spline.ControlPoints,
                        CatmullRomCurve2D catmull => catmull.Points,
                        PolylineCurve2D polyline => polyline.Points,
                        _ => null
                    };
                    var kind = advanced.Curve is SplineCurve2D ? VectorPointKind.Control : VectorPointKind.Interpolation;
                    if (points is not null)
                    {
                        for (int i = 0; i < points.Count; i++) { yield return new(contourIndex, segmentIndex, i, kind, points[i]); }
                    }
                    double midpoint = double.Lerp(advanced.Curve.Domain.Minimum, advanced.Curve.Domain.Maximum, .5);
                    yield return new(contourIndex, segmentIndex, -1, VectorPointKind.Evaluated, advanced.Curve.Evaluate(midpoint).Position);
                    continue;
                }
                yield return new(contourIndex, segmentIndex, -1, VectorPointKind.Endpoint, segment.End);
                if (segment is QuadraticBezierSegment2D quadratic)
                {
                    yield return new(contourIndex, segmentIndex, 0, VectorPointKind.Control, quadratic.Control);
                }
                if (segment is RationalQuadraticBezierSegment2D rational)
                {
                    yield return new(contourIndex, segmentIndex, 0, VectorPointKind.Control, rational.Control);
                }
                if (segment is CubicBezierSegment2D cubic)
                {
                    yield return new(contourIndex, segmentIndex, 0, VectorPointKind.Control, cubic.Control1);
                    yield return new(contourIndex, segmentIndex, 1, VectorPointKind.Control, cubic.Control2);
                }
            }
        }
    }

    internal static DesignVectorShape MovePoint(DesignVectorShape shape, VectorPoint point, Point2D destination, VectorTangentLink link)
    {
        if (point.Position == destination || point.Kind == VectorPointKind.Evaluated) { return shape; }
        if (shape.Geometry is VectorGeometry.Line line)
        {
            return shape with { Geometry = new VectorGeometry.Line(point.Index == 0
                ? new(destination, line.Shape.End) : new(line.Shape.Start, destination)) };
        }
        var path = ((VectorGeometry.Path)shape.Geometry).Shape;
        var contours = path.Contours.ToArray();
        var old = contours[point.Contour];
        var segments = old.Segments.ToArray();
        Point2D start = old.Start;
        if (point.Segment == -1) { start = destination; }
        else
        {
            int at = point.Segment;
            var segment = segments[at];
            segments[at] = segment switch
            {
                LinePathSegment2D => new LinePathSegment2D(destination),
                QuadraticBezierSegment2D q => point.Index < 0 ? new QuadraticBezierSegment2D(q.Control, destination) : new QuadraticBezierSegment2D(destination, q.End),
                RationalQuadraticBezierSegment2D r => point.Index < 0 ? new RationalQuadraticBezierSegment2D(r.Control, destination, r.Weight)
                    : new RationalQuadraticBezierSegment2D(destination, r.End, r.Weight),
                CubicBezierSegment2D c => point.Index switch
                {
                    0 => new CubicBezierSegment2D(destination, c.Control2, c.End),
                    1 => new CubicBezierSegment2D(c.Control1, destination, c.End),
                    _ => new CubicBezierSegment2D(c.Control1, c.Control2, destination)
                },
                EllipticalArcSegment2D e => new EllipticalArcSegment2D(destination, e.RadiusX, e.RadiusY, e.RotationTurns, e.LargeArc, e.SweepPositive),
                CurvePathSegment2D advanced => new CurvePathSegment2D(Move(advanced.Curve, point.Index, destination)),
                _ => throw new DesignRejection("The selected point is not an editable control.")
            };
            if (segments[at] is CurvePathSegment2D first && at == 0) { start = first.Start; }
            if (segment is CubicBezierSegment2D && point.Index >= 0 && link != VectorTangentLink.Independent)
            {
                int neighbor = point.Index == 0 ? at - 1 : at + 1;
                if (old.IsClosed && segments.Length > 1) { neighbor = (neighbor + segments.Length) % segments.Length; }
                if (neighbor >= 0 && neighbor < segments.Length && segments[neighbor] is CubicBezierSegment2D opposite)
                {
                    Point2D anchor = point.Index == 0 ? (at == 0 ? start : segments[at - 1].End) : segments[at].End;
                    var direction = anchor - destination;
                    double length = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
                    Point2D other = point.Index == 0 ? opposite.Control2 : opposite.Control1;
                    var offset = other - anchor;
                    double oldLength = Math.Sqrt(offset.X * offset.X + offset.Y * offset.Y);
                    if (length > 0)
                    {
                        double scale = link == VectorTangentLink.Mirrored ? 1 : oldLength / length;
                        Point2D reflected = new(anchor.X + direction.X * scale, anchor.Y + direction.Y * scale);
                        segments[neighbor] = point.Index == 0 ? new CubicBezierSegment2D(opposite.Control1, reflected, opposite.End)
                            : new CubicBezierSegment2D(reflected, opposite.Control2, opposite.End);
                    }
                }
            }
        }
        contours[point.Contour] = new(start, segments, old.IsClosed);
        return shape with { Geometry = new VectorGeometry.Path(new(contours, path.FillRule)) };
    }

    private static Curve2D Move(Curve2D curve, int point, Point2D position) => curve switch
    {
        SplineCurve2D spline => new SplineCurve2D(spline.Definition,
            Change(spline.ControlPoints, point, position, spline.IsClosed && !spline.IsPeriodic), spline.IsClosed),
        CatmullRomCurve2D catmull => new CatmullRomCurve2D(Change(catmull.Points, point, position, false), catmull.Parameterization, catmull.Boundary),
        PolylineCurve2D polyline => new PolylineCurve2D(Change(polyline.Points, point, position, false), polyline.IsClosed),
        _ => throw new DesignRejection("This position belongs to the evaluated curve.")
    };

    private static Point2D[] Change(IReadOnlyList<Point2D> source, int index, Point2D value, bool pairedEndpoints)
    {
        var points = source.ToArray();
        points[index] = value;
        if (pairedEndpoints && (index == 0 || index == points.Length - 1))
        {
            points[index == 0 ? points.Length - 1 : 0] = value;
        }
        return points;
    }

    internal static DesignVectorShape EditSegment(DesignVectorShape shape, int contourIndex, int segmentIndex,
        Func<Point2D, PathSegment2D, PathSegment2D[]> replace)
    {
        if (shape.Geometry is not VectorGeometry.Path geometry) { throw new DesignRejection("Choose a path first."); }
        var contours = geometry.Shape.Contours.ToArray();
        var contour = contours[contourIndex];
        var segments = contour.Segments.ToList();
        var start = segmentIndex == 0 ? contour.Start : segments[segmentIndex - 1].End;
        var replacements = replace(start, segments[segmentIndex]);
        segments.RemoveAt(segmentIndex);
        segments.InsertRange(segmentIndex, replacements);
        if (segments.FirstOrDefault() is CurvePathSegment2D first) { start = first.Start; }
        else { start = contour.Start; }
        contours[contourIndex] = new(start, segments.ToArray(), contour.IsClosed);
        return shape with { Geometry = new VectorGeometry.Path(new(contours, geometry.Shape.FillRule)) };
    }

    internal static PathSegment2D[] Split(Point2D start, PathSegment2D segment, double parameter)
    {
        Curve2D curve = segment is CurvePathSegment2D advanced ? advanced.Curve : new SegmentCurve2D(start, segment);
        var (left, right) = curve.Split(parameter);
        return [new CurvePathSegment2D(left), new CurvePathSegment2D(right)];
    }
}
