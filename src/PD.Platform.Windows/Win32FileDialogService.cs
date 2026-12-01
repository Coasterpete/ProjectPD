using System.Runtime.InteropServices;
using PD.Platform;

namespace PD.Platform.Windows;

internal sealed class Win32FileDialogService : IFileDialogService
{
    private const int Cancelled = unchecked((int)0x800704C7);
    private const uint OverwritePrompt = 0x2, NoChangeDirectory = 0x8, PickFolders = 0x20,
        ForceFileSystem = 0x40, PathMustExist = 0x800, FileMustExist = 0x1000, DontAddToRecent = 0x02000000;
    private static readonly Guid OpenDialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private static readonly Guid SaveDialog = new("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B");

    public string? ShowOpenFile(IPlatformWindow owner, FileDialogOptions options) => Show(owner, options, false, false);
    public string? ShowSaveFile(IPlatformWindow owner, FileDialogOptions options) => Show(owner, options, true, false);
    public string? ShowSelectFolder(IPlatformWindow owner, string title, string? initialDirectory = null) =>
        Show(owner, new(title, initialDirectory), false, true);

    private static string? Show(IPlatformWindow owner, FileDialogOptions options, bool save, bool folder)
    {
        if (!OperatingSystem.IsWindows()) { throw new PlatformNotSupportedException(); }
        ArgumentNullException.ThrowIfNull(options);
        if (owner is not Win32PlatformWindow window) { throw new ArgumentException("Expected a ProjectPD Windows window.", nameof(owner)); }
        nint hwnd = window.Handle;
        Marshal.ThrowExceptionForHR(CoInitializeEx(0, 2));
        IFileDialog? dialog = null;
        IShellItem? start = null;
        IShellItem? result = null;
        try
        {
            var clsid = save ? SaveDialog : OpenDialog;
            var iid = typeof(IFileDialog).GUID;
            Marshal.ThrowExceptionForHR(CoCreateInstance(in clsid, 0, 1, in iid, out dialog));
            dialog.GetOptions(out uint flags);
            flags |= ForceFileSystem | NoChangeDirectory | PathMustExist | DontAddToRecent;
            flags |= folder ? PickFolders : save ? OverwritePrompt : FileMustExist;
            dialog.SetOptions(flags);
            dialog.SetTitle(options.Title);
            if (options.Filters is { Count: > 0 } filters)
            {
                FilterSpec[] specs = filters.Select(filter => new FilterSpec(filter.DisplayName, filter.Pattern)).ToArray();
                dialog.SetFileTypes((uint)specs.Length, specs);
            }
            if (options.DefaultFileName is { Length: > 0 } file) { dialog.SetFileName(file); }
            if (options.DefaultExtension is { Length: > 0 } extension) { dialog.SetDefaultExtension(extension.TrimStart('.')); }

            if (options.InitialDirectory is { Length: > 0 } path && Directory.Exists(path))
            {
                Guid shellItem = typeof(IShellItem).GUID;
                Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, in shellItem, out start));
                dialog.SetFolder(start);
            }
            int status = dialog.Show(hwnd);
            if (status == Cancelled) { return null; }
            Marshal.ThrowExceptionForHR(status);
            dialog.GetResult(out result);
            result.GetDisplayName(0x80058000, out nint text);
            try { return Marshal.PtrToStringUni(text) ?? throw new IOException("The picker returned an empty filesystem path."); }
            finally { Marshal.FreeCoTaskMem(text); }
        }
        finally
        {
            if (result is not null) { Marshal.ReleaseComObject(result); }
            if (start is not null) { Marshal.ReleaseComObject(start); }
            if (dialog is not null) { Marshal.ReleaseComObject(dialog); }
            CoUninitialize();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private readonly struct FilterSpec(string name, string pattern)
    {
        [MarshalAs(UnmanagedType.LPWStr)] internal readonly string Name = name;
        [MarshalAs(UnmanagedType.LPWStr)] internal readonly string Pattern = pattern;
    }

    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileDialog
    {
        [PreserveSig] int Show(nint owner);
        void SetFileTypes(uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] FilterSpec[] specs);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(nint events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder(IShellItem folder);
        void SetFolder(IShellItem folder);
        void GetFolder(out IShellItem folder);
        void GetCurrentSelection(out IShellItem selection);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName(out nint name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem result);
        void AddPlace(IShellItem item, uint location);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(nint context, in Guid handler, in Guid iid, out nint result);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint format, out nint name);
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint coinit);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IFileDialog dialog);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem item);
}
