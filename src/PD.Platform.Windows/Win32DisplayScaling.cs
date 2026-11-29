using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal static class Win32DisplayScaling
{
    internal static double GetScaleFactor(uint dpi)
    {
        ArgumentOutOfRangeException.ThrowIfZero(dpi);
        return dpi / 96.0;
    }

    internal static uint ReadMessageDpi(nuint wParam)
    {
        uint horizontal = (uint)(wParam & 0xFFFF);
        uint vertical = (uint)((wParam >> 16) & 0xFFFF);
        if (horizontal == 0 || horizontal != vertical)
        {
            throw new ArgumentOutOfRangeException(nameof(wParam), wParam, "Windows DPI must be positive and equal on both axes.");
        }

        return horizontal;
    }

    internal static int ToNativeDimension(double logical, double scaleFactor, string parameterName)
    {
        ValidateScaleFactor(scaleFactor);
        double pixels = logical * scaleFactor;
        if (!double.IsFinite(logical) || logical <= 0 || !double.IsFinite(pixels) || pixels > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(parameterName, logical,
                "The logical dimension must be positive and fit in a Win32 coordinate at the effective scale.");
        }

        return Math.Max(1, checked((int)Math.Round(pixels, MidpointRounding.AwayFromZero)));
    }

    internal static WindowSize ToLogicalSize(PixelSize pixels, double scaleFactor)
    {
        ValidateScaleFactor(scaleFactor);
        return new WindowSize(pixels.Width / scaleFactor, pixels.Height / scaleFactor);
    }

    internal static int AddFrame(int clientSize, int start, int end, string parameterName)
    {
        long frame = (long)end - start;
        long adjusted = clientSize + frame;
        if (clientSize <= 0 || frame < 0 || adjusted > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(parameterName, adjusted,
                "The dimension including the native frame must be positive and fit in a Win32 coordinate.");
        }

        return (int)adjusted;
    }

    internal static PixelSize MeasureRectangle(Rect rect, bool allowEmpty)
    {
        long width = (long)rect.Right - rect.Left;
        long height = (long)rect.Bottom - rect.Top;
        int minimum = allowEmpty ? 0 : 1;
        if (width < minimum || width > int.MaxValue || height < minimum || height > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(rect), "The rectangle dimensions are outside the valid Win32 range.");
        }

        return new PixelSize((int)width, (int)height);
    }

    private static void ValidateScaleFactor(double scaleFactor)
    {
        if (!double.IsFinite(scaleFactor) || scaleFactor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(scaleFactor), scaleFactor, "Scale must be finite and positive.");
        }
    }
}
