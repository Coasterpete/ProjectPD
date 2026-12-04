using System.Runtime.InteropServices;
using PD.Platform;

namespace PD.Platform.Windows;

internal sealed partial class Win32PlatformWindow
{
    private Win32PlatformWindow? _owner;
    private Win32PlatformWindow? _activeModal;
    private ModalSession? _modal;

    public IPlatformWindow? Owner { get { GetOpenWindow(); return _owner; } }
    internal Win32PlatformWindow? NativeOwner => _owner;

    internal void SetOwner(Win32PlatformWindow? owner) => _owner = owner;

    internal static void ValidateOptions(WindowOptions options, WindowsPlatformBackend backend)
    {
        if (!Enum.IsDefined(options.Chrome)) { throw new ArgumentOutOfRangeException(nameof(options.Chrome)); }
        if (!Enum.IsDefined(options.StartupPlacement) ||
            options.StartupPlacement == WindowStartupPlacement.CenterOwner && options.Owner is null)
        {
            throw new ArgumentException("CenterOwner placement requires an owner.", nameof(options));
        }
        if (options.MinimumClientSize is { } min && (min.Width <= 0 || min.Height <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(options.MinimumClientSize));
        }
        if (options.MaximumClientSize is { } max && (max.Width <= 0 || max.Height <= 0 ||
            options.MinimumClientSize is { } lower && (max.Width < lower.Width || max.Height < lower.Height)))
        {
            throw new ArgumentOutOfRangeException(nameof(options.MaximumClientSize));
        }
        if (options.Owner is not null &&
            (options.Owner is not Win32PlatformWindow owner || owner.Backend != backend || owner._lifetime != WindowLifetime.Open))
        {
            throw new ArgumentException("The owner must be an open window of this backend on its UI thread.", nameof(options));
        }
    }

    public Task ShowDialogAsync()
    {
        Win32Window window = GetOpenWindow();
        if (_lifetime != WindowLifetime.Open || _modal is not null || window.IsVisible ||
            _owner is not { _lifetime: WindowLifetime.Open, _activeModal: null } owner || !owner.IsVisible)
        {
            throw new InvalidOperationException("Modal dialogs need a hidden dialog and a visible owner with no active modal child.");
        }

        nint parent = owner.Handle;
        bool enabled = NativeMethods.IsWindowEnabled(parent) != 0;
        nint focus = NativeMethods.GetFocus();
        var session = new ModalSession(owner, enabled, focus == parent);
        _modal = session;
        owner._activeModal = this;
        using var callbacks = new Win32CallbackErrors.Scope();
        try
        {
            if (enabled)
            {
                NativeMethods.EnableWindow(parent, 0);
                if (owner.IsOpen && NativeMethods.IsWindowEnabled(parent) != 0)
                {
                    throw NativeMethods.Error(nameof(NativeMethods.EnableWindow), Marshal.GetLastPInvokeError());
                }
            }
            Win32CallbackErrors.ThrowPending();
            if (_modal != session || !IsOpen) { return session.Completion.Task; }
            window.Show(ApplyPendingState);
            if (_modal == session && IsOpen)
            {
                nint dialog = Handle;
                NativeMethods.SetActiveWindow(dialog);
                if (_modal == session && IsOpen) { NativeMethods.SetFocus(dialog); }
                Win32CallbackErrors.ThrowPending();
            }
            return session.Completion.Task;
        }
        catch (Exception failure)
        {
            try
            {
                if (IsOpen && window.IsVisible) { window.Hide(); }
            }
            catch (Exception cleanup) { Win32CallbackErrors.AddSecondary(failure, cleanup); }
            try { ReleaseModality(restoreFocus: true); }
            catch (Exception cleanup) { Win32CallbackErrors.AddSecondary(failure, cleanup); }
            throw;
        }
    }

    private void ReleaseModality(bool restoreFocus)
    {
        if (_modal is not { } session) { return; }
        _modal = null;
        Win32PlatformWindow owner = session.Owner;
        if (owner._activeModal == this) { owner._activeModal = null; }
        try
        {
            if (owner._lifetime == WindowLifetime.Open)
            {
                nint hwnd = owner.Handle;
                if (session.OwnerEnabled)
                {
                    NativeMethods.EnableWindow(hwnd, 1);
                    if (restoreFocus && session.OwnerHadFocus && owner._lifetime == WindowLifetime.Open &&
                        owner._activeModal is null && owner.IsVisible && NativeMethods.IsWindowEnabled(hwnd) != 0)
                    {
                        nint focus = NativeMethods.GetFocus();
                        if (focus == 0 || focus == hwnd) { NativeMethods.SetActiveWindow(hwnd); NativeMethods.SetFocus(hwnd); }
                    }
                }
            }
        }
        finally { session.Completion.TrySetResult(); }
    }

    private sealed record ModalSession(Win32PlatformWindow Owner, bool OwnerEnabled, bool OwnerHadFocus)
    {
        internal TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

