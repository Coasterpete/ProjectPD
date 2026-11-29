namespace PD.Platform;

/// <summary>Runs a single event loop and dispatches callbacks on the UI thread.</summary>
/// <remarks>
/// CheckAccess, Post, and RequestStop are callable from any thread during the backend's lifetime.
/// </remarks>
public interface IPlatformDispatcher
{
    /// <summary>Returns whether the calling thread owns the dispatcher.</summary>
    bool CheckAccess();

    /// <summary>Queues a callback for asynchronous execution on the UI thread.</summary>
    void Post(Action callback);

    /// <summary>Runs the event loop on the UI thread and propagates callback failures.</summary>
    void Run();

    /// <summary>Requests that the event loop exit and wakes it if necessary.</summary>
    void RequestStop();
}
