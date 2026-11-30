using PD.Geometry;

namespace PD.Core;

internal static class SnapshotTransform
{
    internal static Affine2D Compose(Affine2D first, Affine2D second)
    {
        if (first == Affine2D.Identity) { return second; }
        if (second == Affine2D.Identity) { return first; }

        if (IsTranslation(first) && IsTranslation(second))
        {
            return Affine2D.CreateTranslation(Add(first.OffsetX, second.OffsetX), Add(first.OffsetY, second.OffsetY));
        }
        return first.Then(second);
    }

    internal static Affine2D? Invert(Affine2D transform)
    {
        if (IsTranslation(transform))
        {
            return Affine2D.CreateTranslation(-transform.OffsetX, -transform.OffsetY);
        }
        return transform.TryInvert(out Affine2D inverse) ? inverse : null;
    }

    internal static Point2D Map(Affine2D transform, Point2D point)
    {
        if (transform == Affine2D.Identity) { return point; }
        if (IsTranslation(transform))
        {
            return new(Add(point.X, transform.OffsetX), Add(point.Y, transform.OffsetY));
        }
        return transform.Transform(point);
    }

    private static bool IsTranslation(Affine2D transform) =>
        transform.M11 == 1 && transform.M12 == 0 && transform.M21 == 0 && transform.M22 == 1;

    // Translation reduces each exact affine sum to one binary64 addition and one rounding.
    private static double Add(double first, double second)
    {
        double result = first + second;
        if (!double.IsFinite(result)) { throw new OverflowException("The affine result exceeds binary64 range."); }
        return result == 0 ? 0 : result;
    }
}
