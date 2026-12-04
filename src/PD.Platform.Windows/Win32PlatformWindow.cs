using PD.Input;
using PD.Platform;
using PD.Core;
using PD.Rendering;

namespace PD.Platform.Windows;

internal sealed partial class Win32PlatformWindow(WindowsPlatformBackend backend) : IPlatformOwnedWindow, IPlatformWindowActivity,
    IPlatformWindowFrameAppearance, IPlatformWindowPlacement
{
    private enum WindowLifetime
    {
        Unattached,
        Open,
        Closing,
        Destroying,
        Closed,
        Disposed
    }

    private Win32Window? _window;
    private WindowsPlatformBackend Backend => backend;
    private WindowLifetime _lifetime;
    private (WindowSize LogicalSize, PixelSize PixelSize, double ScaleFactor) _clientGeometry;
    private WindowState? _hiddenStateRequest;
    private bool _disposeRequested;
    private EventHandler<WindowSizeChangedEventArgs>? _sizeChanged;
    private EventHandler<WindowScaleChangedEventArgs>? _scaleChanged;
    private EventHandler<WindowClosingEventArgs>? _closing;
    private EventHandler? _closed;
    private bool _presentationActive;
    public event EventHandler? PresentationActivityChanged;
    public bool IsPresentationActive { get { backend.VerifyAccess(); return _presentationActive; } }

    internal void ObservePresentationActivity()
    {
        if (!IsOpen) { return; }
        bool active = _window!.IsVisible && _window.GetState() != WindowState.Minimized;
        if (active == _presentationActive) { return; }
        _presentationActive = active;
        using var callback = backend.EnterWindowCallback();
        PresentationActivityChanged?.Invoke(this, EventArgs.Empty);
    }

    internal nint Handle => GetOpenWindow().Handle;
    internal nint ClipboardHandle
    {
        get { backend.VerifyAccess(); return IsOpen ? Handle : 0; }
    }
    private bool IsOpen => _lifetime is WindowLifetime.Open or WindowLifetime.Closing;

    public string Title
    {
        get => GetOpenWindow().GetTitle();
        set
        {
            Win32Window window = GetOpenWindow();
            ArgumentNullException.ThrowIfNull(value);
            window.SetTitle(value);
        }
    }

    public WindowSize ClientSize
    {
        get
        {
            GetOpenWindow();
            return _clientGeometry.LogicalSize;
        }
    }

    public PixelSize ClientSizeInPixels
    {
        get
        {
            GetOpenWindow();
            return _clientGeometry.PixelSize;
        }
    }

    public double ScaleFactor
    {
        get
        {
            GetOpenWindow();
            return _clientGeometry.ScaleFactor;
        }
    }

    public bool IsVisible
    {
        get => GetOpenWindow().IsVisible;
        set
        {
            Win32Window window = GetOpenWindow();
            if (!value)
            {
                if (_modal is not null) { throw new InvalidOperationException("Close the modal dialog to dismiss it."); }
                window.Hide();
                return;
            }

            window.Show(ApplyPendingState);
        }
    }

    public WindowState State
    {
        get => GetOpenWindow().GetState();
        set
        {
            Win32Window window = GetOpenWindow();
            if (value is not (WindowState.Normal or WindowState.Minimized or WindowState.Maximized))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The window state is undefined.");
            }

            if (window.IsVisible)
            {
                _hiddenStateRequest = null;
                window.SetState(value);
            }
            else
            {
                _hiddenStateRequest = value;
            }
        }
    }

    public event EventHandler<WindowSizeChangedEventArgs>? SizeChanged
    {
        add
        {
            GetOpenWindow();
            _sizeChanged += value;
        }
        remove
        {
            VerifyNotDisposed();
            _sizeChanged -= value;
        }
    }

    public event EventHandler<WindowScaleChangedEventArgs>? ScaleChanged
    {
        add
        {
            GetOpenWindow();
            _scaleChanged += value;
        }
        remove
        {
            VerifyNotDisposed();
            _scaleChanged -= value;
        }
    }

    public event EventHandler<WindowClosingEventArgs>? Closing
    {
        add
        {
            GetOpenWindow();
            _closing += value;
        }
        remove
        {
            VerifyNotDisposed();
            _closing -= value;
        }
    }

    public event EventHandler? Closed
    {
        add
        {
            GetOpenWindow();
            _closed += value;
        }
        remove
        {
            VerifyNotDisposed();
            _closed -= value;
        }
    }

    public void Close()
    {
        VerifyNotDisposed();
        OnNativeCloseRequested();
    }

    public void Dispose()
    {
        backend.VerifyAccess();
        if (_lifetime == WindowLifetime.Disposed)
        {
            return;
        }

        _disposeRequested = true;
        if (_lifetime is WindowLifetime.Open or WindowLifetime.Closing)
        {
            Destroy();
        }
        else if (_lifetime == WindowLifetime.Closed)
        {
            FinishDisposal();
        }
    }

    internal IWindowRenderAttachment AttachRendering(ICpuRenderer renderer, PortableFrame frame) =>
        GetOpenWindow().AttachRendering(renderer, frame);

    internal IDisposable AttachRetained(VisualTree tree, ICpuRenderer renderer, ColorRgba32 clearColor,
        InputManager? input = null, bool enableAccessibility = false)
    {
        Win32Window window = GetOpenWindow();
        if (!ReferenceEquals(tree.Dispatcher, backend.Dispatcher))
        {
            throw new ArgumentException("The window and tree must belong to the same dispatcher.", nameof(tree));
        }

        var source = new RetainedFrameSource(tree, clearColor, input, enableAccessibility);
        source.Attach(window, renderer);
        return source;
    }

    internal void Attach(Win32Window window)
    {
        PixelSize pixels = window.GetClientSizeInNativePixels();
        double scale = window.ScaleFactor;
        _clientGeometry = (Win32DisplayScaling.ToLogicalSize(pixels, scale), pixels, scale);
        _window = window;
        window.AttachContract(this, backend);
        _lifetime = WindowLifetime.Open;
    }

    internal void OnNativeGeometryChanged(PixelSize pixels, double scale)
    {
        if (!IsOpen)
        {
            return;
        }

        WindowSize logicalSize = Win32DisplayScaling.ToLogicalSize(pixels, scale);
        var previous = _clientGeometry;
        _clientGeometry = (logicalSize, pixels, scale);

        if (previous.ScaleFactor != scale && _scaleChanged is { } scaleChanged)
        {
            using var callback = backend.EnterWindowCallback();
            try
            {
                scaleChanged.Invoke(this, new WindowScaleChangedEventArgs(previous.ScaleFactor, scale));
            }
            catch (Exception failure)
            {
                Win32CallbackErrors.Capture(failure, backend);
            }
        }

        if (IsOpen && previous.LogicalSize != logicalSize && _sizeChanged is { } sizeChanged)
        {
            using var callback = backend.EnterWindowCallback();
            try
            {
                sizeChanged.Invoke(this, new WindowSizeChangedEventArgs(previous.LogicalSize, logicalSize));
            }
            catch (Exception failure)
            {
                Win32CallbackErrors.Capture(failure, backend);
            }
        }
    }

    internal void OnNativeCloseRequested()
    {
        if (_lifetime != WindowLifetime.Open)
        {
            return;
        }

        _lifetime = WindowLifetime.Closing;
        try
        {
            var args = new WindowClosingEventArgs();
            if (_closing is not null)
            {
                using var callback = backend.EnterWindowCallback();
                _closing.Invoke(this, args);
            }

            if (_lifetime == WindowLifetime.Closing && !args.Cancel)
            {
                Destroy();
            }
        }
        finally
        {
            if (_lifetime == WindowLifetime.Closing)
            {
                _lifetime = WindowLifetime.Open;
            }
        }
    }

    internal void OnNativeDestroying() => _lifetime = WindowLifetime.Destroying;

    internal void OnNativeClosed()
    {
        _presentationActive = false;
        _lifetime = WindowLifetime.Closed;
        try
        {
            try { ReleaseModality(restoreFocus: true); }
            catch (Exception failure) { Win32CallbackErrors.Capture(failure, backend); }
            if (_closed is { } closed)
            {
                using var callback = backend.EnterWindowCallback();
                foreach (EventHandler handler in closed.GetInvocationList())
                {
                    try
                    {
                        handler(this, EventArgs.Empty);
                    }
                    catch (Exception failure)
                    {
                        Win32CallbackErrors.Capture(failure, backend);
                    }
                }
            }
        }
        finally
        {
            if (_disposeRequested && _lifetime == WindowLifetime.Closed)
            {
                FinishDisposal();
            }
        }
    }

    private void ApplyPendingState()
    {
        if (_hiddenStateRequest is WindowState pending && IsOpen && _window!.IsVisible)
        {
            _hiddenStateRequest = null;
            _window.SetState(pending);
        }
    }

    private void Destroy()
    {
        WindowLifetime previous = _lifetime;
        _lifetime = WindowLifetime.Destroying;
        try
        {
            Exception? failure = null;
            try { backend.DisposeOwnedWindows(this); }
            catch (Exception error) { Win32CallbackErrors.Record(ref failure, error); }
            try { _window!.Dispose(); }
            catch (Exception error) { Win32CallbackErrors.Record(ref failure, error); }
            CallbackFailures.Throw(failure);
        }
        finally
        {
            if (_lifetime == WindowLifetime.Destroying)
            {
                // A failed native destruction did not deliver WM_NCDESTROY.
                _lifetime = previous;
            }
        }
    }

    private void FinishDisposal()
    {
        _lifetime = WindowLifetime.Disposed;
        _window = null;
        _hiddenStateRequest = null;
        _sizeChanged = null;
        _scaleChanged = null;
        _closing = null;
        _closed = null;
        backend.OnWindowDisposed(this);
    }

    private Win32Window GetOpenWindow()
    {
        VerifyNotDisposed();
        if (!IsOpen)
        {
            throw new InvalidOperationException("The window is closed or is being destroyed.");
        }

        return _window!;
    }

    private void VerifyNotDisposed()
    {
        backend.VerifyAccess();
        ObjectDisposedException.ThrowIf(_lifetime == WindowLifetime.Disposed, this);
    }
}
