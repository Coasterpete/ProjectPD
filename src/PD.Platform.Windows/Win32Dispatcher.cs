using System.Runtime.InteropServices;
using static PD.Platform.Windows.NativeConstants;
using static PD.Platform.Windows.NativeTypes;

namespace PD.Platform.Windows;

internal sealed class Win32Dispatcher(Thread ownerThread, WindowsPlatformBackend backend) : IPlatformDispatcher
{
    private enum DispatcherState
    {
        Ready,
        Running,
        StopRequestedBeforeRun,
        StopRequestedDuringRun,
        Stopped,
        Disposed
    }

    private readonly object _gate = new();
    private readonly Queue<Action> _callbacks = new();
    private readonly EventWaitHandle _wakeEvent = new(false, EventResetMode.AutoReset);
    private DispatcherState _state;

    internal bool IsRunActive
    {
        get
        {
            lock (_gate)
            {
                return _state is DispatcherState.Running or DispatcherState.StopRequestedDuringRun;
            }
        }
    }

    public bool CheckAccess()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_state == DispatcherState.Disposed, this);
            return Thread.CurrentThread == ownerThread;
        }
    }

    public void Post(Action callback)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_state == DispatcherState.Disposed, this);
            ArgumentNullException.ThrowIfNull(callback);
            if (_state is not (DispatcherState.Ready or DispatcherState.Running))
            {
                throw new InvalidOperationException("The dispatcher is stopping or has stopped.");
            }

            if (_callbacks.Count == 0)
            {
                Wake();
            }

            _callbacks.Enqueue(callback);
        }
    }

    public void RequestStop()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_state == DispatcherState.Disposed, this);
            if (_state is DispatcherState.Ready or DispatcherState.Running)
            {
                Wake();
                _state = _state == DispatcherState.Ready
                    ? DispatcherState.StopRequestedBeforeRun
                    : DispatcherState.StopRequestedDuringRun;
                _callbacks.Clear();
            }
        }
    }

    public void Run()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_state == DispatcherState.Disposed, this);
            VerifyAccess();
            if (backend.IsInWindowCallback)
            {
                throw new InvalidOperationException("The dispatcher cannot run from an active window callback.");
            }

            if (_state is not (DispatcherState.Ready or DispatcherState.StopRequestedBeforeRun))
            {
                throw new InvalidOperationException("The dispatcher can run only once.");
            }

            _state = _state == DispatcherState.Ready
                ? DispatcherState.Running
                : DispatcherState.StopRequestedDuringRun;
        }

        try
        {
            backend.ThrowExternalCallbackFailure();
            while (IsRunning())
            {
                bool processedMessage = ProcessMessage();
                Action? callback;
                lock (_gate)
                {
                    if (_state != DispatcherState.Running)
                    {
                        break;
                    }

                    // Dequeuing is the callback's start for shutdown purposes.
                    _callbacks.TryDequeue(out callback);
                }

                if (callback is not null)
                {
                    callback();
                    backend.ThrowExternalCallbackFailure();
                }
                else if (!processedMessage)
                {
                    WaitForWorkOrMessage();
                }
            }
        }
        catch (Exception failure)
        {
            backend.ThrowExternalCallbackFailure(failure);
            throw;
        }
        finally
        {
            lock (_gate)
            {
                _state = DispatcherState.Stopped;
                _callbacks.Clear();
            }
        }
    }

    internal void Dispose()
    {
        VerifyAccess();
        lock (_gate)
        {
            if (_state == DispatcherState.Disposed)
            {
                return;
            }

            if (_state is DispatcherState.Running or DispatcherState.StopRequestedDuringRun)
            {
                throw new InvalidOperationException("The dispatcher cannot be disposed while Run is active.");
            }

            _callbacks.Clear();
            _wakeEvent.Dispose();
            _state = DispatcherState.Disposed;
        }
    }

    private void VerifyAccess()
    {
        if (Thread.CurrentThread != ownerThread)
        {
            throw new InvalidOperationException("Access is limited to the dispatcher UI thread.");
        }
    }

    private bool IsRunning()
    {
        lock (_gate)
        {
            return _state == DispatcherState.Running;
        }
    }

    private void Wake()
    {
        if (!_wakeEvent.Set())
        {
            throw new InvalidOperationException("The dispatcher wake event could not be signaled.");
        }
    }

    private bool ProcessMessage()
    {
        using var errors = new Win32CallbackErrors.Scope();
        int retrieved = NativeMethods.PeekMessageW(out Message message, 0, 0, 0, PmRemove);
        Win32CallbackErrors.ThrowPending();
        if (retrieved == 0)
        {
            return false;
        }

        if (message.Id == WmQuit)
        {
            RequestStop();
        }
        else
        {
            NativeMethods.TranslateMessage(in message);
            NativeMethods.DispatchMessageW(in message);
            Win32CallbackErrors.ThrowPending();
        }

        return true;
    }

    private void WaitForWorkOrMessage()
    {
        using var errors = new Win32CallbackErrors.Scope();
        // Run remains active throughout the wait, so disposal cannot close this handle.
        nint handle = _wakeEvent.SafeWaitHandle.DangerousGetHandle();
        uint result = NativeMethods.MsgWaitForMultipleObjectsEx(1, in handle, Infinite, QsAllInput, MwmoInputAvailable);
        Exception? failure = result switch
        {
            WaitObject0 or WaitObject0 + 1 => null,
            WaitFailed => NativeMethods.Error(nameof(NativeMethods.MsgWaitForMultipleObjectsEx), Marshal.GetLastPInvokeError()),
            _ => new InvalidOperationException($"The dispatcher wait returned unexpected result 0x{result:X8}.")
        };
        Win32CallbackErrors.ThrowPending(failure);
    }
}
