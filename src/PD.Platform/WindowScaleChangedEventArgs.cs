namespace PD.Platform;

/// <summary>Contains the previous and new backing pixels per logical unit reported by a window.</summary>
public sealed class WindowScaleChangedEventArgs : EventArgs
{
    public WindowScaleChangedEventArgs(double previousScaleFactor, double newScaleFactor)
    {
        ValidateScaleFactor(previousScaleFactor, nameof(previousScaleFactor));
        ValidateScaleFactor(newScaleFactor, nameof(newScaleFactor));
        PreviousScaleFactor = previousScaleFactor;
        NewScaleFactor = newScaleFactor;
    }

    public double PreviousScaleFactor { get; }

    public double NewScaleFactor { get; }

    private static void ValidateScaleFactor(double scaleFactor, string parameterName)
    {
        if (!double.IsFinite(scaleFactor) || scaleFactor <= 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, scaleFactor, "Scale must be finite and positive.");
        }
    }
}
