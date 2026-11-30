namespace PD.Rendering.Skia;

public static class SkiaRendering
{
    public static CpuRenderer CreateCpuRenderer() => new(new SkiaCpuRenderer());
}
