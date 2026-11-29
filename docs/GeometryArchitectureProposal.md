# M2.3.1 portable geometry

`PD.Geometry` implements ProjectPD's two-dimensional geometry contracts as a standalone `net10.0` assembly using .NET base libraries. `PD.Rendering` and the Skia adapter use these contracts. Future designer tools, native documents, and generated C# can use the same authoritative geometry. A neutral library remains an option for reusable mathematical kernels after the proposed M2.4 review. [Drawing API and dependencies](DrawingApiProposal.md#responsibilities-and-dependencies) · [Proposed mathematics review](QuantumDynamixLibMathematicsReviewProposal.md)

The listings under Initial value types and Initial mathematical paths cover the 16 types introduced by M2.3.1. The record structs also expose the C# compiler's value equality, hashing, and string formatting members. The listings omit implementation bodies and generated members.

## Coordinates and values

- Geometry uses Cartesian coordinates in its local space. The drawing convention is X right, Y down, and positive angles clockwise on screen. A top-level viewport has its origin at the upper left. One drawing unit is one logical unit at identity, with one backing pixel per logical unit at 100% display scale. Geometry carries no DPI or zoom. Coordinates may be negative and fractional. Angles are radians.
- Use IEEE 754 binary64 (`double`) for points, dimensions, matrix coefficients, angles, and curve data. `System.Numerics.Vector2` and `Matrix3x2` use `float` and are unsuitable as authoritative storage. Portable code keeps double values through construction, editing, and drawing recording. An adapter narrows only its derived data. Subpixel differences below the representable spacing of an authored double cannot be recovered. High magnitudes, cancellation, ill-conditioned transforms, and rational denominators require explicit handling at conversion time. [Fidelity and conversion](VectorFidelityTestPlan.md)
- The value types compare stored values exactly and treat signed zeros as equal. Equality and hashing perform no tolerance checks. Path, contour, and segment objects use reference identity. Comparing authored definitions for serialization or regression tests walks their type tags, values, order, and closure explicitly. Geometric equivalence within a tolerance will be a separate operation if needed. Durable IDs and serialized output must be independent of runtime hash codes.

## Initial value types

```csharp
namespace PD.Geometry;

public readonly record struct Point2D
{
    public Point2D(double x, double y);
    public double X { get; }
    public double Y { get; }
    public static Point2D operator +(Point2D point, Vector2D offset);
    public static Point2D operator -(Point2D point, Vector2D offset);
    public static Vector2D operator -(Point2D end, Point2D start);
}

public readonly record struct Vector2D
{
    public Vector2D(double x, double y);
    public double X { get; }
    public double Y { get; }
    public static Vector2D operator +(Vector2D first, Vector2D second);
    public static Vector2D operator -(Vector2D first, Vector2D second);
    public static Vector2D operator *(Vector2D vector, double scale);
}

public readonly record struct Size2D
{
    public Size2D(double width, double height);
    public double Width { get; }
    public double Height { get; }
}

public readonly record struct Rect2D
{
    public Rect2D(double x, double y, double width, double height);
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public double Right { get; }
    public double Bottom { get; }
}

public readonly record struct Affine2D
{
    public Affine2D(double m11, double m12, double m21, double m22,
                    double offsetX, double offsetY);
    public double M11 { get; }
    public double M12 { get; }
    public double M21 { get; }
    public double M22 { get; }
    public double OffsetX { get; }
    public double OffsetY { get; }
    public static Affine2D Identity { get; }
    public static Affine2D CreateTranslation(double x, double y);
    public static Affine2D CreateScale(double x, double y);
    public static Affine2D CreateRotation(double radians);
    public Affine2D Then(Affine2D next);
    public Point2D Transform(Point2D point);
    public Vector2D Transform(Vector2D vector);
    public bool TryInvert(out Affine2D inverse);
}

public readonly record struct LineSegment2D
{
    public LineSegment2D(Point2D start, Point2D end);
    public Point2D Start { get; }
    public Point2D End { get; }
}

public readonly record struct RoundedRect2D
{
    public RoundedRect2D(Rect2D bounds, Size2D cornerRadii);
    public Rect2D Bounds { get; }
    public Size2D CornerRadii { get; }
}

public readonly record struct Ellipse2D
{
    public Ellipse2D(Rect2D bounds);
    public Rect2D Bounds { get; }
}
```

An ellipse is axis-aligned in its local bounds. Equal extents describe a circle. A rounded rectangle uses one pair of radii for all four corners. Each radius must fit within half the corresponding extent. Either radius being zero gives square corners while preserving the supplied pair. A polyline is a contour of line segments. `Size2D` and `Rect2D` describe drawing geometry. Platform client size and backing pixel size stay in `PD.Platform` with their existing measurement contracts.

### Affine convention

Use column vectors with `x' = M11*x + M12*y + OffsetX` and `y' = M21*x + M22*y + OffsetY`. Vectors omit offsets. `first.Then(next)` applies `first` and then `next`, so its matrix is `next × first`. A scale of `(2,3)` followed by a translation of `(10,20)` maps `(1,2)` to `(12,26)`. Rotation uses the linear rows `(cos θ, −sin θ)` and `(sin θ, cos θ)`, so positive π/2 maps `(1,0)` toward `(0,1)`. Reflections and singular transforms are valid forward maps. `default(Affine2D)` maps all points to the origin. Start a drawing context with `Affine2D.Identity`.

`TryInvert` returns `false` and writes `default` for singular maps, for a reciprocal 2-norm condition at or below `2^-40` for the linear part, or when an inverse coefficient rounds to a nonfinite value. The implementation normalizes the coefficients by a power of two and compares the scaled determinant and squared Frobenius norm using exact binary arithmetic. For singular values `s ≥ t`, their ratio `r = t/s` satisfies `|det| / ||A||²_F = r / (1 + r²)`. This relation gives the condition check without a floating-point determinant or singular value calculation. Forward point/vector operations and composition round each result to binary64 after evaluating the affine sum. They throw `OverflowException` when it rounds outside the finite range. An editor still needs to check the accuracy of the inverse for its active view. [Numerical verification](VectorFidelityTestPlan.md#m231-verification)

### Validation and degeneracy

Reject nonfinite scalars, negative sizes, invalid radii, and nonfinite derived rectangle edges with `ArgumentOutOfRangeException`. `Right` is `X + Width` and `Bottom` is `Y + Height`, computed in double. A positive extent can be smaller than the absolute coordinate's representable spacing. The extent stays authoritative and an adapter can use a local origin before deriving edges. Zero sizes, coincident endpoints, and repeated points are valid source data. Defaults of the other geometry value types are valid zero values. Drawing defines visible coverage for degenerate values and transformed shapes. [Drawing semantics](DrawingApiProposal.md#fills-strokes-transforms-and-clips)

## Initial mathematical paths

```csharp
public enum FillRule { NonZero = 0, EvenOdd = 1 }

public abstract class PathSegment2D
{
    internal PathSegment2D();
    public abstract Point2D End { get; }
}

public sealed class LinePathSegment2D : PathSegment2D
{
    public LinePathSegment2D(Point2D end);
    public override Point2D End { get; }
}

public sealed class QuadraticBezierSegment2D : PathSegment2D
{
    public QuadraticBezierSegment2D(Point2D control, Point2D end);
    public Point2D Control { get; }
    public override Point2D End { get; }
}

public sealed class CubicBezierSegment2D : PathSegment2D
{
    public CubicBezierSegment2D(Point2D control1, Point2D control2, Point2D end);
    public Point2D Control1 { get; }
    public Point2D Control2 { get; }
    public override Point2D End { get; }
}

public sealed class RationalQuadraticBezierSegment2D : PathSegment2D
{
    public RationalQuadraticBezierSegment2D(Point2D control, Point2D end, double weight);
    public Point2D Control { get; }
    public override Point2D End { get; }
    public double Weight { get; }
}

public sealed class PathContour2D
{
    public PathContour2D(Point2D start, ReadOnlySpan<PathSegment2D> segments, bool isClosed = false);
    public Point2D Start { get; }
    public IReadOnlyList<PathSegment2D> Segments { get; }
    public bool IsClosed { get; }
}

public sealed class Path2D
{
    public Path2D(ReadOnlySpan<PathContour2D> contours, FillRule fillRule = FillRule.NonZero);
    public IReadOnlyList<PathContour2D> Contours { get; }
    public FillRule FillRule { get; }
}
```

- A segment starts at the previous segment's end or at the contour start. Continuity of position is implicit. Adjacent tangents may differ, and disconnected geometry starts another contour. Segment and contour order are preserved. Empty paths and move-only contours are valid. Constructors copy the arrays supplied through spans and expose read-only views. Null entries throw `ArgumentException` and undefined fill rules throw `ArgumentOutOfRangeException`.
- The four initial segment types use a local parameter `t` in `[0,1]`. The rational quadratic uses endpoint weights of `1` and a finite, strictly positive middle weight. With quadratic Bernstein basis functions `b0`, `b1`, `b2`, its position is `(b0*start + b1*weight*control + b2*end) / (b0 + b1*weight + b2)`, evaluated componentwise. Retain the segment family and the exact stored weight even at weight `1`. A closed contour stores its closure flag and has an implicit closing line if its endpoint differs from its start. A path's fill rule describes all contours together. `EvenOdd` uses crossing parity, and `NonZero` uses signed winding, so an oppositely wound inner contour can form a hole. Filling an open contour uses a virtual closing line. A stroke of that same contour has open ends. [Drawing fill and stroke rules](DrawingApiProposal.md#fills-strokes-transforms-and-clips)
- Tight curve bounds, conservative culling bounds, and ink bounds are separate concepts. Reserve the general bounds query APIs. A primitive's local rectangle is available now. Future tight path bounds include extrema and closing segments. Control hulls of polynomial curves and positive-weight spans can provide conservative bounds. Ink bounds also include stroke caps and joins, transforms, and relevant clipping. Raster damage additionally allows for the AA filter footprint. [Bounds verification](VectorFidelityTestPlan.md#geometry-and-coverage-fixtures)

## Spline and arc extensibility

Add immutable, typed definitions within `PD.Geometry` as families are approved. A segment can own a complete span or reference an immutable mathematical curve and a domain interval. The first four segment classes remain valid as new types are added. The nonpublic base constructor keeps construction and validation under ProjectPD control. Consumers of paths must account for future segment families. Format versions or adapter errors can identify a family they cannot consume. A future path constructor or factory must check the exact continuity contract for curve-evaluated endpoints. Endpoint agreement beyond representational rounding needs an explicit joining segment or a new contour, never a renderer-dependent snap.

| Future family | Authoritative data to retain |
| --- | --- |
| Circular and elliptical arcs | A center, positive radii, axis rotation, start angle, and signed sweep identify the mathematical arc, including its direction and angular interval. Preserve SVG arc semantics on import, with endpoint and sweep choices carried through conversion within the chosen numeric policy. Arc contour closure remains independent. |
| B-splines and NURBS | Ordered control points and knots, degree, active parameter domain, periodicity and seam convention, and ordered weights for NURBS. Retain knot multiplicities and original parameters. Treat geometric closure, periodic continuation, and the path's closing line as distinct properties. |
| Catmull–Rom | Ordered control points, parameterization or times, endpoint and tangent convention, and open, closed, or periodic policy. Keep this data when using equivalent cubic spans for rendering. |
| General rational curves | Preserve full weights, domain, and family even when an adapter can normalize or reparameterize the curve for rendering. Validate denominators and singularities according to the approved curve family. |

Each adapter converts from the immutable source. The existing Skia path builder can receive lines, polynomial Béziers, and the initial rational quadratic. Split future elliptical arcs into bounded rational-quadratic spans when a direct verb lacks the necessary transform or endpoint semantics. For splines, derive spans over the original knots and use a bounded approximation for unsupported families. Derived paths, polylines, and caches are disposable rendering data. [SkiaSharp path builder](https://github.com/mono/SkiaSharp/blob/v4.158.0/binding/SkiaSharp/SKPathBuilder.cs) · [Device-space error budget](VectorFidelityTestPlan.md#geometry-error-budget)

## Interoperability and implementation boundary

SVG path commands support lines, polynomial Béziers, elliptical arcs, and contour closure. Export other families through a future bounded conversion under an SVG-specific tolerance. Native documents retain the original definitions. Visual editing retains control points, weights, knots, and shape parameters. Future bitmap-to-vector tracing will produce editable definitions for the same tooling. Deterministic C# generation uses canonical ordering and round-trip invariant numeric literals through the public API shared with handwritten code. SVG tooling, tracing, designer editing, document serialization, and code generation require their own milestones. [SVG path commands](https://www.w3.org/TR/SVG2/paths.html) · [Vector geometry requirements](VectorGeometryRequirements.md)

M2.3.1 implements the value types and four initial path segment types above. Arc and spline APIs, evaluation algorithms, Boolean operations, hit testing, general bounds APIs, and shared mathematics remain future decisions. [Implementation scope](DrawingApiProposal.md#m231-implementation-scope)
