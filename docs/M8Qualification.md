# M8 stabilization and Windows qualification

**December 13, 2026 · Incomplete · Owner review required.** Branch `avalonia-migration`, baseline `aff4d3d`. The December 13 production-readiness audit supplies the finding IDs below. The automated gates passed. Native interaction, comprehensive historical equivalence and owner sign-off remain open. M9 has not started.

## Implementation and audit findings

[Architecture](AvaloniaArchitecture.md#m8-editing-and-publication) · [Editing instructions](M5DesignerTutorial.md#edit-values-and-shared-resources) · [Earlier verification](M8AvaloniaVerification.md)

Kept .NET 10, Avalonia software rendering, certified Skia replay, authoritative binary64 definitions and the 0.25 physical-pixel policy. No package, public API, document schema, branding, settings location or assembly change. Project history reuses the existing bounded EditHistory. The resource manager validates the prospective library and closed forms and prepares open sessions before installation. A failed preparation disposes staged realizations. After installation, observer errors are reported separately. A detached surface remounts on activation.

| Finding | Disposition and evidence |
| --- | --- |
| H1 · first library and export | Corrected the reserved window identifier in both paths. M8QualificationTests serializes a resource-only document, imports it into a different form, links two pickers, recovers an interrupted project save and exports both forms. Native picker and file-dialog workflow awaits acceptance. |
| H2 · detached artboard | Installed sessions publish after every replacement is installed. Tested coherent notifications, active surface, reactivated tab, Preview, rejected candidate and replay. |
| H3 · Inspector magnitude | Invariant floating-point drafts reject grouping and nonfinite values. Enter updates the accepted baseline. Focus transfer, invalid drafts, exponent notation, negative zero, extreme values, exact unchanged bits and Undo are covered. Preferences use current culture without grouping. |
| H4 · resource draft loss | Modified docked drafts keep the editor open on shutdown or tab switch. Apply or Cancel resolves the draft. Editing its definition requires discard confirmation. The vector regression checks a blocked close followed by Apply. Check graph, timeline and operating-system shutdown manually. |
| M1 · shortcuts | Generated applications honor repeat and text-editor permissions, scope, command eligibility and physical key locations. Both source styles exercise held keys, release, editor focus, scope and a physical Q with logical A. Lock modifiers and unmappable locations still receive diagnostics. Native keyboard and IME behavior remain open. |
| M2 · swatches | Drafts use the same compiled brush and absolute geometry as realization. Tested an edited linear endpoint in the actual headless dialog. |
| M3 · brush conversion | Absolute untransformed pad gradients with strictly increasing stops round-trip through PdBrushes.From for straight linear and centered circular radial geometry. Relative, transformed, off-center, elliptical, other spread modes and unsupported stop sequences remain outside this bridge contract and can fall back to the first color. Do not rely on those conversions for faithful replay. |
| M4 · transition duration | Apply validates per-property millisecond drafts independently of function selection. Exact whole ticks are required. Tests cover duration-only editing, Undo, maximum range and invalid sub-tick input. |
| M5 · compatibility | Physical shortcut dispatch corrected. Preserved legacy declarations still have exceptions listed below. Full parity remains open. |
| M6 · refresh | Added per-component timing, deferred hidden source work, hierarchy reuse, compatible Inspector row reuse and selection-aware resource refresh. See measurements below. |
| M7 · project ownership | Shell Undo/Redo follows the last 100 recorded form and library operations across tabs. Library creation, replacement, linking, undo through creation and redo are covered. Project metadata and adding forms remain outside this history. Saved files are never deleted by Undo. |
| L1 · historical links | Marked the four cited historical design documents and directed tagged source links to the preserved native revision. |

## Coverage reconciliation

The two project files exclude 33 native shell sources and 31 legacy test files with 331 TestMethod declarations. Counts come from expanding Compile Remove globs and counting attributes, independent of data rows. The following inventory groups files by responsibility. A migrated capability has an active path and some evidence. It does not imply every historical assertion was ported. No exclusions were lifted and no native sources or regression assertions were deleted. The annotated `pd-native-final` tag resolves to `011df6b`.

| Excluded app sources (omit .cs) | Classification and active replacement |
| --- | --- |
| Program, DesignerWorkspace, ApplicationAcceptance, ApplicationBenchmarks, DesignerBenchmarks | Superseded by AvaloniaProgram, DesignerWindow, active tests and M8RefreshTests. Native latency and idle measurements deferred. |
| DesignerWorkspace.Clipboard, .Commands, .Keyboard, .Files, .Projects, .Declarations, DesignerKeymap, InspectorEditors | Migrated to DesignerWindow partials, AvaloniaDesignerKeymap, ApplicationProjectFiles and Inspector. Missing full multi-selection Inspector and declaration editor parity. |
| DesignerWorkspace.BrushEditing, .PlotNavigation, .ResourceAuthoring, PlotWorkspace, ResourceWorkspace, SharedRegionWorkspace, VectorWorkspace, VectorWorkspaceSurface | Migrated core workflows to Brushes, Resources, Functions and Avalonia mathematical controls. Missing full path-tool, shared-region and visual brush editor equivalence. |
| DesignerWorkspace.Preferences, .SettingsDialog, .ShellPanes, DesignerAppearance, DesignerAppearanceService, DesignerSettings, WorkspacePreferences, SourceWorkspace | Migrated shell settings, layout, shortcuts and source display. Missing full legacy persistence, source navigation and docking equivalence. |
| AppearanceEditors, FormAppearance, ThemeWorkspace, TypographyWorkspace | Superseded shell styling through Avalonia. Missing advanced authored visual theme, appearance and typography equivalents. |

| Excluded test suites (omit Tests.cs) | Classification and active evidence |
| --- | --- |
| Designer, AdvancedDesignerAuthoring, DesignerRendering, M6Authoring | Migrated placement, structural rejection, duplication, selection restoration, snap bypass, transforms, Preview, persistence and generation via AvaloniaDesignerTests, M8QualificationTests and DesignerPersistenceTests. Missing full incremental versus full realization fault injection and complex nested placement coverage. |
| BrushEditing, ResourceAuthoring, PlotStrokeWidth, M6PhaseC, M6PhaseD, M6PhaseDAcceptance | Migrated subsets through gradient, vector fidelity, geometry, function and Avalonia interaction suites. Missing complete stroke scaling, grid, typography, catalog and native appearance checks. |
| M6Application, M7Designer, Workspace | Migrated project recovery, owned windows, bindings, commands, keymaps, clipboard, split panes and handwritten preservation via GeneratedAvaloniaApplicationTests, DesignerPublicationTests and interaction tests. Missing full collection, animation, settings migration and docking parity. |
| Control, InputRouting, RetainedLayout, RetainedProperty, RetainedVisual | Superseded native widget, dispatch, layout and property internals. Active Avalonia tests exercise focus and routed input. Project-specific mathematical controls and ReplayResourceTests retain independent coverage. |
| PlatformWindowing, Win32Windowing, Win32WindowIntegration, WindowsBackend, WindowsBackendIntegration, WindowsInput, WindowsLifecycleIntegration, WindowsRendering, WindowsRetained, WindowsWindowingCorrections, WindowsWorkspace | Superseded native backend and compositor assertions. Deferred genuine focus, lifecycle, accessibility, IME, presentation and window-manager acceptance. |
| DisplayScaling, WindowsDisplayScalingIntegration | Migrated synthetic scaling tests in AvaloniaDesignerInteractionTests and AvaloniaDesignerTests. Genuine mixed-monitor testing deferred. |

The checked-in Curve Review v2 file is the same Git blob as at the native tag. Both generated styles load it. The v1–v7 identity and byte round trips use synthetic forms. Historical production fixtures for every version and a one-to-one assertion reconciliation remain missing. DesignCompatibility reports gaps for hidden layout space, chrome, font variations and tracking, vector appearances, tab headers and closing, unmatched events, edit-commit binding triggers and transition triggers. Preserve these declarations when editing. Review Output before relying on equivalent behavior.

## Headless performance

Release x64, same Windows checkout, instrumented baseline before optimization and optimized shell. Run `M8RefreshTests.RefreshWorkloads` alone with `PD_REFRESH_REPORT` pointing to a fresh writable text path. Each size uses a new unshown Designer shell, a Canvas of named text boxes and a selected first control. Five warm-ups precede 30 changed text values. Time the synchronous session edit, then force shell refresh without pumping native frames. Report lower median and nearest-rank p95 in milliseconds. Allocation covers both phases on the calling thread. Raw records are in `artifacts/M8Q/before.txt` and `optimized.txt`.

| Controls | Edit before → after, median / p95 | Shell before → after, median / p95 | Allocated bytes before → after, median / p95 |
| ---: | --- | --- | --- |
| 10 | 0.202 / 0.674 → 0.138 / 0.281 | 18.750 / 49.054 → 0.613 / 1.612 | 2,847,424 / 3,904,776 → 83,520 / 84,432 |
| 100 | 0.206 / 1.054 → 0.371 / 1.085 | 18.620 / 53.228 → 0.633 / 0.819 | 4,181,472 / 5,229,120 → 124,960 / 126,640 |
| 1,000 | 1.071 / 22.057 → 2.093 / 15.414 | 50.520 / 95.688 → 0.653 / 0.894 | 17,396,912 / 17,484,864 → 539,408 / 541,088 |

At 1,000 controls, median hierarchy work went from 4.254 to 0.028 ms, source from 34.202 to 0.001 ms and Inspector from 11.534 to 0.611 ms. The source pane was detached. Generation still costs time when displayed or requested. **Edit-only median regressed at 100 and 1,000 controls.** These single-run samples do not establish why. Project library edits still stage all open tabs, resource-rich documents still refresh the browser and structural hierarchy changes still rebuild the tree.

| Controls | Process private bytes before → after | Managed bytes before → after |
| ---: | ---: | ---: |
| 10 | 97,701,888 → 52,277,248 | 48,427,640 → 9,600,176 |
| 100 | 141,508,608 → 61,722,624 | 89,073,512 → 15,694,400 |
| 1,000 | 252,571,648 → 101,654,528 | 201,925,392 → 48,345,184 |

Snapshots follow each workload in one process per run. Collection timing affects totals. After 5 and 20 optimized open/edit/undo/close cycles, drained dispatcher jobs and forced collection, handle counts were 386 and 386, managed bytes 24,855,976 and 24,856,032, private bytes 93,974,528 and 92,954,624. This short test cannot establish native leak freedom. Idle CPU, rasterization, native presentation, input latency and visible source costs were not isolated.

## Verification and delivery

The .NET 10 Release solution build passed with zero warnings and errors. The active suite ran with a Windows RID per architecture, with GeneratedIntegration run separately once on Release x64. Logs, TRX files, startup records and SHA-256 inventories are under `artifacts/M8Q/final`. Integration results are in `artifacts/M8Q/external.trx`.

| Configuration | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Debug x64 | 167 | 0 | 0 |
| Debug x86 | 167 | 0 | 0 |
| Release x64 | 167 | 0 | 0 |
| Release x86 | 167 | 0 | 0 |
| Release x64 integration | 3 | 0 | 0 |

Readable and FullyQualified each published and ran Standard, Curve Review, the multi-form project and Functions with an independent headless launcher. Tests check dependency boundaries, handwritten preservation, command activation, owned forms, mathematical definitions and event delivery. The additional test used Designer's Build and Run services on a temporary windowless external WinExe and rejected a changed output. Native UI interaction through those commands remains pending.

Earlier development failures included an invalid visibility property, a catch-filter syntax error, a locked test DLL during concurrent builds, an ambiguous dialog selector and a detached surface assertion before reattachment. Corrected the implementation, isolated build outputs and tested actual field selection and mounted surfaces after tab activation. No intermittent test failures observed on the final matrix. Original frame comparisons remain active.

Fresh framework-dependent executables are at `artifacts/M8Q/final/win-x64/PD.Designer.App.exe` and `artifacts/M8Q/final/win-x86/PD.Designer.App.exe`. PE machines 8664 and 014C both exited 0 with `--check-startup`. This initializes Win32 and constructs and closes a hidden window. Both outputs include native DLLs and managed symbols, exclude vendor PDBs from files and manifests, and match the prior mathematics DLL SHA-256 `502F15682FD029171CC9DF4F464BEE2F34BAC3ECCB9C400A469899D1800466B0` from package `0.1.1-functions.1`, assembly version `0.1.0.0`.

## Owner acceptance still required

1. Launch each executable with its corresponding .NET 10 runtime. Check focus order, keyboard repeat, text editing, command scope, modal and owned windows, close cancellation and Snap Layouts.
2. Move between real unequal-DPI monitors. Check resize targets, marquee, group motion, zoom, snapping and layout containers. Exercise Windows UI Automation, a screen reader and a genuine IME.
3. Edit two linked forms, undo and redo across tabs, save, reopen, transfer the library and verify Preview and generated source. Try unchanged high precision, ambiguous numbers, gradients, vector weights, graph and timeline edits and draft cancellation.
4. Open representative older files using copies. Verify backups, regeneration and handwritten preservation. Build and run a trusted external GUI project explicitly. Check large documents, visible source, idle CPU and repeated open/close behavior.
5. Review remaining coverage and compatibility gaps before approving migration or any legacy cleanup. Linux and macOS remain deferred.

Local implementation commits are `121838f` and `5f95c1e` on the original branch. The following documentation commit records the qualification boundary. No push, package distribution or rebranding.
