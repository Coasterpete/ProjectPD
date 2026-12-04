using System.Runtime.InteropServices;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed partial class Win32Window
{
    private nint _nativeIcon;

    private void CenterWindow(nint hwnd, WindowOptions options, WindowSize initial)
    {
        nint reference = (options.Owner as Win32PlatformWindow)?.Handle ?? hwnd;
        if (!Monitor(reference, out var monitor)) { return; }
        Rect available = monitor.Work;
        Rect around = available;
        if (options.StartupPlacement == WindowStartupPlacement.CenterOwner &&
            NativeMethods.GetWindowRect(reference, out var owner) != 0)
        {
            around = owner;
        }

        PixelSize outer = OuterSize(initial, ReadWindowDpi(reference));
        int x = Center(around.Left, around.Right, available.Left, available.Right, outer.Width);
        int y = Center(around.Top, around.Bottom, available.Top, available.Bottom, outer.Height);
        CompleteNativeOperation(nameof(NativeMethods.SetWindowPos),
            NativeMethods.SetWindowPos(hwnd, 0, x, y, outer.Width, outer.Height, SwpNoZOrder | SwpNoActivate));
    }

    private static int Center(int start, int end, int workStart, int workEnd, int extent) =>
        (int)Math.Clamp((long)start + ((long)end - start - extent) / 2, workStart,
            Math.Max(workStart, (long)workEnd - extent));

    private unsafe void SetNativeIcon(nint hwnd, WindowIcon icon)
    {
        PixelSize size = icon.Size;
        var header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader), Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32
        };
        nint color = NativeMethods.CreateDibSection(0, in header, 0, out nint pixels, 0, 0);
        if (color == 0) { throw NativeMethods.Error("CreateDIBSection", Marshal.GetLastPInvokeError()); }
        nint mask = 0;
        try
        {
            byte[] maskBytes = new byte[((size.Width + 15) / 16) * 2 * size.Height];
            fixed (byte* maskPixels = maskBytes)
            {
                mask = NativeMethods.CreateBitmap(size.Width, size.Height, 1, 1, (nint)maskPixels);
            }
            if (mask == 0) { throw NativeMethods.Error("CreateBitmap", Marshal.GetLastPInvokeError()); }
            icon.CopyPixelsTo(new Span<byte>((void*)pixels, size.Width * size.Height * 4));
            var info = new IconInfo { IsIcon = 1, Mask = mask, Color = color };
            _nativeIcon = NativeMethods.CreateIconIndirect(in info);
            if (_nativeIcon == 0) { throw NativeMethods.Error("CreateIconIndirect", Marshal.GetLastPInvokeError()); }
            NativeMethods.SendMessageW(hwnd, 0x0080, 0, _nativeIcon);
            NativeMethods.SendMessageW(hwnd, 0x0080, 1, _nativeIcon);
        }
        finally
        {
            if (mask != 0) { NativeMethods.DeleteObject(mask); }
            NativeMethods.DeleteObject(color);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct IconInfo
    {
        internal int IsIcon;
        internal uint X, Y;
        internal nint Mask, Color;
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("gdi32.dll", EntryPoint = "CreateDIBSection", SetLastError = true)]
    internal static partial nint CreateDibSection(nint dc, in BitmapInfoHeader info, uint usage,
        out nint pixels, nint section, uint offset);
    [LibraryImport("gdi32.dll", SetLastError = true)]
    internal static partial nint CreateBitmap(int width, int height, uint planes, uint bits, nint pixels);
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial nint CreateIconIndirect(in Win32Window.IconInfo info);
    [LibraryImport("user32.dll")]
    internal static partial int DestroyIcon(nint icon);
    [LibraryImport("user32.dll")]
    internal static partial nint SendMessageW(nint hwnd, uint message, nuint wParam, nint lParam);
}
