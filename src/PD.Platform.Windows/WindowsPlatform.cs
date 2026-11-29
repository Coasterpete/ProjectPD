using PD.Platform;

namespace PD.Platform.Windows;

/// <summary>Creates the Windows implementation of the platform contracts.</summary>
public static class WindowsPlatform
{
    /// <summary>Creates a backend to initialize on the application's UI thread.</summary>
    public static IPlatformBackend CreateBackend() => new WindowsPlatformBackend();
}
