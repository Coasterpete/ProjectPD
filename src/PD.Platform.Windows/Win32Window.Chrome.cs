using System.Runtime.InteropServices;
using PD.Core;
using PD.Geometry;
using PD.Platform;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed partial class Win32Window
{
    private const uint NcCalculate = 0x0083, NcHitTest = 0x0084, GetMinimumMaximum = 0x0024;
    private const uint NcRightButtonUp = 0x00A5, SystemCharacter = 0x0106, SystemCommand = 0x0112;
    private const int Client = 1, Caption = 2, LeftEdge = 10, RightEdge = 11, TopEdge = 12, TopLeft = 13,
        TopRight = 14, BottomEdge = 15, BottomLeft = 16, BottomRight = 17;
    private const int MaximizeButton = 9;
    private const uint NcMouseMove = 0x00A0, NcLeftButtonDown = 0x00A1, NcLeftButtonUp = 0x00A2, NcMouseLeave = 0x02A2;
    private const uint NearestMonitor = 2;
    private WindowOptions? _chromeOptions;
    private uint _chromeStyle;
    private bool _snapHover;
    private bool _snapPressed;

    private static WindowSize ConstrainInitialSize(WindowOptions options) => new(
        Math.Clamp(options.InitialClientSize.Width, options.MinimumClientSize?.Width ?? 0,
            options.MaximumClientSize?.Width ?? double.MaxValue),
        Math.Clamp(options.InitialClientSize.Height, options.MinimumClientSize?.Height ?? 0,
            options.MaximumClientSize?.Height ?? double.MaxValue));

    private PixelSize OuterSize(WindowSize size, uint dpi) => _chromeOptions?.Chrome == WindowChromeMode.Custom
        ? new(Win32DisplayScaling.ToNativeDimension(size.Width, Win32DisplayScaling.GetScaleFactor(dpi), nameof(size.Width)),
            Win32DisplayScaling.ToNativeDimension(size.Height, Win32DisplayScaling.GetScaleFactor(dpi), nameof(size.Height)))
        : GetOuterSize(size, _chromeStyle, dpi);

    private unsafe bool HandleChrome(nint hwnd, uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        if (_chromeOptions is not { } options) { return false; }
        bool custom = options.Chrome == WindowChromeMode.Custom;
        switch (message)
        {
            case NcCalculate when custom && lParam != 0:
                if (NativeMethods.IsZoomed(hwnd) != 0 && Monitor(hwnd, out var monitor))
                {
                    ref Rect area = ref *(Rect*)lParam;
                    area.Left = Math.Max(area.Left, monitor.Work.Left);
                    area.Top = Math.Max(area.Top, monitor.Work.Top);
                    area.Right = Math.Max(area.Left, Math.Min(area.Right, monitor.Work.Right));
                    area.Bottom = Math.Max(area.Top, Math.Min(area.Bottom, monitor.Work.Bottom));
                }
                return true;
            case NcHitTest when custom:
                result = HitChrome(hwnd, lParam, options.IsResizable);
                return true;
            case NcMouseMove when custom && wParam == MaximizeButton:
                _snapHover = true;
                return NativeMethods.DwmDefWindowProc(hwnd, message, wParam, lParam, out result) != 0;
            case NcMouseLeave when custom && _snapHover:
                _snapHover = _snapPressed = false;
                return NativeMethods.DwmDefWindowProc(hwnd, message, wParam, lParam, out result) != 0;
            case NcLeftButtonDown when custom && wParam == MaximizeButton:
                _snapPressed = HitChrome(hwnd, lParam, options.IsResizable) == MaximizeButton;
                return true;
            case NcLeftButtonUp when custom && wParam == MaximizeButton:
                bool activate = _snapPressed && HitChrome(hwnd, lParam, options.IsResizable) == MaximizeButton;
                _snapPressed = false;
                if (activate)
                {
                    uint command = NativeMethods.IsZoomed(hwnd) != 0 ? 0xF120u : 0xF030u;
                    NativeMethods.DefWindowProcW(hwnd, SystemCommand, command, 0);
                }
                return true;
            case 0x0006 or 0x001F or 0x0202 or 0x0215 or NcLeftButtonUp when custom:
                _snapPressed = false;
                return false;
            case SystemCharacter when custom && wParam == 0x20:
                if (NativeMethods.GetWindowRect(hwnd, out var windowBounds) != 0)
                {
                    ShowSystemMenu(hwnd, windowBounds.Left, windowBounds.Top + 22, options.IsResizable);
                    return true;
                }
                return false;
            case NcRightButtonUp when custom && wParam == Caption:
                ShowSystemMenu(hwnd, unchecked((short)(long)lParam), unchecked((short)((long)lParam >> 16)),
                    options.IsResizable);
                return true;
            case GetMinimumMaximum when lParam != 0 &&
                (custom || options.MinimumClientSize.HasValue || options.MaximumClientSize.HasValue):
                NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
                ref var info = ref *(MinMaxInfo*)lParam;
                uint dpi = NativeMethods.GetDpiForWindow(hwnd);
                if (dpi == 0) { dpi = NativeMethods.GetDpiForSystem(); }
                if (custom && Monitor(hwnd, out var target))
                {
                    info.MaxPosition = new() { X = target.Work.Left - target.Bounds.Left, Y = target.Work.Top - target.Bounds.Top };
                    info.MaxSize = new() { X = target.Work.Right - target.Work.Left, Y = target.Work.Bottom - target.Work.Top };
                }
                if (options.MinimumClientSize is { } min)
                {
                    PixelSize size = OuterSize(min, dpi);
                    info.MinTrack = new() { X = Math.Max(info.MinTrack.X, size.Width), Y = Math.Max(info.MinTrack.Y, size.Height) };
                }
                if (options.MaximumClientSize is { } max)
                {
                    PixelSize size = OuterSize(max, dpi);
                    info.MaxTrack = new() { X = Math.Max(info.MinTrack.X, size.Width), Y = Math.Max(info.MinTrack.Y, size.Height) };
                    info.MaxSize.X = Math.Min(info.MaxSize.X, info.MaxTrack.X);
                    info.MaxSize.Y = Math.Min(info.MaxSize.Y, info.MaxTrack.Y);
                }
                return true;
            default: return false;
        }
    }

    private int HitChrome(nint hwnd, nint detail, bool resizable)
    {
        Point point = new() { X = unchecked((short)(long)detail), Y = unchecked((short)((long)detail >> 16)) };
        if (NativeMethods.GetClientRect(hwnd, out Rect rect) == 0 ||
            NativeMethods.ScreenToClient(hwnd, ref point) == 0) { return Client; }
        if (NativeMethods.IsZoomed(hwnd) == 0 && resizable)
        {
            uint dpi = NativeMethods.GetDpiForWindow(hwnd);
            if (dpi == 0) { dpi = NativeMethods.GetDpiForSystem(); }
            int padding = NativeMethods.GetSystemMetricsForDpi(92, dpi);
            int horizontal = NativeMethods.GetSystemMetricsForDpi(32, dpi) + padding;
            int vertical = NativeMethods.GetSystemMetricsForDpi(33, dpi) + padding;
            bool left = point.X < rect.Left + horizontal, right = point.X >= rect.Right - horizontal;
            bool top = point.Y < rect.Top + vertical, bottom = point.Y >= rect.Bottom - vertical;
            if (top) { return left ? TopLeft : right ? TopRight : TopEdge; }
            if (bottom) { return left ? BottomLeft : right ? BottomRight : BottomEdge; }
            if (left) { return LeftEdge; }
            if (right) { return RightEdge; }
        }

        VisualSnapshot? snapshot = _input?.PresentedSnapshot ?? _rendering?.PresentedChromeSnapshot;
        var role = _dpi == 0 ? null : snapshot?.ChromeHitRole(new Point2D(point.X / ScaleFactor, point.Y / ScaleFactor));
        if (role == WindowChromeHitRole.Drag) { return Caption; }
        if (role == WindowChromeHitRole.MaximizeButton && resizable && NativeMethods.IsWindowEnabled(hwnd) != 0 &&
            NativeMethods.GetCapture() == 0 && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return MaximizeButton;
        }
        return Client;
    }

    private static bool Monitor(nint hwnd, out MonitorInfo info)
    {
        info = new() { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        nint monitor = NativeMethods.MonitorFromWindow(hwnd, NearestMonitor);
        return monitor != 0 && NativeMethods.GetMonitorInfoW(monitor, ref info) != 0;
    }

    private void ShowSystemMenu(nint hwnd, int x, int y, bool resizable)
    {
        nint menu = NativeMethods.GetSystemMenu(hwnd, 0);
        if (menu == 0) { return; }
        bool maximized = NativeMethods.IsZoomed(hwnd) != 0;
        NativeMethods.EnableMenuItem(menu, 0xF120, maximized ? 0u : 1u); // Restore
        NativeMethods.EnableMenuItem(menu, 0xF010, maximized ? 1u : 0u); // Move
        NativeMethods.EnableMenuItem(menu, 0xF000, maximized || !resizable ? 1u : 0u); // Size
        NativeMethods.EnableMenuItem(menu, 0xF030, maximized || !resizable ? 1u : 0u); // Maximize
        uint command = NativeMethods.TrackPopupMenuEx(menu, 0x0102, x, y, hwnd, 0);
        if (command != 0 && HasLiveAssociation(hwnd))
        {
            NativeMethods.DefWindowProcW(hwnd, SystemCommand, command, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MinMaxInfo
    {
        internal Point Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        internal uint Size;
        internal Rect Bounds, Work;
        internal uint Flags;
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmDefWindowProc(nint hwnd, uint message, nuint wParam, nint lParam, out nint result);
    [LibraryImport("user32.dll")]
    internal static partial int GetWindowRect(nint hwnd, out Rect rect);

    [LibraryImport("user32.dll")]
    internal static partial nint GetSystemMenu(nint hwnd, int revert);

    [LibraryImport("user32.dll")]
    internal static partial uint EnableMenuItem(nint menu, uint item, uint enable);

    [LibraryImport("user32.dll")]
    internal static partial uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint owner, nint parameters);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll")]
    internal static partial int GetMonitorInfoW(nint monitor, ref Win32Window.MonitorInfo info);

    [LibraryImport("user32.dll")]
    internal static partial int IsWindowEnabled(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial int EnableWindow(nint hwnd, int enable);

    [LibraryImport("user32.dll")]
    internal static partial nint SetActiveWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    internal static partial nint SetFocus(nint hwnd);
}

