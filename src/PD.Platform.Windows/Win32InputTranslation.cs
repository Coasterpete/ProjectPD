using System.Text;
using PD.Platform;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal static class Win32InputTranslation
{
    internal const uint MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202,
        RightDown = 0x0204, RightUp = 0x0205, MiddleDown = 0x0207, MiddleUp = 0x0208,
        MouseWheel = 0x020A, XDown = 0x020B, XUp = 0x020C, MouseHorizontalWheel = 0x020E,
        MouseLeave = 0x02A3;
    internal const uint KeyDown = 0x0100, KeyUp = 0x0101, Character = 0x0102, DeadCharacter = 0x0103,
        SystemKeyDown = 0x0104, SystemKeyUp = 0x0105, UnicodeCharacter = 0x0109;
    internal const uint UnicodeProbe = 0xFFFF;
    internal static readonly PointerId Mouse = new(1);

    internal static Point PointFromMessage(nint value) => new()
    {
        X = unchecked((short)value),
        Y = unchecked((short)((nuint)value >> 16))
    };

    internal static PointerButtons Buttons(nuint flags)
    {
        PointerButtons buttons = PointerButtons.None;
        if ((flags & 0x01) != 0) { buttons |= PointerButtons.Primary; }
        if ((flags & 0x02) != 0) { buttons |= PointerButtons.Secondary; }
        if ((flags & 0x10) != 0) { buttons |= PointerButtons.Middle; }
        if ((flags & 0x20) != 0) { buttons |= PointerButtons.X1; }
        if ((flags & 0x40) != 0) { buttons |= PointerButtons.X2; }
        return buttons;
    }

    internal static PointerPacket Pointer(uint message, nuint flags, Point point, double scale, bool inside,
        KeyModifiers modifiers, int clickCount = 0)
    {
        PointerButton button = Button(message, flags);
        PointerPacketKind kind = message switch
        {
            LeftDown or RightDown or MiddleDown or XDown => PointerPacketKind.Press,
            LeftUp or RightUp or MiddleUp or XUp => PointerPacketKind.Release,
            MouseWheel or MouseHorizontalWheel => PointerPacketKind.Wheel,
            MouseLeave => PointerPacketKind.Leave,
            _ => PointerPacketKind.Move
        };

        PointerButtons buttons = Buttons(flags);
        if (button != PointerButton.None)
        {
            var changed = (PointerButtons)(1 << ((int)button - 1));
            buttons = kind == PointerPacketKind.Press ? buttons | changed : buttons & ~changed;
        }
        double scroll = unchecked((short)(flags >> 16)) / 120d;
        return new(new(Mouse, PointerDeviceKind.Mouse, point.X / scale, point.Y / scale, buttons, modifiers, inside),
            kind, button, clickCount, message == MouseHorizontalWheel ? scroll : 0, message == MouseWheel ? scroll : 0);
    }

    internal static PointerButton Button(uint message, nuint flags) => message switch
    {
        LeftDown or LeftUp => PointerButton.Primary,
        RightDown or RightUp => PointerButton.Secondary,
        MiddleDown or MiddleUp => PointerButton.Middle,
        XDown or XUp when (flags >> 16) == 1 => PointerButton.X1,
        XDown or XUp when (flags >> 16) == 2 => PointerButton.X2,
        _ => PointerButton.None
    };

    internal static KeyInput Keyboard(uint virtualKey, nint nativeData, bool pressed, KeyModifiers modifiers)
    {
        uint data = unchecked((uint)nativeData);
        uint scan = (data >> 16) & 0xFF;
        bool extended = (data & (1u << 24)) != 0;
        Key physical = MapScanCode(virtualKey, scan, extended);
        Key logical = virtualKey switch
        {
            0x10 when physical is Key.LeftShift or Key.RightShift => physical,
            0x11 => scan == 0 ? Key.Control : extended ? Key.RightControl : Key.LeftControl,
            0x12 => scan == 0 ? Key.Alt : extended ? Key.RightAlt : Key.LeftAlt,
            0x0D when extended => Key.NumpadEnter,
            0x0C when physical == Key.Numpad5 => Key.NumpadClear,
            _ => MapVirtualKey(virtualKey)
        };
        return new(logical, physical, modifiers, RepeatCount(nativeData), pressed && (data & (1u << 30)) != 0);
    }

    internal static int RepeatCount(nint nativeData) => Math.Max(1, (int)((nuint)nativeData & 0xFFFF));

    private static Key MapVirtualKey(uint key)
    {
        if (key is >= 0x41 and <= 0x5A) { return Key.A + (int)(key - 0x41); }
        if (key is >= 0x30 and <= 0x39) { return Key.Digit0 + (int)(key - 0x30); }
        if (key is >= 0x60 and <= 0x69) { return Key.Numpad0 + (int)(key - 0x60); }
        if (key is >= 0x70 and <= 0x87) { return Key.F1 + (int)(key - 0x70); }
        return key switch
        {
            0x08 => Key.Backspace, 0x09 => Key.Tab, 0x0C => Key.NumpadClear, 0x0D => Key.Enter,
            0x10 => Key.Shift, 0x11 => Key.Control, 0x12 => Key.Alt, 0x13 => Key.Pause, 0x14 => Key.CapsLock,
            0x1B => Key.Escape, 0x20 => Key.Space, 0x21 => Key.PageUp, 0x22 => Key.PageDown,
            0x23 => Key.End, 0x24 => Key.Home, 0x25 => Key.Left, 0x26 => Key.Up, 0x27 => Key.Right, 0x28 => Key.Down,
            0x2C => Key.PrintScreen, 0x2D => Key.Insert, 0x2E => Key.Delete,
            0x5B => Key.LeftMeta, 0x5C => Key.RightMeta, 0x5D => Key.ContextMenu,
            0x6A => Key.NumpadMultiply, 0x6B => Key.NumpadAdd, 0x6C => Key.NumpadSeparator,
            0x6D => Key.NumpadSubtract, 0x6E => Key.NumpadDecimal, 0x6F => Key.NumpadDivide, 0x92 => Key.NumpadEqual,
            0x90 => Key.NumLock, 0x91 => Key.ScrollLock,
            0xA0 => Key.LeftShift, 0xA1 => Key.RightShift, 0xA2 => Key.LeftControl, 0xA3 => Key.RightControl,
            0xA4 => Key.LeftAlt, 0xA5 => Key.RightAlt,
            0xBA => Key.Oem1, 0xBB => Key.OemPlus, 0xBC => Key.OemComma, 0xBD => Key.OemMinus, 0xBE => Key.OemPeriod,
            0xBF => Key.Oem2, 0xC0 => Key.Oem3, 0xDB => Key.Oem4, 0xDC => Key.Oem5, 0xDD => Key.Oem6,
            0xDE => Key.Oem7, 0xDF => Key.Oem8, 0xE2 => Key.Oem102,
            _ => Key.Unknown
        };
    }

    private static Key MapScanCode(uint virtualKey, uint scan, bool extended)
    {
        if (scan == 0) { return Key.Unknown; }
        if (virtualKey == 0x13 && scan is 0x45 or 0x46) { return Key.Pause; }
        if (virtualKey == 0x90 && scan == 0x45) { return Key.NumLock; }
        if (extended)
        {
            return scan switch
            {
                0x1C => Key.NumpadEnter, 0x1D => Key.RightControl, 0x35 => Key.NumpadDivide,
                0x37 => Key.PrintScreen, 0x38 => Key.RightAlt,
                0x47 => Key.Home, 0x48 => Key.Up, 0x49 => Key.PageUp, 0x4B => Key.Left, 0x4D => Key.Right,
                0x4F => Key.End, 0x50 => Key.Down, 0x51 => Key.PageDown, 0x52 => Key.Insert, 0x53 => Key.Delete,
                0x5B => Key.LeftMeta, 0x5C => Key.RightMeta, 0x5D => Key.ContextMenu,
                _ => Key.Unknown
            };
        }

        if (scan is >= 0x02 and <= 0x0A) { return Key.Digit1 + (int)(scan - 0x02); }
        if (scan is >= 0x3B and <= 0x44) { return Key.F1 + (int)(scan - 0x3B); }
        if (scan is >= 0x64 and <= 0x6E) { return Key.F13 + (int)(scan - 0x64); }
        return scan switch
        {
            0x01 => Key.Escape, 0x0B => Key.Digit0, 0x0C => Key.OemMinus, 0x0D => Key.OemPlus,
            0x0E => Key.Backspace, 0x0F => Key.Tab,
            0x10 => Key.Q, 0x11 => Key.W, 0x12 => Key.E, 0x13 => Key.R, 0x14 => Key.T,
            0x15 => Key.Y, 0x16 => Key.U, 0x17 => Key.I, 0x18 => Key.O, 0x19 => Key.P,
            0x1A => Key.Oem4, 0x1B => Key.Oem6, 0x1C => Key.Enter, 0x1D => Key.LeftControl,
            0x1E => Key.A, 0x1F => Key.S, 0x20 => Key.D, 0x21 => Key.F, 0x22 => Key.G,
            0x23 => Key.H, 0x24 => Key.J, 0x25 => Key.K, 0x26 => Key.L, 0x27 => Key.Oem1,
            0x28 => Key.Oem7, 0x29 => Key.Oem3, 0x2A => Key.LeftShift, 0x2B => Key.Oem5,
            0x2C => Key.Z, 0x2D => Key.X, 0x2E => Key.C, 0x2F => Key.V, 0x30 => Key.B, 0x31 => Key.N, 0x32 => Key.M,
            0x33 => Key.OemComma, 0x34 => Key.OemPeriod, 0x35 => Key.Oem2, 0x36 => Key.RightShift,
            0x37 => Key.NumpadMultiply, 0x38 => Key.LeftAlt, 0x39 => Key.Space, 0x3A => Key.CapsLock,
            0x45 => Key.NumLock, 0x46 => Key.ScrollLock, 0x47 => Key.Numpad7, 0x48 => Key.Numpad8, 0x49 => Key.Numpad9,
            0x4A => Key.NumpadSubtract, 0x4B => Key.Numpad4, 0x4C => Key.Numpad5, 0x4D => Key.Numpad6,
            0x4E => Key.NumpadAdd, 0x4F => Key.Numpad1, 0x50 => Key.Numpad2, 0x51 => Key.Numpad3,
            0x52 => Key.Numpad0, 0x53 => Key.NumpadDecimal, 0x56 => Key.Oem102, 0x57 => Key.F11,
            0x58 => Key.F12, 0x59 => Key.NumpadEqual, 0x76 => Key.F24,
            _ => Key.Unknown
        };
    }
}

internal sealed class Win32TextTranslation
{
    private char _high;
    private int _highRepeat;

    internal void Reset() => _high = default;

    internal (string Text, int Repeat)? Character(nuint codeUnit, int repeat)
    {
        if (codeUnit > char.MaxValue) { Reset(); return null; }
        char character = (char)codeUnit;
        if (char.IsHighSurrogate(character))
        {
            _high = character;
            _highRepeat = repeat;
            return null;
        }

        char high = _high;
        Reset();
        if (char.IsLowSurrogate(character))
        {
            return Rune.TryCreate(high, character, out Rune pair) ? (pair.ToString(), Math.Min(repeat, _highRepeat)) : null;
        }
        return Text(new(character), repeat);
    }

    internal (string Text, int Repeat)? Unicode(nuint value, int repeat)
    {
        Reset();
        return value <= 0x10FFFF && Rune.TryCreate((int)value, out Rune rune) ? Text(rune, repeat) : null;
    }

    private static (string Text, int Repeat)? Text(Rune rune, int repeat) =>
        Rune.IsControl(rune) ? null : (rune.ToString(), repeat);
}

