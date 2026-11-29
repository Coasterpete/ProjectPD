using PD.Geometry;
using SkiaSharp;

namespace PD.Rendering.Skia;

internal sealed class PathReplayCache : IDisposable
{
    internal const int Capacity = 512;
    private const long Budget = 4 * 1024 * 1024;
    private readonly ReplayResourceCache<Key, SKPath> _paths = new(Capacity, Budget);
    internal ResourceCacheStatistics Statistics => _paths.Statistics;

    internal BorrowedResource<SKPath> Get(Path2D path, DrawingConversion conversion, bool filling)
    {
        var key = new Key(new(path), conversion.Transform, conversion.Origin, filling);
        if (_paths.TryGet(key, out var cached)) { return cached; }

        SKPath result = DrawingReplay.BuildPath(path, conversion, filling);
        // Include a fixed object charge and charge for points, verbs and weights.
        return _paths.Add(key with { Source = key.Source.Weaken() }, result,
            256 + 16L * result.PointCount + 8L * result.VerbCount);
    }

    public void Dispose() => _paths.Dispose();

    private readonly record struct Key(ReplayIdentity<Path2D> Source, DeviceTransform Transform, Point2D Origin, bool Filling);
}
