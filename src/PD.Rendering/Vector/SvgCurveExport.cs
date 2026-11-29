using System.Globalization;
using System.Text;
using PD.Geometry;

namespace PD.Rendering.Vector;

internal sealed class SvgCurveExport(double tolerance)
{
    private const int MaximumDepth = 24;
    private const int MaximumSegments = 16_384;
    private const int MaximumTopologyChecks = 262_144;
    private int _generated, _divisions, _checks, _commands;

    internal double MaximumError { get; private set; }
    internal int Approximated { get; private set; }

    internal string Path(Path2D path, ExactBinary stretch, bool fills)
    {
        if (path.Contours.Count == 0) { return ""; }
        var text = new StringBuilder();
        bool requiresConversion = path.Contours.Any(contour => contour.Segments.Any(segment => !Direct(segment)));
        Point2D origin = path.Contours[0].Start;
        var proof = new List<Outline>();
        bool checkTopology = false;

        foreach (PathContour2D contour in path.Contours)
        {
            var pieces = new List<Piece>();
            Point2D current = contour.Start;
            Append("M", [current]);
            foreach (PathSegment2D segment in contour.Segments)
            {
                PathSegment2D authored = Unwrap(segment);
                switch (authored)
                {
                    case LinePathSegment2D:
                        Append("L", [authored.End]);
                        break;
                    case QuadraticBezierSegment2D quad:
                        Append("Q", [quad.Control, quad.End]);
                        break;
                    case CubicBezierSegment2D cubic:
                        Append("C", [cubic.Control1, cubic.Control2, cubic.End]);
                        break;
                    case EllipticalArcSegment2D arc when Degrees(arc.RotationTurns) is double degrees:
                        if (current != arc.End)
                        {
                            AppendArc(arc.End, arc.RadiusX, arc.RadiusY, degrees, arc.LargeArc, arc.SweepPositive);
                        }
                        break;
                    default:
                        if (segment is CurvePathSegment2D advanced &&
                            TryCardinalArc(advanced.Curve, current, out ArcVerb[] verbs))
                        {
                            foreach (ArcVerb verb in verbs)
                            {
                                AppendArc(verb.End, verb.RadiusX, verb.RadiusY, verb.Degrees,
                                    verb.Large, verb.Positive);
                            }
                            if (requiresConversion)
                            {
                                foreach (CertifiedSpan span in CertifiedSpans.For(advanced.Curve, origin))
                                {
                                    pieces.Add(new(span, span));
                                }
                            }
                            current = segment.End;
                            continue;
                        }
                        Convert(current, segment, origin, stretch, pieces, Append, ref checkTopology);
                        current = segment.End;
                        continue;
                }

                if (requiresConversion)
                {
                    if (pieces.Count >= MaximumSegments) { throw VectorAsset.Limit("SVG outline proof"); }
                    var curve = new SegmentCurve2D(current, authored);
                    foreach (CertifiedSpan span in CertifiedSpans.For(curve, origin))
                    {
                        if (!span.IsConstant) { pieces.Add(new(span, span)); }
                    }
                }
                current = segment.End;
                CheckLength();
            }
            bool closes = contour.IsClosed || fills;
            if (contour.IsClosed)
            {
                SvgGeometryReader.Count(ref _commands);
                text.Append(" Z");
            }
            if (requiresConversion)
            {
                if (closes && current != contour.Start)
                {
                    CertifiedSpan closing = CertifiedSpan.Line(SpanPoint.Relative(current, origin),
                        SpanPoint.Relative(contour.Start, origin));
                    pieces.Add(new(closing, closing));
                }
                proof.Add(new(pieces, closes || current == contour.Start));
            }
            CheckLength();
        }

        if (checkTopology) { VerifyTopology(proof); }
        return text.ToString();

        void Append(string command, Point2D[] points)
        {
            if (text.Length > 0) { text.Append(' '); }
            SvgGeometryReader.Count(ref _commands);
            text.Append(command);
            foreach (Point2D point in points)
            {
                text.Append(' ').Append(Number(point.X)).Append(' ').Append(Number(point.Y));
            }
            CheckLength();
        }

        void AppendArc(Point2D end, double rx, double ry, double degrees, bool large, bool positive)
        {
            SvgGeometryReader.Count(ref _commands);
            text.Append(" A ").Append(Number(rx)).Append(' ').Append(Number(ry))
                .Append(' ').Append(Number(degrees)).Append(large ? " 1 " : " 0 ")
                .Append(positive ? "1 " : "0 ").Append(Number(end.X)).Append(' ').Append(Number(end.Y));
            CheckLength();
        }

        void CheckLength()
        {
            if (text.Length > SvgAssetCodec.EncodedLimit) { throw VectorAsset.Limit("SVG output length"); }
        }
    }

    private void Convert(Point2D start, PathSegment2D segment, Point2D origin, ExactBinary stretch,
        List<Piece> proof, Action<string, Point2D[]> append, ref bool topology)
    {
        Curve2D curve = segment is CurvePathSegment2D advanced ? advanced.Curve : new SegmentCurve2D(start, segment);
        bool approximated = false;
        Point2D current = start;
        foreach (CertifiedSpan span in CertifiedSpans.For(curve, origin)) { Add(span, 0); }
        topology |= approximated;

        void Add(CertifiedSpan span, int depth)
        {
            if (span.IsConstant) { return; }
            Point2D end = span.Domain.Maximum == curve.Domain.Maximum ? segment.End : Absolute(span.End);
            bool compatible = span.IsPolynomial && span.Degree <= 3;
            Point2D[] points = new Point2D[compatible ? span.Degree + 1 : 2];
            points[0] = current;
            points[^1] = end;
            for (int i = 1; i < points.Length - 1; i++) { points[i] = Absolute(span.Control(i)); }

            ExactBinary numerical = ExactBinary.Max(Residual(span.Start, current), Residual(span.End, end));
            for (int i = 1; i < points.Length - 1; i++)
            {
                numerical = ExactBinary.Max(numerical, Residual(span.Control(i), points[i]));
            }
            ExactBinary budget = (numerical + (compatible ? 0 : span.ChordError())) * stretch;
            if (!(budget > tolerance))
            {
                bool exact = compatible && numerical.Sign == 0;
                CertifiedSpan submitted = exact ? span : Candidate(points);
                Vector2D direction = end - current;
                if (submitted == span || (direction != default && span.Increases(direction) && submitted.Increases(direction)))
                {
                    if (++_generated > MaximumSegments) { throw VectorAsset.Limit("SVG generated segments"); }
                    if (!exact)
                    {
                        Approximated++;
                        approximated = true;
                        RecordError(budget);
                    }
                    proof.Add(new(span, submitted));
                    append(points.Length == 2 ? "L" : points.Length == 3 ? "Q" : "C", points[1..]);
                    current = end;
                    return;
                }
            }
            if (depth >= MaximumDepth || ++_divisions > MaximumSegments * 2)
            {
                throw OutOfBudget("The span could not be converted within tolerance and topology limits.");
            }
            (CertifiedSpan left, CertifiedSpan right) = span.Bisect();
            Add(left, depth + 1);
            Add(right, depth + 1);
        }

        Point2D Absolute(SpanPoint point)
        {
            Point2D local = point.Representative;
            return new(((ExactBinary)origin.X + local.X).ToDouble(), ((ExactBinary)origin.Y + local.Y).ToDouble());
        }

        ExactBinary Residual(SpanPoint point, Point2D candidate)
        {
            ExactBinary x = (ExactBinary)candidate.X - origin.X;
            ExactBinary y = (ExactBinary)candidate.Y - origin.Y;
            return ExactBinary.Max((x - point.MinX).Abs(), (x - point.MaxX).Abs()) +
                ExactBinary.Max((y - point.MinY).Abs(), (y - point.MaxY).Abs());
        }

        CertifiedSpan Candidate(Point2D[] points)
        {
            PathSegment2D definition = points.Length switch
            {
                2 => new LinePathSegment2D(points[1]),
                3 => new QuadraticBezierSegment2D(points[1], points[2]),
                _ => new CubicBezierSegment2D(points[1], points[2], points[3])
            };
            return CertifiedSpans.For(new SegmentCurve2D(points[0], definition), origin).Single();
        }
    }

    private void VerifyTopology(List<Outline> outlines)
    {
        for (int i = 0; i < outlines.Count; i++)
        {
            Outline outline = outlines[i];
            for (int j = 0; j < outline.Pieces.Count; j++)
            {
                Piece a = outline.Pieces[j];
                if (a.Direction == default || !a.Increases(a.Direction))
                {
                    throw OutOfBudget("An SVG piece lacks a common monotone projection.");
                }
                for (int k = j + 1; k < outline.Pieces.Count; k++)
                {
                    Piece b = outline.Pieces[k];
                    CheckWork();
                    if (k == j + 1 || (j == 0 && k == outline.Pieces.Count - 1 && outline.Closed))
                    {
                        Vector2D direction = CurveNumerics.Normalize(a.Direction) + CurveNumerics.Normalize(b.Direction);
                        if (direction == default || !a.Increases(direction) || !b.Increases(direction))
                        {
                            throw OutOfBudget("An SVG curve join lacks a common monotone projection.");
                        }
                    }
                    else { CheckSeparation(a, b); }
                }
                for (int k = i + 1; k < outlines.Count; k++)
                {
                    foreach (Piece b in outlines[k].Pieces)
                    {
                        CheckWork();
                        CheckSeparation(a, b);
                    }
                }
            }
        }

        void CheckWork()
        {
            if (++_checks > MaximumTopologyChecks) { throw OutOfBudget("SVG topology proof exceeded the pair limit."); }
        }

        static void CheckSeparation(Piece a, Piece b)
        {
            if (a.Bounds.Excludes(b.Bounds)) { return; }
            Vector2D first = a.Direction, second = b.Direction;
            if (Separated(new(-first.Y, first.X)) || Separated(new(-second.Y, second.X)) ||
                Separated(a.Submitted.Start.Representative - b.Submitted.Start.Representative))
            {
                return;
            }
            throw OutOfBudget("The original and exported control hulls could not be separated.");

            bool Separated(Vector2D direction)
            {
                if (direction == default) { return false; }
                (double al, double ah) = a.Project(direction);
                (double bl, double bh) = b.Project(direction);
                return ah < bl || bh < al;
            }
        }
    }

    internal void RecordError(ExactBinary budget)
    {
        double error = budget.ToDouble();
        if (budget > error) { error = Math.BitIncrement(error); }
        MaximumError = Math.Max(MaximumError, error);
    }

    // When radius directions and endpoints are exact cardinal points, the
    // SVG endpoint form selects the same center and arc. Split full turns.
    private static bool TryCardinalArc(Curve2D curve, Point2D expectedStart, out ArcVerb[] verbs)
    {
        verbs = [];
        Point2D center;
        double rx, ry, rotation, start, sweep;
        switch (curve)
        {
            case CircularArc2D circle:
                center = circle.Center;
                rx = ry = circle.Radius;
                rotation = 0;
                start = circle.StartTurns;
                sweep = circle.SweepTurns;
                break;
            case EllipticalArc2D ellipse:
                center = ellipse.Center;
                rx = ellipse.RadiusX;
                ry = ellipse.RadiusY;
                rotation = ellipse.RotationTurns;
                start = ellipse.StartTurns;
                sweep = ellipse.SweepTurns;
                break;
            default: return false;
        }
        if (!Cardinal(rotation) || !Cardinal(start) || !Cardinal(sweep)) { return false; }
        if (!Exact(start, expectedStart) || !Exact(start + sweep, curve.End)) { return false; }

        double degrees = Math.IEEERemainder(rotation, 1) * 360;
        if (Math.Abs(sweep) == 1)
        {
            Point2D midpoint = curve.Evaluate(0.5).Position;
            if (!Exact(start + sweep / 2, midpoint) || midpoint == expectedStart) { return false; }
            verbs = [new(midpoint, rx, ry, degrees, false, sweep > 0),
                new(curve.End, rx, ry, degrees, false, sweep > 0)];
        }
        else
        {
            if (expectedStart == curve.End) { return false; }
            verbs = [new(curve.End, rx, ry, degrees, Math.Abs(sweep) > 0.5, sweep > 0)];
        }
        return true;

        static bool Cardinal(double turns) => turns * 4 == Math.Truncate(turns * 4);
        bool Exact(double angle, Point2D point)
        {
            (double x, double y) = ((int)(angle * 4) & 3) switch
            {
                0 => (rx, 0d), 1 => (0d, ry), 2 => (-rx, 0d), _ => (0d, -ry)
            };
            (x, y) = ((int)(rotation * 4) & 3) switch
            {
                0 => (x, y), 1 => (-y, x), 2 => (-x, -y), _ => (y, -x)
            };
            return ((ExactBinary)center.X + x - point.X).Sign == 0 &&
                   ((ExactBinary)center.Y + y - point.Y).Sign == 0;
        }
    }

    private readonly record struct ArcVerb(Point2D End, double RadiusX, double RadiusY, double Degrees, bool Large, bool Positive);

    private static PathSegment2D Unwrap(PathSegment2D segment) =>
        segment is CurvePathSegment2D { Curve: SegmentCurve2D curve } ? curve.Segment : segment;

    private static bool Direct(PathSegment2D segment) => Unwrap(segment) switch
    {
        LinePathSegment2D or QuadraticBezierSegment2D or CubicBezierSegment2D => true,
        EllipticalArcSegment2D arc => Degrees(arc.RotationTurns) is not null,
        _ => false
    };

    private static double? Degrees(double turns)
    {
        if (turns is -1 or 1) { return 0; }
        double degrees = turns * 360;
        // Accept round-trip degrees only if the SVG parser recovers the same
        // binary64 rotation. Otherwise the ordinary span converter handles it.
        return Math.IEEERemainder(degrees, 360) / 360 == turns ? degrees : null;
    }

    internal static string Number(double value) => (value == 0 ? 0 : value).ToString("R", CultureInfo.InvariantCulture);

    internal static AssetException OutOfBudget(string reason) => new(AssetFailure.ConversionOutOfBudget, reason);

    private sealed record Outline(List<Piece> Pieces, bool Closed);

    private sealed record Piece(CertifiedSpan Source, CertifiedSpan Submitted)
    {
        internal Vector2D Direction => Submitted.End.Representative - Submitted.Start.Representative;
        internal SpanBounds Bounds => Source.GetBounds(Affine2D.Identity).Union(Submitted.GetBounds(Affine2D.Identity));
        internal bool Increases(Vector2D direction) => Source.Increases(direction) && Submitted.Increases(direction);

        internal (double, double) Project(Vector2D direction)
        {
            (double a, double b) = Source.Project(direction);
            (double c, double d) = Submitted.Project(direction);
            return (Math.Min(a, c), Math.Max(b, d));
        }
    }
}
