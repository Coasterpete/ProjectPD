namespace PD.Rendering;

/// <summary>An opaque CPU renderer selected by the application and consumed by a presentation host.</summary>
public sealed class CpuRenderer
{
    internal CpuRenderer(ICpuRenderer implementation)
    {
        ArgumentNullException.ThrowIfNull(implementation);
        Implementation = implementation;
    }

    internal ICpuRenderer Implementation { get; }
}
