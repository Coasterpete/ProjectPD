namespace PD.Rendering;

public readonly record struct ColorRgba32(byte Red, byte Green, byte Blue, byte Alpha = 255);

public abstract class DrawingBrush
{
    internal DrawingBrush() { }
}

public sealed class SolidBrush : DrawingBrush
{
    public SolidBrush(ColorRgba32 color) => Color = color;

    public ColorRgba32 Color { get; }
}

public enum StrokeCap { Butt = 0, Round = 1, Square = 2 }
public enum StrokeJoin { Miter = 0, Round = 1, Bevel = 2 }

public sealed class StrokeStyle
{
    public StrokeStyle(double width, StrokeCap cap = StrokeCap.Butt,
        StrokeJoin join = StrokeJoin.Miter, double miterLimit = 4)
    {
        if (!double.IsFinite(width) || width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Stroke width must be finite and positive.");
        }

        if (!Enum.IsDefined(cap))
        {
            throw new ArgumentOutOfRangeException(nameof(cap));
        }

        if (!Enum.IsDefined(join))
        {
            throw new ArgumentOutOfRangeException(nameof(join));
        }

        if (!double.IsFinite(miterLimit) || miterLimit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(miterLimit), "The miter limit must be finite and at least one.");
        }

        Width = width;
        Cap = cap;
        Join = join;
        MiterLimit = miterLimit;
    }

    public double Width { get; }
    public StrokeCap Cap { get; }
    public StrokeJoin Join { get; }
    public double MiterLimit { get; }
}
