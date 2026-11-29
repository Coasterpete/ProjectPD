using System.Runtime.InteropServices;

namespace PD.Platform.Windows;

internal static class Win32DpiAwareness
{
    internal static readonly nint PerMonitorV2 = -4;

    internal static T RunPerMonitorV2<T>(Func<T> operation)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 15063))
        {
            throw new PlatformNotSupportedException("ProjectPD windows require Per-Monitor V2 DPI awareness (Windows 10 version 1703 or later).");
        }

        nint current = NativeMethods.GetThreadDpiAwarenessContext();
        if (current != 0 && NativeMethods.AreDpiAwarenessContextsEqual(current, PerMonitorV2) != 0)
        {
            return operation();
        }

        nint previous = NativeMethods.SetThreadDpiAwarenessContext(PerMonitorV2);
        if (previous == 0)
        {
            throw new PlatformNotSupportedException("Per-Monitor V2 DPI awareness is unavailable for this thread.",
                NativeMethods.Error(nameof(NativeMethods.SetThreadDpiAwarenessContext), Marshal.GetLastPInvokeError()));
        }

        Exception? failure = null;
        try
        {
            return operation();
        }
        catch (Exception exception)
        {
            failure = exception;
            throw;
        }
        finally
        {
            if (NativeMethods.SetThreadDpiAwarenessContext(previous) == 0)
            {
                var restoreFailure = NativeMethods.Error("SetThreadDpiAwarenessContext (restore)", Marshal.GetLastPInvokeError());
                if (failure is null)
                {
                    throw restoreFailure;
                }

                Win32CallbackErrors.AddSecondary(failure, restoreFailure);
            }
        }
    }
}
