namespace PD.Platform;

public enum WindowChromeMode { Standard, Custom }
public enum WindowChromeHitRole { Default, Drag, Client }

public interface IPlatformOwnedWindow : IPlatformWindow
{
    IPlatformWindow? Owner { get; }
    Task ShowDialogAsync();
}
