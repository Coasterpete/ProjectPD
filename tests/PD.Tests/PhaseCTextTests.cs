using Microsoft.VisualStudio.TestTools.UnitTesting;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Skia;
using PD.Rendering.Text;

namespace PD.Tests;

[TestClass]
public sealed class PhaseCTextTests
{
    private static readonly AssetServices Services = SkiaAssetServices.Create();

    [TestMethod]
    public void FontStreamOwnershipStyleAndExactFaceIdentity()
    {
        using Stream source = Font("NotoSans-Regular.ttf");
        using var original = new MemoryStream();
        source.CopyTo(original);
        byte[] bytes = original.ToArray();
        using var input = new MemoryStream(bytes);
        FontFace regular = Services.Fonts.Load(input);
        Assert.IsTrue(input.CanRead);
        Assert.AreEqual("B85C38ECEA8A7CFB39C24E395A4007474FA5A4FC864F6EE33309EB4948D232D5", regular.Id.Sha256);
        bytes.AsSpan().Clear();

        FontFace bold = Load("NotoSans-Bold.ttf");
        FontFace italic = Load("NotoSans-Italic.ttf");
        FontFace condensed = Load("NotoSans-Condensed.ttf");
        FontFace serif = Load("SourceSerif4-Regular.otf");
        FontCollection fonts = Services.CreateFontCollection([regular, bold, italic, condensed, serif]);
        Assert.Contains(regular.Family, fonts.Families);
        Assert.AreEqual(700, bold.Style.Weight);
        Assert.AreEqual(FontSlant.Italic, italic.Style.Slant);
        Assert.AreEqual(FontStretch.Condensed, condensed.Style.Stretch);
        Assert.AreEqual(bold.Id, fonts.MatchFace(regular.Family, new(700))!.Id);
        Assert.Contains(italic.Style, fonts.GetStyles(regular.Family));
        Assert.AreNotEqual(regular.Family, serif.Family);
        Assert.AreEqual(regular.Id, Services.Text.Layout("A", fonts, new(new(regular, 20))).Lines[0].Runs[0].Face.Id);
    }

    [TestMethod]
    public void CollectionIdentityIncludesTheFaceIndex()
    {
        using Stream font = Font("NotoSans-Regular.ttf");
        using var copy = new MemoryStream();
        font.CopyTo(copy);
        byte[] sfnt = copy.ToArray();
        const int header = 20;
        byte[] collection = new byte[header + sfnt.Length];
        "ttcf"u8.CopyTo(collection);
        Write(4, 0x00010000);
        Write(8, 2);
        Write(12, header);
        Write(16, header);
        sfnt.CopyTo(collection, header);
        int count = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(sfnt.AsSpan(4));
        for (int i = 0; i < count; i++)
        {
            int entry = 12 + i * 16 + 8;
            uint old = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(sfnt.AsSpan(entry));
            Write(header + entry, old + header);
        }
        FontFace first = Services.Fonts.Load(collection);
        FontFace second = Services.Fonts.Load(collection, 1);
        Assert.AreEqual(first.Id.Sha256, second.Id.Sha256);
        Assert.AreEqual(0, first.Id.FaceIndex);
        Assert.AreEqual(1, second.Id.FaceIndex);
        Assert.AreNotEqual(first.Id, second.Id);

        void Write(int at, uint value) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(collection.AsSpan(at), value);
    }

    [TestMethod]
    public void WindowsSystemDiscoveryCapturesAUsableFace()
    {
        if (!OperatingSystem.IsWindows()) { Assert.Inconclusive("This fixture uses installed Windows fonts."); }
        FontCollection fonts = Services.CreateFontCollection(includeSystemFonts: true);
        string family = new[] { "Arial", "Segoe UI", "Tahoma" }.First(fonts.Families.Contains);
        Assert.IsNotEmpty(fonts.GetStyles(family));
        FontFace? captured = fonts.MatchFace(family, new());
        Assert.IsNotNull(captured);
        Assert.AreEqual(family, captured.Family);
        Assert.AreEqual(64, captured.Id.Sha256.Length);
        FontCollection explicitOnly = Services.CreateFontCollection([captured]);
        TextLayout layout = Services.Text.Layout("Windows", explicitOnly, new(new(captured, 18)));
        Assert.AreEqual(captured.Id, layout.Lines[0].Runs[0].Face.Id);
    }

    [TestMethod]
    public void InvalidFontAndUnavailableFamilyAreReported()
    {
        Assert.ThrowsExactly<AssetException>(() => Services.Fonts.Load(new byte[12]));
        using Stream font = Font("NotoSans-Regular.ttf");
        Assert.AreEqual(AssetFailure.InvalidData, Assert.ThrowsExactly<AssetException>(() => Services.Fonts.Load(font, 1)).Failure);
        Assert.AreEqual(AssetFailure.UnavailableFont, Assert.ThrowsExactly<AssetException>(() =>
            Services.Text.Layout("A", Services.CreateFontCollection(), new(new("Missing", 12)))).Failure);
        Assert.AreEqual(AssetFailure.InvalidData, Assert.ThrowsExactly<AssetException>(() =>
            Services.Text.Layout("\uD800", Services.CreateFontCollection(), new(new("Missing", 12)))).Failure);
    }

    [TestMethod]
    public void KerningAndLigatureFeaturesAffectMeasuredGlyphs()
    {
        FontFace face = Load("NotoSans-Regular.ttf");
        FontCollection fonts = Services.CreateFontCollection([face]);
        FontDescription font = new(face, 100);
        TextLayout kerned = Services.Text.Layout("AV", fonts, new(font));
        TextLayout separated = Services.Text.Layout("AV", fonts, new(font, kerning: false));
        Assert.IsLessThan(separated.Measurement.AdvanceWidth, kerned.Measurement.AdvanceWidth);
        TextLayout ligature = Services.Text.Layout("ffi", fonts, new(font));
        TextLayout expanded = Services.Text.Layout("ffi", fonts, new(font, standardLigatures: false));
        GlyphRun run = ligature.Lines[0].Runs[0];
        Assert.HasCount(1, run.Glyphs);
        Assert.AreEqual((ushort)1654, run.Glyphs[0].GlyphId);
        Assert.HasCount(3, expanded.Lines[0].Runs[0].Glyphs);
        Assert.AreEqual(new TextRange(0, 3), run.Clusters.Single().Source);
        Assert.HasCount(3, ligature.GraphemeClusters);
        Assert.AreEqual(run.Glyphs[0].Advance.X, ligature.Measurement.AdvanceWidth, 1e-9);
    }

    [TestMethod]
    public void CombiningMarksAndSupplementaryScalarsKeepUtf16Ranges()
    {
        FontFace latin = Load("NotoSans-Regular.ttf");
        FontCollection fonts = Services.CreateFontCollection([latin]);
        TextLayout layout = Services.Text.Layout("x\u0301\U0010FFFF", fonts, new(new(latin, 40)));
        CollectionAssert.AreEqual(new[] { new TextRange(0, 2), new TextRange(2, 2) }, layout.GraphemeClusters.ToArray());
        GlyphRun run = layout.Lines[0].Runs[0];
        ShapingCluster mark = run.Clusters.Single(c => c.Source.Start == 0);
        Assert.AreEqual(2, mark.GlyphCount);
        PositionedGlyph accent = run.Glyphs[mark.FirstGlyph + 1];
        Assert.AreEqual(default, accent.Advance);
        Assert.AreNotEqual(default, accent.Offset);
        Assert.IsTrue(layout.Lines[0].Runs.SelectMany(r => r.Clusters).Single(c => c.Source.Start == 2).HasMissingGlyphs);
    }

    [TestMethod]
    public void BidiOrderingAndContextualFallbackUseShapedVisualRuns()
    {
        FontFace latin = Load("NotoSans-Regular.ttf"), hebrew = Load("NotoSansHebrew-Regular.ttf");
        FontFace arabic = Load("NotoSansArabic-Regular.ttf"), indic = Load("NotoSansDevanagari-Regular.ttf");
        FontCollection fonts = Services.CreateFontCollection([latin, hebrew, arabic, indic]);
        var format = new TextFormat(new(latin, 30), [hebrew.Family, arabic.Family, indic.Family]);
        TextLayout order = Services.Text.Layout("abc אבג 12 xyz", fonts, format);
        GlyphRun[] visual = order.Lines[0].Runs.ToArray();
        int[] hebrewClusters = visual.Where(run => run.Face.Id == hebrew.Id)
            .SelectMany(run => run.Clusters).Where(c => c.Source.Start is >= 4 and <= 6).Select(c => c.Source.Start).ToArray();
        CollectionAssert.AreEqual(new[] { 6, 5, 4 }, hebrewClusters);
        int number = Array.FindIndex(visual, run => run.Source.Start <= 8 && run.Source.Start + run.Source.Length >= 10);
        int rightToLeft = Array.FindIndex(visual, run => run.Face.Id == hebrew.Id);
        Assert.IsTrue(number >= 0 && number < rightToLeft);

        TextLayout joined = Services.Text.Layout("بب", fonts, format);
        TextLayout isolated = Services.Text.Layout("ب", fonts, format);
        GlyphRun arabicRun = joined.Lines[0].Runs.Single();
        Assert.AreEqual(arabic.Id, arabicRun.Face.Id);
        ushort isolatedId = isolated.Lines[0].Runs.Single().Glyphs.Single().GlyphId;
        Assert.HasCount(2, arabicRun.Glyphs);
        Assert.AreNotEqual(isolatedId, arabicRun.Glyphs[0].GlyphId);
        Assert.AreNotEqual(isolatedId, arabicRun.Glyphs[1].GlyphId);
        CollectionAssert.AreEqual(new ushort[] { 101, 102 }, arabicRun.Glyphs.Select(glyph => glyph.GlyphId).ToArray());
        Assert.AreEqual((ushort)100, isolatedId);

        GlyphRun indicRun = Services.Text.Layout("कि", fonts, format).Lines[0].Runs.Single();
        Assert.AreEqual(indic.Id, indicRun.Face.Id);
        Assert.HasCount(2, indicRun.Glyphs);
        Assert.AreEqual((ushort)25, indicRun.Glyphs[1].GlyphId);
        Assert.AreEqual(new TextRange(0, 2), indicRun.Clusters.Single().Source);
        Assert.IsFalse(indicRun.Clusters.Single().HasMissingGlyphs);
    }

    [TestMethod]
    public void LinesWrapReshapeAndHonorBreaksAndBaseline()
    {
        FontFace face = Load("NotoSansArabic-Regular.ttf");
        FontCollection fonts = Services.CreateFontCollection([face]);
        var format = new TextFormat(new(face, 30), alignment: TextAlignment.Center, lineSpacingMultiplier: 1.25);
        TextLayout layout = Services.Text.Layout("بب\r\nب\n", fonts, format, new(1, TextWrap.WordOrGrapheme));
        Assert.HasCount(4, layout.Lines);
        Assert.AreEqual(new TextRange(1, 1), layout.Lines[1].Source);
        Assert.AreEqual(new TextRange(2, 2), layout.Lines[1].Break);
        Assert.AreEqual(new TextRange(6, 0), layout.Lines[3].Source);
        ushort reference = layout.Lines[2].Runs[0].Glyphs[0].GlyphId;
        foreach (TextLine line in layout.Lines.Take(2))
        {
            Assert.AreEqual(reference, line.Runs[0].Glyphs[0].GlyphId);
            Assert.AreEqual((1 - line.AdvanceWidth) / 2, line.LogicalBounds.X, 1e-9);
            Assert.AreEqual(line.Baseline, line.Runs[0].Glyphs[0].Origin.Y, 1e-9);
            Assert.IsGreaterThan(line.Ascent + line.Descent, line.Height);
        }
        Assert.IsTrue(layout.Lines.Zip(layout.Lines.Skip(1)).All(pair => pair.First.Baseline < pair.Second.Baseline));
    }

    [TestMethod]
    public void TextInkMatchesPositionedReplayAndResourceIsReusable()
    {
        FontFace latin = Load("NotoSans-Regular.ttf");
        TextLayout layout = Services.Text.Layout("AV ffi x\u0301", Services.CreateFontCollection([latin]), new(new(latin, 24)));
        Point2D origin = new(11, 8);
        var context = new DrawingContext();
        context.DrawText(layout, origin, new SolidBrush(new(240, 150, 20)));
        DrawingCommandList commands = context.Finish();
        using ICpuRenderSurface surface = new SkiaCpuRenderer().CreateSurface(320, 120);
        var viewport = new RenderViewport(160, 60, 320, 120, 2);
        var frame = new PortableFrame(commands, default);
        surface.Draw(frame, viewport);
        byte[] first = surface.GetPixels().ToArray();
        Rect2D bounds = layout.Measurement.InkBounds;
        int visible = 0;
        for (int y = 0; y < viewport.PixelHeight; y++)
        {
            for (int x = 0; x < viewport.PixelWidth; x++)
            {
                if (first[y * surface.Stride + x * 4 + 3] == 0) { continue; }
                visible++;
                Assert.IsTrue(x >= (bounds.X + origin.X) * 2 - 2 && x <= (bounds.Right + origin.X) * 2 + 2);
                Assert.IsTrue(y >= (bounds.Y + origin.Y) * 2 - 2 && y <= (bounds.Bottom + origin.Y) * 2 + 2);
            }
        }
        Assert.IsGreaterThan(100, visible);
        surface.Draw(frame, viewport);
        Assert.IsTrue(surface.GetPixels().SequenceEqual(first));
    }

    private static Stream Font(string filename) =>
        typeof(PhaseCTextTests).Assembly.GetManifestResourceStream("ProjectPD.Fonts." + filename)!;

    private static FontFace Load(string filename)
    {
        using Stream source = Font(filename);
        return Services.Fonts.Load(source);
    }
}
