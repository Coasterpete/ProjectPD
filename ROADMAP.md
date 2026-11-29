# ProjectPD roadmap

ProjectPD is cross-platform and vector-first by design, with Windows as the first implementation target.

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

See the [windowing sample guide](samples/PD.Samples.Windowing/README.md) and [Windows windowing](docs/WindowsWindowing.md).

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

## M2.3 portable drawing and vector geometry proposal

- Review exact C# signatures for double-precision primitives and typed mathematical paths in a proposed independent `PD.Geometry` assembly. Retain source definitions for future spline editing, SVG interoperability, and deterministic C# generation. [Geometry proposal](docs/GeometryArchitectureProposal.md)
- Review a portable drawing context that records immutable command lists for replay. Verify the 0.25 physical pixel conversion target independently of antialiased coverage. After approval, first implement solid-brush drawing and native-verb paths offscreen through the existing Skia adapter. Stage gradient realization and native seam migration separately. [Drawing proposal](docs/DrawingApiProposal.md) · [Fidelity test plan](docs/VectorFidelityTestPlan.md)

## Proposed M2.4 mathematics review

- Seek separate approval to review reusable numerical and spline functionality in QuantumDynamixLib. Keep ProjectPD-specific `PD.Geometry` mathematics and a neutral shared library open as ownership options. Any extraction or repository dependency is a separate decision. [M2.4 review proposal](docs/QuantumDynamixLibMathematicsReviewProposal.md)

## Permanent visual designer and code-generation objectives

- Build a native cross-platform visual designer with drag-and-drop control placement, property editing, and live interface previews.
- Provide zoom and panning, alignment guides and snapping, and Undo and Redo.
- Support editable vector shapes, clipping paths, icons, and custom controls. Provide Bézier, B-spline, and NURBS control-point editing, including knot and weight editing where appropriate.
- Support SVG import and export, including bounded conversions for geometry outside the SVG path model. Retain authoritative definitions in native interface documents.
- Add raster-to-vector tracing in a later milestone, with editing and SVG-compatible path export.
- Store designs and authoritative geometry in portable, editable, versioned interface documents.
- Generate readable, compilable C# deterministically for interfaces and mathematical geometry.
- Keep generated source files separate from handwritten application logic and preserve handwritten code during regeneration.
- Use the same public geometry, control, layout, styling, and event APIs for generated and handwritten interfaces.
- Let generated applications run independently of the designer.
- Reserve `PD.CodeGeneration` as a proposed future component.

## Provisional future milestones

- Revisit Windows-owned nested loops when rendering or designer functionality establishes a concrete responsiveness requirement.
- Linux and macOS backends are candidates for later milestones.
- Define platform-independent input, clipboard, display, DPI, cursor, and other system integration contracts as needed.
- Develop the layout, input, controls, and themes needed for desktop interfaces in later approved work.
- Define the versioned interface document format and design serialization, then develop code generation and designer capabilities.
- Validate the framework against the needs of applications such as QUANTUM DYNAMIX and SOUNDWAVE#.

Future milestone ordering is provisional. The owner approves the scope, order, and start of each future milestone.
