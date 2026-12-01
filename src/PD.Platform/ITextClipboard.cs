using System.Diagnostics.CodeAnalysis;

namespace PD.Platform;

/// <summary>Reads and writes text on the owning platform thread.</summary>
public interface ITextClipboard
{
    bool TryReadText([NotNullWhen(true)] out string? text);
    bool TryWriteText(string text);
}
