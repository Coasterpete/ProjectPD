using PD.Geometry;
using SkiaSharp;

namespace PD.Rendering.Skia;

internal static class AdvancedPathConversion
{
    private const int MaximumDepth = 24;
    private const int MaximumSegments = 16384;
    private const int MaximumTopologyChecks = 262144;

    internal static SKPath Build(Path2D path, DrawingConversion conversion, bool filling)
    {
        using var builder = new SKPathBuilder
        {
            FillType = path.FillRule == FillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding
        };
        List<ConvertedContour> contours = new();
        int segmentCount = 0;
        int subdivisions = 0;
        string family = nameof(CurvePathSegment2D);
        ParameterInterval at = default;
        try
        {
            foreach (PathContour2D authored in path.Contours)
            {
                var pieces = new List<Piece>();
                Point2D current = authored.Start;
                bool singleClosed = authored.Segments.Count == 1 &&
                    authored.Segments[0] is CurvePathSegment2D { Curve.IsClosed: true };
                foreach (PathSegment2D segment in authored.Segments)
                {
                    Curve2D curve = segment is CurvePathSegment2D advanced ? advanced.Curve : new SegmentCurve2D(current, segment);
                    family = segment is CurvePathSegment2D ? curve.GetType().Name : segment.GetType().Name;
                    SpanPoint? endOfPrevious = pieces.Count == 0 ? null : pieces[^1].Source.End;
                    bool first = true;
                    foreach (CertifiedSpan span in CertifiedSpans.For(curve, conversion.Origin))
                    {
                        at = span.Domain;
                        if (span.IsConstant) { continue; }
                        if (first && endOfPrevious is SpanPoint endpoint && !SamePoint(endpoint, span.Start))
                        {
                            throw Failure("curve join", "The two independently authored endpoints could not be proven identical.");
                        }
                        first = false;
                        Add(span, 0);
                    }
                    current = segment.End;

                    void Add(CertifiedSpan span, int depth)
                    {
                        at = span.Domain;
                        bool closesCurve = singleClosed && span.Domain.Maximum == curve.Domain.Maximum;
                        string? rejection = null;
                        Piece? candidate = Prepare(span, closesCurve, pieces, conversion, family, chord: false, ref rejection);
                        double chordError = candidate is null ? span.ChordError() : 0;
                        if (candidate is null && conversion.AcceptsAdvancedChord(chordError))
                        {
                            candidate = Prepare(span, closesCurve, pieces, conversion, family, chord: true, ref rejection);
                            if (candidate is not null) { conversion.RecordAdvancedChord(chordError); }
                        }
                        else if (candidate is null && rejection is null)
                        {
                            rejection = "The device-space chord bound exceeds 0.1875 physical pixel.";
                        }

                        if (candidate is not null)
                        {
                            if (++segmentCount > MaximumSegments)
                            {
                                throw Failure("subdivision", $"The {MaximumSegments} segment limit was exceeded.");
                            }
                            pieces.Add(candidate);
                            return;
                        }

                        if (depth >= MaximumDepth || ++subdivisions > 2 * MaximumSegments)
                        {
                            throw Failure("subdivision", $"The subdivision bounds could not be established within depth {MaximumDepth} and the work limit. {rejection}");
                        }
                        var (left, right) = span.Bisect();
                        Add(left, depth + 1);
                        Add(right, depth + 1);
                    }
                }

                if (pieces.Count == 0) { continue; }
                bool closedSource = singleClosed || SamePoint(pieces[^1].Source.End, pieces[0].Source.Start);
                if (closedSource && pieces[^1].Native[^1] != pieces[0].Native[0])
                {
                    Piece last = pieces[^1];
                    SKPoint[] points = (SKPoint[])last.Native.Clone();
                    points[^1] = conversion.BoundedPoint(last.Source.End, family, pieces[0].Native[0]);
                    pieces[^1] = new(last.Source, points, last.Weight);
                }
                bool cyclic = authored.IsClosed || filling || closedSource;
                int explicitCount = pieces.Count;
                if (cyclic && !closedSource)
                {
                    SKPoint a = pieces[^1].Native[^1];
                    SKPoint b = pieces[0].Native[0];
                    if (a == b)
                    {
                        throw Failure("closing edge", "Distinct or uncertain closing endpoints collapse in the native path.");
                    }
                    if (++segmentCount > MaximumSegments)
                    {
                        throw Failure("closing edge", $"The {MaximumSegments} segment limit was exceeded.");
                    }
                    pieces.Add(new(CertifiedSpan.Line(pieces[^1].Source.End, pieces[0].Source.Start), [a, b], 1));
                }
                contours.Add(new(pieces, explicitCount, cyclic, authored.IsClosed));
            }

            VerifyTopology(contours, conversion);
            foreach (ConvertedContour contour in contours)
            {
                builder.MoveTo(contour.Pieces[0].Native[0]);
                for (int index = 0; index < contour.ExplicitCount; index++)
                {
                    Piece piece = contour.Pieces[index];
                    SKPoint[] points = piece.Native;
                    switch (points.Length)
                    {
                        case 2: builder.LineTo(points[1]); break;
                        case 3 when piece.Weight != 1: builder.ConicTo(points[1], points[2], piece.Weight); break;
                        case 3: builder.QuadTo(points[1], points[2]); break;
                        case 4: builder.CubicTo(points[1], points[2], points[3]); break;
                        default: throw new InvalidOperationException("Unexpected converted degree.");
                    }
                }
                if (contour.ExplicitlyClosed) { builder.Close(); }
            }
            return builder.Detach();
        }
        catch (ArithmeticException error)
        {
            throw Failure("numerical enclosure", error.Message);
        }

        DrawingConversionException Failure(string stage, string message) => conversion.Failure(stage,
            FormattableString.Invariant($"{family} over [{at.Minimum:R}, {at.Maximum:R}]. {message}"));
    }

    private static Piece? Prepare(CertifiedSpan span, bool closesCurve, List<Piece> pieces,
        DrawingConversion conversion, string family, bool chord, ref string? rejection)
    {
        bool polynomial = span.IsPolynomial;
        if (!chord && (span.Degree > 3 || (!polynomial && span.Degree != 2))) { return null; }
        float weight = 1;
        if (!chord && !polynomial)
        {
            weight = (float)span.NativeConicWeight();
            if (weight is < (1f / 4096) or > 4096f || !float.IsFinite(weight)) { return null; }
        }

        var saved = conversion.SaveBounds();
        bool accepted = false;
        try
        {
            SKPoint[] points = new SKPoint[chord ? 2 : span.Degree + 1];
            points[0] = conversion.BoundedPoint(span.Start, family, pieces.Count > 0 ? pieces[^1].Native[^1] : null);
            for (int index = 1; index < points.Length - 1; index++)
            {
                points[index] = conversion.BoundedPoint(span.Control(index), family);
            }
            SKPoint? last = closesCurve ? pieces.Count == 0 ? points[0] : pieces[0].Native[0] : null;
            points[^1] = conversion.BoundedPoint(span.End, family, last);
            if (!chord && !polynomial)
            {
                conversion.BoundAdvancedWeight(span, weight, family);
            }

            var piece = new Piece(span, points, weight);
            Vector2D along = Delta(points[0], points[^1]);
            if (!piece.Exact && (along == default || !piece.Increases(along)))
            {
                rejection = "The endpoints collapse or the piece lacks a topology certificate.";
                return null;
            }

            accepted = true;
            return piece;
        }
        catch (DrawingConversionException failure)
        {
            // A smaller span may have better conditioned controls or conic weights.
            // Retain the prior command budget until a candidate has been accepted.
            rejection = failure.Message;
            return null;
        }
        finally
        {
            if (!accepted) { conversion.RestoreBounds(saved); }
        }
    }

    private static void VerifyTopology(List<ConvertedContour> contours, DrawingConversion conversion)
    {
        if (contours.All(contour => contour.Pieces.All(piece => piece.Exact))) { return; }
        int checks = 0;
        for (int i = 0; i < contours.Count; i++)
        {
            ConvertedContour contour = contours[i];
            for (int j = 0; j < contour.Pieces.Count; j++)
            {
                Piece left = contour.Pieces[j];
                if (!left.Increases(left.Direction))
                {
                    throw Uncertain(left, "A source or submitted piece lacks a common strictly monotone projection.");
                }
                for (int k = j + 1; k < contour.Pieces.Count; k++)
                {
                    Piece right = contour.Pieces[k];
                    bool cyclicNeighbors = contour.Cyclic && j == 0 && k == contour.Pieces.Count - 1;
                    if (++checks > MaximumTopologyChecks) { throw OutOfChecks(left); }
                    if (k == j + 1 || cyclicNeighbors)
                    {
                        Vector2D direction = CurveNumerics.Normalize(left.Direction) + CurveNumerics.Normalize(right.Direction);
                        if (direction == default || !left.Increases(direction) || !right.Increases(direction))
                        {
                            throw Uncertain(left, "Adjacent pieces have no common strictly monotone projection through the join.");
                        }
                    }
                    else if (!Separated(left, right))
                    {
                        throw Uncertain(left, "Nonadjacent source and submitted hulls could not be separated.");
                    }
                }
                for (int k = i + 1; k < contours.Count; k++)
                {
                    foreach (Piece other in contours[k].Pieces)
                    {
                        if (++checks > MaximumTopologyChecks) { throw OutOfChecks(left); }
                        if (!Separated(left, other))
                        {
                            throw Uncertain(left, "Different contours could not be proven disjoint throughout conversion.");
                        }
                    }
                }
            }
        }

        DrawingConversionException Uncertain(Piece piece, string reason) => conversion.Failure("advanced path topology",
            FormattableString.Invariant($"At [{piece.Source.Domain.Minimum:R}, {piece.Source.Domain.Maximum:R}]. {reason}"));
        DrawingConversionException OutOfChecks(Piece piece) => Uncertain(piece,
            $"The {MaximumTopologyChecks} pair check limit was exceeded.");
    }

    private static bool Separated(Piece a, Piece b)
    {
        if (a.Bounds.Excludes(b.Bounds)) { return true; }
        Vector2D first = a.Direction;
        Vector2D second = b.Direction;
        return Along(new(-first.Y, first.X)) || Along(new(-second.Y, second.X)) ||
            Along(Delta(a.Native[0], b.Native[0])) || Along(Delta(a.Native[^1], b.Native[^1]));

        bool Along(Vector2D direction)
        {
            if (direction == default) { return false; }
            var (lowA, highA) = a.Project(direction);
            var (lowB, highB) = b.Project(direction);
            return highA < lowB || highB < lowA;
        }
    }

    private static bool SamePoint(SpanPoint a, SpanPoint b) => a.IsPoint && a == b;

    private static Vector2D Delta(SKPoint from, SKPoint to) => new((double)to.X - from.X, (double)to.Y - from.Y);

    private sealed record ConvertedContour(List<Piece> Pieces, int ExplicitCount, bool Cyclic, bool ExplicitlyClosed);

    private sealed class Piece
    {
        internal Piece(CertifiedSpan source, SKPoint[] native, float weight)
        {
            Source = source;
            Native = native;
            Weight = weight;
            Bounds = source.GetBounds(Affine2D.Identity);
            Exact = native.Length == source.Degree + 1 &&
                (source.IsPolynomial || (source.Degree == 2 && source.ConicWeightError(weight) == 0));
            for (int index = 0; index < native.Length; index++)
            {
                SKPoint point = native[index];
                Bounds = Bounds.Union(new(point.X, point.Y, point.X, point.Y));
                if (Exact)
                {
                    SpanPoint control = source.Control(index);
                    Exact = control.IsPoint && control.MinX == point.X && control.MinY == point.Y;
                }
            }
        }

        internal CertifiedSpan Source { get; }
        internal SKPoint[] Native { get; }
        internal float Weight { get; }
        internal bool Exact { get; }
        internal SpanBounds Bounds { get; }
        internal Vector2D Direction => Delta(Native[0], Native[^1]);

        internal bool Increases(Vector2D direction)
        {
            if (direction == default || !Source.Increases(direction)) { return false; }
            ExactBinary before = Dot(Native[0], direction);
            for (int index = 1; index < Native.Length; index++)
            {
                ExactBinary current = Dot(Native[index], direction);
                if (!(current > before)) { return false; }
                before = current;
            }
            return true;
        }

        internal (ExactBinary Low, ExactBinary High) Project(Vector2D direction)
        {
            (double low, double high) = Source.Project(direction);
            ExactBinary lower = low;
            ExactBinary upper = high;
            foreach (SKPoint point in Native)
            {
                ExactBinary value = Dot(point, direction);
                if (value < lower) { lower = value; }
                if (value > upper) { upper = value; }
            }
            return (lower, upper);
        }

        private static ExactBinary Dot(SKPoint point, Vector2D direction) =>
            (ExactBinary)direction.X * (double)point.X + (ExactBinary)direction.Y * (double)point.Y;
    }
}
