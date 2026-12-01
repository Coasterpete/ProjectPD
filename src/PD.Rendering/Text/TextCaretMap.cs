using PD.Geometry;

namespace PD.Rendering.Text;

public enum TextAffinity { Downstream, Upstream }

public readonly record struct TextCaret(int Utf16Index, TextAffinity Affinity = TextAffinity.Downstream);

/// <summary>Logical caret positions and visual geometry for one immutable layout.</summary>
public sealed class TextCaretMap
{
    private readonly Row[] _rows;
    private readonly Stop[] _visualOrder;
    private readonly Dictionary<TextCaret, int> _logicalStops = [];
    private readonly int[] _boundaries;

    internal TextCaretMap(TextLayout layout)
    {
        _boundaries = new int[layout.GraphemeClusters.Count + 1];
        for (int index = 0; index < layout.GraphemeClusters.Count; index++)
        {
            _boundaries[index + 1] = layout.GraphemeClusters[index].End;
        }
        _rows = new Row[layout.Lines.Count];
        var stops = new List<Stop>();
        for (int rowIndex = 0; rowIndex < _rows.Length; rowIndex++)
        {
            TextLine line = layout.Lines[rowIndex];
            var spans = new List<Grapheme>();
            var edges = new List<(TextCaret Caret, double X)>();
            double pen = line.LogicalBounds.X;
            foreach (GlyphRun run in line.Runs)
            {
                bool rtl = (run.BidiLevel & 1) != 0;
                foreach (ShapingCluster cluster in run.Clusters)
                {
                    double startX = pen;
                    for (int glyph = cluster.FirstGlyph; glyph < cluster.FirstGlyph + cluster.GlyphCount; glyph++)
                    {
                        pen += run.Glyphs[glyph].Advance.X;
                    }
                    int start = Array.BinarySearch(_boundaries, cluster.Source.Start);
                    int end = Array.BinarySearch(_boundaries, cluster.Source.End);
                    for (int index = start; index < end; index++)
                    {
                        double first = (index - start) / (double)(end - start);
                        double second = (index + 1 - start) / (double)(end - start);
                        double leading = double.Lerp(startX, pen, rtl ? 1 - first : first);
                        double trailing = double.Lerp(startX, pen, rtl ? 1 - second : second);
                        TextCaret before = new(_boundaries[index]);
                        TextCaret after = new(_boundaries[index + 1], TextAffinity.Upstream);
                        edges.Add((before, leading));
                        edges.Add((after, trailing));
                        spans.Add(new(before.Utf16Index, after.Utf16Index, Math.Min(leading, trailing),
                            Math.Max(leading, trailing)));
                    }
                }
            }
            if (edges.Count == 0)
            {
                edges.Add((new(line.Source.Start), line.LogicalBounds.X));
            }
            bool rightToLeft = line.Direction == TextDirection.RightToLeft;
            if (line.Break.Length != 0)
            {
                double x = rightToLeft ? line.LogicalBounds.X : line.LogicalBounds.Right;
                double width = Math.Max(1, line.Height / 4);
                spans.Add(new(line.Break.Start, line.Break.End, rightToLeft ? x - width : x,
                    rightToLeft ? x : x + width));
            }
            int firstStop = stops.Count;
            var coincident = new Dictionary<(int Index, double X), int>();
            foreach (var (caret, x) in edges.OrderBy(edge => edge.X))
            {
                if (!coincident.TryGetValue((caret.Utf16Index, x), out int index))
                {
                    index = stops.Count;
                    coincident.Add((caret.Utf16Index, x), index);
                    stops.Add(new(caret, x, rowIndex));
                }
                _logicalStops.TryAdd(caret, index);
            }
            _rows[rowIndex] = new(line.LogicalBounds.Y, line.Height, firstStop, stops.Count - 1, rightToLeft,
                spans.OrderBy(span => span.Left).ToArray());
        }
        _visualOrder = stops.ToArray();
    }

    public TextCaret HitTest(Point2D point)
    {
        int low = 0, high = _rows.Length - 1;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            Row row = _rows[middle];
            if (point.Y >= row.Top + row.Height) { low = middle + 1; }
            else { high = middle; }
        }
        return Closest(_rows[low], point.X);
    }

    public Rect2D GetCaretBounds(TextCaret caret)
    {
        Stop stop = _visualOrder[Find(caret)];
        Row row = _rows[stop.Row];
        return new(stop.X, row.Top, 0, row.Height);
    }

    public TextCaret MoveHorizontal(TextCaret caret, int steps)
    {
        int current = Find(caret);
        if (steps == 0) { return caret; }
        int index = (int)Math.Clamp((long)current + steps, 0, _visualOrder.Length - 1);
        return index == current ? caret : _visualOrder[index].Caret;
    }

    public TextCaret MoveVertical(TextCaret caret, int lines, double preferredX)
    {
        int current = _visualOrder[Find(caret)].Row;
        if (!double.IsFinite(preferredX)) { throw new ArgumentOutOfRangeException(nameof(preferredX)); }
        int index = (int)Math.Clamp((long)current + lines, 0, _rows.Length - 1);
        return index == current ? caret : Closest(_rows[index], preferredX);
    }

    public TextCaret GetLineBoundary(TextCaret caret, bool end)
    {
        Row row = _rows[_visualOrder[Find(caret)].Row];
        return _visualOrder[end != row.RightToLeft ? row.LastStop : row.FirstStop].Caret;
    }

    public IReadOnlyList<Rect2D> GetSelectionBounds(TextRange range)
    {
        VerifyBoundary(range.Start);
        VerifyBoundary(range.End);
        if (range.Length == 0) { return Array.Empty<Rect2D>(); }
        var result = new List<Rect2D>();
        foreach (Row row in _rows)
        {
            double? left = null;
            double right = 0;
            foreach (Grapheme span in row.Spans)
            {
                if (span.Start >= range.End || span.End <= range.Start || span.Left == span.Right) { continue; }
                if (left is double start && span.Left > right)
                {
                    result.Add(new(start, row.Top, right - start, row.Height));
                    left = null;
                }
                right = left is null ? span.Right : Math.Max(right, span.Right);
                left ??= span.Left;
            }
            if (left is double last) { result.Add(new(last, row.Top, right - last, row.Height)); }
        }
        return result.AsReadOnly();
    }

    private int Find(TextCaret caret)
    {
        if (!Enum.IsDefined(caret.Affinity)) { throw new ArgumentOutOfRangeException(nameof(caret)); }
        if (_logicalStops.TryGetValue(caret, out int index)) { return index; }
        TextAffinity other = caret.Affinity == TextAffinity.Downstream ? TextAffinity.Upstream : TextAffinity.Downstream;
        if (_logicalStops.TryGetValue(new(caret.Utf16Index, other), out index)) { return index; }
        throw new ArgumentOutOfRangeException(nameof(caret), "The caret must lie at a grapheme boundary.");
    }

    private void VerifyBoundary(int index)
    {
        if (Array.BinarySearch(_boundaries, index) < 0) { throw new ArgumentOutOfRangeException(nameof(index)); }
    }

    private TextCaret Closest(Row row, double x)
    {
        int low = row.FirstStop, high = row.LastStop;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (_visualOrder[middle].X < x) { low = middle + 1; }
            else { high = middle; }
        }
        if (low > row.FirstStop && x - _visualOrder[low - 1].X <= _visualOrder[low].X - x) { low--; }
        return _visualOrder[low].Caret;
    }

    private readonly record struct Stop(TextCaret Caret, double X, int Row);
    private readonly record struct Grapheme(int Start, int End, double Left, double Right);
    private sealed record Row(double Top, double Height, int FirstStop, int LastStop, bool RightToLeft, Grapheme[] Spans);
}
