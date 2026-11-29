using static PD.Rendering.PrototypeCommand;

namespace PD.Rendering;

internal static class PrototypeDiagnosticScene
{
    internal static PrototypeScene Create(bool alternate = false)
    {
        PrototypeColor ink = new(32, 42, 56);
        return new(new(242, 245, 248),
        [
            new FillRectangle(new(32, 40, 180, 100), alternate ? new(167, 95, 31) : new(38, 88, 135)),
            new FillRoundedRectangle(new(286, 40, 180, 100), 18, new(22, 118, 106)),
            new FillEllipse(new(540, 40, 180, 100), new(161, 76, 55)),
            new StrokeLine(new(32.25f, 162.5f), new(214.75f, 178.25f), 0.75f, ink),
            new StrokeQuadratic(new(32, 270), new(114, 155), new(212, 260), 1.25f, ink),
            new StrokeCubic(new(286, 270), new(326, 164), new(426, 299), new(466, 192), 1.25f, ink),
            // A quarter circle of radius 78 centered at (678, 268).
            new StrokeConic(new(600, 268), new(600, 190), new(678, 190), MathF.Sqrt(0.5f), 1.25f, ink),
            new FillRectangle(new(32, 310, 90, 58), new(225, 68, 61, 128)),
            new FillRectangle(new(80, 330, 90, 58), new(40, 87, 191, 128))
        ]);
    }
}
