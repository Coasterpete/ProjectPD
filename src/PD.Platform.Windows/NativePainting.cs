using System.Runtime.InteropServices;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal static partial class NativeMethods
{
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int InvalidateRect(nint hwnd, nint rect, int erase);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int ValidateRect(nint hwnd, nint rect);

    [LibraryImport("user32.dll")]
    internal static partial int GetUpdateRect(nint hwnd, nint rect, int erase);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint BeginPaint(nint hwnd, out PaintStruct paint);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int EndPaint(nint hwnd, in PaintStruct paint);

    [LibraryImport("user32.dll")]
    internal static partial int UpdateWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetDC(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int ReleaseDC(nint hwnd, nint dc);

    [LibraryImport("user32.dll")]
    internal static partial nuint SetTimer(nint hwnd, nuint id, uint milliseconds, nint callback);

    [LibraryImport("user32.dll")]
    internal static partial int KillTimer(nint hwnd, nuint id);

    [LibraryImport("gdi32.dll")]
    internal static partial int GetClipBox(nint dc, out Rect rect);

    [LibraryImport("gdi32.dll")]
    internal static unsafe partial int SetDIBitsToDevice(
        nint dc, int destinationX, int destinationY, uint width, uint height,
        int sourceX, int sourceY, uint startScan, uint scanCount, byte* pixels,
        in BitmapInfoHeader bitmapInfo, uint colorUse);
}
