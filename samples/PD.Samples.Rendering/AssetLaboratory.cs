using System.Text;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Rendering.Vector;
using SkiaSharp;

namespace PD.Samples.Rendering;

internal sealed class AssetLaboratory
{
    internal const int Width = 800;
    internal const int Height = 570;
    internal static readonly ColorRgba32 Background = new(250, 249, 246);
    private static readonly SolidBrush Ink = new(new(27, 42, 51));
    private static readonly SolidBrush RuleBrush = new(new(174, 183, 187));
    private static readonly SolidBrush Focus = new(new(36, 131, 151));

    private readonly FontFace _sans, _bold, _italic, _serif;
    private readonly string[] _fallback;
    private readonly TextFormat _body;

    internal AssetLaboratory()
    {
        Services = SkiaAssetServices.Create();
        _sans = LoadFont("NotoSans-Regular.ttf");
        _bold = LoadFont("NotoSans-Bold.ttf");
        _italic = LoadFont("NotoSans-Italic.ttf");
        _serif = LoadFont("SourceSerif4-Regular.otf");
        FontFace arabic = LoadFont("NotoSansArabic-Regular.ttf");
        FontFace indic = LoadFont("NotoSansDevanagari-Regular.ttf");
        FontFace hebrew = LoadFont("NotoSansHebrew-Regular.ttf");
        Fonts = Services.CreateFontCollection([_sans, _bold, _italic, _serif, arabic, indic, hebrew]);
        _fallback = [arabic.Family, indic.Family, hebrew.Family];
        _body = new(new(_sans, 16), _fallback);
        Png = CreateImage();
        Image = Services.Images.Decode(Png);
        Imported = SvgAssetCodec.Import(Encoding.UTF8.GetBytes(SvgFixture));
        Native = NativeCurve();
        Exported = SvgAssetCodec.Export(Native);
        Reimported = SvgAssetCodec.Import(Encoding.UTF8.GetBytes(Exported.Svg));
    }

    internal AssetServices Services { get; }
    internal FontCollection Fonts { get; }
    internal RasterImage Image { get; }
    internal byte[] Png { get; }
    internal VectorAsset Imported { get; }
    internal VectorAsset Native { get; }
    internal SvgExportResult Exported { get; }
    private VectorAsset Reimported { get; }

    internal PortableFrame Frame(bool zoom) => new(Record(), Background, zoom ?
        Affine2D.CreateTranslation(-13, -147).Then(Affine2D.CreateScale(1.45, 1.45)).Then(Affine2D.CreateTranslation(12, 8)) :
        Affine2D.Identity);

    internal DrawingCommandList Record()
    {
        var draw = new DrawingContext();
        Text("Typography", 24, 16, _serif, 26);
        Text("Pinned TrueType and OpenType faces", 25, 53, _sans, 12);
        Text("Regular", 25, 90, _sans, 21);
        Text("Bold", 161, 90, _bold, 21);
        Text("Italic", 266, 90, _italic, 21);
        Text("Source Serif", 360, 90, _serif, 21);
        TextLayout kerned = Services.Text.Layout("AV office", Fonts, new(new(_sans, 24)));
        TextLayout plain = Services.Text.Layout("AV office", Fonts, new(new(_sans, 24), kerning: false, standardLigatures: false));
        Baseline(kerned, 25, 141);
        Baseline(plain, 209, 141);
        Text("Kerning + ligatures", 25, 181, _sans, 12);
        Text("Features disabled", 209, 181, _sans, 12);
        Text("Measured widths", 394, 149, _sans, 12);
        Text(FormattableString.Invariant($"{kerned.Measurement.AdvanceWidth:0.00} / {plain.Measurement.AdvanceWidth:0.00}"), 394, 171, _sans, 15);
        Text("Script fallback and wrapping", 510, 18, _sans, 15);
        TextLayout multilingual = Services.Text.Layout("ProjectPD  العربية  123  עברית\nदेवनागरी  कि  नमस्ते\nCombining x\u0301 and shaped text wrap to this width.",
            Fonts, _body, new(252, TextWrap.WordOrGrapheme));
        draw.DrawText(multilingual, new(510, 54), Ink);

        Separator(216);
        Text("Raster images", 24, 235, _serif, 26);
        Text("Original pixels", 26, 275, _sans, 12);
        Text("Nearest crop", 171, 275, _sans, 12);
        Text("Linear crop", 316, 275, _sans, 12);
        Text("Clipped at 65% opacity", 490, 275, _sans, 12);
        Grid(new(26, 301, 74, 56));
        draw.DrawImage(Image, new(26, 301, 74, 56), ImageFilter.Nearest);
        var crop = new ImagePixelRect(10, 6, 40, 35);
        Grid(new(171, 301, 120, 56));
        draw.DrawImage(Image, crop, new(171.25, 301, 119.5, 56), ImageFilter.Nearest);
        Grid(new(316, 301, 120, 56));
        draw.DrawImage(Image, crop, new(316.25, 301, 119.5, 56), ImageFilter.Linear);
        Grid(new(490, 301, 120, 56));
        draw.PushClip(new Rect2D(490, 301, 120, 56));
        draw.PushTransform(new Affine2D(1, 0.36, -0.21, 1, -95, 104));
        draw.DrawImage(Image, new(478, 294, 145, 76), opacity: 0.65);
        draw.Pop();
        draw.Pop();

        Separator(379);
        Text("Vector assets", 24, 398, _serif, 26);
        Text("Imported SVG", 25, 434, _sans, 12);
        draw.DrawVectorAsset(Imported, new(25, 458, 160, 85));
        draw.DrawVectorAsset(Imported, new(193, 462, 68, 42));
        Text("Native rational spline", 322, 434, _sans, 12);
        Text("Exported and reimported", 561, 434, _sans, 12);
        draw.DrawVectorAsset(Native, new(322, 458, 193, 85));
        draw.DrawVectorAsset(Reimported, new(561, 458, 193, 85));
        Text(FormattableString.Invariant($"SVG bound {Exported.MaximumGeometryDeviation:0.0000} logical units"),
            561, 545, _sans, 11);
        return draw.Finish();

        void Text(string value, double x, double y, FontFace face, double size) =>
            draw.DrawText(Services.Text.Layout(value, Fonts, new(new(face, size), _fallback)), new(x, y), Ink);

        void Baseline(TextLayout layout, double x, double y)
        {
            double baseline = y + layout.Lines[0].Baseline;
            draw.DrawLine(new(new(x - 2, baseline), new(x + layout.Measurement.AdvanceWidth + 2, baseline)),
                Focus, new(0.75));
            draw.DrawText(layout, new(x, y), Ink);
        }

        void Separator(double y) => draw.DrawLine(new(new(24, y), new(776, y)), RuleBrush, new(1));

        void Grid(Rect2D bounds)
        {
            draw.FillRectangle(bounds, new SolidBrush(new(235, 235, 234)));
            draw.PushClip(bounds);
            var tile = new SolidBrush(new(206, 212, 214));
            for (int y = 0; y * 8 < bounds.Height; y++)
            {
                for (int x = y % 2; x * 8 < bounds.Width; x += 2)
                {
                    draw.FillRectangle(new(bounds.X + x * 8, bounds.Y + y * 8, 8, 8), tile);
                }
            }
            draw.Pop();
        }
    }

    internal static void Capture(AssetLaboratory laboratory, ICpuRenderer renderer, string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (bool zoom in new[] { false, true })
        {
            double scale = zoom ? 1.5 : 1;
            int w = (int)(Width * scale), h = (int)(Height * scale);
            using ICpuRenderSurface surface = renderer.CreateSurface(w, h);
            surface.Draw(laboratory.Frame(zoom), new(Width, Height, w, h, scale));
            using SKColorSpace color = SKColorSpace.CreateSrgb();
            var info = new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul, color);
            using SKImage image = SKImage.FromPixelCopy(info, surface.GetPixels(), surface.Stride);
            using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
            using FileStream file = File.Create(Path.Combine(directory, zoom ? "phase-c-assets-zoom.png" : "phase-c-assets.png"));
            data.SaveTo(file);
        }
        File.WriteAllText(Path.Combine(directory, "phase-c-curve.svg"), laboratory.Exported.Svg);
    }

    internal FontFace LoadFont(string file)
    {
        using Stream stream = FontStream(file);
        return Services.Fonts.Load(stream);
    }

    internal static Stream FontStream(string name) =>
        typeof(AssetLaboratory).Assembly.GetManifestResourceStream("ProjectPD.Fonts." + name)
            ?? throw new InvalidOperationException($"Missing fixture {name}.");

    internal static VectorAsset NativeCurve()
    {
        var curve = new SplineCurve2D(SplineDefinition.Clamped(5, 4, [1, 2, 1, 0.5, 1]),
            [new(3, 56), new(21, 2), new(68, 12), new(97, 80), new(144, 15)]);
        var path = new Path2D([new(curve.Start, [new CurvePathSegment2D(curve)])]);
        return new(new(0, 0, 152, 67), new(
        [
            new VectorShape(new VectorGeometry.Rectangle(new(0, 0, 152, 67)), new(new SolidBrush(new(233, 240, 242)))),
            new VectorShape(new VectorGeometry.Path(path), stroke: new(Focus), strokeStyle: new(3))
        ]));
    }

    private static byte[] CreateImage()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(74, 56, SKColorType.Bgra8888, SKAlphaType.Unpremul));
        var pixels = new SKColor[74 * 56];
        for (int y = 0; y < 56; y++)
        {
            for (int x = 0; x < 74; x++)
            {
                double distance = double.Hypot(x - 34, y - 28);
                byte opacity = (byte)Math.Clamp((24 - distance) * 34, 0, 255);
                pixels[y * 74 + x] = (x / 5 + y / 5) % 2 == 0
                    ? new(34, 145, 170, opacity) : new(230, 167, 56, opacity);
            }
        }
        bitmap.Pixels = pixels;
        using SKData encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    internal const string SvgFixture = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 125 70">
          <defs>
            <linearGradient id="plane" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0" stop-color="#76c9d1"/>
              <stop offset="1" stop-color="#26708d"/>
            </linearGradient>
            <clipPath id="boundary"><path d="M0 0 H125 V70 H0 Z"/></clipPath>
          </defs>
          <g clip-path="url(#boundary)">
            <rect x="0" y="0" width="125" height="70" fill="#edf4f4"/>
            <rect x="77" y="14" width="37" height="41" transform="rotate(14 95 33)" fill="url(#plane)"/>
            <g transform="translate(12 7)" opacity=".86">
              <path fill="#274b60" fill-rule="evenodd"
                 d="M27 0 A24 24 0 0 1 51 24 A24 24 0 0 1 27 48 A24 24 0 0 1 3 24 A24 24 0 0 1 27 0 Z
                    M27 11 A13 13 0 0 1 40 24 A13 13 0 0 1 27 37 A13 13 0 0 1 14 24 A13 13 0 0 1 27 11 Z"/>
              <path d="M46 43 L60 57" stroke="#274b60" stroke-width="7" stroke-linecap="round"/>
            </g>
            <path d="M78 55 Q93 22 116 57" fill="none" stroke="#d79439" stroke-width="3"/>
          </g>
        </svg>
        """;
}
