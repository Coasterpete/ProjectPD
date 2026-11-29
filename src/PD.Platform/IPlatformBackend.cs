namespace PD.Platform;

/// <summary>Owns the platform connection and dispatcher for one UI thread.</summary>
public interface IPlatformBackend : IDisposable
{
    /// <summary>Gets the backend-owned dispatcher after successful initialization.</summary>
    IPlatformDispatcher Dispatcher { get; }

    /// <summary>Initializes the backend once and binds it to the calling UI thread.</summary>
    void Initialize();

    /// <summary>Creates a caller-owned window that starts hidden in the normal state.</summary>
    IPlatformWindow CreateWindow(WindowOptions options);
}
