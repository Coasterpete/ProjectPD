using System.Runtime.InteropServices;
using PD.Platform;
using PD.Rendering;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal static class WindowsRendering
{
    internal static IWindowRenderAttachment Attach(
        IPlatformWindow window, ICpuRenderer renderer, PortableFrame frame)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(renderer);
        ValidateWindowFrame(frame);
        if (window is not Win32PlatformWindow windowsWindow)
        {
            throw new ArgumentException("The window must belong to ProjectPD's Windows backend.", nameof(window));
        }

        return windowsWindow.AttachRendering(renderer, frame);
    }

    internal static void ValidateWindowFrame(PortableFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.ClearColor.Alpha != byte.MaxValue)
        {
            throw new ArgumentException("Window frames require an opaque clear color.", nameof(frame));
        }
    }
}

internal interface IWindowRenderAttachment : IDisposable
{
    void SetFrame(PortableFrame frame);
    void Invalidate();
}

internal static class Win32Presentation
{
    internal static bool UpdateCoversClient(nint hwnd, PixelSize client)
    {
        if (client.Width == 0 || client.Height == 0) { return false; }

        nint update = NativeMethods.CreateRectRgn(0, 0, 0, 0);
        if (update == 0) { throw NativeMethods.Error(nameof(NativeMethods.CreateRectRgn), 0); }
        nint rest = 0;
        try
        {
            rest = NativeMethods.CreateRectRgn(0, 0, client.Width, client.Height);
            if (rest == 0) { throw NativeMethods.Error(nameof(NativeMethods.CreateRectRgn), 0); }
            if (NativeMethods.GetUpdateRgn(hwnd, update, 0) == 0)
            {
                throw NativeMethods.Error(nameof(NativeMethods.GetUpdateRgn), 0);
            }

            const int difference = 4;
            return NativeMethods.CombineRgn(rest, rest, update, difference) switch
            {
                1 => true, // NULLREGION, the update covers the client.
                2 or 3 => false,
                _ => throw NativeMethods.Error(nameof(NativeMethods.CombineRgn), 0)
            };
        }
        finally
        {
            if (rest != 0) { NativeMethods.DeleteObject(rest); }
            NativeMethods.DeleteObject(update);
        }
    }

    internal static bool HasVisibleClip(nint dc) => VisibleClipHeight(dc) > 0;

    internal static int VisibleClipHeight(nint dc) => NativeMethods.GetClipBox(dc, out Rect clip) switch
    {
        1 => 0, // NULLREGION
        2 or 3 => checked(clip.Bottom - clip.Top),
        _ => throw NativeMethods.Error(nameof(NativeMethods.GetClipBox), 0)
    };

    internal static unsafe bool Transfer(nint dc, int width, int height, int stride, ReadOnlySpan<byte> pixels,
        int requiredScanLines = 1)
    {
        int byteCount = checked(stride * height);
        if (width <= 0 || height <= 0 || stride != checked(width * 4) || pixels.Length != byteCount)
        {
            throw new ArgumentException("The frame must match the packed 32-bit DIB layout.", nameof(pixels));
        }

        var header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader),
            Width = width,
            Height = -height,
            Planes = 1,
            BitCount = 32,
            SizeImage = (uint)byteCount
        };

        fixed (byte* bytes = pixels)
        {
            int lines = NativeMethods.SetDIBitsToDevice(dc, 0, 0, (uint)width, (uint)height,
                0, 0, 0, (uint)height, bytes, in header, 0);
            if (lines >= requiredScanLines && lines <= height)
            {
                return true;
            }

            if (lines == 0 && NativeMethods.GetClipBox(dc, out _) == 1)
            {
                return false;
            }

            throw NativeMethods.Error(nameof(NativeMethods.SetDIBitsToDevice), 0);
        }
    }
}
