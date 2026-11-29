namespace PD.Platform.Windows;

internal static class NativeConstants
{
    internal const uint WsCaption = 0x00C00000;
    internal const uint WsSysMenu = 0x00080000;
    internal const uint WsThickFrame = 0x00040000;
    internal const uint WsMinimizeBox = 0x00020000;
    internal const uint WsMaximizeBox = 0x00010000;
    internal const uint WsVisible = 0x10000000;

    internal const int CwUseDefault = int.MinValue;

    internal const uint SwpNoSize = 0x0001;
    internal const uint SwpNoMove = 0x0002;
    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpShowWindow = 0x0040;
    internal const uint SwpHideWindow = 0x0080;

    internal const uint PmRemove = 0x0001;
    internal const uint QsAllInput = 0x1CFF;
    internal const uint MwmoInputAvailable = 0x0004;
    internal const uint WaitObject0 = 0;
    internal const uint WaitFailed = uint.MaxValue;
    internal const uint Infinite = uint.MaxValue;

    internal const int SwShowNormal = 1;
    internal const int SwShowMaximized = 3;
    internal const int SwShowMinNoActive = 7;

    internal const uint WmCreate = 0x0001;
    internal const uint WmSize = 0x0005;
    internal const uint WmPaint = 0x000F;
    internal const uint WmClose = 0x0010;
    internal const uint WmEraseBackground = 0x0014;
    internal const uint WmShowWindow = 0x0018;
    internal const uint WmWindowPosChanged = 0x0047;
    internal const uint WmQuit = 0x0012;
    internal const uint WmDestroy = 0x0002;
    internal const uint WmNcCreate = 0x0081;
    internal const uint WmNcDestroy = 0x0082;
    internal const uint WmTimer = 0x0113;
    internal const uint WmDpiChanged = 0x02E0;
}
