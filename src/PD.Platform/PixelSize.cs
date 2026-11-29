namespace PD.Platform;

/// <summary>Represents a size in backing pixels, with nonnegative integer dimensions.</summary>
public readonly record struct PixelSize
{
    /// <summary>Creates a pixel size from its width and height.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A dimension is negative.</exception>
    public PixelSize(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        Width = width;
        Height = height;
    }

    /// <summary>Gets the width in pixels.</summary>
    public int Width { get; }

    /// <summary>Gets the height in pixels.</summary>
    public int Height { get; }
}
