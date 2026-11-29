using System.Runtime.InteropServices;
using PD.Platform;
using PD.Rendering;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal static class WindowsRendering
{
    internal static IWindowRenderAttachment Attach(
        IPlatformWindow window, ICpuRenderer renderer, PrototypeScene scene)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(renderer);
        ValidateWindowScene(scene);
        if (window is not Win32PlatformWindow windowsWindow)
        {
            throw new ArgumentException("The window must belong to ProjectPD's Windows backend.", nameof(window));
        }

        return windowsWindow.AttachRendering(renderer, scene);
    }

    internal static void ValidateWindowScene(PrototypeScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.ClearColor.Alpha != byte.MaxValue)
        {
            throw new ArgumentException("Window frames require an opaque clear color.", nameof(scene));
        }
    }
}

internal interface IWindowRenderAttachment : IDisposable
{
    void SetScene(PrototypeScene scene);
    void Invalidate();
}

internal static class Win32Presentation
{
    internal static bool HasVisibleClip(nint dc) => NativeMethods.GetClipBox(dc, out _) switch
    {
        1 => false, // NULLREGION
        2 or 3 => true, // SIMPLEREGION or COMPLEXREGION
        _ => throw NativeMethods.Error(nameof(NativeMethods.GetClipBox), 0)
    };

    internal static unsafe bool Transfer(nint dc, int width, int height, int stride, ReadOnlySpan<byte> pixels)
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
            if (lines > 0 && lines <= height)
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
