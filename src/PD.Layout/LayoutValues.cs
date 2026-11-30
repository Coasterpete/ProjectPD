using PD.Geometry;

namespace PD.Layout;

public readonly record struct LayoutConstraint
{
    public LayoutConstraint(double? width, double? height)
    {
        if (!LayoutMath.OptionalExtent(width)) { throw new ArgumentOutOfRangeException(nameof(width)); }
        if (!LayoutMath.OptionalExtent(height)) { throw new ArgumentOutOfRangeException(nameof(height)); }
        Width = width;
        Height = height;
    }

    public double? Width { get; }
    public double? Height { get; }
}

public readonly record struct Thickness
{
    public Thickness(double uniform) : this(uniform, uniform, uniform, uniform) { }

    public Thickness(double left, double top, double right, double bottom)
    {
        if (!LayoutMath.Extent(left)) { throw new ArgumentOutOfRangeException(nameof(left)); }
        if (!LayoutMath.Extent(top)) { throw new ArgumentOutOfRangeException(nameof(top)); }
        if (!LayoutMath.Extent(right)) { throw new ArgumentOutOfRangeException(nameof(right)); }
        if (!LayoutMath.Extent(bottom)) { throw new ArgumentOutOfRangeException(nameof(bottom)); }
        Left = left;
        Top = top;
        Right = right;
        Bottom = bottom;
    }

    public double Left { get; }
    public double Top { get; }
    public double Right { get; }
    public double Bottom { get; }

    internal double Horizontal => LayoutMath.Add(Left, Right);
    internal double Vertical => LayoutMath.Add(Top, Bottom);
}

public enum LayoutAlignment { Stretch, Start, Center, End }
public enum Orientation { Horizontal, Vertical }

internal static class LayoutMath
{
    internal static bool Extent(double value) => double.IsFinite(value) && value >= 0;
    internal static bool OptionalExtent(double? value) => value is null || Extent(value.Value);

    internal static double Add(double first, double second)
    {
        double result = first + second;
        return double.IsFinite(result) ? result : throw new OverflowException("Layout geometry exceeds binary64 range.");
    }

    internal static double Remaining(double value, double inset) => Math.Max(0, value - inset);

    internal static double? Remaining(double? value, double inset) =>
        value is double finite ? Remaining(finite, inset) : null;

    internal static double Clamp(double value, double min, double? max) =>
        Math.Clamp(value, min, max ?? double.MaxValue);

    internal static Rect2D Inset(Rect2D rect, Thickness inset) => new(
        Add(rect.X, inset.Left), Add(rect.Y, inset.Top),
        Remaining(rect.Width, inset.Horizontal), Remaining(rect.Height, inset.Vertical));
}
