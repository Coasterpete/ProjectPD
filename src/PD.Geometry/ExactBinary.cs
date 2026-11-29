using System.Numerics;

namespace PD.Geometry;

// Finite binary values represented as an integer times a power of two.
// Exact products and sums also let the adapter compare its residuals without rounding them down.
internal readonly struct ExactBinary
{
    private readonly BigInteger _significand;
    private readonly int _exponent;

    private ExactBinary(BigInteger significand, int exponent)
    {
        if (significand.IsZero)
        {
            return;
        }

        int trailingZeros = (int)BigInteger.TrailingZeroCount(significand);
        _significand = significand >> trailingZeros;
        _exponent = checked(exponent + trailingZeros);
    }

    internal int Sign => _significand.Sign;
    internal ExactBinary Abs() => Sign < 0 ? -this : this;
    internal ExactBinary Scale(int exponent) => new(_significand, checked(_exponent + exponent));
    internal static ExactBinary Max(ExactBinary first, ExactBinary second) => first > second ? first : second;

    public static implicit operator ExactBinary(double value)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Exact binary arithmetic requires finite inputs.");
        }

        long bits = BitConverter.DoubleToInt64Bits(value);
        int exponent = (int)((bits >> 52) & 0x7ff);
        long significand = bits & 0x000f_ffff_ffff_ffffL;
        if (exponent != 0)
        {
            significand |= 1L << 52;
        }

        return new(bits < 0 ? -significand : significand, Math.Max(exponent, 1) - 1075);
    }

    public static ExactBinary operator -(ExactBinary value) => new(-value._significand, value._exponent);
    public static ExactBinary operator +(ExactBinary left, ExactBinary right)
    {
        if (left.Sign == 0)
        {
            return right;
        }

        if (right.Sign == 0)
        {
            return left;
        }

        int exponent = Math.Min(left._exponent, right._exponent);
        return new((left._significand << (left._exponent - exponent)) +
            (right._significand << (right._exponent - exponent)), exponent);
    }

    public static ExactBinary operator -(ExactBinary left, ExactBinary right) => left + -right;
    public static ExactBinary operator *(ExactBinary left, ExactBinary right) =>
        new(left._significand * right._significand, checked(left._exponent + right._exponent));

    public static bool operator >(ExactBinary left, ExactBinary right) => (left - right).Sign > 0;
    public static bool operator <(ExactBinary left, ExactBinary right) => (left - right).Sign < 0;

    internal double ToDouble() => _significand.GetBitLength() <= 52
        ? Math.ScaleB((double)_significand, _exponent)
        : DivideToDouble(1d);

    internal double DivideToDouble(ExactBinary divisor)
    {
        if (Sign == 0)
        {
            return 0;
        }

        // Find the binary64 quantum for the quotient, including at the subnormal boundary.
        BigInteger numerator = BigInteger.Abs(_significand);
        BigInteger denominator = BigInteger.Abs(divisor._significand);
        int exponent = checked(_exponent - divisor._exponent);
        int lengthDifference = checked((int)(numerator.GetBitLength() - denominator.GetBitLength()));
        int leadingExponent = checked(lengthDifference + exponent);
        if ((numerator << Math.Max(0, -lengthDifference)) < (denominator << Math.Max(0, lengthDifference)))
        {
            leadingExponent--;
        }

        int quantum = Math.Max(leadingExponent - 52, -1074);
        if (exponent > quantum)
        {
            numerator <<= exponent - quantum;
        }
        else
        {
            denominator <<= quantum - exponent;
        }

        BigInteger rounded = BigInteger.DivRem(numerator, denominator, out BigInteger remainder);
        int halfway = (remainder << 1).CompareTo(denominator);
        if (halfway > 0 || (halfway == 0 && !rounded.IsEven))
        {
            rounded++;
        }

        double result = Math.ScaleB((double)rounded, quantum);
        return Sign == divisor.Sign ? result : -result;
    }
}
