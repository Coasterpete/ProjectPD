using System.Runtime.InteropServices;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal static partial class NativeMethods
{
    [LibraryImport("user32.dll")]
    internal static partial nint SetCapture(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetCapture();

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int ReleaseCapture();

    [LibraryImport("user32.dll")]
    internal static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    internal static partial short GetKeyState(int virtualKey);

    [LibraryImport("user32.dll")]
    internal static partial uint GetMessageTime();

    [LibraryImport("user32.dll")]
    internal static partial uint GetDoubleClickTime();

    [LibraryImport("user32.dll")]
    internal static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int ScreenToClient(nint hwnd, ref Point point);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int ClientToScreen(nint hwnd, ref Point point);

    [LibraryImport("user32.dll")]
    internal static partial nint WindowFromPoint(Point point);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int TrackMouseEvent(ref MouseTracking request);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint LoadCursorW(nint instance, nint resource);

    [LibraryImport("user32.dll")]
    internal static partial nint SetCursor(nint cursor);

    [LibraryImport("user32.dll")]
    internal static partial int GetUpdateRgn(nint hwnd, nint region, int erase);

    [LibraryImport("gdi32.dll")]
    internal static partial nint CreateRectRgn(int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    internal static partial int CombineRgn(nint destination, nint first, nint second, int operation);

    [LibraryImport("gdi32.dll")]
    internal static partial int DeleteObject(nint handle);
}

