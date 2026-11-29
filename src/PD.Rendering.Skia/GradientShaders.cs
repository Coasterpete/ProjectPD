using PD.Geometry;
using SkiaSharp;

namespace PD.Rendering.Skia;

internal sealed class GradientShaders : IDisposable
{
    // Both ramps are opaque, so Skia's interpolation and premultiplication cannot
    // alter their alpha weighting. The surface's working space is encoded sRGB.
    private const string CombineRamps = """
        uniform shader rgbRamp;
        uniform shader alphaRamp;
        half4 main(float2 point) {
            return half4(rgbRamp.eval(point).rgb, alphaRamp.eval(point).r);
        }
        """;

    private const string CombineStraightRamps = """
        uniform shader rgbRamp;
        uniform shader alphaRamp;
        half4 main(float2 point) {
            half alpha = alphaRamp.eval(point).r;
            return half4(rgbRamp.eval(point).rgb * alpha, alpha);
        }
        """;

    private SKRuntimeEffect? _combineRamps;
    private SKRuntimeEffect? _combineStraightRamps;
    private readonly ReplayResourceCache<Key, SKShader> _shaders = new(128, 1024 * 1024);
    internal ResourceCacheStatistics Statistics => _shaders.Statistics;

    internal BorrowedResource<SKShader> Get(DrawingBrush brush, DrawingConversion conversion, bool straight = false,
        bool brushDiagnostic = false)
    {
        var key = new Key(new(brush), conversion.Transform, conversion.Origin, conversion.Matrix, straight);
        if (_shaders.TryGet(key, out var cached)) { return cached; }
        SKShader shader = Create(brush, brushDiagnostic ? conversion.ForBrush(brush) : conversion, straight, out int stops);
        return _shaders.Add(key with { Brush = key.Brush.Weaken() }, shader, 512 + 64L * stops);
    }

    private SKShader Create(DrawingBrush brush, DrawingConversion conversion, bool straight, out int stopCount)
    {
        (bool radial, SKMatrix geometry, ExactBinary span, IReadOnlyList<GradientStop> stops) = brush switch
        {
            LinearGradientBrush linear => Linear(linear, conversion),
            RadialGradientBrush circle => Radial(circle, conversion),
            _ => throw conversion.Failure("brush", $"Unsupported brush {brush.GetType().Name}.")
        };
        stopCount = stops.Count;
        if (!geometry.TryInvert(out _) || !SKMatrix.Concat(conversion.Matrix, geometry).TryInvert(out _))
        {
            throw conversion.Failure("gradient map", "Skia cannot invert the submitted gradient transform.");
        }

        var offsets = new float[stops.Count];
        var colors = new SKColorF[stops.Count];
        bool opaque = true;
        for (int i = 0; i < stops.Count; i++)
        {
            GradientStop stop = stops[i];
            float offset = (float)stop.Offset;
            float interval = offset - (i == 0 ? 0 : offsets[i - 1]);
            if (i > 0 && interval <= 0)
            {
                throw conversion.Failure("gradient offsets", "Distinct stops collapse after narrowing.");
            }
            if (interval > 0 && !float.IsFinite(1 / interval))
            {
                throw conversion.Failure("gradient offsets", "The native interval reciprocal exceeds the finite range.");
            }

            conversion.CheckGradientOffset(stop.Offset, offset, span);
            offsets[i] = offset;
            ColorRgba32 color = stop.Color;
            float alpha = color.Alpha / 255f;
            float rgbScale = straight ? 1 : alpha;
            colors[i] = new(color.Red / 255f * rgbScale, color.Green / 255f * rgbScale, color.Blue / 255f * rgbScale, 1);
            opaque &= color.Alpha == byte.MaxValue;
        }

        using SKColorSpace srgb = SKColorSpace.CreateSrgb();
        if (opaque)
        {
            return Ramp(colors);
        }

        using SKShader rgb = Ramp(colors);
        for (int i = 0; i < stops.Count; i++)
        {
            float alpha = stops[i].Color.Alpha / 255f;
            colors[i] = new(alpha, alpha, alpha, 1);
        }

        using SKShader opacity = Ramp(colors);
        ref SKRuntimeEffect? effect = ref (straight ? ref _combineStraightRamps : ref _combineRamps);
        effect ??= SKRuntimeEffect.CreateShader(straight ? CombineStraightRamps : CombineRamps, out string error)
            ?? throw conversion.Failure("gradient interpolation", error);
        using var children = new SKRuntimeEffectChildren(effect)
        {
            ["rgbRamp"] = rgb,
            ["alphaRamp"] = opacity
        };
        using var uniforms = new SKRuntimeEffectUniforms(effect);
        return effect.ToShader(uniforms, children)
            ?? throw conversion.Failure("gradient interpolation", "Skia could not combine the color and opacity ramps.");

        SKShader Ramp(SKColorF[] values) => (radial
            ? SKShader.CreateRadialGradient(default, 1, values, srgb, offsets, SKShaderTileMode.Clamp, geometry)
            : SKShader.CreateLinearGradient(default, new(1, 0), values, srgb, offsets, SKShaderTileMode.Clamp, geometry))
            ?? throw conversion.Failure("gradient shader", "Skia could not create the gradient.");
    }

    public void Dispose()
    {
        _shaders.Dispose();
        _combineStraightRamps?.Dispose();
        _combineRamps?.Dispose();
    }

    private readonly record struct Key(ReplayIdentity<DrawingBrush> Brush, DeviceTransform Transform, Point2D Origin,
        SKMatrix Matrix, bool Straight);

    private static (bool, SKMatrix, ExactBinary, IReadOnlyList<GradientStop>) Linear(
        LinearGradientBrush brush, DrawingConversion conversion)
    {
        (SKMatrix matrix, ExactBinary span) = conversion.LinearGradient(brush.Start, brush.End);
        return (false, matrix, span, brush.Stops);
    }

    private static (bool, SKMatrix, ExactBinary, IReadOnlyList<GradientStop>) Radial(
        RadialGradientBrush brush, DrawingConversion conversion)
    {
        (SKMatrix matrix, ExactBinary span) = conversion.RadialGradient(brush.Center, brush.Radius);
        return (true, matrix, span, brush.Stops);
    }
}
