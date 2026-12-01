using PD.Platform;

namespace PD.Platform.Windows;

/// <summary>Creates the Windows implementation of the platform contracts.</summary>
public static class WindowsPlatform
{
    /// <summary>Creates a backend to initialize on the application's UI thread.</summary>
    public static IPlatformBackend CreateBackend() => new WindowsPlatformBackend();

    public static IFileDialogService GetFileDialogService() => new Win32FileDialogService();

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
