using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using PD.Platform;

namespace PD.Platform.Windows;

internal sealed class Win32TextClipboard(Win32PlatformWindow window) : ITextClipboard
{
    private const int MaximumBytes = 16 * 1024 * 1024 + sizeof(char);
    private const uint UnicodeText = 13;
    private const uint MoveableMemory = 2;

    public unsafe bool TryReadText([NotNullWhen(true)] out string? text)
    {
        text = null;
        nint handle = window.ClipboardHandle;
        if (handle == 0 || NativeMethods.OpenClipboard(handle) == 0) { return false; }
        try
        {
            nint memory = NativeMethods.GetClipboardData(UnicodeText);
            if (memory == 0) { return false; }
            nuint size = NativeMethods.GlobalSize(memory);
            if (size < sizeof(char)) { return false; }
            nint pointer = NativeMethods.GlobalLock(memory);
            if (pointer == 0) { return false; }
            try
            {
                ReadOnlySpan<char> storage = new((void*)pointer, (int)Math.Min(size, MaximumBytes) / sizeof(char));
                int end = storage.IndexOf('\0');
                if (end < 0 || !WellFormed(storage[..end])) { return false; }
                text = new(storage[..end]);
                return true;
            }
            finally { NativeMethods.GlobalUnlock(memory); }
        }
        finally { NativeMethods.CloseClipboard(); }
    }

    public unsafe bool TryWriteText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length >= MaximumBytes / sizeof(char) || !WellFormed(text)) { return false; }
        string native = text.ReplaceLineEndings("\r\n").Replace("\f", "\r\n", StringComparison.Ordinal);
        if (native.Length >= MaximumBytes / sizeof(char)) { return false; }
        nint handle = window.ClipboardHandle;
        if (handle == 0) { return false; }
        nint memory = NativeMethods.GlobalAlloc(MoveableMemory, (nuint)((native.Length + 1) * sizeof(char)));
        if (memory == 0) { return false; }
        try
        {
            nint pointer = NativeMethods.GlobalLock(memory);
            if (pointer == 0) { return false; }
            try
            {
                Span<char> buffer = new((void*)pointer, native.Length + 1);
                native.AsSpan().CopyTo(buffer);
                buffer[^1] = '\0';
            }
            finally { NativeMethods.GlobalUnlock(memory); }

            if (NativeMethods.OpenClipboard(handle) == 0) { return false; }
            try
            {
                if (NativeMethods.EmptyClipboard() == 0 || NativeMethods.SetClipboardData(UnicodeText, memory) == 0)
                {
                    return false;
                }
                memory = 0;
                return true;
            }
            finally { NativeMethods.CloseClipboard(); }
        }
        finally { if (memory != 0) { NativeMethods.GlobalFree(memory); } }
    }

    private static bool WellFormed(ReadOnlySpan<char> text)
    {
        while (!text.IsEmpty)
        {
            if (text[0] == '\0' || Rune.DecodeFromUtf16(text, out _, out int consumed) != OperationStatus.Done)
            {
                return false;
            }
            text = text[consumed..];
        }
        return true;
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("user32.dll")] internal static partial int OpenClipboard(nint window);
    [LibraryImport("user32.dll")] internal static partial int CloseClipboard();
    [LibraryImport("user32.dll")] internal static partial int EmptyClipboard();
    [LibraryImport("user32.dll")] internal static partial nint GetClipboardData(uint format);
    [LibraryImport("user32.dll")] internal static partial nint SetClipboardData(uint format, nint data);
    [LibraryImport("kernel32.dll")] internal static partial nint GlobalAlloc(uint flags, nuint bytes);
    [LibraryImport("kernel32.dll")] internal static partial nint GlobalLock(nint memory);
    [LibraryImport("kernel32.dll")] internal static partial int GlobalUnlock(nint memory);
    [LibraryImport("kernel32.dll")] internal static partial nuint GlobalSize(nint memory);
    [LibraryImport("kernel32.dll")] internal static partial nint GlobalFree(nint memory);
}
