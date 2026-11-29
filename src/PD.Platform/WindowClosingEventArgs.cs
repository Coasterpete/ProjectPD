using System.ComponentModel;

namespace PD.Platform;

/// <summary>Allows a window close request to be canceled through the inherited Cancel property.</summary>
public sealed class WindowClosingEventArgs : CancelEventArgs
{
}
