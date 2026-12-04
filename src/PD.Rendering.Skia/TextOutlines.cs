using System.Collections.Immutable;
using PD.Geometry;
using PD.Rendering.Text;
using SkiaSharp;

namespace PD.Rendering.Skia;

public static partial class SkiaAssetServices
{
    /// <summary>Copies native positioned monochrome outlines without flattening their curves.</summary>
    public static ImmutableArray<Path2D> GetTextOutlines(TextLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var paths = ImmutableArray.CreateBuilder<Path2D>();
        var faces = new Dictionary<(FontFaceId, string), SKTypeface>();
        int work = 0;
        try
        {
            foreach (var run in layout.Lines.SelectMany(line => line.Runs))
            {
                if (!faces.TryGetValue(run.Face.InstanceKey, out var face))
                {
                    face = SkiaFontProvider.Realize(run.Face);
                    faces.Add(run.Face.InstanceKey, face);
                }
                float size = (float)run.Size;
                if (!float.IsFinite(size) || size <= 0) { throw new ArgumentException("The font size cannot be outlined at native precision."); }
                using var font = new SKFont(face, size);
                foreach (var glyph in run.Glyphs)
                {
                    if (glyph.GlyphId == 0) { throw new ArgumentException("Resolve missing glyphs before converting to outlines."); }
                    using var path = font.GetGlyphPath(glyph.GlyphId);
                    if (path is null || path.IsEmpty) { continue; }
                    paths.Add(Copy(path, glyph.Origin, ref work));
                }
            }
        }
        finally
        {
            foreach (var face in faces.Values) { face.Dispose(); }
        }
        return paths.ToImmutable();
    }

    private static Path2D Copy(SKPath path, Point2D origin, ref int work)
    {
        var contours = new List<PathContour2D>();
        var segments = new List<PathSegment2D>();
        Point2D start = default;
        bool started = false;
        using var iterator = path.CreateRawIterator();
        Span<SKPoint> values = stackalloc SKPoint[4];
        SKPathVerb verb;
        while ((verb = iterator.Next(values)) != SKPathVerb.Done)
        {
            if (++work > 8192) { throw new ArgumentException("The text outline exceeds the artwork segment budget."); }
            switch (verb)
            {
                case SKPathVerb.Move:
                    End(false);
                    start = At(values[0]);
                    started = true;
                    break;
                case SKPathVerb.Line: segments.Add(new LinePathSegment2D(At(values[1]))); break;
                case SKPathVerb.Quad: segments.Add(new QuadraticBezierSegment2D(At(values[1]), At(values[2]))); break;
                case SKPathVerb.Cubic: segments.Add(new CubicBezierSegment2D(At(values[1]), At(values[2]), At(values[3]))); break;
                case SKPathVerb.Conic:
                    segments.Add(new RationalQuadraticBezierSegment2D(At(values[1]), At(values[2]), iterator.ConicWeight()));
                    break;
                case SKPathVerb.Close: End(true); break;
                default: throw new ArgumentException("The provider returned an unsupported glyph outline verb.");
            }
        }
        End(false);
        return new([.. contours], path.FillType == SKPathFillType.EvenOdd ? FillRule.EvenOdd : FillRule.NonZero);

        Point2D At(SKPoint value) => new(origin.X + value.X, origin.Y + value.Y);

        void End(bool closed)
        {
            if (started && segments.Count != 0) { contours.Add(new(start, [.. segments], closed)); }
            segments.Clear();
            started = false;
        }
    }
}
