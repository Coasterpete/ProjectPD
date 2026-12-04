namespace PD.Platform;

public enum WindowStartupPlacement { Default, CenterOwner, CenterScreen }

public sealed class WindowIcon
{
    private readonly byte[] _pixels;

    public WindowIcon(PixelSize size, ReadOnlySpan<byte> premultipliedBgra)
    {
        if (size.Width is < 1 or > 256 || size.Height is < 1 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Icon dimensions must be between 1 and 256 pixels.");
        }
        if (premultipliedBgra.Length != size.Width * size.Height * 4)
        {
            throw new ArgumentException("Provide a tightly packed, top-down BGRA icon.", nameof(premultipliedBgra));
        }
        for (int i = 0; i < premultipliedBgra.Length; i += 4)
        {
            byte alpha = premultipliedBgra[i + 3];
            if (premultipliedBgra[i] > alpha || premultipliedBgra[i + 1] > alpha || premultipliedBgra[i + 2] > alpha)
            {
                throw new ArgumentException("Color channels must be premultiplied by alpha.", nameof(premultipliedBgra));
            }
        }
        Size = size;
        _pixels = premultipliedBgra.ToArray();
    }

    public PixelSize Size { get; }
    public void CopyPixelsTo(Span<byte> destination) => _pixels.AsSpan().CopyTo(destination);
}

public interface IPlatformWindowActivity : IPlatformWindow
{
    bool IsPresentationActive { get; }
    event EventHandler? PresentationActivityChanged;
}
