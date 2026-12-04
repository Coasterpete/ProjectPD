using System.Buffers;
using System.Text;
using Meziantou.Framework;
using PD.Geometry;

namespace PD.Rendering.Text;

public sealed class TextLayoutEngine
{
    private const int MaximumText = 65_536;
    private const int MaximumLines = 4_096;
    private const int MaximumGlyphs = 262_144;
    private const int MaximumShaping = 2_097_152;
    private const int MaximumFontBytes = 128 * 1024 * 1024;
    private readonly IFontProvider _provider;

    internal TextLayoutEngine(IFontProvider provider) => _provider = provider;

    public TextLayout Layout(string text, FontCollection fonts, TextFormat format,
        TextLayoutConstraints? constraints = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(fonts);
        ArgumentNullException.ThrowIfNull(format);
        TextRange[] graphemes = ReadGraphemes(text);
        int[] starts = new int[text.Length + 1];
        foreach (TextRange range in graphemes) { starts.AsSpan(range.Start, range.Length).Fill(range.Start); }
        starts[^1] = text.Length;

        using IFontSession session = _provider.OpenSession();
        var work = new LayoutWork(_provider, session, text, starts, fonts, format, constraints ?? new());
        return work.Run(graphemes);
    }

    public static IReadOnlyList<TextRange> GetGraphemeClusters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Array.AsReadOnly(ReadGraphemes(text));
    }

    private static TextRange[] ReadGraphemes(string text)
    {
        if (text.Length > MaximumText) { throw Limit("text length"); }

        for (int offset = 0; offset < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(offset), out _, out int consumed) != OperationStatus.Done)
            {
                throw new AssetException(AssetFailure.InvalidData, $"Invalid UTF-16 at index {offset}.");
            }
            offset += consumed;
        }

        var graphemes = new List<TextRange>();
        foreach (Range range in Unicode.EnumerateGraphemeClusters(text))
        {
            (int start, int length) = range.GetOffsetAndLength(text.Length);
            graphemes.Add(new(start, length));
        }
        return graphemes.ToArray();
    }

    private static AssetException Limit(string what) => new(AssetFailure.ResourceLimit, $"Text {what} exceeds the layout limit.");

    private sealed class LayoutWork
    {
        private readonly IFontProvider _provider;
        private readonly IFontSession _session;
        private readonly string _text;
        private readonly int[] _starts;
        private readonly FontCollection _fonts;
        private readonly TextFormat _format;
        private readonly TextLayoutConstraints _constraints;
        private readonly List<FontFace> _faces = [];
        private readonly Dictionary<FontFaceId, FontFace> _faceData = [];
        private readonly Dictionary<Rune, FontFace?> _systemMatches = [];
        private readonly List<LineDraft> _lines = [];
        private int _faceBytes, _shaping, _glyphs;

        internal LayoutWork(IFontProvider provider, IFontSession session, string text, int[] starts,
            FontCollection fonts, TextFormat format, TextLayoutConstraints constraints)
        {
            _provider = provider;
            _session = session;
            _text = text;
            _starts = starts;
            _fonts = fonts;
            _format = format;
            _constraints = constraints;
            FontDescription request = format.Font;
            AddFace(request.ShapingFace ?? fonts.MatchFace(request.Family, request.Style));
            foreach (string family in format.FallbackFamilies) { AddFace(fonts.MatchFace(family, request.Style)); }
            if (_faces.Count == 0 && fonts.AutomaticSystemFallback)
            {
                foreach (Rune scalar in text.EnumerateRunes())
                {
                    AddFace(SystemFace(scalar));
                    if (_faces.Count > 0) { break; }
                }
                if (_faces.Count == 0) { AddFace(SystemFace(new Rune(' '))); }
            }

            if (_faces.Count == 0)
            {
                throw new AssetException(AssetFailure.UnavailableFont, $"No face resolves for '{request.Family}'.");
            }

            void AddFace(FontFace? face)
            {
                if (face is not null && _faces.All(current => current.Id != face.Id))
                {
                    _faces.Add(Own(face));
                }
            }
        }

        internal TextLayout Run(TextRange[] graphemes)
        {
            int first = 0;
            while (true)
            {
                int end = first;
                while (end < _text.Length && _text[end] is not ('\r' or '\n' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029'))
                {
                    end++;
                }

                int separator = end == _text.Length ? 0 :
                    _text[end] == '\r' && end + 1 < _text.Length && _text[end + 1] == '\n' ? 2 : 1;
                Paragraph(first, end, separator);
                if (separator == 0) { break; }
                first = end + separator;
            }

            FontMetrics primary = _session.Metrics(_faces[0], _format.Font.Size);
            double width = _lines.Max(line => line.Width);
            double alignmentWidth = _constraints.MaxWidth ?? width;
            double y = 0;
            Rect2D? logical = null, ink = null;
            var output = new TextLine[_lines.Count];
            for (int index = 0; index < output.Length; index++)
            {
                LineDraft draft = _lines[index];
                bool rightToLeft = (draft.ParagraphLevel & 1) != 0;
                double x = _format.Alignment switch
                {
                    TextAlignment.Center => (alignmentWidth - draft.Width) / 2,
                    TextAlignment.Right => alignmentWidth - draft.Width,
                    TextAlignment.Start when rightToLeft => alignmentWidth - draft.Width,
                    TextAlignment.End when !rightToLeft => alignmentWidth - draft.Width,
                    _ => 0
                };
                FontMetrics metrics = draft.Runs.Count == 0 ? primary : Metrics(draft.Runs);
                double baseline = y + metrics.Ascent;
                double height = (metrics.Ascent + metrics.Descent + metrics.Gap) * _format.LineSpacingMultiplier;
                Rect2D lineBounds = new(x, y, draft.Width, height);
                logical = Union(logical, lineBounds);
                Rect2D? lineInk = null;
                var runs = new GlyphRun[draft.Runs.Count];
                for (int i = 0; i < runs.Length; i++)
                {
                    RunDraft run = draft.Runs[i];
                    var glyphs = new PositionedGlyph[run.Glyphs.Length];
                    var clusters = new ShapingCluster[run.Clusters.Length];
                    for (int j = 0; j < clusters.Length; j++)
                    {
                        ClusterDraft cluster = run.Clusters[j];
                        clusters[j] = new(cluster.Range, cluster.FirstGlyph, cluster.GlyphCount, cluster.Missing);
                    }

                    int[] clusterIndexes = new int[glyphs.Length];
                    for (int j = 0; j < clusters.Length; j++)
                    {
                        clusterIndexes.AsSpan(clusters[j].FirstGlyph, clusters[j].GlyphCount).Fill(j);
                    }

                    double penY = baseline;
                    for (int k = 0; k < glyphs.Length; k++)
                    {
                        RawGlyph glyph = run.Glyphs[k];
                        Point2D origin = new(x + glyph.Offset.X, penY + glyph.Offset.Y);
                        glyphs[k] = new(glyph.Id, origin, glyph.Advance, glyph.Offset, clusterIndexes[k]);
                        if (glyph.Ink.Width > 0 && glyph.Ink.Height > 0)
                        {
                            lineInk = Union(lineInk, new(origin.X + glyph.Ink.X, origin.Y + glyph.Ink.Y,
                                glyph.Ink.Width, glyph.Ink.Height));
                        }
                        x += glyph.Advance.X;
                        penY += glyph.Advance.Y;
                    }
                    runs[i] = new(run.Face, _format.Font.Size, run.Script, run.Level, run.Range, glyphs, clusters);
                }

                if (lineInk is Rect2D painted) { ink = Union(ink, painted); }
                output[index] = new(draft.Source, draft.Break,
                    rightToLeft ? TextDirection.RightToLeft : TextDirection.LeftToRight,
                    runs, draft.Width, metrics, baseline, height, lineBounds, lineInk ?? default);
                y += height;
            }

            return new(_text, graphemes, output, new(width, logical ?? default, ink ?? default));
        }

        private FontMetrics Metrics(List<RunDraft> runs)
        {
            FontMetrics total = default;
            foreach (FontFace face in runs.Select(run => run.Face).DistinctBy(face => face.Id))
            {
                FontMetrics next = _session.Metrics(face, _format.Font.Size);
                total = new(Math.Max(total.Ascent, next.Ascent), Math.Max(total.Descent, next.Descent),
                    Math.Max(total.Gap, next.Gap));
            }
            return total;
        }

        private void Paragraph(int first, int end, int separator)
        {
            int length = end - first;
            ReadOnlySpan<char> paragraph = _text.AsSpan(first, length);
            byte[] levels = new byte[length];
            string?[] scripts = new string?[length];
            UnicodeBidiDirection direction = _format.Direction switch
            {
                TextDirection.LeftToRight => UnicodeBidiDirection.LeftToRight,
                TextDirection.RightToLeft => UnicodeBidiDirection.RightToLeft,
                _ => UnicodeBidiDirection.Auto
            };
            int baseLevel = UnicodeBidi.ResolveLevels(paragraph, direction, levels);
            foreach (UnicodeScriptRun run in Unicode.EnumerateScriptRuns(paragraph))
            {
                scripts.AsSpan(run.Index, run.Length).Fill(UnicodeScripts.GetIso15924Code(run.Script));
            }

            if (length == 0 || _constraints is { MaxWidth: null } or { Wrap: TextWrap.None })
            {
                AddLine(first, end, separator, baseLevel, MakeRuns(first, first, end, levels, scripts, baseLevel));
                return;
            }

            double[] advances = new double[length + 1];
            foreach (RunDraft run in MakeRuns(first, first, end, levels, scripts, baseLevel))
            {
                foreach (ClusterDraft cluster in run.Clusters)
                {
                    for (int i = cluster.FirstGlyph; i < cluster.FirstGlyph + cluster.GlyphCount; i++)
                    {
                        advances[cluster.Range.End - first] += run.Glyphs[i].Advance.X;
                    }
                }
            }
            for (int i = 1; i < advances.Length; i++) { advances[i] += advances[i - 1]; }

            var legal = new List<int>();
            foreach (UnicodeLineBreak boundary in Unicode.EnumerateLineBreaks(paragraph))
            {
                int at = first + boundary.Index;
                if (at > first && _starts[at] == at) { legal.Add(at); }
            }
            if (legal.Count == 0 || legal[^1] != end) { legal.Add(end); }

            double maximum = _constraints.MaxWidth!.Value;
            int start = first;
            while (start < end)
            {
                int next = legal.BinarySearch(start + 1);
                if (next < 0) { next = ~next; }
                int selected = next;
                while (selected + 1 < legal.Count && Width(legal[selected + 1]) <= maximum) { selected++; }
                int finish = legal[selected];
                if (Width(finish) > maximum && _constraints.Wrap == TextWrap.WordOrGrapheme)
                {
                    finish = NextGrapheme(start);
                    while (finish < legal[next] && Width(NextGrapheme(finish)) <= maximum)
                    {
                        finish = NextGrapheme(finish);
                    }
                }

                List<RunDraft> runs = MakeRuns(first, start, finish, levels, scripts, baseLevel);
                while (runs.Sum(run => run.Width) > maximum)
                {
                    int previous;
                    if (selected > next && finish == legal[selected])
                    {
                        previous = legal[--selected];
                    }
                    else if (_constraints.Wrap == TextWrap.WordOrGrapheme)
                    {
                        previous = _starts[finish - 1];
                    }
                    else { break; }

                    if (previous <= start) { break; }
                    finish = previous;
                    runs = MakeRuns(first, start, finish, levels, scripts, baseLevel);
                }
                AddLine(start, finish, finish == end ? separator : 0, baseLevel, runs);
                start = finish;
            }

            double Width(int offset) => advances[offset - first] - advances[start - first];
        }

        private void AddLine(int start, int end, int separator, int level, List<RunDraft> runs)
        {
            if (_lines.Count == MaximumLines) { throw Limit("line count"); }
            _glyphs = checked(_glyphs + runs.Sum(run => run.Glyphs.Length));
            if (_glyphs > MaximumGlyphs) { throw Limit("glyph count"); }
            _lines.Add(new(new(start, end - start), new(end, separator), level, runs, runs.Sum(run => run.Width)));
        }

        private List<RunDraft> MakeRuns(int paragraphStart, int start, int end, byte[] paragraphLevels,
            string?[] scripts, int baseLevel)
        {
            byte[] levels = paragraphLevels.AsSpan(start - paragraphStart, end - start).ToArray();
            ReadOnlySpan<char> context = _text.AsSpan(start, end - start);
            UnicodeBidi.ResetLineLevels(context, baseLevel, levels);
            var runs = new List<RunDraft>();
            int offset = start;
            while (offset < end)
            {
                byte level = levels[offset - start];
                string script = scripts[offset - paragraphStart] ?? "Zyyy";
                int next = NextGrapheme(offset);
                while (next < end && levels[next - start] == level && scripts[next - paragraphStart] == script)
                {
                    next = NextGrapheme(next);
                }
                FontRuns(start, end, offset, next, script, level, runs);
                offset = next;
            }

            if (runs.Count > 1)
            {
                int lowestOdd = runs.Where(run => (run.Level & 1) != 0).Select(run => (int)run.Level).DefaultIfEmpty(126).Min();
                for (int level = runs.Max(run => run.Level); level >= lowestOdd; level--)
                {
                    for (int i = 0; i < runs.Count;)
                    {
                        if (runs[i].Level < level) { i++; continue; }
                        int finish = i + 1;
                        while (finish < runs.Count && runs[finish].Level >= level) { finish++; }
                        runs.Reverse(i, finish - i);
                        i = finish;
                    }
                }
            }
            if (_format.Tracking != 0) { ApplyTracking(runs); }
            return runs;
        }

        private void ApplyTracking(List<RunDraft> runs)
        {
            // Cursive joins must stay contiguous. Only spacing clusters on a line receive tracking.
            bool nextSpaces = false;
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                var run = runs[i];
                bool spaces = run.Script is "Latn" or "Grek" or "Cyrl" or "Hebr" or "Hani" or "Hira" or "Kana" or "Hang" or "Zyyy";
                double width = run.Width;
                for (int j = run.Clusters.Length - 1; j >= 0; j--)
                {
                    var cluster = run.Clusters[j];
                    double advance = 0;
                    for (int k = cluster.FirstGlyph; k < cluster.FirstGlyph + cluster.GlyphCount; k++)
                    {
                        advance += run.Glyphs[k].Advance.X;
                    }
                    if (!(advance > 0)) { continue; }
                    if (spaces && nextSpaces)
                    {
                        int index = cluster.FirstGlyph + cluster.GlyphCount - 1;
                        var glyph = run.Glyphs[index];
                        double change = Math.Max(-advance, _format.Tracking);
                        run.Glyphs[index] = glyph with { Advance = new(glyph.Advance.X + change, glyph.Advance.Y) };
                        width += change;
                        if (!double.IsFinite(width)) { throw Limit("line advance"); }
                    }
                    nextSpaces = spaces;
                }
                runs[i] = run with { Width = width };
            }
        }

        private void FontRuns(int lineStart, int lineEnd, int start, int end, string script, byte level,
            List<RunDraft> output)
        {
            RunDraft primary = Shape(_faces[0], lineStart, lineEnd, start, end, script, level);
            ClusterDraft[] missing = primary.Clusters.Where(cluster => cluster.Missing)
                .OrderBy(cluster => cluster.Range.Start).ToArray();
            if (missing.Length == 0)
            {
                output.Add(primary);
                return;
            }

            var alternate = new List<FallbackCoverage>();
            foreach (FontFace candidate in _faces.Skip(1))
            {
                if (TryWholeRun(candidate)) { return; }
            }

            var candidates = new List<FontFace>();
            if (_fonts.AutomaticSystemFallback)
            {
                foreach (ClusterDraft cluster in missing)
                {
                    foreach (Rune scalar in _text.AsSpan(cluster.Range.Start, cluster.Range.Length).EnumerateRunes())
                    {
                        FontFace? face = SystemFace(scalar);
                        if (face is not null && _faces.All(x => x.Id != face.Id) && candidates.All(x => x.Id != face.Id))
                        {
                            candidates.Add(face);
                        }
                        if (candidates.Count >= 8) { break; }
                    }
                    if (candidates.Count >= 8) { break; }
                }
            }

            foreach (FontFace candidate in candidates)
            {
                if (TryWholeRun(candidate)) { return; }
            }

            int position = start;
            FontFace faceForRun = primary.Face;
            foreach (ClusterDraft cluster in primary.Clusters.OrderBy(cluster => cluster.Range.Start))
            {
                FontFace face = cluster.Missing
                    ? alternate.FirstOrDefault(coverage => coverage.Covers(cluster.Range))?.Face ?? primary.Face
                    : primary.Face;
                if (face.Id == faceForRun.Id) { continue; }
                if (cluster.Range.Start > position)
                {
                    output.Add(Shape(faceForRun, lineStart, lineEnd, position, cluster.Range.Start, script, level));
                }
                faceForRun = face;
                position = cluster.Range.Start;
            }

            output.Add(position == start && faceForRun.Id == primary.Face.Id ? primary :
                Shape(faceForRun, lineStart, lineEnd, position, end, script, level));

            bool TryWholeRun(FontFace candidate)
            {
                RunDraft shaped = Shape(candidate, lineStart, lineEnd, start, end, script, level);
                TextRange[] unavailable = shaped.Clusters.Where(cluster => cluster.Missing)
                    .Select(cluster => cluster.Range).OrderBy(range => range.Start).ToArray();
                if (unavailable.Length == 0)
                {
                    output.Add(shaped);
                    return true;
                }
                alternate.Add(new(candidate, unavailable));
                return false;
            }
        }

        private RunDraft Shape(FontFace face, int contextStart, int contextEnd, int start, int end,
            string script, byte level)
        {
            _shaping = checked(_shaping + end - start);
            if (_shaping > MaximumShaping) { throw Limit("shaping work"); }
            RawGlyph[] glyphs = _session.Shape(face, _format.Font.Size, _text.AsSpan(contextStart, contextEnd - contextStart),
                start - contextStart, end - start, script, level, _format.Language ?? "und",
                _format.Kerning, _format.StandardLigatures, MaximumGlyphs);
            var groups = new List<(int Start, int First, int Count, bool Missing)>();
            int index = 0;
            double width = 0;
            while (index < glyphs.Length)
            {
                int cluster = ClusterStart(glyphs[index]);
                bool missing = false;
                int first = index;
                do
                {
                    width += glyphs[index].Advance.X;
                    missing |= glyphs[index].Id == 0;
                    index++;
                } while (index < glyphs.Length && ClusterStart(glyphs[index]) == cluster);
                groups.Add((cluster, first, index - first, missing));
            }

            if (groups.All(group => group.Start != start))
            {
                groups.Insert((level & 1) == 0 ? 0 : groups.Count, (start,
                    (level & 1) == 0 ? 0 : glyphs.Length, 0, false));
            }
            var clusterEnds = groups.Select(group => group.Start).Distinct().Order().Append(end).ToArray();
            ClusterDraft[] clusters = groups.Select(group => new ClusterDraft(
                new(group.Start, clusterEnds[Array.BinarySearch(clusterEnds, group.Start) + 1] - group.Start),
                group.First, group.Count, group.Missing)).ToArray();
            return new(face, script, level, new(start, end - start), glyphs, clusters, width);

            int ClusterStart(RawGlyph glyph) => _starts[Math.Clamp(contextStart + glyph.Cluster, start, end - 1)];
        }

        private FontFace? SystemFace(Rune scalar)
        {
            if (_systemMatches.TryGetValue(scalar, out FontFace? existing)) { return existing; }
            FontFace? result = null;
            if (_systemMatches.Count < 64)
            {
                result = _provider.MatchCharacter(_format.Font.Style, _format.Language ?? "und", scalar);
                if (result is not null) { result = Own(result); }
                _systemMatches.Add(scalar, result);
            }
            return result;
        }

        private FontFace Own(FontFace face)
        {
            if (_faceData.TryGetValue(face.Id, out FontFace? existing)) { return existing; }
            if (face.Data.Length > MaximumFontBytes - _faceBytes) { throw Limit("retained font data"); }
            _faceBytes += face.Data.Length;
            _faceData.Add(face.Id, face);
            return face;
        }

        private int NextGrapheme(int start)
        {
            int next = start + 1;
            while (_starts[next] == start) { next++; }
            return next;
        }
    }

    private static Rect2D Union(Rect2D? previous, Rect2D next)
    {
        if (previous is not Rect2D first) { return next; }
        double x = Math.Min(first.X, next.X), y = Math.Min(first.Y, next.Y);
        return new(x, y, Math.Max(first.Right, next.Right) - x, Math.Max(first.Bottom, next.Bottom) - y);
    }

    private sealed record FallbackCoverage(FontFace Face, TextRange[] Missing)
    {
        internal bool Covers(TextRange range)
        {
            int left = 0, right = Missing.Length;
            while (left < right)
            {
                int mid = left + (right - left) / 2;
                if (Missing[mid].End <= range.Start) { left = mid + 1; }
                else { right = mid; }
            }
            return left == Missing.Length || Missing[left].Start >= range.End;
        }
    }

    private readonly record struct ClusterDraft(TextRange Range, int FirstGlyph, int GlyphCount, bool Missing);
    private sealed record RunDraft(FontFace Face, string Script, byte Level, TextRange Range, RawGlyph[] Glyphs,
        ClusterDraft[] Clusters, double Width);
    private sealed record LineDraft(TextRange Source, TextRange Break, int ParagraphLevel, List<RunDraft> Runs,
        double Width);
}
