# M8 stabilization and Windows qualification

**December 13, 2026 · Incomplete · Owner review required.** Branch `avalonia-migration`, baseline `aff4d3d`. The December 13 production-readiness audit supplies the finding IDs below. The latest automated runs passed after an intermittent x86 failure. Native interaction, comprehensive historical equivalence and owner sign-off remain open. The owner subsequently reported a successful compile and launch on a second Windows x64 computer at 144 DPI and authorized [M9](M9Qualification.md). This single-display observation leaves the M8 acceptance gates and unresolved findings open.

## GitHub checkpoint · December 13, 2026

Implementation commits `4549db0` and `808775d` build on the audit commits below. **M8 remains open.** See the [owner checklist](DesignerUserGuide.md#acceptance-checklist) and [historical gaps](#coverage-reconciliation). The current local executables are `artifacts/M8Checkpoint/win-x64/PD.Designer.App.exe` and `artifacts/M8Checkpoint/win-x86/PD.Designer.App.exe`. Build from source using the [README](../README.md#build-and-test). Logs and raw data under `artifacts/M8Checkpoint` remain local.

| Windows .NET 10 | First run passed / failed / skipped | Same-binary repeat |
| --- | --- | --- |
| Debug x64 | 189 / 0 / 0 | — |
| Release x64 | 189 / 0 / 0 | — |
| Debug x86 | 188 / 1 / 0 | 189 / 0 / 0 |
| Release x86 | 189 / 0 / 0 | — |
| Release x64 generated integration | 3 / 0 / 0 | — |

The Release solution built with SDK 11.0.100 targeting .NET 10, with zero warnings and errors. Both Windows outputs passed hidden startup, including the separate README builds. The checkpoint PE machines were 8664 and 014C. Studio, Designer, Controls, Serialization, mathematics and native Skia and HarfBuzz DLLs matched the respective Release test output hashes. Vendor PDBs were absent from application folders and dependency manifests. Regenerating the seven-frame ICO and 256 px PNG from the temporary master reproduced the published asset bytes.

Both restore graphs matched the earlier appearance build. All 35 cached package archives matched their SHA-512 sidecars and SDK NuGet content hashes matched both restore graphs. The mathematics DLL matched the pinned hash below. No package, assembly identity or document format changes. Synthetic form v1–v7 checks passed and Curve Review v2 matches the native tag. Both C# styles built and ran the four headless examples. The external build check verified output identity and rejected changed files. These checks leave real desktop interaction and representative historical documents outstanding.

### Intermittent x86 allocation

Ran configurations serially with separate architecture outputs. Debug x86 recorded 3,988 bytes in `DenseGridRecordsOneCommandAndLookupStaysAllocationFree`. The measurement starts after sorting the landmarks and warming 1,000 queries. It covers 100,000 two-axis lookups on the headless dispatcher. Each of five fresh test hosts per x86 configuration ran that method alone against the same binaries and measured zero bytes (Debug 29.42–32.41 ms, Release 15.30–20.36 ms). The full Debug x86 repeat also measured zero. A separate x86 counter probe with another thread allocating 4 KiB arrays, with and without forced collection, showed no cross-thread increase. That probe did not reproduce the dispatcher workload. Attribution remains open. The assertion, workload and allocation threshold are unchanged.

### Controlled refresh comparison

Ran [the refresh workload](#headless-performance) alone on Release x64, five warmups then 30 edits per size per process. Each of the six possible orders of retained M8Grid, retained M8Studio and checkpoint ran once. No concurrent test or build jobs were scheduled during the comparison. Each cell gives the median of six run statistics in that order, in ms except bytes. The p95 values are medians of per-run p95s.

| Controls | Edit median | Edit p95 | Shell median | Shell p95 | Median bytes |
| ---: | --- | --- | --- | --- | --- |
| 10 | 0.095 / 0.087 / 0.086 | 0.162 / 0.176 / 0.125 | 0.467 / 0.059 / 0.058 | 0.633 / 0.106 / 0.063 | 82,408 / 28,344 / 28,344 |
| 100 | 0.287 / 0.240 / 0.238 | 0.647 / 0.649 / 0.326 | 0.529 / 0.062 / 0.060 | 1.380 / 0.119 / 0.075 | 123,848 / 69,784 / 69,784 |
| 1,000 | 1.750 / 1.715 / 1.948 | 16.482 / 4.848 / 16.094 | 0.651 / 0.132 / 0.132 | 1.320 / 0.292 / 0.278 | 538,296 / 484,232 / 484,232 |

The earlier 10- and 1,000-control shell p95 regressions did not repeat in the aggregate. The 1,000-control Inspector median was 0.613 / 0.078 / 0.078 ms. **The larger edit p95 persisted before shell refresh.** Studio ranged from 3.32 to 12.71 ms and checkpoint from 14.80 to 17.07 ms. The older Grid results overlap the checkpoint. The original pre-optimization figures below remain historical samples.

For a diagnostic control, repeated Studio and checkpoint four times each in balanced order with `DOTNET_TieredCompilation=0` only in the test hosts. At 1,000 controls the median edit p95 was 0.598 vs 0.615 ms and median allocation was 484,168 bytes in both. This indicates sensitivity to runtime warmup and compilation settings. It does not establish a cause or resolve the default-runtime regression. Production settings are unchanged. Native presentation, visible source generation, idle use and sustained editing require separate measurement.


## Appearance preferences · December 13, 2026

**Earlier appearance builds** are `artifacts/M8Appearance/win-x64/PD.Designer.App.exe` and `artifacts/M8Appearance/win-x86/PD.Designer.App.exe`. Use the matching .NET 10 runtime. Both hidden startup checks returned 0. Verified PE types, pinned mathematics SHA-256, native libraries, vendor symbol exclusion and matching hashes for the tested Studio, Designer and Controls DLLs. The ignored directory holds logs, TRX files, SHA-256 inventories and a local working-file checkpoint in `appearance.tar`.

**Preferences > Appearance** now exposes 21 palette entries including 13 independent requested settings. Dark, Light and Low Contrast Dark provide defaults. RGBA swatches preview changes in the shell, owned dialogs, live samples and open editor drafts. Reset acts on one row. Choosing a preset replaces displayed overrides. Applying saves per-user settings. See [Studio colors](DesignerUserGuide.md#studio-colors).

Six new headless cases exercise picker acceptance and dismissal, preset persistence, reopening the Function Library, independent Graph, Timeline and Vector drafts, axis and tick drawing commands, and artboard isolation in Preview. They also check the authored control background, document identity, Undo state and generated source text. The theme continues to use the existing v1 codec. No change to authored formats, dependencies, public contracts, precision policy or generated application behavior.

**Verification.** Debug and Release x64 and x86 each passed 189 tests including compatibility, with zero failures and skips on the last run per configuration. Raw results are in `artifacts/M8Appearance` under `final-*` and `serialized-x86`. Earlier Release tests read the user's enabled vector snapping and moved a conic point to 88 instead of the expected unsnapped 90. Headless Designer tests now use temporary settings. The original coordinate, weight and Undo assertions pass unchanged.

All three Release x64 generated integration checks passed, covering Readable and FullyQualified exports and project output identity. The final test and publish builds logged zero warnings or errors. During development, compiler errors in initialization order and a missing geometry import in the sample were corrected.

The existing x86 allocation check was intermittent. The first focused Debug run counted 976 bytes. A Release run counted 6,868. The isolated Release check and full same-binary rerun passed. The last runs measured zero bytes for 100,000 two-axis lookups over 10,000 landmarks. Release x64 took 26.59 ms and Release x86 took 18.40 ms. The cause remains unresolved.

**Refresh workload.** Ran the retained M8Studio and new M8Appearance Release x64 binaries consecutively with five warmups and 30 text edits per size. Raw results are in `*-refresh.txt`. Values show previous → current in milliseconds. Median allocated bytes for edit plus refresh were identical.

| Controls | Edit median | Shell median | Shell p95 | Median bytes |
| ---: | ---: | ---: | ---: | ---: |
| 10 | 0.0900 → 0.0896 | 0.0623 → 0.0618 | 0.0764 → 0.0827 | 28,344 |
| 100 | 0.2560 → 0.2465 | 0.0684 → 0.0644 | 0.6497 → 0.0927 | 69,784 |
| 1,000 | 3.0634 → 1.4155 | 0.1733 → 0.1343 | 0.3042 → 0.8424 | 484,232 |

The 10- and 1,000-control shell p95 regressed. At 1,000 controls edit p95 also rose from 5.8355 to 11.3924 ms. The current build retained 384 handles after both 5 and 20 cycles. Live managed memory after 20 cycles was 26,803,200 bytes versus 26,605,656 previously. This short headless comparison cannot attribute timing variation to the palette or establish native latency, idle usage or picker performance.

**Owner acceptance remains open.** Check each preset on real monitors, including text contrast, focus, picker interaction, nested dialogs and high-DPI layout. Verify color reset and restart, then compare Design, Preview and generated application colors. Native file pickers and system chrome follow Windows.

## Professional UI and workflow refinement · December 13, 2026

**Earlier Windows builds** are under `artifacts/M8Studio/win-x64` and `artifacts/M8Studio/win-x86`. Start PD.Designer.App.exe with the matching .NET 10 runtime. The numbered audit findings and older measurements below describe earlier work. The [user guide](DesignerUserGuide.md#studio-refinement) has the current owner checklist.

### What changed

* Retained the PDV Studio placeholder artwork, proportional shell font, monospaced source, existing grid settings and command bindings. Refined light and dark panel colors, rulers, tab and field typography, Toolbox glyphs, command groups, focus and disabled feedback, splitters, Welcome and dialog sizing. Welcome can be disabled. Panel layout can be restored from General.
* Unified eight preference categories with topic filtering, interface sliders, live theme and grid previews, channel color pickers and defaults. Switching away restores unapplied previews. Toolbar dimensions edit the document, zoom changes the camera, interface scale changes the shell and the Windows DPI label follows the display.
* Inspector search and category expansion retain row editing and reset commands. Added value provenance, validation feedback and typed editors for size, insets, tracks, paint, gradients, fonts, colors and runtime grids. A changed string row can retain its editor and update its accepted text after history replay.
* Added explicit compatible-parent and slot lists for insertion and reparenting, including menu attachments and nonvisual children in Hierarchy. The chooser excludes occupied slots and cycles. It applies the existing model validation and Undo rules. Closed the gap where activating an unassigned graph, timeline or vector badge gave no assignment workflow.
* Added VectorView creation and assignment alongside the plot pickers, editor-only grid and snap status, plot and handle contrast, independent series/channel lists and add/remove controls, keyframe insertion with duplicate-time validation and cubic tangent linking. Project names appear in the title, toolbar commands expose generated source, export, Build and Run, and Build opens Output. Generation and handwritten ownership rules remain unchanged.

No new dependencies, public SDK contracts, document versions or changes to mathematical definitions or replay tolerance. See the [shell architecture](AvaloniaArchitecture.md#studio-shell-and-editing). The initial working changes on branch `avalonia-migration` at `8f893b2` were archived in before.tar under the ignored M8Studio directory. The final working changes are in refined.tar. No desktop recording was found in the repository or audit materials. Reproduction used documented workflows and headless input.

### Final automated evidence

| Windows .NET 10 | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Debug x64 | 182 | 0 | 0 |
| Debug x86 | 182 | 0 | 0 |
| Release x64 | 182 | 0 | 0 |
| Release x86 | 182 | 0 | 0 |
| GeneratedIntegration Release x64 | 3 | 0 | 0 |

The Release solution build, RID test builds and framework-dependent publish logs show zero build warnings and errors. Both hidden startup checks exited 0. PE machines are 8664 and 014C. Verified the pinned mathematics SHA-256 against the earlier record, both branding file hashes, native DLL retention and vendor PDB exclusion in files and manifests. The inventory export emitted a PowerShell deprecation warning about NoTypeInformation. SHA-256 CSV inventories, startup results, logs and TRX evidence are under `artifacts/M8Studio`.

The active suites include compatibility, original frame checks, editing, gestures, precision, save/recovery, generation and project history. Nine new Studio cases in the matrix cover preference navigation and rollback, client-size precision and filtering, menu capacity and reparent history, local gradients and insets, text reuse across Undo and all three resource assignments. The timeline test rejects duplicate time and preserves a distinct binary64 time. A tenth Studio case added after the matrix exercises marquee selection, a two-control drag, atomic Undo/Redo and wheel zoom at the cursor. It passed separately in Debug and Release on both x64 and x86 against the same application code. The published application DLL hashes match the corresponding Release test outputs. Generated integration exercises both source styles and external project output identity. Historical exclusions and parity gaps listed below remain open.

During development, live sample resizing moved the interface Apply target. Moving the action row above the sample corrected the failed interaction test. Two new test selectors initially matched both artboard and editor controls. They now identify the visible draft or the Inspector specifically. One initial Release x86 grid test measured 7,956 bytes instead of zero. It passed in isolation and in the final matrix with its original assertion. The cause remains unresolved. All four final loops recorded zero bytes. Release x64 measured 43.91 ms and Release x86 17.42 ms for 100,000 two-axis queries over 10,000 landmarks. Runs overlapped other work and cannot establish architecture rankings.

### Interactive workload

Release x64 M8RefreshTests, five warmups and 30 text edits at each size. The comparison uses the retained M8Grid Release test binary and the refined build, without native presentation or visible source generation. Each cell shows baseline → refined. Timing is in ms. Bytes cover edit plus refresh on the measuring thread.

| Controls | Edit median | Shell median | Shell p95 | Median bytes |
| ---: | ---: | ---: | ---: | ---: |
| 10 | 0.0476 → 0.0948 | 0.2349 → 0.0641 | 0.2618 → 0.0730 | 82,408 → 28,344 |
| 100 | 0.1074 → 0.2715 | 0.2354 → 0.0689 | 0.3178 → 0.1739 | 123,848 → 69,784 |
| 1,000 | 0.7807 → 1.1930 | 0.2981 → 0.1226 | 0.4352 → 0.8113 | 538,296 → 484,232 |

Before text-row reuse the first revised build added 11,216 median bytes per edit at every size and shell medians rose to 0.2734, 0.2873 and 0.4680 ms. The revised path reduced median shell cost and allocations. Edit-only medians regressed in the final sample, as did the largest shell p95. Machine load varied. These samples do not establish a general end-to-end speedup. After 5 and 20 revised open/edit/undo/close cycles the process held 386 handles at both points, with 26,516,280 and 26,495,952 live managed bytes respectively. Raw measurements are in before-bench.txt, after-bench.txt and reuse-bench.txt.

### Limits and owner gate

Owner acceptance remains open. Check real Windows DPI transitions, keyboard and pointer focus, target sizes, panel persistence, palette contrast, scrolling at high interface scale, menu attachments, nested layout and draft editing. Verify native Preview, dialogs, UI Automation, IME, external Build/Run, idle consumption and large forms with visible source. Use the complete acceptance checklist below and in the guide.

Preference search matches categories and topic keywords. Command search is inside Keyboard shortcuts. Docking uses the three existing regions. The shell uses Fluent templates and retains the existing mapping limits for custom themes. Detailed declarations, shared partition topology, vector weights and some complex properties still use definitions. Existing vector hit-test and historical compatibility limits remain. Newly added example curves and channels may initially overlap. No M9 work or release distribution.

## Earlier M8 branding refinement · December 13, 2026

PDV Studio is the product name. ProjectPD retains the SDK, repository and generation identifiers. The [branding directory](../assets/branding/README.md) contains the master and replacement instructions. The branding-stage Release builds live under `artifacts/M8Branding/{win-x64,win-x86}`. Earlier qualification records below describe the builds tested at that time.

Check the desktop shortcut, title bar, taskbar, dismissible welcome panel and **Help > About PDV Studio** on Windows. Opening a document from the command line bypasses Welcome. Desktop appearance and future installer behavior remain unverified.

## Earlier M8 grid refinement · December 13, 2026

[Workspace guide](DesignerUserGuide.md#grids-and-precise-editing) · [Architecture](AvaloniaArchitecture.md#m8-designer-grid-and-navigation)

The artboard, graph, timeline and vector resource editors now use independent persistent grids with an optional shared artboard style. Added physical-pixel attraction, Shift bypass, axis constraints, numerical coordinate drafts, timeline frame snapping, vector navigation and scoped commands. The default shell font follows Avalonia's proportional interface font. Generated C# retains its monospace font. The runtime API, document formats and pinned mathematics package remain unchanged.

Under `artifacts/M8Grid`, the Debug and Release x64 and x86 suites each passed 172 tests, including document compatibility. All three Release x64 generated integration checks passed. After final changes to shared legends, graph landmarks and duplicate viewport and snap calculations, 28 focused Release checks passed on each architecture. No final failures, skips, build warnings or errors. During development the vector drag regression exposed a mismatched Shift modifier enum. The fix uses Avalonia's modifier and preserves the original conic and draft assertions.

Final Release tests measured 100,000 two-axis queries over 10,000 landmarks after warmup and index construction at 54.68 ms on x64 and 15.63 ms on x86 with zero managed bytes allocated in each query loop. Concurrent work varied, so these observations do not establish an architecture comparison or end-to-end latency. The dense 3840 × 2160 fixture recorded a single grid command. Native painting, idle consumption, real mixed-DPI transitions and desktop usability remain for owner testing. No desktop recordings accompanied this request.

The fresh framework-dependent executables in `artifacts/M8Grid/final/win-x64` and `win-x86` both passed the hidden startup check. Their PE machines are 8664 and 014C. The mathematics DLL hash matches the earlier record below. The following audit and matrix describe the prior M8 baseline.

## Implementation and audit findings

[Architecture](AvaloniaArchitecture.md#m8-editing-and-publication) · [Editing instructions](M5DesignerTutorial.md#edit-values-and-shared-resources) · [Earlier verification](M8AvaloniaVerification.md)

The initial audit preceded the branding change. It kept .NET 10, Avalonia software rendering, certified Skia replay, authoritative binary64 definitions and the 0.25 physical-pixel policy. No package, public API, document schema, branding, settings location or assembly change. Project history reuses the existing bounded EditHistory. The resource manager validates the prospective library and closed forms and prepares open sessions before installation. A failed preparation disposes staged realizations. After installation, observer errors are reported separately. A detached surface remounts on activation.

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

The initial audit implementation commits were `121838f` and `5f95c1e` on the original branch. The following documentation commit records the qualification boundary. That earlier work preceded the PDV Studio identity update.
