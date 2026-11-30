# M3 retained visuals, properties, and layout

M3 adds a logical visual tree and a committed snapshot used by both portable hit testing and rendering. Application composition chooses the renderer. The technical sample selects the existing Skia CPU renderer and Win32 presentation. [Rendering foundation](RenderingFoundation.md) · [Phase D fidelity and caches](PhaseDRendering.md)

| Project | Responsibility |
| --- | --- |
| `PD.Core` | Typed local property values, visual ownership, staged updates, snapshots, command composition, and geometric hit queries. References `PD.Geometry`, `PD.Rendering`, and `PD.Platform`. |
| `PD.Layout` | Logical measure and arrange, constraints, and five layout containers. References `PD.Core`, `PD.Geometry`, and `PD.Rendering`. |
| `PD.Platform.Windows` | Attaches a retained tree to a window and manages the native paint lifecycle. Its shared dependencies include `PD.Core`. |
| `PD.Rendering`, `PD.Rendering.Skia`, `PD.Geometry` | Portable recordings and the opaque CPU renderer token, Skia realization, and authoritative geometry respectively. The CPU pixel exchange remains internal. |
| `PD.Controls`, `PD.Input`, `PD.Themes`, `PD.Designer`, `PD.Serialization` | Future control, routing, theme, editing, and document layers. |

## Typed properties and authoring

Register static descriptors with an owner type. For an attached property, specify the accepted target independently from the declaring owner. A read-only registration returns a key. Its owner can hold the key privately and publish the typed descriptor for reads. Defaults and authored values pass the same typed validation. An instance can validate relationships among its properties before the change is stored. M3 resolves **local value → registered default**. Future precedence would be animation, local literal or binding result, style, theme, inherited value, then default.

```text
PropertyMetadata<T>(T defaultValue, PropertyEffects effects = None, Func<T,bool>? validate = null)
PropertyMetadata<T>.DefaultValue : T
PropertyMetadata<T>.Effects : PropertyEffects
PropertyMetadata<T>.Validate : Func<T,bool>?
PropertyEffects = None | Measure | Arrange | Render | HitTest

Property<T>.Register<TOwner>(string name, PropertyMetadata<T> metadata) -> Property<T>
Property<T>.RegisterAttached<TOwner,TTarget>(string name, PropertyMetadata<T> metadata) -> Property<T>
Property<T>.RegisterReadOnly<TOwner>(string name, PropertyMetadata<T> metadata) -> PropertyKey<T>
Property<T>.Metadata : PropertyMetadata<T>
PropertyKey<T>.Property : Property<T>
PropertyDefinition.GetRegisteredProperties(Type targetType) -> IReadOnlyList<PropertyDefinition>
PropertyDefinition members: Name, OwnerType, TargetType, ValueType, DefaultValue, Effects, IsAttached, IsReadOnly

PropertyObject.CheckAccess() -> bool
PropertyObject.GetValue<T>(Property<T> property) -> T
PropertyObject.TryGetLocalValue<T>(Property<T> property, out T value) -> bool
PropertyObject.SetValue<T>(Property<T> property, T value)
PropertyObject.ClearValue<T>(Property<T> property)
PropertyObject.GetAuthoredValues() -> IReadOnlyList<LocalPropertyValue>
PropertyObject.PropertyChanged : Action<PropertyObject,PropertyChange>?
PropertyObject protected SetValue<T>(PropertyKey<T> key, T value)
PropertyObject protected ClearValue<T>(PropertyKey<T> key)
PropertyObject protected virtual ValidatePropertyValue<T>(Property<T> property, T value)
PropertyObject protected virtual OnPropertyChanged(PropertyChange change)

LocalPropertyValue(PropertyDefinition Property, object? Value)
PropertyChange(PropertyDefinition Property, object? OldValue, object? NewValue,
               bool HadLocalValue, bool HasLocalValue)
```

Validation and equality checks can read retained state and must be free of mutation. A rejected edit leaves the local value and dirty state intact. Registration can initialize a descriptor while another type is validating. Inspector discovery initializes the target hierarchy base-first. Attached descriptors from other owners become discoverable when those owners register. For example, a tool can inspect `typeof(Canvas)` to initialize its built-in placement descriptors before inspecting a child.

An explicitly assigned default remains a local value. A change in local presence notifies observers even when the effective value compares equal. Only an effective change triggers metadata effects. Measure implies arrange and composition. Arrange preserves valid measurement and redraws from the new placement. Render effects rerecord local content where applicable. Built-in transform, clip, visibility, and z-order edits reuse unchanged recordings. Hit-only changes publish fresh hit state with the existing frame commands.

Property delivery invokes the protected hook and the captured observers in order. Reentrant commits join a thread-local FIFO, with up to 256 commits per drain. The next commit is rejected before being stored. The drain continues after an observer throws, then rethrows the first failure and records additional failures when possible. Edits and dirty flags already committed remain effective. Notification arguments retain each committed transition even when a later edit has already changed the current value.

Authoring values must be immutable, including reference-type values supplied by application property definitions. The store uses equality and never observes in-place mutations. An editor edits immutable values by replacing them. If an application maintains mutable external state, it should keep that state outside the property store, copy the needed values into immutable geometry and drawing resources, and explicitly invalidate measure, arrange, or render when the state changes. An old snapshot retains the geometry and immutable command inputs captured at publication.

Applications and editors can inspect registered properties, save writable local values in declaring assembly, type, and property name order, and preserve authored child order. Stable asset identifiers and a persisted document format remain future decisions. The same property calls, visual edits, and mathematical drawing APIs are suitable for generated and handwritten C#.

## Visual tree and snapshots

```text
Visual()
Visual.Parent : Visual?
Visual.Children : IReadOnlyList<Visual>
Visual.Tree : VisualTree?
Visual.ZIndex : int
Visual.Visibility : Visibility
Visual.LocalTransform : Affine2D
Visual.ClipToBounds : bool
Visual.Clip : Path2D?
Visual.HitTestMode : HitTestMode
Visual.HitGeometry : Path2D?
Visual.AddChild(Visual child)
Visual.InsertChild(int index, Visual child)
Visual.RemoveChild(Visual child) -> bool
Visual.MoveChild(int oldIndex, int newIndex)
Visual.Reparent(Visual newParent, int index)
Visual.InvalidateRender()
Visual protected virtual GetLocalBounds() -> Rect2D
Visual protected virtual OnRender(DrawingContext context, Rect2D localBounds)
Visual protected virtual OnAttachedToTree(VisualTree tree)
Visual protected virtual OnDetachedFromTree(VisualTree tree)

VisualTree(IPlatformDispatcher dispatcher)
VisualTree.Dispatcher : IPlatformDispatcher
VisualTree.Root : Visual?
VisualTree.Snapshot : VisualSnapshot?
VisualTree.Update(Size2D viewportSize) -> VisualSnapshot
VisualTree.RequestUpdate()
VisualTree.Dispose()

VisualSnapshot.Version : long
VisualSnapshot.ViewportSize : Size2D
VisualSnapshot.Commands : DrawingCommandList
VisualSnapshot.TryGetPlacement(Visual visual, out VisualPlacement placement) -> bool
VisualSnapshot.TryConvertPoint(Visual? source, Visual? target, Point2D point, out Point2D result) -> bool
VisualSnapshot.HitTest(Point2D viewportPoint, GeometryQueryOptions? geometryOptions = null) -> VisualHit?
VisualPlacement(Rect2D LocalBounds, Rect2D ArrangedBounds, Size2D? DesiredSize,
                Affine2D LocalToViewport, bool IsVisible)
VisualHit(Visual Visual, Point2D LocalPoint)

Visibility = Visible | Hidden | Collapsed
HitTestMode = Bounds | Geometry | ChildrenOnly | None
```

The writable visual properties have corresponding public static typed `...Property` descriptors. An unattached subtree has a creating thread and can be edited on that thread. A tree must be constructed on its dispatcher thread. A visual has one parent or is the root of one tree. Inserting a child requires an unparented and detached node. Move indices refer to the final authored order. Reparenting under a new parent inserts at the given index and preserves same-tree attachment. A move between trees requires detachment first and the same creating thread.

Structural edits validate before mutation. They commit all ownership and links before lifecycle callbacks. Attachment invokes callbacks in preorder and detachment uses reverse preorder. An exception leaves the completed edit in effect, delivers the remaining hooks, and propagates the primary exception. Structural changes during lifecycle delivery or snapshot preparation are rejected. A visual has managed lifetime. Removing it detaches its subtree while preserving links inside that subtree. Disposing a tree unbinds native presentation, detaches its root, and releases its reference to the published snapshot.

Parents draw before children. Siblings draw in ascending z-order, breaking ties by the authored child list. The default is z-index zero, visible, identity transform, bounds-based hit testing, empty plain-visual bounds, and no clip. Hidden subtrees participate in layout and retain placements while drawing and hits are suppressed. Collapsed branches are omitted. A layout element is a layout root or child of another layout element. Plain visuals can act as unmanaged overlays under layout.

A successful preparation publishes one snapshot and increments its version once. Clean updates reuse the current snapshot. Previous snapshots can be queried across threads and retain their captured topology, placements, hit geometry, and recording. Visual references returned from snapshots identify live objects, whose mutable state still belongs to the creating thread. A plain visual can override local bounds and record drawing. A layout visual receives local bounds starting at zero with its arranged extents.

## Logical layout

```text
LayoutConstraint(double? width, double? height)
Thickness(double uniform)
Thickness(double left, double top, double right, double bottom)
LayoutAlignment = Stretch | Start | Center | End
Orientation = Horizontal | Vertical

LayoutElement.Width, Height : double?
LayoutElement.MinWidth, MinHeight : double
LayoutElement.MaxWidth, MaxHeight : double?
LayoutElement.Margin, Padding : Thickness
LayoutElement.HorizontalAlignment, VerticalAlignment : LayoutAlignment
LayoutElement.InvalidateMeasure()
LayoutElement.InvalidateArrange()
LayoutElement protected virtual MeasureOverride(LayoutConstraint available) -> Size2D
LayoutElement protected virtual ArrangeOverride(Rect2D contentBounds)
LayoutElement protected MeasureChild(LayoutElement child, LayoutConstraint available) -> Size2D
LayoutElement protected GetChildDesiredSize(LayoutElement child) -> Size2D
LayoutElement protected ArrangeChild(LayoutElement child, Rect2D slot)

OverlayPanel()
StackPanel()
StackPanel.Orientation : Orientation
StackPanel.Spacing : double
Canvas()
Canvas.GetLeft(LayoutElement child) -> double
Canvas.SetLeft(LayoutElement child, double value)
Canvas.GetTop(LayoutElement child) -> double
Canvas.SetTop(LayoutElement child, double value)
GridPanel()
GridPanel.Rows, Columns : ImmutableArray<GridTrack>
GridPanel.GetRow(LayoutElement child) -> int
GridPanel.SetRow(LayoutElement child, int value)
GridPanel.GetColumn(LayoutElement child) -> int
GridPanel.SetColumn(LayoutElement child, int value)
GridTrack(GridUnit unit, double value, double min = 0, double? max = null)
GridUnit = Auto | Fixed | Star
Border()
Border.Child : LayoutElement?
Border.Background, BorderBrush : DrawingBrush?
Border.BorderThickness : double
```

Layout and container settings have corresponding typed property descriptors. Canvas and grid place their child settings in attached properties. Layout uses logical binary64 coordinates without pixel rounding. Authored sizes and thicknesses are finite and nonnegative. `LayoutConstraint` represents an unbounded axis with `null`. On a layout element, `null` denotes an automatic width or height or an unrestricted maximum. Minimums default to zero. Clearing a value restores its registered default. An explicit dimension is clamped to its minimum and maximum and can exceed its slot. Automatic measurement can report a desired size larger than the available space. Arrange uses the remaining slot for stretch, and uses the desired extent for automatic start, center, and end alignment. Minimum or explicit overflow can move centered and end-aligned content outside its slot. The visual clip determines whether it remains visible there.

Measurement subtracts margins and padding before calling the override. Reported desired size includes both. Arrangement removes margin from the slot, applies alignment and size limits, and gives the override a padded local rectangle. A container measures its direct layout children before arranging each non-collapsed layout child once. Measure dirtiness propagates to parents. A layout pass reuses compatible measurements and arrangements and stages all changed placements before publication. Overflow and exhausted convergence limits fail the update.

- **OverlayPanel** assigns the same slot to every child.
- **StackPanel** measures unbounded on its stacking axis. It defaults to vertical with zero spacing. Hidden children keep their slots and collapsed children consume no space or spacing.
- **Canvas** measures unbounded in both directions, then places desired sizes at finite left and top offsets, which can be negative. Its desired size describes positive reach from the padded origin.
- **GridPanel** clamps fixed tracks, measures auto tracks from child demand, and redistributes finite star space after minimum and maximum saturation. An unbounded star axis uses measured demand. Finite star measurement uses the resolved track size and auto tracks receive unbounded constraints on their own axis. Cross-axis demand can settle over up to eight sizing rounds. Arrangement uses the measured auto demand and resolves stars again against the final slot. An empty track list gives one star track. Cell indices beyond the tracks resolve to the final track. Auto track values are zero, fixed lengths are finite and nonnegative, and star weights are finite and positive. Track minimums can overflow an undersized slot.
- **Border** accepts one layout child through every child edit. Its uniform border thickness adds to padding. Background and border brushes default to empty. The border is painted inside the arranged bounds.

## Drawing, hit testing, and native paint

A visual maps coordinates through its local transform, then its layout translation, then its ancestors’ transforms. A clip is captured with the transform active where it was declared. The logical viewport constrains hits and the surface applies display scale. Layout placement is available separately from transformed coordinates. A snapshot point conversion uses `null` for viewport space and fails when a placement is missing, a required inverse is unavailable, or the mapped point overflows. Forward mappings can be singular.

Drawing uses the existing `DrawingContext`. M3 caches finished local command lists by visual, bounds, and content revision. Composing a frame reuses the immutable commands and their paths, text layouts, brushes, and asset identities. Phase D still owns realization caches per surface with exact device-map keys. The native adapter rasterizes complete frames. [Drawing API](DrawingApiProposal.md) · [Phase D cache limits](PhaseDRendering.md#conversion-and-resource-ownership)

Hits traverse in reverse draw order. Ancestor visibility, clips, and unavailable inverses prune branches. `ChildrenOnly` skips the visual itself and `None` prunes its branch. Rectangle hits use half-open bounds. Path hits and path clips use `GeometryQueries2D.ClassifyFill` in the node’s local coordinates, with a default distance tolerance of `1e-6`. Inside is a hit. Outside, boundary-band, and indeterminate results miss. Rendered stroke coverage, mathematical centerline proximity, and fill containment are distinct. Hit testing only reads captured geometry. [Geometry queries](QuantumDynamixLibMathematicsReviewProposal.md#length-and-queries)

```csharp
using PD.Core;
using PD.Platform;
using PD.Platform.Windows;
using PD.Rendering;
using PD.Rendering.Skia;

using IPlatformBackend backend = WindowsPlatform.CreateBackend();
backend.Initialize();
using IPlatformWindow window = backend.CreateWindow(new WindowOptions());
using var tree = new VisualTree(backend.Dispatcher) { Root = new PD.Layout.OverlayPanel() };
CpuRenderer renderer = SkiaRendering.CreateCpuRenderer();
using IDisposable host = WindowsRetainedRendering.Attach(window, tree, renderer, new ColorRgba32(255, 255, 255));
window.Closed += (_, _) => backend.Dispatcher.RequestStop();
window.IsVisible = true;
backend.Dispatcher.Run();
```

The composition signatures are `CpuRenderer SkiaRendering.CreateCpuRenderer()` and `IDisposable WindowsRetainedRendering.Attach(IPlatformWindow window, VisualTree tree, CpuRenderer renderer, ColorRgba32 clearColor)`. A window and tree must belong to the same dispatcher. The clear color must be opaque. Each can participate in one attachment at a time. A detached tree can be reused or updated headlessly. A window owns the presentation resources. Closing it or disposing either lease unbinds the tree and releases the surface through the original native lifetime rules.

The outer eligible `WM_PAINT` prepares layout and commands using the stable client viewport. Property edits inside layout or recording can invalidate the candidate and trigger up to eight attempts. Reentering a retained preparation is rejected for application calls. An incidental paint on another retained window defers its preparation to the outer dispatcher. The native paint path retains its requested, target, and presented generation checks. It can prepare during a Windows-owned sizing loop without pumping the managed FIFO. Logical size changes affect layout, physical size changes affect the surface, and scale-only changes with the same logical size can reuse layout. Idle windows do not self-schedule frames. Exposure and the one-shot restore paint keep their existing behavior. [Windows presentation](WindowsPresentation.md) · [Nested native loops](DispatcherArchitecture.md#nested-native-message-loops)

**Prepared and presented state.** `VisualTree.Snapshot` is the latest successfully prepared snapshot. A preparation failure leaves it unchanged. Replay or GDI transfer can fail after publication. In that case the last presented generation remains unchanged and the prepared snapshot may be newer than the pixels the user last saw. There is no public presented-snapshot API in M3. Future native pointer routing will need to select a presentation-coherent hit snapshot or suppress routing while prepared and presented generations differ. Native callback exceptions retain their existing managed reporting path. A later explicit update, visual edit, real native exposure, or eligible target change can retry. [Callback error ownership](DispatcherArchitecture.md#stop-disposal-and-failures)

## Verification and performance

The rendering sample adds `--retained`, `--retained-check`, `--benchmark-retained`, and `--benchmark-retained-native`. The interactive mode demonstrates nested grids, stacks, a canvas and border, changes in visibility, and an absolute-positioned geometric probe over live layout. The check mode exercises native initial paint, a coalesced change burst, command reuse, snapshot hits, and resizing before it exits.

Solution restore, RID-neutral Debug and Release builds, and all RID-specific sample and test builds finished with zero warnings or errors. MSTest discovery and execution preserved every Phase D case name and the eight diagnostic SHA-256 cases. The mathematics package still has SHA-256 `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`.

| Windows configuration | Original cases | Added cases | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: | ---: |
| Debug x64 | 295 | 29 | 324 | 0 | 0 |
| Debug x86 | 295 | 29 | 324 | 0 | 0 |
| Release x64 | 295 | 29 | 324 | 0 | 0 |
| Release x86 | 295 | 29 | 324 | 0 | 0 |

Both original standalone sample checks passed in the four builds. The windowing sample verified launch, resize and title, minimize and restore, and clean close. The rendering sample verified its offscreen scale series, native diagnostic replacement, resize, repeated restore and exposure, gradient laboratory, and mathematics views. Release x86 also passed the native asset-pixel check. The Release x64 asset captures and weighted-curve SVG were byte-identical to Phase D. Both Skia and HarfBuzz native binaries had the expected machine type in all four outputs.

The retained sample check exited successfully in all four builds. The Release x64 desktop capture verified a 790 × 485 client at 96 DPI before the edits and a 926 × 485 client afterward. This desktop showed an outline during cursor dragging. A programmatic resize during the active Windows sizing loop moved the grid border, and a native pixel probe confirmed paint at the new position before the loop ended. The later snapshot reported an empty hit at the original probe. Both screenshots and the native capture log are in `artifacts/m3`. Synthetic DPI transition tests passed. Genuine mixed-DPI, ARM64, and non-Windows operation remain unverified.

The benchmark uses the Phase D timer and allocation harness, with 30 warm-ups and 150 timed samples per operation and a separate first operation. The original diagnostic is replayed from both direct and retained commands for a matched comparison. The retained tile scene distinguishes creation, local property edits, initial layout and recording, clean and localized updates, hit-only traversal, command recording and reuse, geometric hits, rasterization, native paint, and native resize. Measurements cover CPU work, managed bytes per operation, and tracked surface resources. Desktop composition and native allocator internals remain outside that measurement boundary. [Phase D methodology](PhaseDRendering.md#measurement-procedure)

### Retained CPU timings

Release measurements used an Intel Core i7-14700KF, Windows build 26300, .NET 10.0.15, process affinity mask `0x1`, and tiered compilation disabled. Times are p50 / p95 / p99 in milliseconds. Managed allocation is per measured operation. The benchmark places the direct original diagnostic before the retained one, so the direct case pays its one-time initialization first. The matched steady-state cases submit the same commands.

| Workload | x64 ms | x86 ms | Managed bytes x64 / x86 |
| --- | ---: | ---: | ---: |
| Create 128 visuals | 0.006 / 0.009 / 0.011 | 0.004 / 0.010 / 0.011 | 20,504 / 15,372 |
| Insert and remove 128 children | 0.005 / 0.008 / 0.010 | 0.005 / 0.009 / 0.010 | 0 / 0 |
| Set 128 local properties | 0.006 / 0.011 / 0.015 | 0.006 / 0.012 / 0.015 | 3,072 / 1,536 |
| Initial layout and recording, 128 precreated tiles | 0.220 / 0.318 / 6.102 | 0.145 / 0.268 / 7.190 | 269,104 / 207,864 |
| Repeated clean update | <0.001 / 0.001 / 0.001 | <0.001 / 0.001 / 0.001 | 0 / 0 |
| Localized measure, arrange, and compose | 0.062 / 0.096 / 0.179 | 0.053 / 0.086 / 0.195 | 110,584 / 91,540 |
| Traversal and hit-only snapshot | 0.040 / 0.054 / 0.112 | 0.032 / 0.047 / 0.111 | 44,376 / 38,229 |
| Record 128 path commands | 0.002 / 0.005 / 0.005 | 0.002 / 0.005 / 0.006 | 8,512 / 4,288 |
| Rerecord one tile and compose | 0.047 / 0.064 / 0.155 | 0.037 / 0.056 / 0.154 | 64,904 / 51,800 |
| Move one tile and reuse every recording | 0.046 / 0.062 / 0.071 | 0.036 / 0.058 / 0.135 | 64,416 / 51,460 |
| Bounds hit test | 0.003 / 0.007 / 0.007 | 0.004 / 0.007 / 0.007 | 0 / 0 |
| Path fill hit test | 0.170 / 0.247 / 0.425 | 0.171 / 0.228 / 0.307 | 23,218 / 16,512 |
| Stable replay of 128 retained mathematical tiles | 0.808 / 0.947 / 1.060 | 0.866 / 1.080 / 1.187 | 721,341 / 379,537 |
| Localized layout, compose, and replay | 0.902 / 1.080 / 1.173 | 0.913 / 1.159 / 1.235 | 832,082 / 471,207 |
| Logical viewport resize of 128 tiles | 0.092 / 0.124 / 0.244 | 0.081 / 0.120 / 0.236 | 144,528 / 117,212 |
| Original diagnostic direct replay at 1280 × 720 | 0.180 / 0.294 / 0.316 | 0.185 / 0.366 / 0.433 | 26,408 / 15,496 |
| Original diagnostic retained replay at 1280 × 720 | 0.183 / 0.309 / 0.367 | 0.186 / 0.375 / 0.415 | 26,408 / 15,496 |

In the initial layout and recording row, the first operations took 27.805 ms on x64 and 28.594 ms on x86. The stable tile replay used 128 native paths, one per exact device transform, then recorded 23,040 cache hits and zero evictions on each architecture. The paired original diagnostics allocated the same managed bytes per draw. Phase D reported 26,412 bytes per 1280 × 720 diagnostic draw on x64 in its 1,000-frame series. [Phase D replay baselines](PhaseDRendering.md#earlier-workload-replay)

The preliminary x64 bounds probe took 0.1371 ms p50 and allocated 34,944 bytes per operation. Using an equivalent binary64 addition for pure translations brought the probe to 0.0034 ms and zero bytes. The general affine and fill-query paths still use `PD.Geometry`. The local property batch fell from 36,864 to 3,072 bytes per operation after the FIFO was reused across drains. Logical transforms already computed for the snapshot also serve command composition, with the original transform operations preserved at replay.

### Native paint timings

These measurements include synchronous Windows paint and GDI transfer. The sample resize alternates backing dimensions, so a new surface and its cold resources contribute to the measured operation.

| Workload | x64 p50 / p95 / p99 ms | x86 p50 / p95 / p99 ms | Managed bytes x64 / x86 |
| --- | ---: | ---: | ---: |
| Phase D original native paint, 1280 × 720 | 0.415 / 1.010 / 2.144 | 0.440 / 0.816 / 1.155 | 26,936 / 15,760 |
| Retained original native paint, 1280 × 720 | 0.420 / 0.660 / 1.046 | 0.451 / 3.484 / 7.344 | 27,168 / 15,900 |
| Native burst of 100 property edits and one paint | 1.988 / 2.422 / 3.692 | 2.058 / 3.687 / 4.743 | 360,584 / 219,355 |
| Native retained sample resize, layout, and paint | 12.213 / 14.511 / 26.490 | 12.270 / 15.080 / 16.226 | 1,315,500 / 820,800 |

The retained diagnostic paint medians stayed close to Phase D. The x86 tail was longer in this run. The x64 sample resize p99 exceeded 16.67 ms. Coalescing the native request before paint reduced repeated viewport checks during bursts. The preliminary x64 burst measured 2.194 ms p50 and 408,654 managed bytes per operation. Each final native run drew zero additional frames during its two-second idle check and released all tracked backing bytes on detach. Peak tracked backing payload was 5,190,936 bytes. [Phase D native presentation baselines](PhaseDRendering.md#native-presentation-and-idle)

The four `release-*-retained*.csv` reports in `artifacts/m3` include first-operation times, steady-state percentiles, and process-private memory samples. The directory also contains the TRX results, discovery output, sample logs, two retained screenshots, and verified legacy asset captures.

## Changed files

| Area | Added | Updated |
| --- | --- | --- |
| `src/PD.Core` | `CallbackFailures.cs`, `LayoutState.cs`, `Properties.cs`, `SnapshotBuilder.cs`, `SnapshotTransform.cs`, `Visual.cs`, `VisualSnapshot.cs`, `VisualTree.cs` | `PD.Core.csproj` |
| `src/PD.Layout` | `GridPanel.cs`, `LayoutElement.cs`, `LayoutPass.cs`, `LayoutValues.cs`, `Panels.cs` | `PD.Layout.csproj` |
| Rendering | `src/PD.Rendering/CpuRenderer.cs`, `src/PD.Rendering.Skia/SkiaRendering.cs` | `src/PD.Rendering/DrawingContext.cs`, `src/PD.Rendering/PD.Rendering.csproj` |
| `src/PD.Platform.Windows` | `WindowsRetainedRendering.cs` | `PD.Platform.Windows.csproj`, `Win32PlatformWindow.cs`, `Win32Window.Rendering.cs` |
| `samples/PD.Samples.Rendering` | `RetainedBenchmarks.cs`, `RetainedLaboratory.cs` | `PD.Samples.Rendering.csproj`, `Program.cs`, `RenderingBenchmarks.cs`, `README.md` |
| `tests/PD.Tests` | `RetainedLayoutTests.cs`, `RetainedPropertyTests.cs`, `RetainedVisualTests.cs`, `WindowsRetainedTests.cs` | `PD.Tests.csproj` |
| Documentation | `docs/M3RetainedVisuals.md` | Root `README.md`, `ROADMAP.md`, `docs/DispatcherArchitecture.md`, `docs/PhaseDRendering.md`, `docs/RenderingFoundation.md`, `docs/WindowsPresentation.md` |

M4 Phase A extends the native retained attachment with a presentation-coherent input route. [Input, focus, and capture architecture](M4InputInfrastructure.md)

## Remaining scope

M3 leaves grid spans, scrolling, virtualization, docking, logical control trees, input routing, focus, capture, drag-and-drop, styling, binding, animation, document persistence, code generation, accelerated rendering, and new OS backends for later milestones.

