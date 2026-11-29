using System.Runtime.ExceptionServices;

namespace PD.Platform.Windows;

internal static class Win32CallbackErrors
{
    internal const string SecondaryFailuresKey = "PD.Platform.Windows.SecondaryFailures";

    [ThreadStatic]
    private static Exception? s_pending;

    [ThreadStatic]
    private static bool s_hasScope;

    internal static bool HasPending => s_pending is not null;

    internal static void Capture(Exception failure, WindowsPlatformBackend? backend = null)
    {
        if (s_hasScope)
        {
            Record(ref s_pending, failure);
        }
        else
        {
            backend?.CaptureExternalCallbackFailure(failure);
        }
    }

    internal static void Record(ref Exception? pending, Exception failure)
    {
        if (pending is null)
        {
            pending = failure;
        }
        else
        {
            AddSecondary(pending, failure);
        }
    }

    internal static void AddSecondary(Exception primary, Exception secondary)
    {
        if (ReferenceEquals(primary, secondary))
        {
            return;
        }

        // Exception.Data can be overridden or read-only. Failure reporting must preserve the primary
        // exception even if it cannot annotate that exception.
        try
        {
            if (primary.Data[SecondaryFailuresKey] is not List<Exception> failures)
            {
                failures = [];
                primary.Data[SecondaryFailuresKey] = failures;
            }

            failures.Add(secondary);
        }
        catch (Exception)
        {
        }
    }

    internal static void ThrowPending(Exception? secondary = null)
    {
        Exception? primary = s_pending;
        s_pending = null;
        if (primary is not null)
        {
            if (secondary is not null)
            {
                AddSecondary(primary, secondary);
            }

            ExceptionDispatchInfo.Throw(primary);
        }

        if (secondary is not null)
        {
            ExceptionDispatchInfo.Throw(secondary);
        }
    }

    // A native call can enter a window procedure, which can in turn issue another native call.
    // Save the enclosing call's failures until this call's boundary has reported its own.
    internal readonly struct Scope : IDisposable
    {
        private readonly bool _hasEnclosingScope;
        private readonly Exception? _enclosingFailure;

        public Scope()
        {
            _hasEnclosingScope = s_hasScope;
            _enclosingFailure = s_pending;
            s_hasScope = true;
            s_pending = null;
        }

        public void Dispose()
        {
            Exception? unreported = s_pending;
            s_pending = _enclosingFailure;
            s_hasScope = _hasEnclosingScope;
            if (_hasEnclosingScope && unreported is not null)
            {
                Record(ref s_pending, unreported);
            }
        }
    }
}
