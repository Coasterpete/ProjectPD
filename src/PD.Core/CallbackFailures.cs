using System.Runtime.ExceptionServices;

namespace PD.Core;

internal static class CallbackFailures
{
    internal static void Record(ref Exception? primary, Exception failure)
    {
        if (primary is null)
        {
            primary = failure;
            return;
        }

        if (ReferenceEquals(primary, failure)) { return; }

        try
        {
            const string key = "PD.Core.SecondaryFailures";
            if (primary.Data[key] is not List<Exception> secondary)
            {
                secondary = [];
                primary.Data[key] = secondary;
            }
            secondary.Add(failure);
        }
        catch { } // A diagnostic failure must not replace the original exception.
    }

    internal static void Throw(Exception? failure)
    {
        if (failure is not null) { ExceptionDispatchInfo.Throw(failure); }
    }
}
