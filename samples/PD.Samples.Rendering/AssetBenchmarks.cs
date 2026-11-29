using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using PD.Geometry;
using PD.Rendering;
using PD.Rendering.Images;
using PD.Rendering.Skia;
using PD.Rendering.Text;
using PD.Rendering.Vector;

namespace PD.Samples.Rendering;

internal static class AssetBenchmarks
{
    private const string ShapingText = "office AV x\u0301 ProjectPD — shaped text";
    private const string Multilingual = "office AV  العربية  123  עברית\nकि नमस्ते  combining x\u0301 and wrapping";
    private const int Batches = 5;

    internal static void Run(ICpuRenderer renderer, string report)
    {
        using Process process = Process.GetCurrentProcess();
        ulong selectedAffinity = 0;
        if (OperatingSystem.IsWindows())
        {
            ulong affinity = (ulong)process.ProcessorAffinity;
            selectedAffinity = 1UL << System.Numerics.BitOperations.TrailingZeroCount(affinity);
            process.ProcessorAffinity = (nint)selectedAffinity;
        }
        var lab = new AssetLaboratory();
        using Stream fontData = AssetLaboratory.FontStream("NotoSans-Regular.ttf");
        using var fontDataCopy = new MemoryStream();
        fontData.CopyTo(fontDataCopy);
        byte[] fontBytes = fontDataCopy.ToArray();
        FontFace font = lab.Services.Fonts.Load(fontBytes);
        FontFace arabic = lab.LoadFont("NotoSansArabic-Regular.ttf");
        FontFace hebrew = lab.LoadFont("NotoSansHebrew-Regular.ttf");
        FontFace indic = lab.LoadFont("NotoSansDevanagari-Regular.ttf");
        var format = new TextFormat(new(font, 23), [arabic.Family, hebrew.Family, indic.Family]);
        var constraints = new TextLayoutConstraints(290, TextWrap.WordOrGrapheme);
        TextLayout layout = lab.Services.Text.Layout(Multilingual, lab.Fonts, format, constraints);
        byte[] svg = Encoding.UTF8.GetBytes(AssetLaboratory.SvgFixture);
        PortableFrame composed = lab.Frame(zoom: false);
        PortableFrame text = Record(draw => draw.DrawText(layout, new(16, 16), new SolidBrush(new(24, 45, 18))));
        PortableFrame pixels = Record(draw => draw.DrawImage(lab.Image, new(6, 3, 55, 30),
            new(40.25, 40, 600.5, 300), ImageFilter.Linear, 0.75));
        PortableFrame vector = Record(draw => draw.DrawVectorAsset(lab.Imported, new(50, 115, 600, 332)));
        using ICpuRenderSurface surface = renderer.CreateSurface(AssetLaboratory.Width, AssetLaboratory.Height);
        var viewport = new RenderViewport(AssetLaboratory.Width, AssetLaboratory.Height, AssetLaboratory.Width, AssetLaboratory.Height, 1);
        using ICpuRenderSurface baselineSurface = renderer.CreateSurface(800, 420);
        var baselineViewport = new RenderViewport(800, 420, 800, 420, 1);
        PortableFrame diagnostic = PrototypeDrawing.FrameFor(PrototypeDiagnosticScene.Create());
        Point2D[] controls = [new(0, 0), new(1, 2), new(2, 1), new(3, -1), new(4, 0)];
        double[] weights = [1, 2, 1, 0.5, 1];
        var baseline = new SplineCurve2D(SplineDefinition.Clamped(5, 4, weights), controls);
        var baselineCurve = new Path2D([new(baseline.Start, [new CurvePathSegment2D(baseline)])]);
        PortableFrame baselineNormal = new(Record(draw =>
            draw.StrokePath(baselineCurve, new SolidBrush(new(0, 0, 0)), new(0.05))).Commands, Background,
            new Affine2D(30, 0, 0, 30, 100.25, 200.375));
        PortableFrame baselineZoom = new(baselineNormal.Commands, baselineNormal.ClearColor,
            new Affine2D(120, 14.25, 7.5, 132, 100.25, 200.375));
        using IFontSession shaper = new SkiaFontProvider().OpenSession();

        var output = new StringBuilder();
        output.AppendLine(FormattableString.Invariant($"ProjectPD Phase C | {RuntimeInformation.FrameworkDescription} | {RuntimeInformation.ProcessArchitecture} | {RuntimeInformation.OSDescription}"));
        output.AppendLine(FormattableString.Invariant($"Affinity 0x{selectedAffinity:X}, {Batches} batches per workload, warm-up min(300, batch size)."));
        output.AppendLine(FormattableString.Invariant($"Surface {AssetLaboratory.Width}x{AssetLaboratory.Height}, BGRA8, 100% scale, backing {AssetLaboratory.Width * AssetLaboratory.Height * 4} bytes."));
        output.AppendLine(FormattableString.Invariant($"Image {lab.Image.PixelWidth}x{lab.Image.PixelHeight}, PNG {lab.Png.Length} bytes, pixels {lab.Image.Stride * lab.Image.PixelHeight} bytes. Font {fontBytes.Length} bytes."));
        output.AppendLine("Times are medians of batch means. Managed bytes are current-thread allocations. Private bytes are maximum observed growth from pre-workload process private bytes.");
        output.AppendLine("Workload,Calls per batch,Microseconds per op,Managed bytes per op,Private growth bytes");

        var meter = new Meter(process, output);
        meter.Measure("Font loading", 40, () => lab.Services.Fonts.Load(fontBytes).Id.FaceIndex);
        meter.Measure("Typeface realization", 80, () =>
        {
            using SkiaSharp.SKTypeface typeface = SkiaFontProvider.Realize(font);
            return typeface.GlyphCount;
        });
        meter.Measure("HB shaping after font realization", 1500, () =>
            shaper.Shape(font, 23, ShapingText, 0, ShapingText.Length, "Latn", 0, "en", true, true, 1024).Length);
        meter.Measure("Multilingual layout and wrapping", 100, () => lab.Services.Text.Layout(Multilingual, lab.Fonts, format, constraints).Lines.Count);
        meter.Measure("Repeated measurement", 200_000, () => layout.Measurement.AdvanceWidth);
        meter.Measure("PNG decoding", 150, () => lab.Services.Images.Decode(lab.Png).PixelWidth);
        meter.Measure("SVG import", 100, () => SvgAssetCodec.Import(svg).Root.Children.Count);
        meter.Measure("Vector asset construction", 2000, () => AssetLaboratory.NativeCurve().Root.Children.Count);
        meter.Measure("Certified SVG export", 10, () => SvgAssetCodec.Export(lab.Native).Svg.Length);
        meter.Measure("Repeated text drawing", 200, () => Replay(surface, text, viewport));
        meter.Measure("Image realization, linear crop and compositing", 200, () => Replay(surface, pixels, viewport));
        meter.Measure("Imported vector drawing", 100, () => Replay(surface, vector, viewport));
        meter.Measure("Combined asset laboratory replay", 50, () => Replay(surface, composed, viewport));
        meter.Measure("Phase B spline construction", 20_000, () => new SplineCurve2D(SplineDefinition.Clamped(5, 4, weights), controls).ControlPoints.Count);
        meter.Measure("Phase B spline position", 40_000, () => baseline.Evaluate(0.643).Position.X);
        meter.Measure("Phase B original diagnostic replay", 300, () => Replay(baselineSurface, diagnostic, baselineViewport));
        meter.Measure("Phase B rational quartic replay", 40, () => Replay(baselineSurface, baselineNormal, baselineViewport));
        meter.Measure("Phase B rational quartic high zoom replay", 25, () => Replay(baselineSurface, baselineZoom, baselineViewport));

        File.WriteAllText(report, output.ToString());
    }

    private static PortableFrame Record(Action<DrawingContext> record)
    {
        var draw = new DrawingContext();
        record(draw);
        return new(draw.Finish(), Background);
    }

    private static byte Replay(ICpuRenderSurface surface, PortableFrame frame, RenderViewport viewport)
    {
        surface.Draw(frame, viewport);
        return surface.GetPixels()[0];
    }

    private static readonly ColorRgba32 Background = AssetLaboratory.Background;

    private sealed class Meter(Process process, StringBuilder output)
    {
        internal void Measure<T>(string name, int iterations, Func<T> run)
        {
            process.Refresh();
            long baseline = process.PrivateMemorySize64;
            T last = default!;
            for (int i = 0; i < Math.Min(300, iterations); i++) { last = run(); }
            double[] elapsed = new double[Batches];
            double[] managed = new double[Batches];
            long maximum = baseline;
            for (int i = 0; i < Batches; i++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                for (int j = 0; j < iterations; j++) { last = run(); }
                elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / iterations;
                managed[i] = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)iterations;
                process.Refresh();
                maximum = Math.Max(maximum, process.PrivateMemorySize64);
            }
            GC.KeepAlive(last);
            Array.Sort(elapsed);
            Array.Sort(managed);
            output.AppendLine(FormattableString.Invariant(
                $"\"{name}\",{iterations},{elapsed[Batches / 2]:F3},{managed[Batches / 2]:F1},{maximum - baseline}"));
        }
    }
}
