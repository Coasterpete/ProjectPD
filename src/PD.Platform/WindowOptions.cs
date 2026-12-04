namespace PD.Platform;

/// <summary>Specifies initial settings for a platform window.</summary>
public sealed class WindowOptions
{
    private readonly string _title = string.Empty;
    private readonly WindowSize _initialClientSize = new(800, 600);

    /// <summary>Gets the initial title, which is empty by default.</summary>
    /// <exception cref="ArgumentNullException">The assigned title is null.</exception>
    public string Title
    {
        get => _title;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _title = value;
        }
    }

    /// <summary>Gets the requested initial logical client size, which defaults to 800 by 600.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An assigned dimension is zero.</exception>
    public WindowSize InitialClientSize
    {
        get => _initialClientSize;
        init
        {
            if (value.Width <= 0 || value.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Initial client dimensions must both be positive.");
            }

            _initialClientSize = value;
        }
    }

    /// <summary>Gets whether interactive resizing is enabled. The default is true.</summary>
    public bool IsResizable { get; init; } = true;
    public WindowChromeMode Chrome { get; init; }
    public WindowSize? MinimumClientSize { get; init; }
    public WindowSize? MaximumClientSize { get; init; }
    public IPlatformWindow? Owner { get; init; }
    public WindowStartupPlacement StartupPlacement { get; init; }
    public WindowIcon? Icon { get; init; }
    public WindowFrameColorScheme FrameColorScheme { get; init; }
}
