namespace PD.Platform;

public sealed record FileDialogFilter(string DisplayName, string Pattern);

public sealed record FileDialogOptions(
    string Title,
    string? InitialDirectory = null,
    string? DefaultFileName = null,
    string? DefaultExtension = null,
    IReadOnlyList<FileDialogFilter>? Filters = null);

/// <summary>Displays an owner-modal filesystem picker on the owning platform thread.</summary>
public interface IFileDialogService
{
    string? ShowOpenFile(IPlatformWindow owner, FileDialogOptions options);
    string? ShowSaveFile(IPlatformWindow owner, FileDialogOptions options);
    string? ShowSelectFolder(IPlatformWindow owner, string title, string? initialDirectory = null);
}
