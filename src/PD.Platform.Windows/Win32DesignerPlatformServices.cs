using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PD.Platform;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed class Win32AppearanceService(Action verify) : IPlatformAppearanceService
{
    private SystemAppearance _current = ReadAppearance();
    private EventHandler? _changed;

    public SystemAppearance Current { get { verify(); return _current; } }
    public event EventHandler? Changed
    {
        add { verify(); _changed += value; }
        remove { verify(); _changed -= value; }
    }

    internal void Refresh()
    {
        var next = ReadAppearance();
        if (next == _current) { return; }
        _current = next;
        _changed?.Invoke(this, EventArgs.Empty);
    }

    private static SystemAppearance ReadAppearance()
    {
        if (!OperatingSystem.IsWindows()) { return new(SystemColorScheme.Light, false, null); }
        bool dark = false;
        try
        {
            dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
        var contrast = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
        bool high = NativeMethods.GetHighContrast(0x0042, contrast.Size, ref contrast, 0) != 0 && (contrast.Flags & 1) != 0;
        PlatformColor? accent = NativeMethods.DwmGetColorizationColor(out uint color, out _) == 0
            ? new PlatformColor((byte)(color >> 16), (byte)(color >> 8), (byte)color) : null;
        return new(dark ? SystemColorScheme.Dark : SystemColorScheme.Light, high, accent);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HighContrast
    {
        internal uint Size, Flags;
        internal nint Scheme;
    }
}

internal sealed partial class Win32PlatformWindow
{
    private WindowFrameColorScheme _frameColorScheme;

    public WindowFrameColorScheme FrameColorScheme
    {
        get { _ = Handle; return _frameColorScheme; }
        set
        {
            nint hwnd = Handle;
            if (!Enum.IsDefined(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (_frameColorScheme == value) { return; }
            _frameColorScheme = value;
            int dark = value == WindowFrameColorScheme.Dark ? 1 : 0;
            if (NativeMethods.DwmSetWindowAttribute(hwnd, 20, in dark, sizeof(int)) < 0)
            {
                _ = NativeMethods.DwmSetWindowAttribute(hwnd, 19, in dark, sizeof(int));
            }
        }
    }

    public string CaptureRestoreState()
    {
        var placement = NewPlacement();
        if (NativeMethods.GetWindowPlacement(Handle, ref placement) == 0)
        {
            throw NativeMethods.Error("GetWindowPlacement", Marshal.GetLastPInvokeError());
        }
        var bounds = placement.Normal;
        bool maximized = placement.Show == 3 || (placement.Flags & 2) != 0;
        return FormattableString.Invariant($"win32:1:{bounds.Left}:{bounds.Top}:{bounds.Right}:{bounds.Bottom}:{(maximized ? 1 : 0)}");
    }

    public bool TryRestoreState(string state)
    {
        nint hwnd = Handle;
        if (state is null || state.Length > 100 || state.Split(':') is not
            ["win32", "1", var left, var top, var right, var bottom, var maximized] ||
            !Parse(left, out int x) || !Parse(top, out int y) || !Parse(right, out int r) || !Parse(bottom, out int b) ||
            maximized is not ("0" or "1") || (long)r - x is < 100 or > 32768 || (long)b - y is < 80 or > 32768)
        {
            return false;
        }
        var bounds = new Rect { Left = x, Top = y, Right = r, Bottom = b };
        nint monitor = NativeMethods.MonitorFromRect(in bounds, 0);
        var info = new Win32Window.MonitorInfo { Size = (uint)Marshal.SizeOf<Win32Window.MonitorInfo>() };
        if (monitor == 0 || NativeMethods.GetMonitorInfoW(monitor, ref info) == 0 ||
            (long)Math.Min(r, info.Work.Right) - Math.Max(x, info.Work.Left) < 100 ||
            (long)Math.Min(b, info.Work.Bottom) - Math.Max(y, info.Work.Top) < 80)
        {
            return false;
        }
        var placement = NewPlacement();
        if (NativeMethods.GetWindowPlacement(hwnd, ref placement) == 0) { return false; }
        placement.Normal = bounds;
        placement.Flags = 0;
        bool visible = IsVisible;
        placement.Show = visible ? (maximized == "1" ? 3u : 1u) : 0u;
        if (NativeMethods.SetWindowPlacement(hwnd, in placement) == 0) { return false; }
        if (!visible) { State = maximized == "1" ? WindowState.Maximized : WindowState.Normal; }
        return true;

        static bool Parse(string value, out int result) =>
            int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result);
    }

    private static Placement NewPlacement() => new() { Length = (uint)Marshal.SizeOf<Placement>() };

    [StructLayout(LayoutKind.Sequential)]
    internal struct Placement
    {
        internal uint Length, Flags, Show;
        internal Point Minimized, Maximized;
        internal Rect Normal;
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    internal static partial int GetHighContrast(uint action, uint size, ref Win32AppearanceService.HighContrast value, uint flags);
    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetColorizationColor(out uint color, out int opaqueBlend);
    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(nint window, uint attribute, in int value, uint size);
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int GetWindowPlacement(nint window, ref Win32PlatformWindow.Placement placement);
    [LibraryImport("user32.dll", SetLastError = true)]
    internal static partial int SetWindowPlacement(nint window, in Win32PlatformWindow.Placement placement);
    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromRect(in Rect rect, uint flags);
}
