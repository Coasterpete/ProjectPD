namespace PD.Platform;

/// <summary>Contains the previous and new logical client sizes reported by a window.</summary>
public sealed class WindowSizeChangedEventArgs : EventArgs
{
    public WindowSizeChangedEventArgs(WindowSize previousSize, WindowSize newSize)
    {
        PreviousSize = previousSize;
        NewSize = newSize;
    }

    public WindowSize PreviousSize { get; }

    public WindowSize NewSize { get; }
}
