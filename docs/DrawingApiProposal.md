# M2.3 portable drawing API proposal

Use immediate-style drawing calls to record commands and return an immutable command list for replay. Immediate raster execution alone couples control drawing to a live target and makes replay for exposure, new scale, and offscreen previews harder. A command-list-only authoring API exposes command construction and state bookkeeping to every caller. The combined approach gives control authors a small drawing surface and lets a future retained visual tree cache a list per visual, track its own dirty state, and compose ordered lists during a frame. Retained tree identity, child ordering, invalidation, hit testing, and layout stay above command recording. [Geometry contracts](GeometryArchitectureProposal.md) · [Existing renderer and presentation](RenderingFoundation.md)

## Responsibilities and dependencies

An arrow points from a referencing assembly to a dependency. The geometry project and the public contracts below are proposed. The existing CPU exchange continues to be internal.

```text
PD.Geometry             → .NET base libraries
PD.Rendering            → PD.Geometry
PD.Rendering.Skia       → PD.Rendering, PD.Geometry, SkiaSharp and its native assets
PD.Platform             → .NET base libraries
PD.Platform.Windows     → PD.Platform, PD.Rendering (internal CPU exchange)
Windows composition root → PD.Platform.Windows, PD.Rendering, PD.Rendering.Skia
Portable drawing code   → PD.Rendering and PD.Geometry
```

`PD.Geometry` owns source shapes, curve definitions, and geometry operations. `PD.Rendering` owns portable paint descriptors and ordered drawing, plus the existing internal viewport and pixel exchange. `PD.Rendering.Skia` translates logical draws into Skia objects, owns raster resources, and produces pixels. `PD.Platform.Windows` retains native window, paint, and presentation ownership. The existing rendering sample is the composition root. Other OS adapters can use the same logical drawing and geometry. The application code that describes content can also run without a window. This leaves platform and renderer selection independent. [Platform architecture](PlatformArchitecture.md) · [Windows presentation](WindowsPresentation.md)

## Exact proposed paint and stroke signatures

The following listings omit method bodies and compiler-synthesized members. They include gradient contracts for review. The first implementation slice can use solid brushes and add gradients as a separate increment.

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

### Color, gradients, and validation

- `ColorRgba32` stores encoded sRGB byte components with straight alpha. Alpha is linear opacity in `[0,255]`. The default value is transparent black. RGB values at alpha zero remain part of the authored color. Convert to premultiplied values for compositing and CPU exchange. The initial CPU reference uses source-over on premultiplied encoded sRGB channels and writes top-down premultiplied BGRA8. AA coverage modulates both source alpha and premultiplied color. The prototype's opaque window clear remains a host rule. [CPU pixel exchange](RenderingFoundation.md#pixel-exchange-and-ownership)
- Gradient coordinates are local drawing coordinates and use the same transforms as the shape. A linear gradient uses projection onto the start-to-end axis. A centered radial gradient uses distance from its center divided by radius. Nonuniform affine transforms can produce an elliptical radial gradient in device coordinates. Require finite offsets in `[0,1]`, at least two stops in strictly increasing order, distinct linear endpoints, and a finite positive radial radius. Copy stop inputs and expose a read-only view in the supplied order. Clamp outside the first and last stop. Interpolate alpha and premultiplied encoded sRGB components linearly between stops. Confirm the adapter's native interpolation agrees using translucent stops. If it differs, the adapter needs a matching realization before the gradient increment is accepted. Source descriptors continue to store straight alpha.
- `StrokeStyle` requires a finite positive logical `Width`, defined cap and join enum values, and a finite `MiterLimit` of at least 1. A miter bevels when the distance from the centerline vertex to the outer tip divided by the half-width exceeds the limit or the miter tip is undefined. `Square` caps extend by half a width along the tangent. `Round` caps use a semicircle of radius half the width. Closed contours use joins at closure. Dashes, hairlines, stroke alignment, independent end caps, gradient hard stops, focal or repeat gradients, brush transforms, image brushes, color management, and resource dictionaries remain open for later design.
- Null reference arguments throw `ArgumentNullException`. Invalid scalar or enum arguments throw `ArgumentOutOfRangeException`. A too-short or out-of-order stop span throws `ArgumentException`. A coincident gradient axis throws `ArgumentException`. Renderer precision and resource failures are reported at replay through the existing render-host failure path. Rejected recording calls leave the current list and state unchanged.

## Exact proposed recording signatures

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
- Frame clear belongs to the render host and runs before replay over the full backing surface. Onscreen and offscreen callers provide their initial viewport independently of the drawing list. A future internal frame can pair the list with a clear color and a scene-to-viewport view transform, leaving effective display scale in `RenderViewport`. The same list can replay with different view transforms and on different targets. [Replay verification](VectorFidelityTestPlan.md#reference-frames)

### Ownership and resource lifetime

Commands retain immutable geometry and paint descriptors by reference or value. They contain no native handles, mutable arrays supplied by callers, OS state, or target-specific caches. Publish a completed list through ordinary managed synchronization and share it for repeated reads or independent replays. Portable geometry, brushes, styles, and lists need no disposal. Native `SKPath`, paint, shader, and surface objects belong to the renderer. Temporary realizations may be released after replay. Future bounded caches can reuse compatible realizations and release native resources on eviction and their appropriate target or renderer teardown. The existing CPU surface still belongs to its offscreen caller or window attachment, is used on its creating thread, and lends pixels synchronously until another draw, replacement, or disposal. [Existing ownership](RenderingFoundation.md#pixel-exchange-and-ownership)

## Prototype migration

| M2.2 source | Proposed destination |
| --- | --- |
| `PrototypeColor` | `ColorRgba32` plus `SolidBrush` where a paint is required. Preserve all four bytes. |
| `PrototypePoint` | `Point2D` by exact binary32-to-binary64 widening. |
| `PrototypeRect` | `Rect2D` by widening components. Use `RoundedRect2D` with equal radii and `Ellipse2D` with the original bounds. |
| `PrototypeCommand` | Portable draw and state operations. A line becomes `DrawLine`. Quadratic, cubic, and conic strokes become one open `PathContour2D` each and a `StrokePath` with the same controls, weight, width, and butt cap. |
| `PrototypeScene` | A frozen `DrawingCommandList` plus the existing clear color at the internal frame boundary. The diagnostic view uses identity before display scaling. |

1. Keep the original authored fixture and both color variants as the migration input. Preserve the exact promoted `MathF.Sqrt(0.5f)` weight in the migrated fixture and use an independently authored double-precision quarter circle for numerical verification. Preserve the original draw order, clear, fractional coordinates, and translucent overlap. Keep all 169 existing test cases and their assertions active, including native tests. [M2.2 diagnostic and verification](WindowsPresentation.md#verification)
2. Add an internal translation from the existing prototype scene to portable commands. Let both the old surface entry point and the new offscreen entry point use one replay implementation on the existing Skia CPU surface. Map primitive commands to native draw verbs and map line, quadratic, cubic, and supported conic paths with `MoveTo`, `LineTo`, `QuadTo`, `CubicTo`, `ConicTo`, and `Close` as appropriate. Set winding explicitly. Replay transform/clip pushes and restores with the same semantics as recording. Use the old entry point for all original tests and verify the portable list directly offscreen. Use the fidelity policy to select float conversions. [Pinned SkiaSharp path builder](https://github.com/mono/SkiaSharp/blob/v4.158.0/binding/SkiaSharp/SKPathBuilder.cs) · [Conversion verification](VectorFidelityTestPlan.md#geometry-error-budget)
3. After offscreen parity, move the sample composition and the internal surface and attachment seam to the portable frame in an approved increment. Translate the legacy fixture once per snapshot at its compatibility boundary. Keep the same Skia surface allocation, paint scheduling, stale-frame checks, GDI pixel transfer, and bounded restore follow-up. Retire transitional prototype contracts only after consumers and tests exercise the permanent seam with at least the existing assertions and fixture behavior. The composition root constructs the selected renderer. Portable drawing authors reference `PD.Rendering` and `PD.Geometry` alone.

## Smallest implementation after approval

Approve the `PD.Geometry` boundary, the geometry and recording signatures, validation, and the fidelity budget first. The smallest useful slice adds the proposed geometry values and four segment definitions, solid color and stroke descriptors, and primitive and path drawing with transform and clip recording. Convert the existing fixture and replay offscreen through one Skia CPU draw path. Verify logical and device-space behavior, original fixture parity, and the full baseline. Keep the native seam in place during this first check. Stage gradient realization and native seam migration as subsequent approved increments. Advance arcs, splines, reusable mathematics, and broader resource or styling work through separate review. [Fidelity acceptance](VectorFidelityTestPlan.md#acceptance-and-evidence) · [Windows follow-up register](WindowsPresentation.md#m22-follow-up-register)
