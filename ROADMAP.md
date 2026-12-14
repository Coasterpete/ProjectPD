# ProjectPD roadmap

ProjectPD is cross-platform and vector-first by design, with Windows as the first implementation target.

M0 through M7 Phase A describe the native implementation preserved at `pd-native-final`. The active Windows desktop migration follows M8 below.

## M0 framework foundation

- Register ten class libraries, including the platform-independent `PD.Platform` and the Windows-specific `PD.Platform.Windows`, plus the MSTest project in `ProjectPD.slnx`.
- Reserve `src/PD.Platform.Linux/` and `src/PD.Platform.MacOS/` for future backends.
- Target `net10.0` in every project with nullable reference types and implicit usings enabled.
- Keep zero project-to-project references. Limit NuGet dependencies to the MSTest project.
- Verify restore, Debug and Release builds, and MSTest discovery and execution.

## M1.1 platform-independent windowing contracts

- Define the public backend, dispatcher, and window contracts in `PD.Platform`, together with window creation options, logical size and state, and resize and close event data.
- Document threading, resource ownership, and the window and dispatcher lifecycles. Reserve native implementation and lifecycle verification for backend milestones.
- Keep `PD.Platform` independent. Allow `PD.Tests` to reference it for headless tests of the concrete types.

See [Platform architecture](docs/PlatformArchitecture.md) for contract details.

## M1.2 native Windows windowing foundation

- Add internal Win32 class registration and top-level windows in `PD.Platform.Windows`. Create windows hidden with Unicode titles and configurable resizing. Provide visibility, client measurement, and deterministic cleanup on the creating thread.
- Keep native handles and interop types internal. Preserve all eight M1.1 contracts. Allow `PD.Platform.Windows` to reference `PD.Platform` and `PD.Tests` to reference both projects.
- Verify native lifecycle, failure recovery, and interoperability through bounded Windows integration tests. Keep headless verification independently runnable.

See [Windows windowing](docs/WindowsWindowing.md) for the implementation and verification details.

## M1.3 Windows backend and dispatcher integration

- Add the Windows backend factory and bind each initialized backend to its Windows UI thread and message queue.
- Run native messages and managed FIFO callbacks in the Windows dispatcher. Wake the idle loop for work or shutdown, and propagate callback failures on the managed side.
- Implement the platform window contract over the M1.2 primitive, including effective state, resize notification, cancellable close, and deterministic cleanup.
- Verify the headless and native suites under Debug and Release with x64 and x86 Windows test processes. ARM64 verification remains pending.

See [Dispatcher architecture](docs/DispatcherArchitecture.md) for lifecycle, scheduling, and nested-loop behavior.

## M1.4 Windows window lifecycle hardening and standalone application

- Recognize native teardown before closure notification, retain disposal requests across reentrancy and retry, and invalidate the HWND association before delivering `Closed`.
- Deliver each `Closed` subscription once in order and preserve callback failures through cleanup. Apply pending window state after a successful show and protect the first dispatcher run from window callback reentrancy.
- Register the framework-dependent `PD.Samples.Windowing` executable. The sample selects the Windows backend at its entry point and uses the platform contracts for application behavior and deterministic disposal.
- Verify window state, lifecycle, and dispatcher concurrency on Windows under Debug and Release in x64 and x86. ARM64 verification remains pending.

See the [windowing sample guide](https://github.com/Coasterpete/ProjectPD/blob/pd-native-final/samples/PD.Samples.Windowing/README.md) and [Windows windowing](docs/WindowsWindowing.md).

## M1.5 DPI awareness and display scaling

- Define per-window scale and effective logical and backing-pixel client dimensions in `PD.Platform`.
- Use Per-Monitor V2 for ProjectPD windows on Windows, including DPI-aware initial sizing, native frame adjustment, and scaling transitions with coherent notifications.
- Display current scale and effective client dimensions in the standalone sample title. Verify conversions, the native window lifecycle, and scaling behavior. [Display scaling and verification](docs/DisplayScaling.md)

## M1.6 windowing foundation review

- Review Windows windowing, DPI, dispatcher behavior, public APIs, and dependencies before rendering work. Record the ordinary resize reentrancy and host callback failure reproductions and the remaining mixed-DPI verification requirements. [Windowing foundation review](docs/WindowingFoundationReview.md)

## M1.6.1 windowing corrections and vector-first requirements

- Serialize the publication of reentrant Windows resize and DPI notifications and retain coherent logical size, pixel size, and scale during event delivery.
- Associate unscoped native callback failures with the Windows backend that owns the window. Report them at `Run()` or after backend disposal has performed cleanup.
- Establish backend-independent mathematical geometry, scalable vector assets, logical drawing, adaptive approximation, rasterization, and native presentation as future architecture requirements. Preserve the source geometry for editing, serialization, and code generation. [Vector geometry requirements](docs/VectorGeometryRequirements.md)
- Prepare the rendering candidate evaluation criteria for owner review. [Rendering requirements](docs/RenderingRequirements.md#candidate-evaluation)

## M2.1 rendering architecture and backend evaluation

- Compare SkiaSharp, Cairo, Direct2D and DirectWrite, WebGPU, and independent rasterization using common geometry, quality, deployment, typography, lifecycle, and performance criteria. Record package evidence and define a shared diagnostic scene. [Backend evaluation](docs/RenderingBackendEvaluation.md)
- Recommend SkiaSharp CPU rasterization with Win32 GDI presentation for an initial Windows x64/x86 prototype. Propose renderer-independent drawing and geometry, internal Windows attachment, and on-demand paint scheduling. Approve the backend and prototype scope before proceeding. [Architecture proposal](docs/RenderingArchitectureProposal.md)

## M2.2 Windows rendering prototype

- Implement an internal CPU pixel exchange, a SkiaSharp CPU adapter, and Win32 GDI presentation. Verify offscreen drawing, native paint and invalidation, resize and DPI handling, and deterministic teardown with the rendering sample on Windows x64 and x86. [Rendering foundation](docs/RenderingFoundation.md) · [Windows presentation and verification](docs/WindowsPresentation.md)
- Preserve the bounded diagnostic fixture and track the baseline placement assertion, bounded restore follow-up, genuine mixed-DPI behavior, ARM64, non-Windows runtime, and Windows-owned nested loops. [M2.2 follow-up register](docs/WindowsPresentation.md#m22-follow-up-register)

## M2.3.1 portable drawing and vector geometry

- Implemented double-precision primitives and four typed path segments in the independent `PD.Geometry` assembly. Implemented solid-brush drawing and immutable command lists with shared Skia CPU replay. Verified direct conversion against the physical-pixel budget and checked both original diagnostic variants. [Geometry API](docs/GeometryArchitectureProposal.md) · [Drawing API](docs/DrawingApiProposal.md) · [Fidelity evidence](docs/VectorFidelityTestPlan.md)
- Kept the prototype attachment and used a compatibility translation for native replay. Identified portable frame integration and gradient realization as the next work. [Prototype migration](docs/DrawingApiProposal.md#prototype-migration) · [Native follow-up register](docs/WindowsPresentation.md#m22-follow-up-register)

## M2 portable rendering phases

| Phase | Scope |
| --- | --- |
| A. Complete portable drawing and native frame integration | Present immutable command lists through the portable CPU frame boundary. Add linear and radial gradients, establish independent zoom and pan diagnostics, and verify native painting and byte-identical original diagnostic frames. [Drawing API](docs/DrawingApiProposal.md) · [Reference verification](docs/VectorFidelityTestPlan.md#m2-phase-a-verification) |
| B. Advanced mathematical vector geometry and spline capabilities | Share numerical kernels with QuantumDynamixLib. Add authored curve and graph mathematics, fitting, arc length, geometric queries, bounded Skia conversion, and diagnostic views. [Implementation and public API](docs/QuantumDynamixLibMathematicsReviewProposal.md) |
| C. Typography, images, and vector assets | Provide portable text, raster image drawing, and editable vector assets with bounded SVG interchange. [Implementation and verification](docs/PhaseCAssets.md) |
| D. Rendering laboratory, optimization, and consolidation | Profile certified conversion and native replay, reuse bounded resources, and measure matched rendering workloads. [Performance and verification](docs/PhaseDRendering.md) |

M2 Phase D is complete. The recorded QuantumDynamixLib quadrature slowdown remains a separate SDK optimization item. [Phase D verification](docs/PhaseDRendering.md#verification)

## M3 retained visual trees, layout, and property infrastructure

- Establish dispatcher-owned visual trees, typed authored properties, coherent layout snapshots, and portable geometric hit testing.
- Provide overlay, stack, canvas, grid, and border layout in logical units. Compose immutable local command lists and retain compatible CPU surface caches.
- Attach a retained tree through the existing native Windows paint lifecycle. Demonstrate nested layout, resizing, property and visibility changes, and hit diagnostics in the rendering sample.
- Verify the x64/x86 matrix and measure retained update, replay, and resize costs. [M3 APIs, verification, and performance](docs/M3RetainedVisuals.md)

## M4 Phase A input and interaction infrastructure

- Provide portable pointer, keyboard, text, cursor, routed-event, focus, capture, and drag infrastructure.
- Associate native spatial input with a successfully presented retained snapshot and validate live ownership throughout routing.
- Demonstrate keyboard navigation, transformed handles, captured panning, and editable weighted splines in the retained rendering sample. [M4 Phase A APIs and verification](docs/M4InputInfrastructure.md)

## M4 Phase B controls, styling, and themes

- Add desktop controls with portable behavior, keyboard and pointer interaction, drawing templates, and inspectable accessibility semantics.
- Add typed style setters, selectors, inheritance, scoped resources, and runtime theme replacement through the retained property system.
- Add committed Unicode text editing with a portable clipboard service, binary64 ranges, scrolling, and single-selection lists and dropdowns.
- Demonstrate the same controls with two opt-in appearances in the standalone gallery. [M4 Phase B architecture and verification](docs/M4ControlsAndThemes.md) · [Control gallery](https://github.com/Coasterpete/ProjectPD/blob/pd-native-final/samples/PD.Samples.Controls/README.md)

## M4 Phase C application workspaces and advanced controls

- Add logical grid spans, dock and split layout, document tabs, and deterministic in-window workspace state.
- Share retained menu and popup infrastructure. Add tools, status information, tree navigation and typed property inspection.
- Edit graph and timeline data through shared transactions and history. Certify scalar plots within the existing physical-pixel allowances.
- Add portable custom chrome and owned dialogs with the Windows backend. Demonstrate the approved controls in the standalone workspace sample.
- Verify the Windows x64 and x86 matrix and record desktop observations and performance. [Architecture and verification](docs/M4WorkspaceArchitecture.md)

## M5 Phase A visual authoring

- Author a window in memory using the standalone ProjectPD designer and public framework controls.
- Place controls through pointer capture and layout-aware drop targets. Edit the hierarchy and typed properties, undo changes, and interact with a fresh preview.
- Verify the Windows x64 and x86 matrix, desktop workflow, and designer performance. [Designer architecture](docs/M5DesignerArchitecture.md)

## M5 Phase B document persistence and deterministic C# generation

- Save and reopen version 1 `.pdform` documents with typed values, original mathematical geometry, embedded assets, and event declarations.
- Generate C# through the public runtime APIs. Use ownership manifests for generated files and optional create-new code-behind for standalone .NET 10 projects.
- Use the Windows designer to preview generated source, export, and build or run a trusted project explicitly. [Designer architecture](docs/M5DesignerArchitecture.md) · [Developer tutorial](docs/M5DesignerTutorial.md)

## M5 Phase C advanced vector, template, and theme authoring

- Author editable vector assets, clipping paths, icons, drawing appearances, styles, and themes with the existing ProjectPD controls.
- Preserve curve families, knots, weights, parameterization, and mathematical graph and timeline definitions through persistence and generated runtime code.
- Use version 2 for advanced resources and keep canonical version 1 output for compatible designs. Prepare supported localized designer edits incrementally.
- Defer robust path Booleans, exact spline refinement beyond interval splitting, bitmap tracing, cross-channel shared partitions, independent region functions, and general visual-tree templates. [Phase C architecture](docs/M5DesignerArchitecture.md#m5-phase-c-advanced-authoring)

## M6 Phase A Windows framework refinement and designer usability

- Improve practical Windows authoring across the designer workspace, property editors, artboard, and vector, appearance, graph, and timeline tools. Refine control behavior, diagnostics, and responsiveness using the existing ProjectPD architecture.
- Qualify native Windows behavior and exercise the opt-in Snap Layout, UI Automation, and IMM32 pilots under the available desktop conditions. Exercise the neutral Curve Review form through independent generation, compilation, and execution. [Approved proposal](docs/M6PhaseAProposal.md) · [Architecture and verification](docs/M6PhaseA.md)

## M6 Phase B data binding, animation, multi-window projects, and application development infrastructure

- Add typed binding, observable collections, shared commands, scoped shortcuts, and property animation to the portable runtime.
- Extend Designer with project tabs, multi-form generation, shared resource validation, and application shell authoring. Keep `.pdform` versions 1 and 2 usable alongside version 3. [Approved proposal](docs/M6PhaseBProposal.md) · [Implementation and verification](docs/M6PhaseB.md)

## M6 Phase C advanced visual authoring, typography, and mathematical editing

- Establish functional Designer appearance, typography, vector authoring, exact spline refinement, synchronized graph and timeline editing, and the generated C# learning workflow.

## M6 Phase D Professional UI Polish and Production Readiness

- Add replaceable light and dark reference themes, reusable artboard and runtime grids, clearer mathematical editors, and checkout discovery for generated projects. Windows automated verification and owner acceptance are tracked in the [Phase D completion report](docs/M6PhaseD.md). The [final M6 efficiency report](docs/M6Efficiency.md) records the grid replay optimization and artifact retention policy.

## M7 Phase A Designer professionalization, preferences, and customization

- Consolidate Designer commands, menu organization, shortcuts, preferences, appearance, and workspace management.
- Add shareable Designer themes, independent interface scaling, clipboard authoring, improved artboard and plot navigation, and dockable Output and Generated Source. [Architecture, verification, and owner acceptance](docs/M7PhaseA.md)
- Ship Overpass Mono as the Designer's default and document the workspace with actual Windows application captures. [Historical PD Designer gallery](https://github.com/Coasterpete/ProjectPD/blob/pd-native-final/README.md#pd-designer)
- Make resources discoverable where they are used: double-click and placeholder activation, contextual commands, Inspector selectors, a dockable Resources browser, and graph, timeline, and vector editors docked beside the artboard. [Resource authoring](docs/M7PhaseA.md#resource-authoring-and-discovery)
- Edit brushes visually everywhere they are used, with swatches, live preview, one Undo step per gesture, and explicit shared-brush editing. [Brush editing](docs/M7PhaseA.md#brush-editing)
- Add fixed-width plot strokes that stay uniform under independent axis zoom, stored in `.pdform` v6 only when used. [Fixed-width strokes](docs/M7PhaseA.md#fixed-width-plot-strokes) · [Form version 6](docs/PdformV6.md)

## M8 — Avalonia stabilization and Windows qualification

- Adopt the approved open-source Avalonia Windows and software rendering stack, retaining the certified ProjectPD drawing bridge and mathematical model.
- Port visual authoring and code-only generation, protect existing applications and documents, and verify generated applications and the Designer on Windows. [Migration architecture](docs/AvaloniaArchitecture.md) · [Designer tutorial](docs/M5DesignerTutorial.md)
- Refine the Avalonia Designer with scoped, customizable commands, per-user interface and hit-target preferences, and larger pointer targets across workspace and mathematical editing controls.
- Integrate the verified shared mathematics function package with the visual Function Library, reusable picker, plot and transition resources, diagnostics, and independent C# exports. Restore resource search, exchange, and docked editing in the same refinement.
- Share grid rendering and authored-coordinate snapping across the artboard and mathematical editors. Keep workspace appearance and navigation independent of generated applications.
- Refine the PDV Studio shell, unified preferences, property and resource editors, layout workflows and project feedback. Include independent Studio colors and Low Contrast Dark across owned dialogs and editor workspaces. [Professional authoring guide](docs/DesignerUserGuide.md)
- Complete owner desktop acceptance. The owner authorized M9 while M8 remains open.

[M8 qualification record](docs/M8Qualification.md) · **Incomplete pending acceptance.** PDV Studio is the official product name. M8 includes the [temporary logo and Windows branding](assets/branding/README.md). ProjectPD remains the repository and SDK identity.

## M9 — Application Structure and Advanced Window Design

Implemented on `development/application-structure` while M8 remains open. [Implementation and qualification](docs/M9Qualification.md).

- Organize window authoring into levels so authors can work on application structure, individual windows and the controls within each window.
- Provide visual navigation between levels, windows and pages while retaining the current editing context.
- Define reusable components and show where each component is used across windows.
- Make window relationships visible and editable, including startup, ownership and modal or modeless behavior.
- Maintain compatible form and project reads, a verified local mathematics feed, safe generation and independent consumer verification.

Owner review and native acceptance remain open. M10 was authorized while these checks remain outstanding.

## M10 — SDK and Windows distribution

Implemented locally on `development/windows-distribution`. [Qualification and release gates](docs/M10Qualification.md) · [Measurements](docs/M10Performance.md)

- Provide graphical x64 and x86 Windows installers, self-contained and framework-dependent ZIP editions, separate symbols and SHA-256 inventories.
- Package the runtime SDK and verify independent consumers and generated applications.
- Refine structure navigation, component exchange, validation and mathematical resource creation. Add engineering telemetry using the existing vector replay path.
- Keep installer lifecycle, clean Windows, native usability, historical parity and intermittent x86 allocation checks open. Owner review precedes publication. No release has been published.

## M11 — Cross-platform qualification

- Qualify Linux and macOS after separate authorization and access to suitable native environments.

Accelerated rendering remains deferred pending evidence and owner approval. Each milestone begins after owner approval.
