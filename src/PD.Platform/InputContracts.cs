namespace PD.Platform;

public readonly record struct PointerId(uint Value);
public enum PointerDeviceKind { Mouse, Touch, Pen }
public enum PointerButton { None, Primary, Secondary, Middle, X1, X2 }

[Flags]
public enum PointerButtons
{
    None = 0, Primary = 1, Secondary = 2, Middle = 4, X1 = 8, X2 = 16
}

[Flags]
public enum KeyModifiers
{
    None = 0, Shift = 1, Control = 2, Alt = 4, Meta = 8,
    CapsLock = 16, NumLock = 32, ScrollLock = 64
}

public enum CursorShape
{
    Arrow, Hand, Text, Crosshair, ResizeHorizontal, ResizeVertical,
    ResizeNorthwestSoutheast, ResizeNortheastSouthwest, Move
}

public readonly record struct PointerSample(
    PointerId Id, PointerDeviceKind DeviceKind, double X, double Y,
    PointerButtons Buttons, KeyModifiers Modifiers, bool IsInClient);

public readonly record struct KeyInput(
    Key LogicalKey, Key PhysicalKey, KeyModifiers Modifiers, int RepeatCount, bool IsRepeat);

public enum Key
{
    Unknown,
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    Digit0, Digit1, Digit2, Digit3, Digit4, Digit5, Digit6, Digit7, Digit8, Digit9,
    Escape, Tab, Enter, Space, Backspace, Insert, Delete, Home, End,
    PageUp, PageDown, Left, Up, Right, Down,
    Shift, Control, Alt, LeftShift, RightShift, LeftControl, RightControl,
    LeftAlt, RightAlt, LeftMeta, RightMeta, CapsLock, NumLock, ScrollLock,
    PrintScreen, Pause, ContextMenu,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    F13, F14, F15, F16, F17, F18, F19, F20, F21, F22, F23, F24,
    Numpad0, Numpad1, Numpad2, Numpad3, Numpad4,
    Numpad5, Numpad6, Numpad7, Numpad8, Numpad9,
    NumpadAdd, NumpadSubtract, NumpadMultiply, NumpadDivide,
    NumpadDecimal, NumpadSeparator, NumpadEnter, NumpadEqual, NumpadClear,
    Oem1, Oem2, Oem3, Oem4, Oem5, Oem6, Oem7, Oem8, Oem102,
    OemPlus, OemMinus, OemComma, OemPeriod
}

internal enum PointerPacketKind { Move, Press, Release, Wheel, Leave }

internal readonly record struct PointerPacket(
    PointerSample Sample, PointerPacketKind Kind, PointerButton ChangedButton = PointerButton.None,
    int ClickCount = 0, double WheelDeltaX = 0, double WheelDeltaY = 0);

internal interface IPlatformInputPeer
{
    bool TryCapture(PointerId id);
    bool HasCapture(PointerId id);
    void ReleaseCapture(PointerId id);
    void SetCursor(CursorShape cursor);
    void ResetText();
    void Detach();
}

