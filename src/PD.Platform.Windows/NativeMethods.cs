using System.ComponentModel;
using System.Runtime.InteropServices;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal static partial class NativeMethods
{
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint GetModuleHandleW(string? moduleName);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial ushort RegisterClassExW(in WndClassEx windowClass);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial int UnregisterClassW(string className, nint instance);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial nint CreateWindowExW(
        uint extendedStyle, string className, string title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint creationData);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int AdjustWindowRectExForDpi(ref Rect rect, uint style, int hasMenu, uint extendedStyle, uint dpi);

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForSystem();

    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint GetThreadDpiAwarenessContext();

    [LibraryImport("user32.dll")]
    internal static partial int AreDpiAwarenessContextsEqual(nint first, nint second);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetClientRect(nint hwnd, out Rect rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int SetWindowPos(
        nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint DefWindowProcW(nint hwnd, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial uint MsgWaitForMultipleObjectsEx(
        uint count, in nint handles, uint milliseconds, uint wakeMask, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int PeekMessageW(out Message message, nint hwnd, uint min, uint max, uint remove);

    [LibraryImport("user32.dll")]
    internal static partial int TranslateMessage(in Message message);

    [LibraryImport("user32.dll")]
    internal static partial nint DispatchMessageW(in Message message);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetWindowTextLengthW(nint hwnd);

    [LibraryImport("user32.dll", SetLastError = true)]
    internal static unsafe partial int GetWindowTextW(nint hwnd, char* buffer, int capacity);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    internal static partial int SetWindowTextW(nint hwnd, string title);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int IsIconic(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int IsZoomed(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int ShowWindow(nint hwnd, int command);

    internal static Win32Exception Error(string operation, int code)
    {
        string detail = code == 0
            ? "Windows did not supply an extended error code."
            : new Win32Exception(code).Message;
        return new Win32Exception(code, $"{operation} failed. {detail}");
    }
}
