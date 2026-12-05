# ProjectPD

ProjectPD is an original C# desktop GUI framework designed for multiple platforms, with Windows as the first implementation target. It is intended to support both handwritten and visually designed interfaces for applications such as QUANTUM DYNAMIX and SOUNDWAVE#.

## PD Designer

<img src="assets/branding/PDDesigner.png" alt="PD Designer logo created in VectorCraft" width="96" height="96">

[![PD Designer dark workspace with the Curve Lab artboard, Toolbox, Hierarchy, and Inspector](docs/screenshots/designer-dark.png)](docs/screenshots/designer-dark.png)

- Lay out controls on a visual artboard, edit their properties, and preview the form using the same ProjectPD controls that run in the application.
- Edit mathematical curves, timelines, and shared regions alongside the rest of the interface.
- Inspect readable generated C# beside the artboard. Use the generated partial class with your own handlers, commands, and application code.
- Customize the workspace with dark and light appearances, shareable themes, independent interface scaling, and a searchable command palette. The Designer includes Overpass Mono as its default font.

[Designer tutorial](docs/M5DesignerTutorial.md) · [Windows build instructions](#build-and-test)

### Screenshot gallery

| | |
| --- | --- |
| [![Light workspace](docs/screenshots/designer-light.png)](docs/screenshots/designer-light.png) **Light workspace** | [![Preferences for fonts and scaling](docs/screenshots/preferences.png)](docs/screenshots/preferences.png) **Preferences** |
| [![Designer theme token editor](docs/screenshots/theme-editor.png)](docs/screenshots/theme-editor.png) **Theme editor** | [![Artboard with readable generated C#](docs/screenshots/code-generation.png)](docs/screenshots/code-generation.png) **Generated C#** |
| [![Mathematical graph and shared-region editor](docs/screenshots/graph-editor.png)](docs/screenshots/graph-editor.png) **Graph and shared regions** | [![Search results in the command palette](docs/screenshots/command-palette.png)](docs/screenshots/command-palette.png) **Command palette** |
| [![Curve Lab running as a generated Windows application](docs/screenshots/runtime-application.png)](docs/screenshots/runtime-application.png) **Generated application running on Windows** | |

## Solution structure

`ProjectPD.slnx` contains twelve class libraries, one MSTest project, four standalone samples, and the designer application. All eighteen projects target `net10.0` with nullable reference types and implicit usings enabled.

| Project | Planned area |
| --- | --- |
| `PD.Core` | Typed properties, retained visual trees, snapshots, geometric hits, and routed events |
| `PD.Controls` | Desktop controls, drawing templates, selection, and committed Unicode text editing |
| `PD.Designer` | Portable designer document, control registration, authoring sessions, and design surface |
| `PD.Designer.App` | Standalone Windows authoring workspace |
| `PD.Geometry` | Portable double-precision geometry and immutable mathematical paths |
| `PD.Input` | Portable pointer targeting, keyboard focus, capture, and drag lifecycle |
| `PD.Layout` | Logical measure and arrange, overlay, stack, canvas, grid, and border |
| `PD.Platform` | Portable windowing, input, cursor, and text clipboard contracts |
| `PD.Platform.Windows` | Windows platform integration |
| `PD.Rendering` | Portable drawing recorder, brushes, and internal CPU frame and pixel exchange |
| `PD.Rendering.Skia` | SkiaSharp CPU rasterization adapter |
| `PD.Serialization` | Serialization |
| `PD.Themes` | Typed style setters, selectors, scoped resources, and runtime themes |
| `PD.Tests` | MSTest verification |
| `PD.Samples.Windowing` | Standalone Windows windowing sample |
| `PD.Samples.Rendering` | Standalone Windows rendering, retained layout, and interactive spline diagnostics |
| `PD.Samples.Controls` | Standalone interactive control gallery with two opt-in appearances |
| `PD.Samples.Workspace` | Standalone workspace with docking, mathematical editing and owned dialogs |

## Platform design

`PD.Platform` defines the backend, dispatcher, and window contracts and the data types they share. A window reports its effective client size in logical units and backing pixels, plus its current scale factor. [Platform architecture](docs/PlatformArchitecture.md) · [Display scaling](docs/DisplayScaling.md)

Create an uninitialized Windows backend with `WindowsPlatform.CreateBackend()` from `PD.Platform.Windows`, then call `Initialize()` on the UI thread before creating windows or running the dispatcher. Windows windows use Per-Monitor V2 awareness and update their client geometry and scale as the effective DPI changes. [Dispatcher architecture](docs/DispatcherArchitecture.md) · [Windows windowing](docs/WindowsWindowing.md)

The standalone sample opens a resizable native window, displays its scale and effective client dimensions in the title, and requests dispatcher shutdown when the window closes. Build and run it on Windows with the matching .NET 10 runtime. [Windowing sample guide](samples/PD.Samples.Windowing/README.md)

Input, cursor, and text clipboard types use platform-independent abstractions in `PD.Platform`. Windows-specific APIs belong in `PD.Platform.Windows`. The directories `src/PD.Platform.Linux/` and `src/PD.Platform.MacOS/` are reserved for future backends. Rendering backend selection is independent of platform selection.

## Input and interaction

Attach an `InputManager` to a retained Windows window to enable typed visual events, snapshot-consistent pointer targeting, keyboard focus and Unicode text, cursor selection, capture, and dragging. The `--interactive` rendering sample edits a weighted spline and demonstrates transformed hit testing, Tab navigation, panning, zoom, and cancellation. [M4 Phase A input architecture](docs/M4InputInfrastructure.md) · [Rendering sample](samples/PD.Samples.Rendering/README.md)

## Controls and themes

Phase B adds buttons and commands, binary and grouped toggles, committed Unicode text editing, binary64 numerical controls, scroll viewers, lists, in-client dropdowns, and text, raster, and vector displays. Controls use the retained layout and input APIs. Typed styles and scoped resources resolve through the same property system as authored values. Drawing templates let applications replace a control's appearance while preserving its behavior and content. Accessible names, roles, states, and keyboard interaction provide the groundwork for future native accessibility providers. [Controls and theme APIs](docs/M4ControlsAndThemes.md)

Run the Windows control gallery to switch two neutral appearances on the same controls and exercise keyboard focus, clipboard editing, selection, scrolling, and custom vector drawing. [Control gallery guide](samples/PD.Samples.Controls/README.md)

```powershell
dotnet run --project samples/PD.Samples.Controls/PD.Samples.Controls.csproj -c Release -r win-x64
```

## Application workspaces

M4 Phase C adds menus and application shortcuts, resizable split regions and grid spans, in-window docking, tabs, toolbars, an object tree, and a typed property inspector. The graph and timeline editors share plot coordinates and undoable editing. Windows supports authored title-bar content, native sizing and owned dialogs. [Workspace APIs and architecture](docs/M4WorkspaceArchitecture.md)

```powershell
dotnet run --project samples/PD.Samples.Workspace/PD.Samples.Workspace.csproj -c Release -r win-x64
```

See the [workspace sample guide](samples/PD.Samples.Workspace/README.md) for editing, docking, and verification commands.

## Vector-first rendering

The M2.2 prototype draws ProjectPD scene data offscreen with SkiaSharp CPU and presents opaque window frames with Win32 GDI. Paint is on demand, with live backing dimensions and display scale on each eligible frame. The Skia dependency belongs to the adapter, the GDI bridge belongs to the Windows backend, and application composition chooses the renderer. The prototype contracts are internal. [Rendering foundation](docs/RenderingFoundation.md) · [Windows presentation](docs/WindowsPresentation.md) · [Rendering sample](samples/PD.Samples.Rendering/README.md)

M2.3.1 adds immutable double-precision primitives and paths, with a drawing context that records solid fills, strokes, transforms, and clips. Phase A adds linear and radial gradients and replays the same immutable command list through the offscreen and native portable frame contract. A frame's view transform is independent of the display scale. Conversion checks the mathematical geometry submitted to Skia against a physical-pixel budget. [Geometry API](docs/GeometryArchitectureProposal.md) · [Drawing API](docs/DrawingApiProposal.md) · [Fidelity and verification](docs/VectorFidelityTestPlan.md)

ProjectPD will preserve editable mathematical geometry for scalable icons, borders, shapes, clipping paths, and custom controls. Interfaces will be authored in logical coordinates and rendered at the effective backing-surface resolution. Designer zoom and operating-system display scaling will remain independent. Curve approximation will adapt to the transformed geometry's screen-space accuracy requirements, and raster images will be supported as assets. [Vector geometry requirements](docs/VectorGeometryRequirements.md) · [Rendering requirements](docs/RenderingRequirements.md)

Phase C adds immutable text layouts, PNG and JPEG assets, and editable vector assets with a documented SVG subset. The rendering sample exercises these resources through the same Skia CPU and GDI path. [Typography and assets](docs/PhaseCAssets.md) · [Rendering sample](samples/PD.Samples.Rendering/README.md)

Phase D reuses certified native paths and realized assets on each CPU surface. The rendering sample includes repeatable offscreen and native benchmarks for geometry, text, images, SVG, zoom and pan, and GDI presentation. [Performance and verification](docs/PhaseDRendering.md) · [Rendering sample](samples/PD.Samples.Rendering/README.md)

## Retained visuals and layout

M3 adds a dispatcher-owned visual tree, typed authored properties, and double-precision logical layout. An immutable snapshot supplies both portable drawing commands and geometric hit tests. The Windows attachment prepares updates on demand and reuses the existing Skia CPU renderer and native paint lifecycle. Run the rendering sample with `--retained` to see nested layout, live resize, visibility changes, and a geometric hit probe. [M3 architecture, APIs, and verification](docs/M3RetainedVisuals.md) · [Sample guide](samples/PD.Samples.Rendering/README.md)

## Visual designer and code generation

M5 Phase A adds a Windows visual designer built with ProjectPD. Start with an empty artboard, drag a container from the toolbox, then add controls and edit their properties. Canvas supports direct positioning and resizing. Stack, grid, overlay, dock, and content slots use their normal layout rules. The hierarchy supports selection, rename, reorder, and reparenting. Undo and Redo operate on the authored document. Preview starts a fresh interactive realization.

```powershell
dotnet run --project src/PD.Designer.App/PD.Designer.App.csproj -c Release -r win-x64
```

Use the inspector to edit local assignments, layout tracks, collection items, and event declarations. The artboard supports wheel zoom, middle-button pan, Fit, grid snapping, and alignment guides. Hold Shift to bypass snapping during a gesture.

Save a versioned `.pdform` design, reopen it, and inspect generated C#. Export the form to an application project with `MainWindow.g.cs` alongside developer-owned `MainWindow.cs` and `Program.cs`. Explicit Build and Run commands target a trusted local project. Designer Preview remains an isolated realization. [Developer tutorial](docs/M5DesignerTutorial.md) · [Form format](docs/PdformV1.md) · [Designer architecture](docs/M5DesignerArchitecture.md)

Phase C adds mathematical artwork editing, named resources, appearance and theme authoring, and declarative graph and timeline definitions. The designer uses incremental realization for supported local edits and retains the complete realization as a correctness reference. [Phase C architecture](docs/M5DesignerArchitecture.md#m5-phase-c-advanced-authoring) · [Version 2 format](docs/PdformV2.md) · [Authoring tutorial](docs/M5DesignerTutorial.md#author-resources-and-apply-them)

### M6 Phase A Windows authoring

The Designer saves workspace layout, toolbar groups, grid settings, numeric formatting, and a replaceable light or dark shell appearance as per-user preferences. The inspector supports categorized and alphabetical views, common-property edits across a selection, and component editors. The existing authoring workspaces add graphical color and gradient handles, appearance-state previews, vector layer controls, and adaptive plot axes. The neutral Curve Review sample combines a Designer-authored form with a handwritten runtime shell. [Phase A architecture and API](docs/M6PhaseA.md) · [Designer workflow](docs/M5DesignerTutorial.md#customize-the-designer-and-edit-properties) · [Curve Review sample](samples/PD.Samples.CurveReview/README.md)

## Build and test

The M6 Phase B application host composes the existing windowing, input and renderer APIs. Runtime applications can bind typed properties to ordinary C# models, register commands and scoped shortcuts, observe collections, and run property animations. [Application workflow](docs/M5DesignerTutorial.md#author-a-multi-window-project) · [Phase B architecture](docs/M6PhaseB.md)

M6 Phase C adds a replaceable dark reference workspace in **PD Designer**, editable typography and embedded variable-face instances, bounded vector operations, spline refinement, synchronized graph and timeline channels, and guided inspection of generated C#. PD Designer reads `.pdform` versions 1–4 and version 1 `.pdproject` manifests. The writer chooses the lowest version required by the authored data. [Phase C architecture and verification](docs/M6PhaseC.md) · [Form version 4](docs/PdformV4.md)

M6 Phase D adds light and dark runtime reference themes, a dot-grid artboard with independent snapping, an authorable runtime grid overlay, and adaptive graph and timeline presentation. New applications use the light reference by default. PD Designer keeps its own dark default. New appearance values use `.pdform` v5 when needed. Build locates the ProjectPD source checkout for newly exported projects in the checkout and for ordinary Designer-driven development. [Phase D completion report](docs/M6PhaseD.md) · [Form version 5](docs/PdformV5.md)

Final M6 reduces managed allocations for dense combined grid replay on Windows. Use the current Release builds for either x64 or x86 and reuse the documented output locations during qualification. [Efficiency measurements, launch instructions, and artifact retention](docs/M6Efficiency.md)

### M7 Phase A Designer preferences and customization

Open **Edit → Preferences** to customize PD Designer's appearance, fonts, interface scale, workspaces, shortcuts, and editing behavior. Search actions with **Ctrl+Shift+P** and dock **Output** and **Generated Source** alongside the artboard. **Ctrl+1** restores 100% artboard zoom at the display's DPI. Copy and paste work within and across forms through the validated Designer clipboard. Share shell themes as `.pdtheme` files. [Phase A architecture, launch, and verification](docs/M7PhaseA.md) · [Designer tutorial](docs/M5DesignerTutorial.md#customize-the-designer-and-edit-properties)

Install the .NET 10 SDK and make the owner-built
`QuantumDynamix.Mathematics` package available from a local NuGet source.
`PD.Geometry` pins `[0.1.0-phaseb.1]`. From the QuantumDynamixLib checkout,
pack the approved Phase B source into an ignored feed directory.

```powershell
$package = 'artifacts/phase-b/feed/QuantumDynamix.Mathematics.0.1.0-phaseb.1.nupkg'
if (!(Test-Path -LiteralPath $package)) {
    dotnet pack QuantumDynamix.Mathematics/QuantumDynamix.Mathematics.csproj -c Release -o artifacts/phase-b/feed
}
```

From the ProjectPD checkout, set the feed to your local directory and restore.
The original checkout layout is shown below. The same setting is used by the
architecture-specific builds further down the page. [Shared mathematics and package provenance](docs/QuantumDynamixLibMathematicsReviewProposal.md)

```powershell
$env:RestoreAdditionalProjectSources = (Resolve-Path '../QuantumDynamixLib/artifacts/phase-b/feed').Path
dotnet restore ProjectPD.slnx
dotnet build ProjectPD.slnx -c Debug --no-restore
dotnet build ProjectPD.slnx -c Release --no-restore
dotnet test ProjectPD.slnx -c Debug --no-build --list-tests
foreach ($configuration in 'Debug', 'Release') {
    dotnet test ProjectPD.slnx -c $configuration --no-build --filter 'TestCategory!=WindowsIntegration'
}
```

The headless suite covers MSTest discovery, windowing data types, Win32 structure layouts and callback ABI, geometry and styles, DPI conversion and validation, uninitialized backend behavior, and nested callback failure scopes.

Run the complete matrix on an interactive Windows desktop with the x64 and x86 .NET 10 runtimes installed. The architecture flag supplies a single runtime identifier, which solution-level builds reject with `NETSDK1134`. Use it on the sample and test projects. Native tests record the test process architecture.

```powershell
$windowingSample = 'samples/PD.Samples.Windowing/PD.Samples.Windowing.csproj'
$renderingSample = 'samples/PD.Samples.Rendering/PD.Samples.Rendering.csproj'
$controlSample = 'samples/PD.Samples.Controls/PD.Samples.Controls.csproj'
$workspaceSample = 'samples/PD.Samples.Workspace/PD.Samples.Workspace.csproj'
$designerApp = 'src/PD.Designer.App/PD.Designer.App.csproj'
$testProject = 'tests/PD.Tests/PD.Tests.csproj'
foreach ($configuration in 'Debug', 'Release') {
    foreach ($architecture in 'x64', 'x86') {
        dotnet build $windowingSample -c $configuration -a $architecture
        dotnet build $renderingSample -c $configuration -a $architecture
        dotnet build $controlSample -c $configuration -a $architecture
        dotnet build $workspaceSample -c $configuration -a $architecture
        dotnet build $designerApp -c $configuration -a $architecture
        dotnet build $testProject -c $configuration -a $architecture
        dotnet test $testProject -c $configuration -a $architecture --no-build --blame-hang-timeout 30s --blame-hang-dump-type none
    }
}
```

The native suite covers window DPI and frame sizing, simulated DPI transitions, reentrant geometry and teardown, host callback failure reporting, exception ordering, rollback retry, concurrent dispatch, and cleanup after dispatch faults. It reports an inconclusive result when an interactive Windows desktop with Per-Monitor V2 support is unavailable. [Windowing foundation review and M1.6.1 verification](docs/WindowingFoundationReview.md) · [M1.5 scaling verification](docs/DisplayScaling.md#verification) · [Roadmap](ROADMAP.md)

The M2.2 suite verifies native Skia loading, offscreen scaling and pixel correctness, GDI presentation, paint invalidation, resizing, and surface lifetime. [M2.2 verification](docs/WindowsPresentation.md#verification)

The M2.3.1 suite adds contract, numerical conversion, coverage, replay recovery, and diagnostic parity tests to the 169 baseline cases. [M2.3.1 verification](docs/VectorFidelityTestPlan.md#m231-verification)

Phase A adds gradient interpolation, portable frame replacement, replay recovery, and hash checks against the original diagnostic bytes. [M2 Phase A verification](docs/VectorFidelityTestPlan.md#m2-phase-a-verification)

Phase D verifies all 289 existing cases and the eight diagnostic frame hashes in the Windows x64 and x86 matrix. Additional cases exercise cache keys, memory limits, replay recovery, invalidation, resizing, and teardown. [M2 Phase D verification](docs/PhaseDRendering.md#verification)

M4 Phase C passed 403 tests in each Windows Debug and Release x64/x86 configuration, including all 383 Phase B identities and eight original diagnostic hashes. [Workspace verification and performance](docs/M4WorkspaceArchitecture.md#verification-and-performance)

M5 Phase A passed 427 tests in each Windows configuration, including the 403 Phase C cases and eight original frame hashes. Release x64 and x86 desktop runs exercised the designer from toolbox placement through interactive Preview at 96 DPI. [Designer verification, screenshots, and measurements](artifacts/m5-designer/CompletionReport.md)

M5 Phase B passed 436 tests in each Windows Debug and Release x64/x86 configuration, including all 427 Phase A identities and eight original frame hashes. The independent application and advanced asset fixtures built in all four configurations. The Windows desktop run verified save and reopen, generated event execution, and code-behind preservation across regeneration. [Phase B completion evidence](artifacts/m5-phase-b/CompletionReport.md)
