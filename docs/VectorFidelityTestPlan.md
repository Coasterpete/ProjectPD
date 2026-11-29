# M2.3.1 device-space vector fidelity and test plan

The conversion budget is **0.25 physical pixel** from authoritative geometry to the submitted path or primitive. M2.3.1 implements the direct-verb checks described below. Pixel coverage is measured independently and depends on Skia's antialiasing, compositing, sample positions, and internal processing. The broader fixtures remain the test plan for later approved increments. [M2.1 correctness criteria](RenderingBackendEvaluation.md#correctness-and-performance-criteria)

## Reference frames

Map a source point through its local and ancestor transforms into scene coordinates, then through the view transform and finally the effective display scale. The view contains independent zoom and pan. The target's measured integer backing dimensions define the viewport clip. Tests use a top-left device origin and pixel centers at `(i+0.5, j+0.5)`. Preserve fractional positions throughout. Offscreen tests supply their own exact backing dimensions and scale. Native tests record the measured client size and effective DPI. [Affine convention](GeometryArchitectureProposal.md#affine-convention) · [Platform scaling](DisplayScaling.md#coordinate-model)

| Suite | Reference settings |
| --- | --- |
| Baseline | Keep the original M2.2 scene and alternate scene at 800 × 420 logical units, at scale 1, 1.25, 1.5, and 2. Reproduce original interior pixel selections, fractional stroke and conic checks, alpha overlap, and native invalidation behavior. |
| Portable geometry and coverage | Run synthetic displays at scale 1, 1.25, 1.5, 1.75, and 2 crossed with preview zoom 0.5, 1, 2, and 4. Use an 800 × 420 logical viewport, with the view zoom anchored on the feature under test. Include screen-relative pan with fractional offsets equivalent to 0.25 and 0.5 pixel. Add a 16× zoom stress case and keep the target dimensions fixed when changing zoom alone. |
| Affine variants | Include identity, fractional translation, 22.5° rotation, reflection, nonuniform scale `(1.25, 0.8)`, shear, a noncommuting nested transform, a zero-axis scale, and a nearly singular transform. Cross affine stress fixtures with scales 1.25 and 2 and zoom 1 and 4. Test an equal effective magnification obtained from different scale/zoom pairs, and a scale-only change whose backing size is unchanged. |
| Native follow-up | Exercise the unchanged presentation regressions on Windows x64 and x86. On a genuine mixed-DPI desktop, record both directions of a move between distinct effective scales and launch on each display. Verify coherent size and DPI, no stretched stale surface, device alignment, and the final frame after a native resize or restore. Track ARM64 and non-Windows evidence separately. [M2.2 follow-up register](WindowsPresentation.md#m22-follow-up-register) |

## Geometry error budget

For a curve approximated in spans, compare the source curve in device space with the emitted representation over the corresponding parameter interval. Require an upper bound of 0.25 px in Euclidean distance over the whole interval. A same-parameter bound after an explicit parameter mapping supplies a conservative two-sided distance bound. Preserve endpoints, contour order and closure, and the intended winding and topology. A small positional deviation can still close a narrow hole or change a self-intersection. Near contacts, narrow gaps, or crossings require refinement, a compatible direct representation, or an explicit conversion failure.

| Budget | Limit |
| --- | --- |
| Mathematical approximation | At most 0.1875 px for simplification or subdivision in the reference adapter. Exact verb mappings spend zero here when expressed in exact arithmetic. |
| Numerical conversion | At most 0.0625 px for evaluating and composing transforms, constructing derived values, and rounding coordinates, parameters, weights, and adapter matrices. Bound the cumulative effect at the device boundary. |
| Combined | At most 0.25 px by the triangle inequality. Report both contributions and the combined maximum. Preserve narrower budgets needed for topology. |

### Implemented Skia boundary checks

- The adapter evaluates ancestor, view, and display transforms and measures the submitted binary32 residuals with exact binary arithmetic. For a path, it bounds lines and polynomial Béziers over the whole parameter interval by the largest device-space L1 residual of the control points. For a positive-weight conic, it also bounds movement from the rounded middle weight. With `u = 2t(1-t)` and `v = (1-t)^2 + t^2`, the change in the middle share `uw/(v+uw)` is bounded by `|w-w'|/max(1,w,w')`. The adapter rounds that denominator down to a power of two for an exact comparison and multiplies by the farthest control-to-endpoint L1 distance. All these handoffs use direct native verbs and spend **0 px** of the mathematical approximation budget.
- Rectangle edges use the authoritative extents, including when adding a width or height rounds back to the origin in binary64. The maximum mapped corner residual bounds the submitted rectangle and the ellipse defined by its bounds. Rounded corners add the mapped radius residuals. Stroke width and miter narrowing have a parameter check. The full ink outline also depends on the native stroker, including tangent, cap, and join decisions. Straight lines projecting below 0.5 px in perpendicular width use Skia's local filled stroke outline to avoid its hairline shortcut.
- The adapter tries local coordinates when a direct cast fails and rebases proactively at large anchors or pans. The initial thresholds are an anchor coordinate at magnitude `2^16` or a translation above `2^20` device pixels with a nonzero anchor. Native local coordinates and linear coefficients are limited to magnitude `2^48`, and submitted device coordinates to `2^25`. Native conic weights must narrow into `[2^-12, 2^12]`. A zero, collapsed, orientation-changing, or out-of-budget conversion is handled according to the source degeneracy rules or yields an explicit replay failure. The adapter can reject oversized offscreen geometry because it does not perform conservative ink culling.
- Exact local path points and weights preserve mathematical winding and contacts under the submitted affine map. For lossy fills and path clips, the initial guard accepts a single strictly convex polygon of up to 64 segments or a demonstrably simple single curve closed by its chord. Other lossy compound or complex fills and clips may fail even when positional error is within budget. Native flattening, coverage, and the full stroked outline remain observed behavior. [Implemented drawing contracts](DrawingApiProposal.md#fills-strokes-transforms-and-clips)

### Conversion procedures

1. **Direct mapping.** Build lines, quadratics, cubics, and compatible rational quadratics with native verbs. Compare the submitted native geometry, including the values and transforms after narrowing, with the authoritative source. For affine polynomial Béziers with a consistent parameter, the maximum transformed control-point residual bounds the curve residual by the Bernstein convex hull. For conics, also bound the effect of weight rounding and the denominator. Verify that the chosen backend verb actually represents the derived weight, endpoints, and closure. Direct handoff establishes the path supplied to the backend. Its internal flattening and AA are evaluated separately unless the backend supplies a certifiable bound. [SkiaSharp path builder](https://github.com/mono/SkiaSharp/blob/v4.158.0/binding/SkiaSharp/SKPathBuilder.cs)
2. **Approximation.** Subdivide in device space or conservatively convert the device tolerance to local units using an upper bound on the largest singular value of the composed linear transform. Use an inflated Frobenius norm or a numerically guarded singular-value bound. A polynomial span can compare its Bernstein controls against the controls of its endpoint chord elevated to the same degree. Subdivide until the maximum control difference fits the budget. For a positive-weight rational span `N(t)/W(t)` and a candidate `Q(t)`, bound the Bernstein coefficients of `N − WQ` and divide by a strictly positive lower bound for `W`. Use homogeneous subdivision and bounded arithmetic. For a future spline, split at its relevant knots, respect repeated knots and seams, and verify each span. Treat denominator uncertainty, subdivision limits, overflow, and loss of progress as explicit failures unless a different proven conversion succeeds. Finite depth and segment limits are required. Record their actual values and test exhaustion when an approximation implementation is proposed.
3. **Narrowing and large coordinates.** Validate finite and usable `float` points, dimensions, radii, weights, and composed transforms at the Skia boundary. A finite cast can still collapse an edge, underflow a width or weight, or magnify residuals beyond the budget. Use a stable local origin or evaluate into a nearby device origin in double before conversion, preserving stroke and clip semantics. Bound the complete residual including the origin and any float math retained in the adapter. Cull fully invisible geometry only against conservative ink bounds. If a visible conversion still cannot meet the tolerance or preserve topology, report a render failure with curve family, stage, and effective transform. The existing frame path must publish no partial pixel borrow.
4. **Independent verification.** Compare analytic endpoints and extrema, conic circle samples, and independent high-precision or exact test references for polynomial and rational spans. Use independent dense and adaptive samples to detect errors around extrema, cusps, inflections, and knot boundaries. Also check the claimed analytical or interval bound, including rounding allowances and the maximum error across the full parameter interval. A regression that passes sampling and lacks a bound is recorded as observed accuracy. Record that distinction for each conversion route. Emit the original segment parameters, scale, view and object transforms, cast values, and bound or failure reason for reproducible diagnostics.

## Geometry and coverage fixtures

Use deterministic source coordinates and command order. Check structural geometry, submitted adapter data, and raster output at the appropriate level.

| Fixture | Verification |
| --- | --- |
| Primitives and edges | Use axis-aligned and transformed rectangles, rounded rectangles, ellipses, and lines, with integer and fractional placements and zero extents. Check the intended corners, axes, edge positions, measured viewport size, and empty fills and clips. For a long horizontal fractional edge on transparent clear, compare summed alpha across a perpendicular strip with analytic strip coverage and inspect coverage distribution. An integer-aligned opaque interior has exact expected BGRA bytes. |
| Paths and approximation | Exercise a line, quadratic with an interior axis extremum, cubic with an inflection or loop, and a double-precision circular conic with middle weight `sqrt(1/2)`. Test coincident endpoints with noncoincident controls, tiny or large positive weights, and a whole contour of coincident segments. Future fixtures add elliptical arcs, rational spline spans, repeated knots, periodic seams, and exhaustion or denominator failures. |
| Local strokes | Use widths 0.25, 0.75, 1.25, and 4 logical units, all cap and join cases, a miter on either side of its limit, a reversal, and an open versus closed contour. For straight segments measure perpendicular thickness on analytic device-space offsets of the local stroke under rotation, shear, and nonuniform scale. Measure around both endpoints to detect cap errors. A centerline error bound alone does not certify a stroked outline near a high curvature, cusp, join, or cap. Require a separate outline bound when an adapter constructs an approximate stroke mesh or outline. Exercise native stroke by geometry sanity checks and independent coverage references. |
| Winding and clips | Use same-wound and opposite-wound nested contours, a compound hole, a near-touching hole, and a self-intersection under `EvenOdd` and `NonZero`. Include a reversed or reflected scene and an open outline whose fill closes virtually. Compare representative interior, hole, and exterior points using an independent crossing test. Combine path and rectangle clips, change transforms after pushing a clip, and verify LIFO state restoration and clear behavior. Require unchanged topology when features are within the supported precision envelope. |
| Bounds | Compare analytic local and transformed extrema for primitives and curves, including cases where controls extend past the actual curve. Verify conservative device bounds enclose geometry, stroke caps and joins, and the relevant AA margin for damage. Use oriented or sheared fixtures to catch incorrect scaling of width. For clipped output, verify conservative bounds enclose the ink that survives the clip. A control hull can be a valid conservative bound while failing a tight-bounds assertion. |
| Precision and range | Translate small shapes around coordinates near `2^20`, `2^24`, and `2^40`, then pan them into view. Compare with equivalent origin-local geometry, including a 1/256-unit feature near `2^40`. Include a positive rectangle extent below the spacing at its absolute origin and exercise local origin handling. For two double coordinates near `2^52` whose 0.25-unit difference is lost on construction, confirm the stored points are coincident. Also test oversized offscreen geometry, visible values that overflow intermediates, a float-collapsed width or weight, and nearly singular maps. Verify either the certified fallback or the documented failure path. |
| Alpha and gradients | Check premultiplied BGRA order, transparent clear, and overlapped translucent rectangles with known source-over results. In the approved gradient increment, sample linear and radial stops, midpoints of uneven intervals, clamped ends, transformed gradients, and transparent colored stops. Compare to premultiplied encoded sRGB interpolation and compositing applied in that order. |
| Replay and source preservation | Record with owned snapshots, mutate the original constructor input arrays, and replay on multiple surfaces and view settings. Compare the original type tags, points, order, dimensions, controls, weights, closure, and fill rule before and after. Confirm that conversion failure and successful replay both leave authored definitions intact. Later extend this to knots, degree, domain, and periodicity, and compare native document and deterministic C# round trips. |

### Raster acceptance

- Use analytic or independent supersampled coverage for simple isolated edges, thin strokes, and transformed fixtures. Continue reference refinement until further changes are smaller than the chosen coverage comparison tolerance. On reference Skia CPU, use a provisional placement allowance of at most one physical pixel for isolated, resolvable AA edge comparisons and up to three 8-bit values per channel for interior alpha or gradient samples. For analytical opaque interior and clear samples retain exact values. Declare the coverage metric and comparison threshold per fixture before testing. Use integrated coverage checks for subpixel strokes without a resolvable threshold edge.
- Check for gaps at joined spans, missing holes, leaked clip coverage, unexpected color fringes, and source-over order errors. Pixel equality at every antialiased boundary across different backends is outside the acceptance criteria. Record backend version, AA mode, color settings, pixel size, scale/zoom/pan, and affine transform alongside captures and coverage metrics.
- A derived geometry cache must keep the recorded error bound valid for its reuse conditions. Cache only by compatible immutable source identity and conversion inputs. Include relevant fill or stroke semantics and physical transform or a proven envelope. Device-origin rebasing and fractional translation can affect numeric conversion. Any allowed reuse across translations must account for that. Change zoom and display scale independently in tests and verify target-dependent resources are retired at the relevant surface lifetime boundary.

## Acceptance and evidence

1. Run portable contract tests before renderer tests. Cover immutable storage, value equality, validation, degenerate defaults, transform composition and inversion, recorder state errors, and scene replay order. For the first slice use line, polynomial Bézier, and conic routes supported by the existing adapter. Add precision and bounds regressions with the fixtures above. General spline approximation tests belong to separately approved work.
2. Run offscreen reference tests over the matrix, retaining measured bounds, failure diagnostics, and individual coverage metrics. Track direct verb fidelity, approximation fidelity, and pixel coverage separately. Keep the 0.25 px threshold for certified routes unless evidence and owner review change it. Surfaces with unsupported precision cases must fail in a diagnosable way rather than silently change the original geometry or submit an incomplete frame.
3. Preserve all 169 baseline cases and the original M2.2 fixture. Run solution restore, Debug and Release builds, MSTest discovery, and full test runs, with architecture-specific sample and native tests where supported. Track native observations independently from synthetic scale tests. [Existing test commands](../README.md#build-and-test) · [Windows presentation verification](WindowsPresentation.md#verification)

## M2.3.1 verification

The .NET SDK 10.0.404 restored the solution, built the solution in Debug and Release, and discovered all 214 MSTest cases. The sample and test project builds below reported zero warnings and errors, as did the solution builds. The matrix includes the 169 original cases with their existing assertions and 45 new cases.

| Configuration | Passed | Failed | Skipped | Loaded Skia PE machine |
| --- | ---: | ---: | ---: | --- |
| Debug x64 | 214 | 0 | 0 | `0x8664` |
| Debug x86 | 214 | 0 | 0 | `0x014c` |
| Release x64 | 214 | 0 | 0 | `0x8664` |
| Release x86 | 214 | 0 | 0 | `0x014c` |

The suites used the pinned SkiaSharp 4.158.0 CPU adapter with antialiased draws and top-down premultiplied sRGB BGRA8 surfaces. Both diagnostic variants matched byte for byte through the legacy and portable offscreen calls at 100%, 125%, 150%, and 200% scale in every matrix cell. A separate Debug x64 capture of the pre-change renderer matched all eight full-frame SHA-256 hashes after the change.

| Device-space handoff fixture | Analytical bound | Maximum observed sample residual |
| --- | ---: | ---: |
| Quadratic | 0.000871648 px | 0.000862454 px |
| Cubic | 0.001900950 px | 0.000862454 px |
| Quarter-circle conic, weight `sqrt(1/2)` | 0.002070810 px | 0.000815517 px |
| Conic weight endpoints `2^-12` and `2^12` | 0.001018050 px | 0.000815517 px |

Polynomial fixtures sampled 1,025 parameters using de Casteljau evaluation. Conic fixtures sampled 4,097 parameters against the original binary64 definition and the verb, points, and weight read back from Skia's path iterator. The table rounds bounds and observations upward. The direct conversions have a per-command analytical upper limit of 0.0625 px, including transform and narrowing effects. Sample maxima and raster coverage provide separate observations.

- Tests exercise affine composition and the inversion cutoff immediately above, at, and below `2^-40`. Uniform scales from `2^-1023` through `double.MaxValue` invert when their coefficients are representable. Reciprocal overflow, translation overflow, rank loss, and poor conditioning return failure.
- Pixel fixtures include all five display scales crossed with preview zoom through 16×, fractional pans, a reflected and sheared rotation, nested clipping, a one-pixel compound hole rebased from `2^40`, and a positive rectangle extent below its absolute origin's binary64 spacing. Cases also exercise exact singularity, a usable nearly singular forward map, distinct points that collapse on narrowing, and an over-budget finite cast. Successful recovery after failed replay is checked on both the CPU surface and the canvas.
- The fractional rectangle strip measured 5.25490 px against 5.25 px analytically. A sheared line at widths 0.25, 0.75, 1.25, and 4 measured 20.62353, 61.89412, 103.16471, and 330.01569 px² respectively, against 20.625, 61.875, 103.125, and 330 px² analytically. Cap and join tests use clear and opaque samples or an explicit AA tolerance at the miter tip. These comparisons measure raster behavior.

Both samples passed the existing desktop checks in all four configurations at 96 DPI. The rendering sample passed offscreen mode and verified the initial and alternate colors, native resize, restore repaint, and a native update region. A separate Debug x64 check exercised the native sizing loop. The windowing sample verified launch, the client-size title after resize, minimize, and restore. The harness also checked the native Skia PE machines and packaged third-party notices.

The native placement regression and one-shot restore-paint test passed in all four matrix cells. The placement assertion remains tracked as intermittent. The one-shot restore follow-up retains the existing 350 ms timing and idle check. Genuine mixed-DPI moves, ARM64, and non-Windows replay remain open. [Native follow-up register](WindowsPresentation.md#m22-follow-up-register)

## M2 Phase A verification

Phase A uses the existing direct-verb geometry conversion. Its mathematical approximation spend remains 0 px, with independent limits of 0.1875 px for mathematical approximation and 0.0625 px for numerical conversion within the 0.25 px policy. Skia's raster coverage and stroke outlines remain observational results. Brush coordinate conversion checks the mapped anchors and extents separately from the shape and rejects collapsed stops, overflowing intervals, and gradient maps Skia cannot invert.

Independent pixel references evaluate linear projection or radial distance in the draw's local coordinates, interpolate premultiplied encoded sRGB and opacity, and apply source-over at pixel centers. The tests use the existing three-value per-channel allowance for fully covered gradient pixels. Coverage includes clamps, transparent RGB, translucent backgrounds, gradient strokes and paths, reflected and sheared transforms, nested clips, rebasing from large coordinates, and replay after conversion failure.

The new Windows tests verify that a view-only frame replacement keeps the original command list and backing surface, presents at the new position, and rejects invalid replacement frames. A failed gradient replay propagates through the native paint callback, yields no borrowed pixels, and recovers on the next valid replacement. The original diagnostic variants are checked against eight full-frame SHA-256 values captured from M2.3.1 before migration.

The Windows test matrix used .NET SDK 11.0.100 with the existing `net10.0` target. Solution restore, Debug and Release builds, and RID-specific sample and test builds succeeded with zero warnings and errors. MSTest discovered 231 cases, including the 214 baseline cases and 17 new cases.

| Configuration | Passed | Failed | Skipped | Loaded Skia PE machine |
| --- | ---: | ---: | ---: | --- |
| Debug x64 | 231 | 0 | 0 | `0x8664` |
| Debug x86 | 231 | 0 | 0 | `0x014c` |
| Release x64 | 231 | 0 | 0 | `0x8664` |
| Release x86 | 231 | 0 | 0 | `0x014c` |

Both standalone samples passed the desktop checks in all four configurations. The rendering sample verified offscreen output, the timed diagnostic replacement, native resize, repeated minimize and restore, exposure, and laboratory paint. Debug x64 also exercised the standalone zoom, pan, and combined modes. The windowing sample verified launch, resize and title reporting, minimize, restore, and clean shutdown.

The intermittent placement assertion and the one-shot restore-paint regression passed in the matrix and in five additional Release x64 runs. Both monitors on the test desktop reported 96 DPI. Genuine mixed-DPI transitions, ARM64, and non-Windows execution remain unverified. [Native follow-up register](WindowsPresentation.md#m22-follow-up-register)

### CPU replay measurements

Release x64 measurements on the same Windows desktop compare warmed replay of the same original diagnostic commands before and after migration. Each pass used a fixed 100% display scale, one existing backing surface, 300 warm-up draws, and 1,000 measured draws per size. Ranges span two passes. Allocations are managed bytes on the rendering thread. Native allocation and GDI transfer are outside these measurements.

| Backing pixels | M2.3.1 p50 (ms) | Phase A p50 (ms) | M2.3.1 managed B/draw | Phase A managed B/draw |
| --- | ---: | ---: | ---: | ---: |
| 1280 × 720 | 0.277–0.279 | 0.276–0.279 | 27,748 | 27,748 |
| 1920 × 1080 | 0.315–0.317 | 0.317 | 27,674–27,691 | 27,641–27,666 |
| 3840 × 2160 | 1.157–1.179 | 0.963–1.129 | 27,364 | 27,364 |

The original draw has comparable managed allocations. The 4K timing varied during the two passes. The expanded laboratory measured 0.703 ms p50 at 800 × 420 and 1.880–1.892 ms p50 at 1600 × 840, with about 113 KB of managed allocations per draw. It exercises more commands and gradient shader realization.

## M2 Phase B advanced path conversion

The source family, controls, knots and angular definitions remain attached to
the drawing command. The Skia CPU adapter derives homogeneous Bézier spans at
knot boundaries. Catmull–Rom interpolation yields cubic spans. Circles and
ellipses yield native conic candidates over angular spans of at most one eighth
of a turn. Each conic has a monotone reparameterization of its angular span.

For high-order or unsupported native spans, the adapter evaluates the
Bernstein coefficients of `N - WQ`, where `N/W` is the source and `Q` is the
endpoint chord. An upper bound on the coefficient norm divided by the minimum
positive weight bounds the same-parameter separation over the entire span.
The induced L1 norm of the exact composed linear transform maps this
conservative bound to physical pixels. Chord error can spend at most
**0.1875 px**. Derived control enclosures, rebase origin, affine narrowing and
native weight or position rounding share a **0.0625 px** numerical allowance.
The total handoff bound is **0.25 px**. Translation cancels in the span error
calculation and still contributes to the numerical handoff check.

An advanced path with any changed local geometry uses a separate topology
proof. A strictly increasing projected control sequence gives a strictly
monotone piece even for positive rational weights. Within an adjacent pair,
both source and submitted pieces must increase along a common direction.
Every corresponding interpolation of their positions increases along that
direction as well. Nonadjacent pieces and different contours require
separating projections for the convex hulls containing each source and
submitted piece. Each intermediate piece stays in its joint hull. This proves
injectivity and separation through the deformation, including closing edges.
Geometrically closed curves share the submitted seam vertex. The contour flag
still controls the native close verb and the stroke's cap and join behavior.
The source and native affine maps must have the same orientation. A path whose
pieces are provably exact in local space can retain its existing contacts.

Limits are 24 subdivision levels, 16,384 submitted segments and 262,144
topology-pair checks per conversion attempt, plus a bounded subdivision work
count. Unresolved joins or topology, unresolved rational denominators, and
out-of-budget conversions report a conversion failure. Self-intersections and
cusps that require a proof stronger than the available checks may fail.
Stroke outline and antialiasing measurements remain coverage observations.
Phase B measurements ran without a derived-path cache. Phase D retains certified native paths on each surface using the immutable path identity, exact composed device transform, rebase origin, and fill or stroke topology mode. [Phase D numerical policy and verification](PhaseDRendering.md#conversion-and-resource-ownership)

### Verification

Both original Phase A fixture variants retained all eight SHA-256 frame hashes
across the test matrix. The suite covers exact analytical identities,
independent decimal reference evaluation of a rational quartic, bounds under
shear and fractional translation, high-zoom rebasing from coordinates near
2^40, sided repeated knots, exact circle curvature and numerical lengths,
scalar joins and fitting, closest-point queries, nested fill topology,
ambiguous contacts, and renderer recovery.

The shared geometry was also evaluated side by side against the pre-extraction
SDK on a weighted nonuniform cubic. The maximum position and first through
third derivative deltas were 9.16×10⁻¹⁶, 4.44×10⁻¹⁵, 2.66×10⁻¹⁴ and
3.41×10⁻¹³, respectively. The estimated total length delta was 8.88×10⁻¹⁶.
The half-length inverse parameter delta was 2.22×10⁻¹⁶. All built-in easing
values and first through third jets agreed exactly over the comparison grid.
These comparisons are observations against the original library.

| Windows configuration | Passed | Failed | Skipped | Native Skia machine |
| --- | ---: | ---: | ---: | --- |
| Debug x64 | 256 | 0 | 0 | `0x8664` |
| Debug x86 | 256 | 0 | 0 | `0x014C` |
| Release x64 | 256 | 0 | 0 | `0x8664` |
| Release x86 | 256 | 0 | 0 | `0x014C` |

The .NET SDK 11.0.100 restored the solution and built Debug and Release with
zero warnings and errors. MSTest discovered the original 231 cases and 25
new cases. The two standalone samples exercised resize, minimize, restore and
clean shutdown at 96 DPI. The rendering sample also exercised timed fixture
replacement, exposure, portable offscreen rendering, and the three
mathematics modes. No full SDK engineering DLL was required in the Windows
sample output. Genuine mixed-DPI transitions, ARM64, and non-Windows execution
remain unverified.

For the measured rational quartic at high zoom, the certified handoff bounds
were **0.185477 px mathematical** and **0.000017261 px numerical**, rounded
upward. An independent 2,049-point decimal reference found a maximum
point-to-submitted-polyline residual of **0.071677 px**. That last value is a
sampled centerline observation. Pixel probes and the eight original hashes
are separate raster observations.

### ProjectPD performance

Measured on an Intel Core i7-14700KF with Windows 11 Pro build 26300, .NET
10.0.15, and SkiaSharp 4.158.0 CPU. Release x64 and x86 were pinned to one
logical processor with tiered compilation disabled. The harness warmed up to
300 calls and collected five batches. Times are the median of the batch
means. Allocations use current-thread managed bytes. The benchmark excludes
native allocations and GDI presentation.

The math fixture was a five-control quartic with points (0,0), (1,2), (2,1),
(3,-1), (4,0) and weights 1, 2, 1, 0.5, 1. The basis test used a cached
delegate bound to the internal basis method. The scalar graph was a two-part
quintic transition. Rendering reused the same immutable command and an
800 × 420 BGRA8 backing surface at 100% display scale. The normal view used a
30× transform, and the high-zoom view used linear coefficients
(120, 14.25, 7.5, 132) plus fractional translation (100.25, 200.375). The
resulting polylines had 44 and 93 vertices respectively.

| Workload | x64 µs/op | x64 managed B/op | x86 µs/op | x86 managed B/op |
| --- | ---: | ---: | ---: | ---: |
| Spline definition and curve construction | 0.182 | 904 | 0.149 | 644 |
| Local basis through third order | 0.409 | 0 | 0.383 | 0 |
| Position evaluation | 0.095 | 0 | 0.125 | 0 |
| Position and derivatives through third order | 0.218 | 0 | 0.298 | 0 |
| Arc-length map construction | 26.218 | 1,240 | 37.269 | 952 |
| Distance-to-parameter inversion | 42.695 | 1,623 | 61.044 | 1,292 |
| Scalar graph evaluation | 0.085 | 0 | 0.137 | 0 |
| Normal adaptive conversion | 3,643.940 | 403,397 | 3,047.185 | 261,102 |
| High-zoom adaptive conversion | 8,228.172 | 990,836 | 6,453.515 | 637,876 |
| Original diagnostic replay | 122.486 | 28,442 | 125.836 | 17,564 |
| Repeated unchanged spline replay | 3,691.406 | 404,242 | 2,937.090 | 261,620 |
| Repeated high-zoom spline replay | 8,433.939 | 992,073 | 6,604.938 | 638,638 |

The math timing batches used 1,000 to 80,000 calls, conversion used 400, and
replay used 300. On x64 the high-zoom conversion ranged from 8.219 to 8.241 ms
per call. Repeated high-zoom replay ranged from 8.378 to 8.667 ms. The majority
of this fixture's replay time is in certified conversion. The original
diagnostic replay figure uses its smaller 800 × 420 backing surface and
describes a different workload from the Phase A resolution series.


## M2 Phase C asset verification

All 289 cases passed in each Debug and Release Windows x64 and x86 run. The 256 Phase B cases retained their assertions and all eight original diagnostic SHA-256 values matched. The new native asset test samples completed text, raster image, and vector frames through GDI. Offscreen checks use 100%, 125%, 150%, and 200% backing scale with an independent view transform. The original Skia device-space limits remain 0.1875 physical pixel for mathematical approximation and 0.0625 physical pixel for numerical conversion.

SVG export applies its own viewport-unit tolerance, 0.01 by default, after accounting for transforms and serialization. The weighted-curve regression separately verifies the certified 0.02-unit test bound, measures distances to the reopened polyline, and checks the declared endpoint and retained source curve. Arc tests compare authored endpoints, radius correction, rotation, and sweep with analytical values. Gradient and compositing tests sample raster coverage and colors independently of these geometry certificates. [Phase C results and performance](PhaseCAssets.md#verification)
