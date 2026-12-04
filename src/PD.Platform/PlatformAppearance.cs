namespace PD.Platform;

public readonly record struct PlatformColor(byte R, byte G, byte B, byte A = 255);

public enum SystemColorScheme { Light, Dark }

public sealed record SystemAppearance(SystemColorScheme ColorScheme, bool IsHighContrast, PlatformColor? Accent);

/// <summary>Reports the desktop appearance on the platform's UI thread.</summary>
public interface IPlatformAppearanceService
{
    SystemAppearance Current { get; }
    event EventHandler? Changed;
}

public enum WindowFrameColorScheme { Default, Light, Dark }

public interface IPlatformWindowFrameAppearance : IPlatformWindow
{
    WindowFrameColorScheme FrameColorScheme { get; set; }
}

/// <summary>Captures and restores backend-specific normal placement and maximize state.</summary>
public interface IPlatformWindowPlacement : IPlatformWindow
{
    string CaptureRestoreState();
    bool TryRestoreState(string state);
}
