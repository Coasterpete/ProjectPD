using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed class Win32WindowClass : IDisposable
{
    private readonly Thread _ownerThread = Thread.CurrentThread;
    private readonly List<Win32Window> _unreturnedWindows = [];
    private bool _registered;
    private bool _disposing;
    private int _creationDepth;

    private Win32WindowClass(nint instance)
    {
        Instance = instance;
        Name = $"ProjectPD.Window.{Guid.NewGuid():N}";
    }

    internal string Name { get; }
    internal nint Instance { get; }
    internal bool IsRegistered => _registered;

    internal static unsafe Win32WindowClass Register()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Native ProjectPD windows require Windows.");
        }

        nint instance = NativeMethods.GetModuleHandleW(null);
        if (instance == 0)
        {
            throw NativeMethods.Error(nameof(NativeMethods.GetModuleHandleW), Marshal.GetLastPInvokeError());
        }

        var registration = new Win32WindowClass(instance);
        fixed (char* name = registration.Name)
        {
            var windowClass = new WndClassEx
            {
                Size = (uint)sizeof(WndClassEx),
                WindowProcedure = Win32Window.ProcedureAddress,
                Instance = instance,
                ClassName = (nint)name
            };

            if (NativeMethods.RegisterClassExW(in windowClass) == 0)
            {
                throw NativeMethods.Error(nameof(NativeMethods.RegisterClassExW), Marshal.GetLastPInvokeError());
            }
        }

        registration._registered = true;
        return registration;
    }

    internal Win32Window CreateWindow(WindowOptions options, Win32PlatformWindow? contract = null)
    {
        VerifyAccess();
        ObjectDisposedException.ThrowIf(!_registered, this);
        if (_disposing)
        {
            throw new InvalidOperationException("The window class is being disposed.");
        }

        ArgumentNullException.ThrowIfNull(options);
        var window = new Win32Window(this);
        _unreturnedWindows.Add(window);
        _creationDepth++;
        bool returned = false;
        try
        {
            try
            {
                window.Create(options);
                contract?.Attach(window);
            }
            catch (Exception creationFailure)
            {
                try
                {
                    window.Dispose();
                }
                catch (Exception cleanupFailure)
                {
                    Win32CallbackErrors.AddSecondary(creationFailure, cleanupFailure);
                }

                throw;
            }

            returned = true;
            return window;
        }
        finally
        {
            _creationDepth--;
            if (returned || !window.HasNativeWindow)
            {
                _unreturnedWindows.Remove(window);
            }
        }
    }

    internal void VerifyAccess()
    {
        if (Thread.CurrentThread != _ownerThread)
        {
            throw new InvalidOperationException("Access is limited to the thread that registered the window class.");
        }
    }

    public void Dispose()
    {
        VerifyAccess();
        if (!_registered || _disposing)
        {
            return;
        }

        if (_creationDepth != 0)
        {
            throw new InvalidOperationException("The window class cannot be disposed during window creation.");
        }

        _disposing = true;
        try
        {
            Exception? failure = null;
            // A failed rollback leaves its window here so the registration owner can retry destruction.
            foreach (Win32Window window in _unreturnedWindows.ToArray())
            {
                try
                {
                    window.Dispose();
                }
                catch (Exception exception)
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
                finally
                {
                    if (!window.HasNativeWindow)
                    {
                        _unreturnedWindows.Remove(window);
                    }
                }
            }

            if (_unreturnedWindows.Count == 0)
            {
                if (NativeMethods.UnregisterClassW(Name, Instance) != 0)
                {
                    _registered = false;
                }
                else
                {
                    var nativeFailure = NativeMethods.Error(nameof(NativeMethods.UnregisterClassW), Marshal.GetLastPInvokeError());
                    if (failure is null)
                    {
                        failure = nativeFailure;
                    }
                    else
                    {
                        Win32CallbackErrors.AddSecondary(failure, nativeFailure);
                    }
                }
            }

            if (failure is not null)
            {
                ExceptionDispatchInfo.Throw(failure);
            }
        }
        finally
        {
            _disposing = false;
        }
    }
}
