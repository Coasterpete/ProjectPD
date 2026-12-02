using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text;
using PD.Core;
using PD.Input;
using PD.Platform;
using PD.Rendering;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed class Win32Ime(nint hwnd, InputManager input, IPlatformInputPeer peer)
{
    private const uint Start = 0x010D, End = 0x010E, Change = 0x010F, SetContext = 0x0281, ImeChar = 0x0286;
    private const uint String = 0x8, Attributes = 0x10, Clauses = 0x20, Cursor = 0x80, Result = 0x800;
    private bool _ownsSession;
    private bool _suppressImeChar;
    private CandidateForm? _lastPosition;

    internal bool IsComposing => _ownsSession && input.HasTextComposition;
    internal static bool IsImeMessage(uint message) => message is Start or End or Change or SetContext or ImeChar;
    internal bool SuppressCharacter(uint message) => message == ImeChar && _suppressImeChar;

    internal bool Handle(uint message, nuint parameter, nint flags, RenderViewport viewport, out nint result)
    {
        result = 0;
        switch (message)
        {
            case SetContext when parameter != 0 && input.HasCompositionTarget:
                result = NativeMethods.DefWindowProcW(hwnd, message, parameter, flags & ~unchecked((nint)0x80000000u));
                return true;
            case ImeChar: return SuppressCharacter(message);
            case Start:
                _ownsSession = input.BeginTextComposition(peer);
                _suppressImeChar = _ownsSession;
                _lastPosition = null;
                if (_ownsSession && input.PresentedSnapshot is { } frame) { Position(frame, viewport); }
                return _ownsSession;
            case End when _ownsSession:
                _ownsSession = false;
                input.EndTextComposition(peer, null);
                _lastPosition = null;
                return true;
            case Change when _ownsSession:
                ReadChange(unchecked((uint)flags));
                return true;
            default: return false;
        }
    }

    private unsafe void ReadChange(uint flags)
    {
        nint context = NativeMethods.ImmGetContext(hwnd);
        if (context == 0) { return; }
        try
        {
            if ((flags & Result) != 0 && input.HasTextComposition)
            {
                input.EndTextComposition(peer, ReadString(context, Result));
            }
            if ((flags & (String | Attributes | Clauses | Cursor)) != 0 &&
                (input.HasTextComposition || input.BeginTextComposition(peer)))
            {
                string? text = ReadString(context, String);
                if (text is null) { return; }
                byte[] attributes = ReadBuffer(context, Attributes) ?? [];
                byte[] clauseBytes = ReadBuffer(context, Clauses) ?? [];
                var positions = MemoryMarshal.Cast<byte, int>(clauseBytes);
                var clauses = ImmutableArray.CreateBuilder<CompositionClause>();
                for (int index = 1; index < positions.Length; index++)
                {
                    int first = positions[index - 1], last = positions[index];
                    if (first < 0 || first >= last || last > text.Length) { continue; }
                    bool selected = first < attributes.Length && attributes[first] is 1 or 3;
                    clauses.Add(new(first, last, selected));
                }
                int caret = NativeMethods.ImmGetCompositionStringW(context, Cursor, null, 0);
                input.UpdateTextComposition(peer, new(text, caret < 0 ? text.Length : caret, clauses.ToImmutable()));
            }
            else if (flags == 0) { input.EndTextComposition(peer, null); }
        }
        finally { NativeMethods.ImmReleaseContext(hwnd, context); }
    }

    internal void Cancel()
    {
        if (!_ownsSession) { return; }
        _ownsSession = false;
        _lastPosition = null;
        input.EndTextComposition(peer, null);
        nint context = NativeMethods.ImmGetContext(hwnd);
        if (context == 0) { return; }
        try { NativeMethods.ImmNotifyIME(context, 0x0015, 0x0004, 0); }
        finally { NativeMethods.ImmReleaseContext(hwnd, context); }
    }

    internal void Position(VisualSnapshot frame, RenderViewport viewport)
    {
        if (!IsComposing || input.CompositionCaret(frame) is not { } caret) { return; }
        int x = ToPixel(caret.X, viewport.PixelWidth), y = ToPixel(caret.Y, viewport.PixelHeight);
        int right = ToPixel(caret.Right, viewport.PixelWidth), bottom = ToPixel(caret.Bottom, viewport.PixelHeight);
        var next = new CandidateForm
        {
            Style = 0x0080,
            Current = new() { X = x, Y = bottom },
            Area = new() { Left = x, Top = y, Right = right, Bottom = bottom }
        };
        if (_lastPosition is { } last && last.Current.X == x && last.Current.Y == bottom &&
            last.Area.Top == y && last.Area.Right == right) { return; }
        nint context = NativeMethods.ImmGetContext(hwnd);
        if (context == 0) { return; }
        try
        {
            if (NativeMethods.ImmSetCandidateWindow(context, in next) != 0) { _lastPosition = next; }
        }
        finally { NativeMethods.ImmReleaseContext(hwnd, context); }

        int ToPixel(double value, int maximum) => (int)Math.Clamp(Math.Round(value * viewport.ScaleFactor), 0, maximum);
    }

    private static string? ReadString(nint context, uint index) =>
        ReadBuffer(context, index) is { } bytes && bytes.Length % 2 == 0 ? Encoding.Unicode.GetString(bytes) : null;

    private static unsafe byte[]? ReadBuffer(nint context, uint index)
    {
        int length = NativeMethods.ImmGetCompositionStringW(context, index, null, 0);
        if (length is < 0 or > 262144) { return null; }
        if (length == 0) { return []; }
        byte[] data = new byte[length];
        fixed (byte* buffer = data)
        {
            if (NativeMethods.ImmGetCompositionStringW(context, index, buffer, (uint)data.Length) != length) { return null; }
        }
        return data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct CandidateForm { internal uint Index, Style; internal Point Current; internal Rect Area; }
}

internal static partial class NativeMethods
{
    [LibraryImport("imm32.dll")] internal static partial nint ImmGetContext(nint hwnd);
    [LibraryImport("imm32.dll")] internal static partial int ImmReleaseContext(nint hwnd, nint context);
    [LibraryImport("imm32.dll")] internal static unsafe partial int ImmGetCompositionStringW(nint context, uint index, void* buffer, uint length);
    [LibraryImport("imm32.dll")] internal static partial int ImmNotifyIME(nint context, uint action, uint index, uint value);
    [LibraryImport("imm32.dll")] internal static partial int ImmSetCandidateWindow(nint context, in Win32Ime.CandidateForm form);
}
