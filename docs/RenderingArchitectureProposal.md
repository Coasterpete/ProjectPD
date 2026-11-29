# M2.1 rendering architecture proposal

The owner approved the Skia CPU and Win32 GDI architecture for M2.2. The implementation uses the internal exchange below, an expanded reduced fixture, `PD.Samples.Rendering` as the composition root, and a direct test reference to the Skia adapter. The following proposal records the M2.1 design and original scope. [Implemented contracts and dependencies](RenderingFoundation.md#projects-and-internal-contracts) · [Windows paint lifecycle](WindowsPresentation.md)

For the M2.3 owner decision, review `PD.Geometry` as the home of double-precision mathematical definitions, `PD.Rendering` as the owner of portable drawing and immutable lists, and the adapter as the boundary for native path conversion. The proposed signatures supersede the illustrative portable API in this historical proposal. The M2.2 CPU exchange and Win32 presenter are the migration baseline. [Geometry proposal](GeometryArchitectureProposal.md) · [Drawing API and dependency graph](DrawingApiProposal.md) · [Device-space fidelity](VectorFidelityTestPlan.md)

**Recommendation for owner review.** Use SkiaSharp CPU rasterization for a bounded Windows prototype. Keep the pixel surface reusable offscreen and transfer the completed opaque client image through Win32 GDI. The prototype would test the boundary between drawing and presentation on Windows x64 and x86. See the [backend evaluation](RenderingBackendEvaluation.md) for package evidence, alternatives, costs, and the full diagnostic scene.

## Responsibilities and dependency directions

| Layer | Responsibility |
| --- | --- |
| Mathematical geometry | ProjectPD owns editable primitives, mathematical curves, compound paths, fill rules, bounds, stroke geometry, Boolean operations, clipping geometry, and hit tests. Geometry is authoritative for documents and generated source. |
| Logical drawing | ProjectPD owns ordered drawing operations in logical coordinates, including transforms, clipping, fill, stroke, image drawing, and eventually positioned text. Controls and the designer share their drawing semantics. |
| Drawing resources | Portable descriptors carry colors, brush coordinates and stops, image asset references, font requests, and stroke properties. Backends may realize these as native resources with independent cache lifetimes. |
| Geometry conversion | Derive adapter paths or meshes from mathematical geometry within a device-space error budget. Reuse portable conversion where it gives consistent results. The original mathematical definition remains the editing, serialization, and code-generation input. |
| CPU and GPU rasterization | Render coverage, sample assets, and composite into a pixel surface or texture. Each backend owns its rasterization machinery, derived caches, and device resources. |
| Native presentation | The OS adapter obtains a paint DC, compositor buffer, or native window surface and presents a completed frame. Platform-specific objects remain in platform integration code. |
| Surface lifetime | A window attachment controls frame admission, target recreation, and ordered release. An offscreen caller owns and releases its target independently of any window. |

In the proposed dependency graph, an arrow points from the referencing assembly to its dependency.

```text
PD.Geometry                             → .NET base libraries
PD.Rendering                            → PD.Geometry
PD.Rendering.Skia                       → PD.Rendering, PD.Geometry*, SkiaSharp
PD.Rendering.WebGPU                     → PD.Rendering, PD.Geometry*, selected WebGPU binding
PD.Rendering.Software                   → PD.Rendering, PD.Geometry*
PD.Platform                             → .NET base libraries
PD.Platform.Windows                     → PD.Platform, PD.Rendering**
PD.Platform.Linux / PD.Platform.MacOS    → PD.Platform, PD.Rendering** (future)
Windows renderer composition root       → PD.Platform.Windows, PD.Rendering,
                                           the chosen renderer
```

`*` A renderer declares a direct geometry reference when its adapter consumes those types. `**` The OS adapter references the renderer-independent presentation exchange. For example, the CPU exchange carries dimensions and borrowed pixels. An accelerated composition may use OS-specific glue in the relevant platform assembly and a separately approved private device interface. That integration would retain an acyclic graph. No renderer assembly needs to reference an OS platform assembly. `PD.Geometry` is a candidate new project, `PD.Rendering` already exists, and each concrete rendering assembly is a candidate. Application windows, controls, generated code, and design documents use ProjectPD contracts. A composition root chooses the renderer at startup.

Windows-specific Win32 and any future Windows-only graphics interop stay in `PD.Platform.Windows`. Direct2D could be investigated there as a comparison via the renderer-independent draw/target contracts. Window creation continues to work independently of renderer choice. For another OS, adapt its redraw and presentation model around the same logical drawing and geometry. Evaluate Wayland or X11 buffer lifetimes on Linux and AppKit view or layer presentation on macOS before treating either target as deployable.

## Geometry, conversion, and resources

- Preserve lines and polylines, quadratic and cubic Béziers, B-splines, NURBS, Catmull–Rom splines, circular and elliptical arcs, and compound contours. Preserve family, control points, weights, knots, degree, parameter domain, closure or periodicity, contour order, transforms, and winding. Define degeneracy, tolerance, stroke and Boolean semantics in future approved geometry work. Use those semantics for hit testing and clipped or stroked geometry.
- Map source points through object, scene, and designer-view transforms, then the effective backing scale. An initial approximation target for the evaluation is a maximum **0.25 physical pixel** geometric deviation where a bound can be established. Use tolerance-bounded subdivision after the composed transform, or divide the screen-space tolerance by a conservative bound on the linear transform's maximum stretch. Handle singular or near-singular transforms, repeated knots, rational denominator problems, numerical limits, and subdivision exhaustion explicitly. A sampled comparison can help check the result. It cannot certify an otherwise unbounded algorithm.
- Send supported primitive segments directly and split splines into spans where appropriate. A rational quadratic with compatible weights can become a Skia conic. Polynomial quadratic segments can be degree-elevated exactly for Cairo. General rational segments need a bounded approximation to supported polynomial curves or polylines, and GPU triangle paths also need fill and stroke tessellation or another coverage algorithm. Preserve holes, fill rules, endpoints, and closure during conversion. [Vector geometry requirements](VectorGeometryRequirements.md) · [Skia path overview](https://skia.org/docs/user/api/skpath_overview/) · [Cairo path API](https://www.cairographics.org/manual/cairo-Paths.html)
- Key approximate paths and meshes by geometry revision, fill or stroke parameters where relevant, and a compatible transform and error budget. Treat cached resources as discardable. Invalidate target-dependent resources by surface or device generation. Define a portable working color space, pixel format, premultiplication, gradient interpolation, filtering, sampling, and transform order before standardizing a public contract. Use sRGB-tagged premultiplied BGRA8 with a documented stride for the CPU prototype.
- Plan SVG import and export around editable geometry and documented bounded conversion for curves beyond SVG path commands. A future bitmap tracer should produce editable vector data that can be inspected and corrected. Native design documents and deterministic C# preserve source curve and asset definitions in stable order. The designer uses the same drawing and text metrics as the application for offscreen previews, with independent zoom and DPI. Hit testing uses the corresponding inverse transforms where invertible. [SVG path commands](https://www.w3.org/TR/SVG2/paths.html) · [Designer and code generation](VectorGeometryRequirements.md#designer-and-code-generation)

The planned owner-approved QuantumDynamixLib review covers vectors and matrices, Bézier, B-spline and NURBS evaluation, derivatives, arc length and parameter inversion, fitting, and adaptive approximation. Review dimensional assumptions, numerical accuracy, degeneracy handling, and API suitability. Decide independently whether `PD.Geometry` or a neutral shared library would own reusable mathematics. M2.1 uses the existing requirements and published backend features. The prototype uses a cubic fixture and can proceed independently of the mathematics review. [Potential shared mathematics](VectorGeometryRequirements.md#potential-shared-mathematics)

## Typography boundary

Phase C implements the portable layout and resource boundary with `PD.Rendering.Text`, a managed Unicode analyzer, and an internal HarfBuzz shaping provider in the existing Skia adapter. New drawing commands retain owned font snapshots, positioned glyphs, decoded pixels, or authored vector nodes. Presentation keeps the existing completed-pixel exchange. [Implemented Phase C contracts](PhaseCAssets.md)

Future layout owns Unicode segmentation, script and direction runs, font matching and fallback, shaping, line wrapping, measurement, and baseline alignment. Keep portable positioned glyph runs and cluster-to-text mappings with font identity, advances, offsets, and line metrics. Measurement and drawing use the same run data. A renderer realizes the selected faces and renders glyphs. The shared layout needs grapheme boundaries, logical and visual ordering, selection ranges, caret positions, and text hit testing, including ligatures, combining marks, and mixed-direction multiline text. App font assets and fallback should have explicit lifetime and licensing. Bundled test fonts provide reproducible results while platform fallback is evaluated for normal UI. Vector icons use geometry resources. [HarfBuzz scope](https://harfbuzz.github.io/what-harfbuzz-doesnt-do.html) · [Unicode bidi](https://unicode.org/reports/tr9/) · [Unicode line breaking](https://unicode.org/reports/tr14/) · [Unicode text segmentation](https://unicode.org/reports/tr29/)

Evaluate HarfBuzz as a portable shaping component and DirectWrite as a Windows reference for layout and fallback. Compare glyph positioning and cluster behavior using the diagnostic scene. Use ProjectPD text, font, layout, and drawing types for any future public API. Native font and glyph cache objects belong to the renderer or font provider. [Skia text overview](https://docs.skia.org/docs/dev/design/text_overview/) · [DirectWrite](https://learn.microsoft.com/en-us/windows/win32/directwrite/direct-write-portal)

## Proposed API boundaries

Future public API families are portable geometry, drawing resources, and drawing operations over those types, plus renderer-independent offscreen rendering when approved. A representative drawing signature is `void FillGeometry(Geometry2D geometry, Brush brush)` on a ProjectPD drawing context, with `Geometry2D` and `Brush` owned by the portable assemblies. The public surface, naming, and shapes of these types require separate approval. Drawing invalidation can initially belong to the rendering host. A public scheduling contract for custom renderers can be considered once multiple platform adapters need the same operations. The prototype uses internal contracts and the existing public window and dispatcher APIs.

The following signatures specify the proposed M2.2 boundary for review. The scene is an immutable, ordered, internal fixture consisting of a clear color and fill-rectangle and stroke-cubic commands. Coordinates, stroke widths, and the viewport's logical dimensions are in ProjectPD logical units. One frame may use a borrowed span whose lifetime ends before the surface is drawn again or released.

```csharp
// PD.Rendering
internal readonly record struct RenderViewport(
    double LogicalWidth, double LogicalHeight,
    int PixelWidth, int PixelHeight, double ScaleFactor);

internal interface ICpuRenderer
{
    ICpuRenderSurface CreateSurface(int pixelWidth, int pixelHeight);
}

internal interface ICpuRenderSurface : IDisposable
{
    void Draw(PrototypeScene scene, RenderViewport viewport);
    ReadOnlySpan<byte> GetPixels();
    int Stride { get; }
}

// PD.Platform.Windows
internal static class WindowsRendering
{
    internal static IWindowRenderAttachment Attach(
        IPlatformWindow window, ICpuRenderer renderer, PrototypeScene scene);
}

internal interface IWindowRenderAttachment : IDisposable
{
    void SetScene(PrototypeScene scene);
    void Invalidate();
}
```

These are conceptual declarations. `Attach` accepts only a live ProjectPD Windows window on its owning thread, creates at most one attachment, and requires an opaque clear for window frames. `SetScene` replaces the immutable snapshot and invalidates. The caller supplies a factory that stays available for the attachment lifetime. The attachment owns each successfully acquired surface. `CreateSurface` either returns ownership or cleans its own partial acquisition before propagating the failure. Surfaces are measured in exact pixels and expose top-down premultiplied BGRA8 bytes with checked `width × 4` stride for the initial exchange. Offscreen surfaces may use a transparent clear. The CPU contract makes no window handle or GPU assumptions. The intended separate-assembly access uses narrowly scoped `InternalsVisibleTo` declarations for the approved renderer, Windows bridge, sample, and relevant test assembly. Proposed Win32 message hooks stay private to existing windowing internals.

## Window attachment and surface ownership

M1.6.1 already returns a live HWND with measured client geometry and owns it through destruction. The managed geometry notification can deliberately lag a reentrant native change. `Closed` follows native disassociation and is too late for target cleanup. Existing callback scopes carry managed failures out of the native window procedure via the managed caller, dispatcher, or backend disposal. [Windowing foundation review](WindowingFoundationReview.md) · [Geometry publication](WindowsWindowing.md#reentrant-geometry-publication) · [Dispatcher failures](DispatcherArchitecture.md#stop-disposal-and-failures)

1. **Attach.** Validate native ownership, UI thread, window state, and single attachment. After window creation succeeds, register the attachment and request initial paint if eligible. Hidden, minimized, and empty windows defer pixel allocation until eligible. Roll back registration and release partial resources if attaching or requesting the initial repaint fails. The HWND stays owned by the window and can be used for a later attachment attempt. The first surface allocation occurs in the paint path and follows frame failure rules.
2. **Measure.** Observe native geometry, visibility, minimization, and destruction inside the Windows adapter. Schedule from stable native geometry changes after the existing `WM_SIZE`/`WM_DPICHANGED` drain. Observe visibility transitions via `WM_WINDOWPOSCHANGED` as well as `WM_SHOWWINDOW` because the existing show/hide path uses `SetWindowPos`. Preserve default processing that derives resize notifications. At paint, reconcile live client pixels and effective DPI as a coherent snapshot using the window's Per-Monitor V2 context. Derive logical viewport dimensions with the existing conversion. Defer if a reentrant resize or DPI change is still being applied. A scale-only change invalidates the frame and scale-sensitive caches even when buffer dimensions match. Use the measured client dimensions directly for allocation and transfer. [Display scaling](DisplayScaling.md) · [WM_DPICHANGED](https://learn.microsoft.com/en-us/windows/win32/hidpi/wm-dpichanged)
3. **Acquire and present.** Only Win32 borrows an HDC for the paint scope. The CPU surface can draw directly into reusable raster storage. After drawing, verify attachment, visibility, size, and geometry generation before presenting. Pass its scoped pixel span to `SetDIBitsToDevice` with a top-down 32-bit DIB into the paint DC. Preserve 1:1 pixel transfer and let the DC clip to the update region. The opaque clear makes the GDI transfer appropriate for a normal opaque top-level window. Keep any transparent image compositing inside the rasterizer. [BeginPaint](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-beginpaint) · [SetDIBitsToDevice](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-setdibitstodevice) · [BITMAPINFOHEADER](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/ns-wingdi-bitmapinfoheader)
4. **Recreate.** Allocate on the first eligible size or a dimension change, then swap ownership and dispose the previous surface. An allocation failure leaves the current buffer available for its original size. Discard any obsolete frame rather than stretching it. Zero size and hidden or minimized periods suspend raster work. Retain at most the last surface until replacement or detach. Mark a full frame pending on restore. Future GPU backends also invalidate device resources by generation and coordinate acquisition, in-flight work, and replacement.
5. **Detach.** Disable frame admission and mark the target unavailable before `DestroyWindow` on managed close, forced disposal, or backend cleanup. During external destruction, use `WM_DESTROY` for release while the association is live and `WM_NCDESTROY` as an idempotent fallback before disassociation. Run existing teardown and native default processing even when release fails. Preserve the first failure and record later cleanup failures under the existing callback policy. A failed `DestroyWindow` retains the window and its retry semantics, with the renderer detached and eligible for fresh attachment if the HWND is still open. If teardown reenters a paint, prohibit presentation and defer freeing the in-flight CPU storage until the paint scope exits. Release it exactly once. A future presenter that owns HWND-dependent resources must quiesce them while the target is still valid. [Windows close and disposal](WindowsWindowing.md#closure-and-disposal) · [WM_DESTROY](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-destroy) · [WM_NCDESTROY](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-ncdestroy)

An explicit detach clears the window's attachment first, then releases the associated surface. Repeated disposal on the owning thread is harmless. Backend disposal keeps its established ordering and force-closes its windows, which release their attachments before the window class is unregistered. The composition root releases any future renderer-wide resources after its last window and offscreen surfaces have been released.

## On-demand frame scheduling

For the first prototype, use `WM_PAINT` as the only drawing trigger. Use full-client `InvalidateRect(hwnd, NULL, FALSE)` for pending application content, initial show, stable resize/DPI changes, and restoration. Native exposure already contributes an update region. Observe visibility and show/restore messages in Win32 while preserving their default processing. Equivalent signals can feed a different platform adapter. Respect the existing dispatcher and its nested-loop behavior. [Win32 invalidation](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-invalidaterect) · [WM_PAINT](https://learn.microsoft.com/en-us/windows/win32/gdi/wm-paint) · [Nested loops](DispatcherArchitecture.md#nested-native-message-loops)

- Track a requested generation, a successfully presented generation, and a paint-in-progress guard. Repeated application requests advance the desired state but share one outstanding full invalidation. Ineligible windows remember pending work and avoid posting further paints until eligible. Use an exposure with a real update region to redraw the latest scene even when generations match. An internal-only paint message with no update region can re-arm eligible pending work via ordinary invalidation.
- When an attached window has a real update region, enter the paint guard before `BeginPaint`, which can cause synchronous background erase. Pair a successful `BeginPaint` with `EndPaint` in a `finally` path, including when the window is ineligible, drawing fails, or nested paint defers drawing. The attached opaque presenter handles background coverage. Take the scene and generation snapshot once. Render the whole viewport with no nested application callbacks. Consume only the generation actually presented and retain dirty work if the target changed. If a nested paint validates an exposure while the outer paint is active, record a new pending repaint. Re-arm at most one eligible application repaint after the outer paint completes, so requests made during rendering survive paint validation. Pass unattached window painting to existing default processing.
- A stale or temporarily ineligible frame waits for a window or content transition, or schedules one new eligible paint after a confirmed generation change. A rasterization, allocation, or presentation failure leaves the frame pending and uses existing Windows error reporting after ending the paint scope. It does not self-invalidate repeatedly on the same failed inputs. A later explicit request or a new eligible native paint can retry if the window and dispatcher remain usable. Treat a fully clipped or obscured transfer separately from a failed transfer. [SetDIBitsToDevice](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-setdibitstodevice)
- Windows-owned sizing loops can deliver native paints. Render from the current immutable scene when a stable, eligible native paint arrives. Require a correctly sized frame after drag resize, with opportunistic live paints where Win32 delivers them. Measure their duration. Continuous animation, a guaranteed live resize cadence, and draining managed dispatcher work in nested loops need separate requirements.

## Exact proposed M2.2 scope

1. Approve the prototype seam, pinned SkiaSharp CPU package and notices, target architectures, and project additions. Use the existing `PD.Rendering` assembly for internal fixture and CPU exchange types. Add `PD.Rendering.Skia` and `PD.Samples.Rendering.Windows` only. The Windows platform assembly references `PD.Rendering`, the Skia adapter references `PD.Rendering` and SkiaSharp, and the new sample references `PD.Platform.Windows`, `PD.Rendering`, and `PD.Rendering.Skia`. Allow the existing test project to reference `PD.Rendering` for a fake CPU surface and focused regression coverage. The existing windowing sample retains its current dependency graph.
2. Implement the internal Windows attachment, native paint/visibility/size/destroy hooks, CPU surface ownership, whole-client invalidation, and GDI transfer described above. Draw only an opaque clear, filled rectangles, and one antialiased cubic stroke through portable fixture data. The sample can change a rectangle to demonstrate explicit invalidation. Expose a sample offscreen verification mode that renders the same fixture and checks dimensions and selected pixels with synthetic scales of 100%, 125%, 150%, and 200%.
3. Verify x64 and x86 native load, both solution build configurations, the 145 existing tests, and new focused tests for first frame, exposure, repeated and mid-paint invalidation, scale-only and pixel-size change, hidden/minimized/zero-size suspension, restore, drag-resize final frame, and canceled close. Exercise partial attachment, failed or stale frame, explicit detach, normal and external destruction, failed destruction retry, and backend disposal. Verify Win32 paint-region validation and absence of an idle repaint loop. Run the [measurement protocol](RenderingBackendEvaluation.md#correctness-and-performance-criteria) on the reduced fixture where applicable and report timings and allocation separately from full-scene criteria. Record genuine mixed-DPI transitions when a suitably configured desktop is available and label synthetic results separately.

M2.2 is a bounded CPU prototype. The full diagnostic scene, typography and shaping, GPU or native device initialization, a production drawing API, new geometry algorithms or projects, layout, controls, Linux/macOS adapters, designer tools, tracing, SVG tooling, and generated C# remain future work.

## Decisions for owner review

Approve the backend and package baseline, the two proposed projects and internal assembly access, the pixel exchange and Win32 presenter, and the M2.2 scope and Windows acceptance matrix. Decide whether real mixed-DPI evidence is a prerequisite for prototype sign-off or a separately tracked follow-up if suitable hardware is unavailable. Keep geometry library ownership, public drawing/resource APIs, text layout and fallback, accelerated presentation, and portability targets open for their respective milestones.
