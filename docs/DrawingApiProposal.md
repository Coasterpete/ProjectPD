# Portable drawing API

Immediate-style drawing calls record commands and return an immutable command list for replay. A future retained visual tree can cache one list per visual, track its dirty state, and compose ordered lists during a frame. Retained tree identity, child ordering, invalidation, hit testing, and layout are future work above command recording. [Geometry contracts](GeometryArchitectureProposal.md) · [Existing renderer and presentation](RenderingFoundation.md)

## Responsibilities and dependencies

An arrow points from a referencing assembly to a dependency. The CPU exchange and command replay are internal.

```text
PD.Geometry             → .NET base libraries
PD.Rendering            → PD.Geometry
PD.Rendering.Skia       → PD.Rendering, PD.Geometry, SkiaSharp and its native assets
PD.Platform             → .NET base libraries
PD.Platform.Windows     → PD.Platform, PD.Rendering (internal CPU exchange)
PD.Samples.Windowing    → PD.Platform.Windows
PD.Samples.Rendering    → PD.Platform.Windows, PD.Rendering, PD.Rendering.Skia
PD.Tests                → PD.Geometry, PD.Platform, PD.Platform.Windows, PD.Rendering, PD.Rendering.Skia
Portable drawing code   → PD.Rendering and PD.Geometry
```

`PD.Geometry` owns source shapes, curve definitions, and geometry operations. `PD.Rendering` owns portable paint descriptors and ordered drawing, plus the existing internal viewport and pixel exchange. `PD.Rendering.Skia` translates logical draws into Skia objects, owns raster resources, and produces pixels. `PD.Platform.Windows` retains native window, paint, and presentation ownership. The existing rendering sample is the composition root. Other OS adapters can use the same logical drawing and geometry. The application code that describes content can also run without a window. This leaves platform and renderer selection independent. [Platform architecture](PlatformArchitecture.md) · [Windows presentation](WindowsPresentation.md)

## Implemented paint and stroke signatures

The paint and recording listings cover the eight public types introduced by M2.3.1. They omit method bodies and compiler-synthesized members. The positional color record struct adds init-only component properties, a four-component deconstructor, and the compiler's value equality, hashing, and string formatting members.

```csharp
using PD.Geometry;

namespace PD.Rendering;

public readonly record struct ColorRgba32(byte Red, byte Green, byte Blue, byte Alpha = 255);

public abstract class DrawingBrush
{
    internal DrawingBrush();
}

public sealed class SolidBrush : DrawingBrush
{
    public SolidBrush(ColorRgba32 color);
    public ColorRgba32 Color { get; }
}

public enum StrokeCap { Butt = 0, Round = 1, Square = 2 }
public enum StrokeJoin { Miter = 0, Round = 1, Bevel = 2 }

public sealed class StrokeStyle
{
    public StrokeStyle(double width, StrokeCap cap = StrokeCap.Butt,
                       StrokeJoin join = StrokeJoin.Miter, double miterLimit = 4);
    public double Width { get; }
    public StrokeCap Cap { get; }
    public StrokeJoin Join { get; }
    public double MiterLimit { get; }
}
```

### Color and validation

- `ColorRgba32` stores encoded sRGB byte components with straight alpha. Alpha is linear opacity in `[0,255]`. The default value is transparent black. RGB values at alpha zero remain part of the authored color. Convert to premultiplied values for compositing and CPU exchange. The initial CPU reference uses source-over on premultiplied encoded sRGB channels and writes top-down premultiplied BGRA8. AA coverage modulates both source alpha and premultiplied color. The prototype's opaque window clear remains a host rule. [CPU pixel exchange](RenderingFoundation.md#pixel-exchange-and-ownership)
- `StrokeStyle` requires a finite positive logical `Width`, defined cap and join enum values, and a finite `MiterLimit` of at least 1. A miter bevels when the distance from the centerline vertex to the outer tip divided by the half-width exceeds the limit or the miter tip is undefined. `Square` caps extend by half a width along the tangent. `Round` caps use a semicircle of radius half the width. Closed contours use joins at closure. Dashes, hairlines, stroke alignment, independent end caps, gradient hard stops, focal or repeat gradients, brush transforms, image brushes, color management, and resource dictionaries remain open for later design.
- Null reference arguments throw `ArgumentNullException`. Invalid scalar or enum arguments throw `ArgumentOutOfRangeException`. A transform push whose composition overflows binary64 throws `OverflowException`. Renderer precision and resource failures are reported at replay through the existing render-host failure path. Rejected recording calls leave the current list and state unchanged.

## Implemented recording signatures

```csharp
public sealed class DrawingContext
{
    public DrawingContext();

    public void FillRectangle(Rect2D bounds, DrawingBrush brush);
    public void StrokeRectangle(Rect2D bounds, DrawingBrush brush, StrokeStyle style);
    public void FillRoundedRectangle(RoundedRect2D shape, DrawingBrush brush);
    public void StrokeRoundedRectangle(RoundedRect2D shape, DrawingBrush brush, StrokeStyle style);
    public void FillEllipse(Ellipse2D shape, DrawingBrush brush);
    public void StrokeEllipse(Ellipse2D shape, DrawingBrush brush, StrokeStyle style);
    public void DrawLine(LineSegment2D line, DrawingBrush brush, StrokeStyle style);
    public void FillPath(Path2D path, DrawingBrush brush);
    public void StrokePath(Path2D path, DrawingBrush brush, StrokeStyle style);

    public void PushTransform(Affine2D localToParent);
    public void PushClip(Rect2D bounds);
    public void PushClip(Path2D path);
    public void Pop();
    public DrawingCommandList Finish();
}

public sealed class DrawingCommandList
{
    internal DrawingCommandList();
    public int Count { get; }
}
```

`DrawingContext` is mutable, single-use, and confined to its creating thread. Every push saves the previous state on a single LIFO stack. `Pop()` restores the last state. Underflow, `Finish()` with an unbalanced stack, calls on the wrong thread, and calls after a successful `Finish()` throw `InvalidOperationException`. An unsuccessful finish due to unbalanced state leaves the recorder open. A successful finish transfers or copies command storage and yields an immutable managed list, including for an empty recording. `Count` is the recorded operation count including state operations. The list has no public constructor. Replay and command inspection use internal contracts initially. Each replay restores the adapter canvas state on success or failure. Window exposure replays the last immutable snapshot at the current target size and scale.

### Fills, strokes, transforms, and clips

- Draws use call order, with source-over for overlapping operations. Paths use the fill rule stored in `Path2D` for fills and clips. Fill closes open contours virtually. Stroking follows the original open or closed contour. Preserve authored degenerate segments. A move-only or entirely coincident contour and a zero-length `DrawLine` have zero coverage for all cap modes. Coincident endpoints with distinct controls can still form a drawable curve. Zero-width or zero-height rectangular, rounded rectangular, and ellipse bounds have zero coverage for fill and stroke. An open collinear path may still produce a stroke. These rules require explicit translation when interchanging zero-length strokes with formats that give them cap-dependent coverage.
- Stroke construction happens in current local coordinates. Apply the composed affine transform to the resulting shape, including caps and joins. A nonuniform transform can make thickness direction-dependent. A singular forward transform produces zero area for these draws and yields an empty clip when applied to a clip shape. A nearly singular forward transform remains eligible if the adapter meets the conversion requirements. No drawing operation rounds authored coordinates to integers. Explicit snapping, if later approved, adjusts derived device geometry.
- The context starts with an identity local-to-scene transform and no further clip beyond the target viewport. `PushTransform(B)` changes the current map `A` to `B.Then(A)`. A draw is then mapped through the view (designer zoom and pan, if present) and the surface display scale. A clip intersects the current clip using the transform active when pushed. Later transforms do not move the existing clip. A zero-area clip intersects to empty. The viewport bounds constrain all clips. Transform, clip, and pop operations have no standalone coverage.
- Frame clear belongs to the render host and runs before replay over the full backing surface. Onscreen and offscreen callers supply a `PortableFrame` with the list, clear color, and scene-to-viewport transform. Effective display scale remains in `RenderViewport`. The same list can replay with different view transforms and on different targets. [Replay verification](VectorFidelityTestPlan.md#reference-frames)

### Ownership and resource lifetime

Commands retain immutable geometry and paint descriptors by reference or value. They contain no native handles, mutable arrays supplied by callers, OS state, or target-specific caches. Publish a completed list through ordinary managed synchronization and share it for repeated reads or independent replays. Portable geometry, brushes, styles, and lists need no disposal. Native `SKPath`, paint, shader, and surface objects belong to the renderer. Temporary realizations may be released after replay. Future bounded caches can reuse compatible realizations and release native resources on eviction and their appropriate target or renderer teardown. The existing CPU surface still belongs to its offscreen caller or window attachment, is used on its creating thread, and lends pixels synchronously until another draw, replacement, or disposal. [Existing ownership](RenderingFoundation.md#pixel-exchange-and-ownership)

## M2 Phase A gradient signatures

- Gradient descriptors copy their stops and expose a read-only view. At least two strictly increasing finite offsets in `[0,1]` are required. A short or out-of-order span or a coincident gradient axis throws `ArgumentException`. An invalid stop offset or radial radius throws `ArgumentOutOfRangeException`. The radial radius must be finite and positive.
- Evaluate the linear gradient at the projection onto its axis, where start is parameter 0 and end is 1. Evaluate the radial gradient at the distance from its center divided by the radius. Coordinates are local to the draw. The same affine maps apply to the geometry and to the brush. The brush clamps to the first and last stop's colors outside their authored offsets.
- Between stops, separately interpolate opacity and encoded sRGB channels multiplied by the stop opacity. Use the resulting premultiplied color for source-over. Authored RGB is retained at zero alpha and contributes zero premultiplied color. Skia receives opaque channel ramps for premultiplied RGB and opacity, which the CPU shader combines directly before compositing. Opaque gradients need only the RGB ramp. Temporary shaders belong to replay. The surface owns the compiled effect and releases it on disposal. [Skia shader color conventions](https://skia.org/docs/user/sksl/#premultiplied-alpha)

```csharp
public readonly record struct GradientStop
{
    public GradientStop(double offset, ColorRgba32 color);
    public double Offset { get; }
    public ColorRgba32 Color { get; }
}

public sealed class LinearGradientBrush : DrawingBrush
{
    public LinearGradientBrush(Point2D start, Point2D end, ReadOnlySpan<GradientStop> stops);
    public Point2D Start { get; }
    public Point2D End { get; }
    public IReadOnlyList<GradientStop> Stops { get; }
}

public sealed class RadialGradientBrush : DrawingBrush
{
    public RadialGradientBrush(Point2D center, double radius, ReadOnlySpan<GradientStop> stops);
    public Point2D Center { get; }
    public double Radius { get; }
    public IReadOnlyList<GradientStop> Stops { get; }
}
```

## M2 Phase C asset drawing

The existing recorder accepts immutable captured layouts, raster images, and editable vector assets through `DrawText`, two `DrawImage` overloads, and `DrawVectorAsset`. Text measurement comes from the shaped layout. Raster source coordinates address oriented image pixels. Text origins and asset destinations use logical geometry. The existing transform and clip states apply during replay. [Phase C API signatures and ownership](PhaseCAssets.md)

## Prototype migration

| M2.2 source | M2.3.1 compatibility mapping |
| --- | --- |
| `PrototypeColor` | `ColorRgba32` plus `SolidBrush` where a paint is required. Preserve all four bytes. |
| `PrototypePoint` | `Point2D` by exact binary32-to-binary64 widening. |
| `PrototypeRect` | `Rect2D` by widening components. Use `RoundedRect2D` with equal radii and `Ellipse2D` with the original bounds. |
| `PrototypeCommand` | Portable draw and state operations. A line becomes `DrawLine`. Quadratic, cubic, and conic strokes become one open `PathContour2D` each and a `StrokePath` with the same controls, weight, width, and butt cap. |
| `PrototypeScene` | A frozen `DrawingCommandList` plus the existing clear color at the internal frame boundary. The diagnostic view uses identity before display scaling. |

1. M2.3.1 uses the original fixture and both variants as the migration input. Tests check every translated command against the original types, order, coordinates, colors, stroke widths, and exact promoted `MathF.Sqrt(0.5f)` weight. A separate fixture uses a double-precision quarter circle. [M2.3.1 verification](VectorFidelityTestPlan.md#m231-verification)
2. The adapter translates and caches the portable list per immutable prototype snapshot. The legacy surface call and internal portable offscreen overload share one replay path. The offscreen overload takes a command list, a clear color, a viewport, and an optional view transform. Replay uses native primitives and path verbs and restores matrix and clipping state after success or failure. A failed replay revokes pixel borrowing until a later draw completes. [Conversion verification](VectorFidelityTestPlan.md#geometry-error-budget)
3. M2 Phase A passes the portable frame through the CPU surface, sample, and native attachment. It retains the original fixture types and data for regression comparison. Paint still uses the existing allocation, scheduling, stale-frame checks, GDI transfer, and bounded restore follow-up. [Native attachment](WindowsPresentation.md#attachment-and-paint)

## M2.3.1 implementation scope

M2.3.1 implemented the geometry, solid paint, and recording declarations and the compatibility replay. Phase A adds the gradient types and the native portable frame boundary. Arcs, splines, reusable mathematics, and broader resource and styling work remain future phases. [Fidelity acceptance](VectorFidelityTestPlan.md#acceptance-and-evidence) · [Windows follow-up register](WindowsPresentation.md#m22-follow-up-register)
