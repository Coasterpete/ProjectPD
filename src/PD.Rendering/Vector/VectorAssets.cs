using PD.Geometry;

namespace PD.Rendering.Vector;

public enum VectorFit { Contain, Stretch }
public enum VectorGradientInterpolation { PremultipliedSrgb, StraightSrgb }

public abstract record VectorGeometry
{
    private VectorGeometry() { }

    public sealed record Rectangle(Rect2D Bounds) : VectorGeometry;
    public sealed record RoundedRectangle(RoundedRect2D Shape) : VectorGeometry;
    public sealed record Ellipse(Ellipse2D Shape) : VectorGeometry;
    public sealed record Line(LineSegment2D Shape) : VectorGeometry;
    public sealed record Path(Path2D Shape) : VectorGeometry;
}

public sealed class VectorPaint
{
    public VectorPaint(DrawingBrush brush, Affine2D? brushToLocal = null, double opacity = 1,
        VectorGradientInterpolation interpolation = VectorGradientInterpolation.PremultipliedSrgb)
    {
        ArgumentNullException.ThrowIfNull(brush);
        if (!Enum.IsDefined(interpolation)) { throw new ArgumentOutOfRangeException(nameof(interpolation)); }

        Brush = brush;
        BrushToLocal = brushToLocal ?? Affine2D.Identity;
        Opacity = AssetInput.Opacity(opacity, nameof(opacity));
        Interpolation = interpolation;
    }

    public DrawingBrush Brush { get; }
    public Affine2D BrushToLocal { get; }
    public double Opacity { get; }
    public VectorGradientInterpolation Interpolation { get; }
}

public sealed class VectorClip
{
    public VectorClip(Path2D path, Affine2D? clipToLocal = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        Path = path;
        ClipToLocal = clipToLocal ?? Affine2D.Identity;
    }

    public Path2D Path { get; }
    public Affine2D ClipToLocal { get; }
}

public abstract class VectorNode
{
    private protected VectorNode(Affine2D? transform, double opacity, VectorClip? clip)
    {
        Transform = transform ?? Affine2D.Identity;
        Opacity = AssetInput.Opacity(opacity, nameof(opacity));
        Clip = clip;
    }

    public Affine2D Transform { get; }
    public double Opacity { get; }
    public VectorClip? Clip { get; }
}

public sealed class VectorGroup : VectorNode
{
    public VectorGroup(ReadOnlySpan<VectorNode> children, Affine2D? transform = null, double opacity = 1,
        VectorClip? clip = null) : base(transform, opacity, clip)
    {
        if (children.Length > VectorAsset.MaximumNodes) { throw VectorAsset.Limit("child count"); }
        VectorNode[] snapshot = children.ToArray();
        foreach (VectorNode child in snapshot) { ArgumentNullException.ThrowIfNull(child); }
        Children = Array.AsReadOnly(snapshot);
    }

    public IReadOnlyList<VectorNode> Children { get; }
}

public sealed class VectorShape : VectorNode
{
    public VectorShape(VectorGeometry geometry, VectorPaint? fill = null, VectorPaint? stroke = null,
        StrokeStyle? strokeStyle = null, Affine2D? transform = null, double opacity = 1, VectorClip? clip = null)
        : base(transform, opacity, clip)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        if (geometry is VectorGeometry.Path path) { ArgumentNullException.ThrowIfNull(path.Shape); }
        if ((stroke is null) != (strokeStyle is null))
        {
            throw new ArgumentException("Supply both a stroke paint and a stroke style.", nameof(strokeStyle));
        }

        Geometry = geometry;
        Fill = fill;
        Stroke = stroke;
        StrokeStyle = strokeStyle;
    }

    public VectorGeometry Geometry { get; }
    public VectorPaint? Fill { get; }
    public VectorPaint? Stroke { get; }
    public StrokeStyle? StrokeStyle { get; }
}

public sealed class VectorAsset
{
    internal const int MaximumDepth = 32;
    internal const int MaximumNodes = 8192;
    internal const int MaximumSegments = 65_536;
    internal const int MaximumStops = 256;

    public VectorAsset(Rect2D viewport, VectorGroup root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (viewport.Width <= 0 || viewport.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(viewport), "A vector viewport must have positive dimensions.");
        }
        Viewport = viewport;
        Root = root;

        int nodes = 0, segments = 0;
        Visit(root, 1);

        void Visit(VectorNode node, int depth)
        {
            if (++nodes > MaximumNodes || depth > MaximumDepth) { throw Limit("node count or depth"); }
            if (node.Clip is { } clip) { CountPath(clip.Path); }
            if (node is VectorGroup group)
            {
                foreach (VectorNode child in group.Children) { Visit(child, depth + 1); }
                return;
            }

            var shape = (VectorShape)node;
            if (shape.Geometry is VectorGeometry.Path path) { CountPath(path.Shape); }
            CheckPaint(shape.Fill);
            CheckPaint(shape.Stroke);
        }

        void CountPath(Path2D path)
        {
            foreach (PathContour2D contour in path.Contours)
            {
                if (contour.Segments.Count >= MaximumSegments - segments) { throw Limit("path segments"); }
                segments += contour.Segments.Count + 1;
            }
        }
    }

    public Rect2D Viewport { get; }
    public VectorGroup Root { get; }

    private static void CheckPaint(VectorPaint? paint)
    {
        int count = paint?.Brush switch
        {
            LinearGradientBrush linear => linear.Stops.Count,
            RadialGradientBrush radial => radial.Stops.Count,
            _ => 0
        };
        if (count > MaximumStops) { throw Limit("gradient stops"); }
    }

    internal static AssetException Limit(string limit) => new(AssetFailure.ResourceLimit, $"Vector {limit} exceeds the resource limit.");
}
