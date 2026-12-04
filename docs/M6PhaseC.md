# M6 Phase C advanced visual authoring, typography, and mathematical editing

PD Designer uses ProjectPD's retained controls for its workspace, editors, and source inspector. The dark and light reference styles are local to PD Designer. The shell can load a resource-only `.pdform` theme from **View → Load Designer theme**. Canvas, managed layout, and slot editing use the existing authoring transactions. Incremental realization now translates the authored child index to the visual children slot, which fixes insertion after an attached context menu. [Designer architecture](M5DesignerArchitecture.md) · [Tutorial](M5DesignerTutorial.md)

## Typography and vector operations

`FontDescription.Variations` retains binary64 design coordinates and canonical tag order. `FontFace.VariationAxes` describes the intersection of axes supported by the two native providers. HarfBuzz shaping and Skia typeface realization receive the same native coordinates, and both cache identities include the instance. Installed font choices use a family and style request and can vary by computer. Designer and new generated projects expose installed families and ordered fallback requests through `CreateFontCollection` with `automaticSystemFallback` disabled. The resource library retains imported bytes, the face index, permission, and notices. `FontFace.EmbeddingFlags` reads the original OpenType bits for display. Tracking adds logical spacing between eligible visual shaping clusters without splitting ligatures, marks, or graphemes. Cursive runs keep their joins. A negative adjustment can reduce an eligible cluster advance to zero. Default tracking preserves existing shaping and rendering paths.

| Operation | Mathematical or numerical contract |
| --- | --- |
| Insert knot | Boehm's basis change on a nonperiodic scalar or planar spline, including positive rational weights. The exact construction preserves the domain and parameterization. |
| Elevate degree | Homogeneous Bernstein elevation of a single clamped span within the existing degree limit. Rational and polynomial weights retain their authored representation. |
| Split and join | Split retains exact interval slices. Join arranges the original segments in order at an equal endpoint. Inspect sided derivative jets separately from the structural continuity implied by knot multiplicity. |
| Union, intersection, subtraction, XOR | A deterministic sweep on closed axis-aligned line contours in a common coordinate system. It uses existing vertex coordinates, respects even-odd and nonzero fills, and emits compound contours without tessellating a curve. |
| Straight stroke | Butt and square caps produce a closed quadrilateral in local coordinates. Interval arithmetic encloses the analytic corners and bounds binary64 rounding. An unresolved or collapsed outline is rejected. |
| Text outline | The adapter reads the shaped glyph IDs, native instance and size, and glyph origins. It copies line, quadratic, conic and cubic verbs. There is no flattening relative to the provider's outline. The result inherits the provider's native precision, and translation into artwork coordinates adds binary64 rounding. |

For refinement, `SplineRefinement` returns a full-domain maximum absolute error per coordinate for the stored mathematical coefficients. Exact and rounded coefficients share the refined nonnegative basis. The bound uses the largest homogeneous numerator and weight errors and divides by the minimum stored weight. Refinement rejects a result above `2^-44 × max(1, largest absolute input control coordinate)`. The stroke operation uses the same relative position budget at the emitted coordinate scale. These bounds describe the new authored geometry. Skia still applies the separate 0.25 physical-pixel rendering policy. General curved Booleans, curved stroke expansion, bitmap tracing, periodic refinement, multi-span elevation, and arbitrary knot removal require separate mathematical approval.

## Shared-region model

`SharedRegionModel` carries immutable ordered boundaries and channels. A channel has one built-in function per region. `GraphEditor.SharedRegions` and `TimelineEditor.SharedRegions` use the same portable model, render each function at the configured scale, and share the validated boundary gesture. A drag publishes the candidate shape and commits one history action on release. An invalid final position restores the pre-gesture model. Diagnostics identify the boundary, the channel and the failed continuity order, with the tolerance and suggested values or slopes to adjust.

For a region `[a,b]` with function `f` on `[u0,u1]`, evaluate `f(u0 + (u1-u0) × (x-a)/(b-a))`. Moving a boundary changes `a` or `b` of its two neighboring regions for every channel. The local parameter functions and endpoint values stay fixed. An order-`k` derivative with respect to `x` scales by `(old width / new width)^k`. Compare one-sided values and slopes after remapping. Splitting restricts the old local function on each side. Merging removes the shared boundary and stores the functions as a piecewise definition inside the resulting region. Linked endpoint values update both eligible two-key definitions together. Independent endpoints can have jumps. An explicit C0 or C1 constraint validates the resulting candidate. The horizontal axis accepts any supported finite domain and authored unit.

The existing Application Review fixture has a shared-region option with five channels and four unequal distance regions. It uses a GraphEditor in the main window and a TimelineEditor in Settings. Both definitions live in the project's v4 resource library. Both C# styles construct the same runtime objects. [Format](PdformV4.md) · [Application Review](../samples/PD.Samples.ApplicationReview/README.md)

## Generated-source workflow

The Inspector opens the selected declaration using the generator's stable element ID map. The read-only C# view highlights the bounded generated source syntax and compares the last committed form revision with the current revision. Its reference view uses the registered control properties and event argument types and the form's binding and command declarations. The build panel groups compiler diagnostics with file and position while keeping the raw SDK output available. Build, Run, and generated-file publication continue to use the established ownership checks.

## Verification

| Windows configuration | Passed | Failed | Skipped | Phase B IDs and names retained | Original frame hashes |
| --- | ---: | ---: | ---: | ---: | ---: |
| Debug x64 | 485 | 1 | 0 | 471 | 8 |
| Debug x86 | 485 | 1 | 0 | 471 | 8 |
| Release x64 | 485 | 1 | 0 | 471 | 8 |
| Release x86 | 485 | 1 | 0 | 471 | 8 |

The pre-existing `ShowsAndHidesIndependentlyWithoutMovingResizingActivatingOrReordering` integration test fails its native window rectangle comparison in all four configurations. The pre-Phase C placement-review binary reproduced the same assertion failure on the current Windows desktop. The initial Phase C attempt also found a preference default inconsistency, corrected before the final matrix. [Final matrix logs and TRX files](../artifacts/m6-phase-c/final-verification/) · [Pre-Phase C reproduction](../artifacts/m6-phase-c/verification/native-pre-phase-c.log)

After that matrix, the shared-region editor gained controls for channel legend labels and strokes, and its endpoint field was corrected to follow the selected side. The Release x64 Designer build passed with zero warnings and errors. Owner desktop acceptance covers both changes.

The solution, Windows sample projects, Designer, and the generated review application built with zero warnings and errors. Both source styles passed Release x64 native smoke. All eight independent application dependency manifests contain zero Designer or Serialization assemblies. Reopening and regenerating the three-form review project preserved the bytes of `Program.cs`, `Application.csproj`, and `FormAppearance.cs` in both styles. Offscreen replay rendered all five channels in both controls and verified that moving a boundary changed the graph frame while the other control retained its accepted model. Tests exercised variable-face selection with the installed Windows Bahnschrift face, and the pinned mathematics package still matches SHA-256 `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`. [Regeneration and offscreen replay](../artifacts/m6-phase-c/performance/offscreen.log)

## Performance

The matched Release x64 application benchmark used the same Phase B review project and operation counts. An early Phase C run allocated an extra 1.94 MB per three-form realization after enabling automatic per-character system fallback. Keeping explicit installed-family selection and restoring the scaffold's prior fallback behavior returned realization and shared publication allocations to within 4 KiB of Phase B. The 5,000-target notification workload used 7.08 MB per operation in the final run and 7.40 MB in the matched Phase B run. The timing and allocation samples characterize these workloads on this machine. [Phase B application workload](../artifacts/m6-phase-c/performance/phase-b-application.csv) · [Early Phase C workload](../artifacts/m6-phase-c/performance/phase-c-application.csv) · [Final Phase C workload](../artifacts/m6-phase-c/performance/phase-c-application-final.csv)

| Final Release x64 probe | Samples | Median CPU preparation | Median managed bytes |
| --- | ---: | ---: | ---: |
| Move a shared boundary and prepare a five-channel, four-region plot | 30 | 0.055 ms | 28,264 |
| Commit one cubic control-point edit and prepare the form | 30 | 0.071 ms | 43,616 |
| Replace the shell style and prepare a synthetic 5,000-control tree | 12 | 69.07 ms | 26,365,392 |

The separate large-form run measured 1,498 ms median initial realization, 125.86 MB mean managed allocation, and 49.87 ms median property commit with inspector and snapshot preparation at 5,000 elements. The earlier Phase B runs used 15 samples and yielded lower medians on this workload. Phase C's large-form run used five samples before the fallback adjustment. That timing difference remains unresolved. [Large-form benchmark](../artifacts/m6-phase-c/performance/phase-c-realization.csv) · [Probe results](../artifacts/m6-phase-c/performance/offscreen.csv)

## Owner desktop acceptance

From the original checkout, launch [PD Designer](../src/PD.Designer.App/bin/Release/net10.0/win-x64/PD.Designer.App.exe), or build and run it with `dotnet run --project src/PD.Designer.App/PD.Designer.App.csproj -c Release -a x64`. Open the [Readable review project](../artifacts/m6-phase-c/review-final/Readable/Application.pdproject) to try the shared-region example. Owner desktop acceptance is pending.

| Workflow | What to verify |
| --- | --- |
| Workspace and placement | In a new preference profile, check the dark reference workspace. Load a local theme and switch to light. Add an attached context menu to a Canvas, then drag two controls onto it. Select both, move and align them, and Undo/Redo. Check a StackPanel or GridPanel drop against its preview. |
| Typography and vector | Import a permitted TTF or OTF, adjust a supported variable axis and tracking, and apply it to a control. Save, reopen, and Preview. Create native glyph outlines from a licensed specimen. Try a rectilinear Boolean, straight stroke outline, knot insertion, and a clipped compound path. |
| Shared regions | Move one interior boundary in the five-channel plot. At an independent join with different endpoint values, switch sides and check that the field shows the selected value. Change a channel's legend label and stroke. Try a continuity violation, split and merge, then use Undo/Redo. Save All, reopen, and use interactive Preview. |
| Generated code | Select a control, open Readable source, change a property, and compare the revision. Follow an event template to a handwritten partial. Export and build the review app, then open Main and Settings. |
