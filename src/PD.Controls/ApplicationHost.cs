using System.Text.Json;
using PD.Core;
using PD.Input;
using PD.Platform;
using PD.Rendering;
using PD.Themes;

namespace PD.Controls;

public enum ApplicationShutdownMode { OnLastWindowClosed, OnMainWindowClosed, Explicit }
public enum WindowCaptionAction { Minimize, ToggleMaximize, Close }
public delegate IDisposable ApplicationWindowPresenter(IPlatformWindow window, VisualTree tree,
    InputManager input, CpuRenderer renderer, ColorRgba32 clearColor);

public sealed record ApplicationHostOptions(ControlTextServices TextServices, ColorRgba32 ClearColor)
{
    public ControlTheme? Theme { get; init; } = ReferenceControlThemes.Light;
    public bool MotionEnabled { get; init; } = true;
    public ResourceDictionary Resources { get; init; } = ResourceDictionary.Empty;
    public Func<IPlatformWindow, ITextClipboard?>? GetClipboard { get; init; }
    public ApplicationShutdownMode ShutdownMode { get; init; }
    public string? PreferencesPath { get; init; }
}

public sealed record ApplicationDiagnostic(string Code, string Message, Exception? Exception = null);

public sealed class ApplicationPreferences
{
    private const int MaximumBytes = 1024 * 1024;
    private readonly string _path;

    internal ApplicationPreferences(string path) => _path = Path.GetFullPath(path);

    public JsonElement Read()
    {
        if (!File.Exists(_path)) { return JsonSerializer.SerializeToElement(new Dictionary<string, string>()); }
        using var input = File.OpenRead(_path);
        if (input.Length > MaximumBytes) { throw new IOException("The preferences exceed 1 MiB."); }
        using var document = JsonDocument.Parse(input);
        if (document.RootElement.GetProperty("version").GetInt32() != 1 ||
            document.RootElement.GetProperty("values").ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected a version 1 preferences object.");
        }
        return document.RootElement.GetProperty("values").Clone();
    }

    public void Write(JsonElement values)
    {
        if (values.ValueKind != JsonValueKind.Object) { throw new ArgumentException("Provide a JSON object.", nameof(values)); }
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new { version = 1, values });
        if (bytes.Length > MaximumBytes) { throw new IOException("The preferences exceed 1 MiB."); }
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string staging = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(staging, FileMode.CreateNew))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(staging, _path, overwrite: true);
        }
        finally { if (File.Exists(staging)) { File.Delete(staging); } }
    }
}

public sealed class ApplicationHost : IDisposable
{
    private readonly IPlatformBackend _backend;
    private readonly CpuRenderer _renderer;
    private readonly ApplicationWindowPresenter _present;
    private readonly ApplicationHostOptions _options;
    private readonly List<ApplicationWindow> _windows = [];
    private readonly DispatcherRegistry<ShortcutGesture, ShortcutBinding> _shortcuts;
    private ApplicationWindow? _mainWindow;
    private bool _running;
    private bool _ran;
    private bool _disposing;
    private bool _disposed;
    private bool _closing;
    private bool _stopping;

    public ApplicationHost(IPlatformBackend backend, CpuRenderer renderer, AssetServices assets,
        ApplicationWindowPresenter present, ApplicationHostOptions options)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _present = present ?? throw new ArgumentNullException(nameof(present));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        Assets = assets ?? throw new ArgumentNullException(nameof(assets));
        ArgumentNullException.ThrowIfNull(options.TextServices);
        ArgumentNullException.ThrowIfNull(options.Resources);
        if (!Enum.IsDefined(options.ShutdownMode)) { throw new ArgumentOutOfRangeException(nameof(options)); }
        Preferences = options.PreferencesPath is { } path ? new(path) : null;
        try
        {
            backend.Initialize();
            Dispatcher = backend.Dispatcher;
            Commands = new(Dispatcher);
            _shortcuts = new(Dispatcher);
            Animations = new(Dispatcher) { MotionEnabled = _options.MotionEnabled };
        }
        catch (Exception error)
        {
            try { backend.Dispose(); }
            catch (Exception cleanup) { CallbackFailures.Record(ref error!, cleanup); }
            throw;
        }
    }

    public IPlatformDispatcher Dispatcher { get; }
    public AssetServices Assets { get; }
    public ResourceDictionary Resources => _options.Resources;
    public CommandRegistry Commands { get; }
    public AnimationScheduler Animations { get; }
    public ApplicationPreferences? Preferences { get; }
    public IReadOnlyList<ApplicationWindow> Windows { get { VerifyAccess(); return _windows.ToArray(); } }
    public ApplicationWindow? MainWindow
    {
        get { VerifyAccess(); return _mainWindow; }
        set
        {
            VerifyLive();
            if (value is not null && (!_windows.Contains(value) || value.Owner is not null))
            {
                throw new ArgumentException("The main window must be an independent window of this host.", nameof(value));
            }
            _mainWindow = value;
        }
    }

    public event Action<ApplicationDiagnostic>? Diagnostic;

    public ApplicationWindow CreateWindow(WindowOptions settings, Action<ApplicationWindow> initialize,
        ApplicationWindow? owner = null, bool modal = false)
    {
        VerifyLive();
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(initialize);
        if (_closing || _stopping || settings.Owner is not null || modal && owner is null ||
            owner is not null && !_windows.Contains(owner))
        {
            throw new InvalidOperationException("Create hosted windows with an open owner from the same host.");
        }
        var creation = new WindowOptions
        {
            Title = settings.Title, InitialClientSize = settings.InitialClientSize,
            IsResizable = settings.IsResizable, Chrome = settings.Chrome, Owner = owner?.Window,
            MinimumClientSize = settings.MinimumClientSize, MaximumClientSize = settings.MaximumClientSize,
            StartupPlacement = settings.StartupPlacement, Icon = settings.Icon
        };
        IPlatformWindow native = _backend.CreateWindow(creation);
        ApplicationWindow? window = null;
        try
        {
            var root = new ControlRoot
            {
                TextServices = _options.TextServices, Clipboard = _options.GetClipboard?.Invoke(native),
                IsModalShortcutScope = modal,
                ApplicationShortcut = gesture => _shortcuts.TryGet(gesture, out var binding) ? binding : null
            };
            Styling.SetTheme(root, _options.Theme);
            Styling.SetResources(root, Resources);
            window = new(this, native, root, owner, modal, settings.IsResizable);
            _windows.Add(window);
            initialize(window);
            window.Connect(_present, _renderer, _options.ClearColor);
            return window;
        }
        catch (Exception error)
        {
            try
            {
                if (window is not null) { window.Dispose(); }
                else { native.Dispose(); }
            }
            catch (Exception cleanup) { CallbackFailures.Record(ref error!, cleanup); }
            Diagnostic?.Invoke(new("window.initialize", error.Message, error));
            throw;
        }
    }

    public IDisposable RegisterShortcut(ShortcutBinding binding)
    {
        VerifyLive();
        return _shortcuts.Add(ControlRoot.ValidateShortcut(binding), binding);
    }

    public void Run()
    {
        VerifyLive();
        if (_ran) { throw new InvalidOperationException("The application can only run once."); }
        _ran = _running = true;
        try { if (!_stopping) { Dispatcher.Run(); } }
        finally
        {
            _running = false;
            if (_disposing) { DisposeBackend(); }
        }
    }

    public bool RequestShutdown()
    {
        VerifyAccess();
        if (_stopping || _disposed) { return true; }
        if (_closing) { return false; }
        _closing = true;
        try
        {
            while (_windows.Count > 0)
            {
                ApplicationWindow window = _windows[^1];
                window.Close();
                if (_windows.Contains(window)) { return false; }
            }
            Stop();
            return true;
        }
        finally { _closing = false; }
    }

    public void Dispose()
    {
        VerifyAccess();
        if (_disposed || _disposing) { return; }
        _disposing = true;
        Exception? failure = null;
        foreach (ApplicationWindow window in _windows.ToArray().Reverse())
        {
            try { window.Dispose(); }
            catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        }
        try { Stop(); }
        catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        if (!_running)
        {
            try { DisposeBackend(); }
            catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        }
        CallbackFailures.Throw(failure);
    }

    internal void WindowClosed(ApplicationWindow window)
    {
        bool wasMain = _mainWindow == window;
        if (wasMain) { _mainWindow = null; }
        if (!_windows.Remove(window) || _closing || _disposing) { return; }
        if (_options.ShutdownMode == ApplicationShutdownMode.OnLastWindowClosed && _windows.Count == 0) { Stop(); }
        if (_options.ShutdownMode == ApplicationShutdownMode.OnMainWindowClosed && wasMain)
        {
            if (_windows.Count == 0) { Stop(); }
            else { Dispatcher.Post(() => _ = RequestShutdown()); }
        }
    }

    internal void Report(CommandFailedEventArgs failure) =>
        Diagnostic?.Invoke(new($"command.{failure.Stage}", failure.Exception.Message, failure.Exception));

    internal void VerifyAccess()
    {
        if (!Dispatcher.CheckAccess()) { throw new InvalidOperationException("Use the application dispatcher."); }
    }

    private void VerifyLive()
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposing || _disposed, this);
    }

    private void Stop()
    {
        if (_stopping) { return; }
        _stopping = true;
        Dispatcher.RequestStop();
    }

    private void DisposeBackend()
    {
        if (_disposed) { return; }
        _disposed = true;
        Exception? failure = null;
        try { Animations.Dispose(); }
        catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        try { Commands.Dispose(); _shortcuts.Dispose(); }
        catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        try { _backend.Dispose(); }
        catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        CallbackFailures.Throw(failure);
    }
}

public sealed class ApplicationWindow : IDisposable
{
    private readonly ApplicationHost _host;
    private readonly bool _modal;
    private readonly bool _resizable;
    private readonly List<IDisposable> _lifetimes = [];
    private readonly Dictionary<WindowCaptionAction, IControlCommand> _captions = [];
    private VisualTree? _tree;
    private InputManager? _input;
    private IDisposable? _presentation;
    private bool _closed;

    internal ApplicationWindow(ApplicationHost host, IPlatformWindow window, ControlRoot root,
        ApplicationWindow? owner, bool modal, bool resizable)
    {
        (_host, Window, Root, Owner, _modal, _resizable) = (host, window, root, owner, modal, resizable);
        Window.Closed += Closed;
        Root.CommandFailed += CommandFailed;
    }

    public IPlatformWindow Window { get; }
    public ControlRoot Root { get; }
    public ApplicationWindow? Owner { get; }

    public void Own(IDisposable lifetime)
    {
        VerifyLive();
        ArgumentNullException.ThrowIfNull(lifetime);
        _lifetimes.Add(lifetime);
    }

    public IControlCommand GetCaptionCommand(WindowCaptionAction action)
    {
        VerifyLive();
        if (!Enum.IsDefined(action)) { throw new ArgumentOutOfRangeException(nameof(action)); }
        if (!_captions.TryGetValue(action, out var command))
        {
            command = new DelegateCommand(_ =>
            {
                switch (action)
                {
                    case WindowCaptionAction.Minimize: Window.State = WindowState.Minimized; break;
                    case WindowCaptionAction.ToggleMaximize:
                        Window.State = Window.State == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                        break;
                    case WindowCaptionAction.Close: Close(); break;
                }
            }, _ => !_closed && (action != WindowCaptionAction.ToggleMaximize || _resizable));
            _captions.Add(action, command);
        }
        return command;
    }

    public void Show()
    {
        VerifyConnected();
        if (_modal) { throw new InvalidOperationException("Use ShowDialogAsync for this window."); }
        Window.IsVisible = true;
    }

    public Task ShowDialogAsync()
    {
        VerifyConnected();
        if (!_modal || Window is not IPlatformOwnedWindow owned)
        {
            throw new InvalidOperationException("This window does not support application modality.");
        }
        return owned.ShowDialogAsync();
    }

    public void Close() { VerifyLive(); Window.Close(); }
    public void Dispose() => Release();

    internal void Connect(ApplicationWindowPresenter present, CpuRenderer renderer, ColorRgba32 clearColor)
    {
        VerifyLive();
        if (_tree is not null) { throw new InvalidOperationException("The window is already connected."); }
        _tree = new(_host.Dispatcher);
        _tree.Root = Root;
        _input = new(_tree);
        _presentation = present(Window, _tree, _input, renderer, clearColor);
        if (Window is IPlatformWindowActivity activity)
        {
            activity.PresentationActivityChanged += ActivityChanged;
            ActivityChanged(activity, EventArgs.Empty);
        }
    }

    private void ActivityChanged(object? sender, EventArgs args)
    {
        if (_tree is not null && sender is IPlatformWindowActivity activity)
        {
            _host.Animations.SetSuspended(_tree, !activity.IsPresentationActive);
        }
    }

    private void Closed(object? sender, EventArgs args) => Release();
    private void CommandFailed(object? sender, CommandFailedEventArgs args) => _host.Report(args);

    private void Release()
    {
        _host.VerifyAccess();
        if (_closed) { return; }
        _closed = true;
        Window.Closed -= Closed;
        Root.CommandFailed -= CommandFailed;
        Root.ApplicationShortcut = null;
        if (Window is IPlatformWindowActivity activity) { activity.PresentationActivityChanged -= ActivityChanged; }
        Exception? failure = null;
        for (int index = _lifetimes.Count - 1; index >= 0; index--) { ReleaseOne(_lifetimes[index].Dispose); }
        _lifetimes.Clear();
        if (_presentation is not null) { ReleaseOne(_presentation.Dispose); }
        if (_input is not null) { ReleaseOne(_input.Dispose); }
        if (_tree is not null)
        {
            ReleaseOne(_tree.Dispose);
            ReleaseOne(() => _host.Animations.SetSuspended(_tree, false));
        }
        ReleaseOne(Window.Dispose);
        ReleaseOne(() => _host.WindowClosed(this));
        CallbackFailures.Throw(failure);

        void ReleaseOne(Action release)
        {
            try { release(); }
            catch (Exception error) { CallbackFailures.Record(ref failure, error); }
        }
    }

    private void VerifyLive() { _host.VerifyAccess(); ObjectDisposedException.ThrowIf(_closed, this); }
    private void VerifyConnected()
    {
        VerifyLive();
        if (_presentation is null) { throw new InvalidOperationException("The window has not completed initialization."); }
    }
}
