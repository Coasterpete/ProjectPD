using System.Runtime.ExceptionServices;
using PD.Platform;

namespace PD.Platform.Windows;

internal sealed class WindowsPlatformBackend(
    Func<Win32WindowClass, Win32Dispatcher>? createDispatcher = null) : IPlatformBackend
{
    private enum BackendState
    {
        New,
        Initializing,
        Initialized,
        InitializationFailed,
        Disposing,
        CleanupPending,
        Disposed
    }

    [ThreadStatic]
    private static WindowsPlatformBackend? s_queueOwner;

    private readonly object _initializationGate = new();
    private readonly List<Win32PlatformWindow> _windows = [];
    private volatile Thread? _ownerThread;
    private volatile BackendState _state;
    private Win32WindowClass? _windowClass;
    private Win32Dispatcher? _dispatcher;
    private Exception? _externalCallbackFailure;
    private int _creationDepth;
    private int _callbackDepth;
    private Win32AppearanceService? _appearance;
    internal Win32AppearanceService Appearance
    {
        get { VerifyInitialized(); return _appearance ??= new(VerifyInitialized); }
    }

    internal void RefreshAppearance() => _appearance?.Refresh();

    public IPlatformDispatcher Dispatcher
    {
        get
        {
            VerifyInitialized();
            return _dispatcher!;
        }
    }

    public void Initialize()
    {
        lock (_initializationGate)
        {
            ObjectDisposedException.ThrowIf(_state == BackendState.Disposed, this);
            VerifyAccess();
            if (_state != BackendState.New)
            {
                throw new InvalidOperationException("The backend can be initialized only once.");
            }

            _ownerThread = Thread.CurrentThread;
            _state = BackendState.Initializing;
        }

        try
        {
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("The ProjectPD Windows backend requires Windows.");
            }

            if (s_queueOwner is not null)
            {
                throw new InvalidOperationException("This UI thread already has a Windows platform backend.");
            }

            s_queueOwner = this;
            _windowClass = Win32WindowClass.Register();
            _dispatcher = createDispatcher is null
                ? new Win32Dispatcher(_ownerThread, this)
                : createDispatcher(_windowClass);
            _state = BackendState.Initialized;
        }
        catch (Exception failure)
        {
            Exception? cleanupFailure = ReleaseResources();
            if (cleanupFailure is not null)
            {
                Win32CallbackErrors.AddSecondary(failure, cleanupFailure);
            }

            _state = ReferenceEquals(s_queueOwner, this)
                ? BackendState.CleanupPending
                : BackendState.InitializationFailed;
            throw;
        }
    }

    public IPlatformWindow CreateWindow(WindowOptions options)
    {
        VerifyInitialized();
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.FrameColorScheme)) { throw new ArgumentOutOfRangeException(nameof(options)); }
        Win32PlatformWindow.ValidateOptions(options, this);

        var window = new Win32PlatformWindow(this);
        window.SetOwner(options.Owner as Win32PlatformWindow);
        _windows.Add(window);
        _creationDepth++;
        try
        {
            _windowClass!.CreateWindow(options, window);
            window.FrameColorScheme = options.FrameColorScheme;
            return window;
        }
        catch
        {
            _windows.Remove(window);
            throw;
        }
        finally
        {
            _creationDepth--;
        }
    }

    public void Dispose()
    {
        lock (_initializationGate)
        {
            VerifyAccess();
            if (_state is BackendState.Disposed or BackendState.Disposing)
            {
                return;
            }

            if (_state == BackendState.New)
            {
                _state = BackendState.Disposed;
                return;
            }

            if (_state == BackendState.Initializing || _creationDepth != 0 ||
                (_windowClass is not null && IsInWindowCallback) || _dispatcher?.IsRunActive == true)
            {
                throw new InvalidOperationException("The backend cannot be disposed during initialization, dispatch, window creation, or a window callback.");
            }

            _state = BackendState.Disposing;
        }

        Exception? failure = ReleaseResources();
        _state = ReferenceEquals(s_queueOwner, this) ? BackendState.CleanupPending : BackendState.Disposed;
        ThrowExternalCallbackFailure(failure);
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    internal void VerifyAccess()
    {
        if (_ownerThread is not null && Thread.CurrentThread != _ownerThread)
        {
            throw new InvalidOperationException("Access is limited to the backend UI thread.");
        }
    }

    internal void OnWindowDisposed(Win32PlatformWindow window) => _windows.Remove(window);

    internal void DisposeOwnedWindows(Win32PlatformWindow owner)
    {
        Exception? failure = null;
        foreach (var window in _windows.ToArray())
        {
            if (window.NativeOwner != owner) { continue; }
            try { window.Dispose(); }
            catch (Exception error) { Win32CallbackErrors.Record(ref failure, error); }
        }
        if (failure is not null) { ExceptionDispatchInfo.Throw(failure); }
    }

    internal bool IsInWindowCallback => _callbackDepth != 0 || Win32Window.IsInWindowProcedure;

    // Capture and delivery both run on this backend's UI thread.
    internal void CaptureExternalCallbackFailure(Exception failure) =>
        Win32CallbackErrors.Record(ref _externalCallbackFailure, failure);

    internal void ThrowExternalCallbackFailure(Exception? secondary = null)
    {
        if (_externalCallbackFailure is not { } failure)
        {
            return;
        }

        _externalCallbackFailure = null;
        if (secondary is not null)
        {
            Win32CallbackErrors.AddSecondary(failure, secondary);
        }

        ExceptionDispatchInfo.Throw(failure);
    }

    internal WindowCallbackScope EnterWindowCallback() => new(this);

    private void VerifyInitialized()
    {
        BackendState state = _state;
        ObjectDisposedException.ThrowIf(state == BackendState.Disposed, this);
        VerifyAccess();
        if (state != BackendState.Initialized)
        {
            throw new InvalidOperationException("The backend must be initialized and live.");
        }
    }

    private Exception? ReleaseResources()
    {
        Exception? failure = null;
        if (_dispatcher is not null)
        {
            try
            {
                _dispatcher.Dispose();
                _dispatcher = null;
            }
            catch (Exception exception)
            {
                RecordFailure(exception);
            }
        }

        foreach (Win32PlatformWindow window in _windows.ToArray())
        {
            try
            {
                window.Dispose();
            }
            catch (Exception exception)
            {
                RecordFailure(exception);
            }
        }

        if (_windows.Count == 0 && _windowClass is not null)
        {
            try
            {
                _windowClass.Dispose();
            }
            catch (Exception exception)
            {
                RecordFailure(exception);
            }
            finally
            {
                if (!_windowClass.IsRegistered)
                {
                    _windowClass = null;
                }
            }
        }

        if (_dispatcher is null && _windows.Count == 0 && _windowClass is null && ReferenceEquals(s_queueOwner, this))
        {
            s_queueOwner = null;
        }

        return failure;

        void RecordFailure(Exception exception)
        {
            if (failure is null)
            {
                failure = exception;
            }
            else
            {
                Win32CallbackErrors.AddSecondary(failure, exception);
            }
        }
    }

    internal readonly struct WindowCallbackScope : IDisposable
    {
        private readonly WindowsPlatformBackend _backend;

        internal WindowCallbackScope(WindowsPlatformBackend backend)
        {
            _backend = backend;
            _backend._callbackDepth++;
        }

        public void Dispose() => _backend._callbackDepth--;
    }
}
