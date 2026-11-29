namespace PD.Platform;

/// <summary>Represents a caller-owned top-level window on the UI thread.</summary>
public interface IPlatformWindow : IDisposable
{
    /// <summary>Gets or sets the window title. The empty string is valid.</summary>
    string Title { get; set; }

    /// <summary>Gets the reported client-area size in device-independent logical units.</summary>
    WindowSize ClientSize { get; }

    /// <summary>Gets the effective client-area size in backing pixels.</summary>
    PixelSize ClientSizeInPixels { get; }

    /// <summary>Gets the effective number of backing pixels per logical unit.</summary>
    double ScaleFactor { get; }

    /// <summary>Gets or sets whether the window is shown.</summary>
    bool IsVisible { get; set; }

    /// <summary>Gets the effective window state or requests a change to it.</summary>
    WindowState State { get; set; }

    /// <summary>Occurs when the reported logical client-area size changes.</summary>
    event EventHandler<WindowSizeChangedEventArgs>? SizeChanged;

    /// <summary>Occurs when the effective scale changes, before any size notification for the same update.</summary>
    event EventHandler<WindowScaleChangedEventArgs>? ScaleChanged;

    /// <summary>Occurs when the user or application requests a cancellable close.</summary>
    event EventHandler<WindowClosingEventArgs>? Closing;

    /// <summary>Occurs once when the window closes, including closure during disposal.</summary>
    event EventHandler? Closed;

    /// <summary>Requests that the window close, subject to cancellation.</summary>
    void Close();
}
