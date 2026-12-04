using System.Runtime.InteropServices;
using PD.Platform;

namespace PD.Platform.Windows;

/// <summary>Creates the Windows implementation of the platform contracts.</summary>
public static class WindowsPlatform
{
    private const uint SpiGetClientAreaAnimation = 0x1042;
    /// <summary>Creates a backend to initialize on the application's UI thread.</summary>
    public static IPlatformBackend CreateBackend() => new WindowsPlatformBackend();

    public static IFileDialogService GetFileDialogService() => new Win32FileDialogService();

    public static IPlatformAppearanceService GetAppearanceService(IPlatformBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        return backend is WindowsPlatformBackend windows ? windows.Appearance :
            throw new ArgumentException("Use a ProjectPD Windows backend.", nameof(backend));
    }

    public static bool ClientAnimationsEnabled =>
        NativeMethods.SystemParametersInfoW(SpiGetClientAreaAnimation, 0, out int enabled, 0) != 0 && enabled != 0;

    public static ITextClipboard GetClipboard(IPlatformWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (window is not Win32PlatformWindow windowsWindow)
        {
            throw new ArgumentException("The window must belong to ProjectPD's Windows backend.", nameof(window));
        }
        _ = windowsWindow.Handle;
        return new Win32TextClipboard(windowsWindow);
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("user32.dll")]
    internal static partial int SystemParametersInfoW(uint action, uint parameter, out int value, uint flags);
}
