using PD.Geometry;

namespace PD.Rendering.Text;

public enum TextDirection { Auto, LeftToRight, RightToLeft }
public enum TextAlignment { Start, Center, End, Left, Right }
public enum TextWrap { None, Word, WordOrGrapheme }

public sealed class TextFormat
{
    public TextFormat(FontDescription font, ReadOnlySpan<string> fallbackFamilies = default,
        TextDirection direction = TextDirection.Auto, TextAlignment alignment = TextAlignment.Start,
        string? language = null, double lineSpacingMultiplier = 1, bool kerning = true, bool standardLigatures = true)
        : this(font, fallbackFamilies, direction, alignment, language, lineSpacingMultiplier, kerning, standardLigatures, 0) { }

    public TextFormat(FontDescription font, ReadOnlySpan<string> fallbackFamilies, TextDirection direction,
        TextAlignment alignment, string? language, double lineSpacingMultiplier, bool kerning, bool standardLigatures,
        double tracking)
    {
        ArgumentNullException.ThrowIfNull(font);
        if (!double.IsFinite(tracking)) { throw new ArgumentOutOfRangeException(nameof(tracking)); }
        if (!Enum.IsDefined(direction)) { throw new ArgumentOutOfRangeException(nameof(direction)); }
        if (!Enum.IsDefined(alignment)) { throw new ArgumentOutOfRangeException(nameof(alignment)); }
        if (!double.IsFinite(lineSpacingMultiplier) || lineSpacingMultiplier < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(lineSpacingMultiplier));
        }
        if (language is not null && (language.Length is < 1 or > 63 || language.Split('-').Any(part =>
            part.Length is < 1 or > 8 || part.Any(c => !char.IsAsciiLetterOrDigit(c)))))
        {
            throw new ArgumentException("Use a BCP 47 language tag.", nameof(language));
        }

        Font = font;
        string[] fallback = fallbackFamilies.ToArray();
        foreach (string family in fallback) { ArgumentException.ThrowIfNullOrWhiteSpace(family); }
        FallbackFamilies = Array.AsReadOnly(fallback);
        Direction = direction;
        Alignment = alignment;
        Language = language;
        LineSpacingMultiplier = lineSpacingMultiplier;
        Kerning = kerning;
        StandardLigatures = standardLigatures;
        Tracking = tracking;
    }

    public FontDescription Font { get; }
    public IReadOnlyList<string> FallbackFamilies { get; }
    public TextDirection Direction { get; }
    public TextAlignment Alignment { get; }
    public string? Language { get; }
    public double LineSpacingMultiplier { get; }
    public bool Kerning { get; }
    public bool StandardLigatures { get; }
    public double Tracking { get; }
}

public sealed class TextLayoutConstraints
{
    public TextLayoutConstraints(double? maxWidth = null, TextWrap wrap = TextWrap.None)
    {
        if (maxWidth is double width && (!double.IsFinite(width) || width < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(maxWidth));
        }
        if (!Enum.IsDefined(wrap)) { throw new ArgumentOutOfRangeException(nameof(wrap)); }
        MaxWidth = maxWidth;
        Wrap = wrap;
    }

    public double? MaxWidth { get; }
    public TextWrap Wrap { get; }
}

public readonly record struct TextRange
{
    public TextRange(int start, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _ = checked(start + length);
        Start = start;
        Length = length;
    }

    public int Start { get; }
    public int Length { get; }
    internal int End => Start + Length;
}

public sealed class TextLayout
{
    internal TextLayout(string text, TextRange[] graphemes, TextLine[] lines, TextMeasurement measurement)
    {
        Text = text;
        GraphemeClusters = Array.AsReadOnly(graphemes);
        Lines = Array.AsReadOnly(lines);
        Measurement = measurement;
    }

    public string Text { get; }
    public IReadOnlyList<TextRange> GraphemeClusters { get; }
    public IReadOnlyList<TextLine> Lines { get; }
    public TextMeasurement Measurement { get; }
    public TextCaretMap CreateCaretMap() => new(this);
}

public readonly record struct TextMeasurement(double AdvanceWidth, Rect2D LogicalBounds, Rect2D InkBounds);
public readonly record struct PositionedGlyph(ushort GlyphId, Point2D Origin, Vector2D Advance,
    Vector2D Offset, int ClusterIndex);
public readonly record struct ShapingCluster(TextRange Source, int FirstGlyph, int GlyphCount, bool HasMissingGlyphs);

public sealed class GlyphRun
{
    internal GlyphRun(FontFace face, double size, string scriptTag, byte bidiLevel, TextRange source,
        PositionedGlyph[] glyphs, ShapingCluster[] clusters)
    {
        Face = face;
        Size = size;
        ScriptTag = scriptTag;
        BidiLevel = bidiLevel;
        Source = source;
        Glyphs = Array.AsReadOnly(glyphs);
        Clusters = Array.AsReadOnly(clusters);
    }

    public FontFace Face { get; }
    public double Size { get; }
    public string ScriptTag { get; }
    public byte BidiLevel { get; }
    public TextRange Source { get; }
    public IReadOnlyList<PositionedGlyph> Glyphs { get; }
    public IReadOnlyList<ShapingCluster> Clusters { get; }
}

public sealed class TextLine
{
    internal TextLine(TextRange source, TextRange lineBreak, TextDirection direction, GlyphRun[] runs,
        double advance, FontMetrics metrics, double baseline, double height, Rect2D logical, Rect2D ink)
    {
        Source = source;
        Break = lineBreak;
        Direction = direction;
        Runs = Array.AsReadOnly(runs);
        AdvanceWidth = advance;
        Ascent = metrics.Ascent;
        Descent = metrics.Descent;
        Baseline = baseline;
        Height = height;
        LineSpacing = height - metrics.Ascent - metrics.Descent;
        LogicalBounds = logical;
        InkBounds = ink;
    }

    public TextRange Source { get; }
    public TextRange Break { get; }
    public TextDirection Direction { get; }
    public IReadOnlyList<GlyphRun> Runs { get; }
    public double AdvanceWidth { get; }
    public double Ascent { get; }
    public double Descent { get; }
    public double Baseline { get; }
    public double Height { get; }
    public double LineSpacing { get; }
    public Rect2D LogicalBounds { get; }
    public Rect2D InkBounds { get; }
}
