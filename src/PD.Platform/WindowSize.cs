namespace PD.Platform;

/// <summary>Represents a finite, nonnegative size in device-independent logical units.</summary>
public readonly record struct WindowSize
{
    /// <summary>Creates a logical size from its width and height.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is negative or non-finite.</exception>
    public WindowSize(double width, double height)
    {
        if (!double.IsFinite(width) || width < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be finite and nonnegative.");
        }

        if (!double.IsFinite(height) || height < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be finite and nonnegative.");
        }

        Width = width;
        Height = height;
    }

    /// <summary>Gets the logical width.</summary>
    public double Width { get; }

    /// <summary>Gets the logical height.</summary>
    public double Height { get; }
}
