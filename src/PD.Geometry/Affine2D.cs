namespace PD.Geometry;

public readonly record struct Affine2D
{
    public Affine2D(double m11, double m12, double m21, double m22, double offsetX, double offsetY)
    {
        GeometryValue.RequireFinite(m11, nameof(m11));
        GeometryValue.RequireFinite(m12, nameof(m12));
        GeometryValue.RequireFinite(m21, nameof(m21));
        GeometryValue.RequireFinite(m22, nameof(m22));
        GeometryValue.RequireFinite(offsetX, nameof(offsetX));
        GeometryValue.RequireFinite(offsetY, nameof(offsetY));
        M11 = m11;
        M12 = m12;
        M21 = m21;
        M22 = m22;
        OffsetX = offsetX;
        OffsetY = offsetY;
    }

    public double M11 { get; }
    public double M12 { get; }
    public double M21 { get; }
    public double M22 { get; }
    public double OffsetX { get; }
    public double OffsetY { get; }

    public static Affine2D Identity { get; } = new(1, 0, 0, 1, 0, 0);
    public static Affine2D CreateTranslation(double x, double y) => new(1, 0, 0, 1, x, y);
    public static Affine2D CreateScale(double x, double y) => new(x, 0, 0, y, 0, 0);

    public static Affine2D CreateRotation(double radians)
    {
        GeometryValue.RequireFinite(radians, nameof(radians));
        (double sin, double cos) = Math.SinCos(radians);
        return new(cos, -sin, sin, cos, 0, 0);
    }

    public Affine2D Then(Affine2D next)
    {
        Point2D offset = next.Transform(new Point2D(OffsetX, OffsetY));
        Vector2D first = next.Transform(new Vector2D(M11, M21));
        Vector2D second = next.Transform(new Vector2D(M12, M22));
        return new(first.X, second.X, first.Y, second.Y, offset.X, offset.Y);
    }

    public Point2D Transform(Point2D point) => new(
        FiniteResult(Dot(M11, M12, point.X, point.Y) + OffsetX),
        FiniteResult(Dot(M21, M22, point.X, point.Y) + OffsetY));

    public Vector2D Transform(Vector2D vector) => new(
        FiniteResult(Dot(M11, M12, vector.X, vector.Y)),
        FiniteResult(Dot(M21, M22, vector.X, vector.Y)));

    public bool TryInvert(out Affine2D inverse)
    {
        inverse = default;
        double maximum = Math.Max(Math.Max(Math.Abs(M11), Math.Abs(M12)), Math.Max(Math.Abs(M21), Math.Abs(M22)));
        if (maximum == 0)
        {
            return false;
        }

        int exponent = Math.ILogB(maximum);
        ExactBinary a = ((ExactBinary)M11).Scale(-exponent);
        ExactBinary b = ((ExactBinary)M12).Scale(-exponent);
        ExactBinary c = ((ExactBinary)M21).Scale(-exponent);
        ExactBinary d = ((ExactBinary)M22).Scale(-exponent);
        ExactBinary determinant = a * d - b * c;
        ExactBinary cutoff = Math.ScaleB(1, -40);
        ExactBinary frobeniusSquared = a * a + b * b + c * c + d * d;

        // For singular values s >= t, |det| / ||A||_F² = r / (1 + r²),
        // with r = t / s. The function is strictly increasing on [0, 1].
        if (!(determinant.Abs() * (1d + cutoff * cutoff) > cutoff * frobeniusSquared))
        {
            return false;
        }

        ExactBinary divisor = determinant.Scale(exponent);
        double m11 = d.DivideToDouble(divisor);
        double m12 = (-b).DivideToDouble(divisor);
        double m21 = (-c).DivideToDouble(divisor);
        double m22 = a.DivideToDouble(divisor);
        double x = (b * OffsetY - d * OffsetX).DivideToDouble(divisor);
        double y = (c * OffsetX - a * OffsetY).DivideToDouble(divisor);
        if (!double.IsFinite(m11) || !double.IsFinite(m12) ||
            !double.IsFinite(m21) || !double.IsFinite(m22) ||
            !double.IsFinite(x) || !double.IsFinite(y))
        {
            return false;
        }

        inverse = new(m11, m12, m21, m22, x, y);
        return true;
    }

    private static ExactBinary Dot(double a, double b, double x, double y) =>
        (ExactBinary)a * x + (ExactBinary)b * y;

    private static double FiniteResult(ExactBinary value)
    {
        double result = value.ToDouble();
        return double.IsFinite(result) ? result : throw new OverflowException("The affine result exceeds binary64 range.");
    }
}
