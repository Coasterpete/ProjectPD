# M9 · Application Structure and Advanced Window Design

December 13, 2026 · Windows development builds · **Owner review and native acceptance pending**

The local branch `development/application-structure` starts from `6c6d6ef`, whose tree matched `origin/avalonia-migration` at `7a5d5f7`. The qualified dependency is recorded in `7bd0886` and the implementation and regression tests in `bf3c442`. [M8 qualification](M8Qualification.md) stays open. The owner reported compiling and launching the prior build on a second Windows x64 computer at 144 DPI. A clean-machine run of M9 remains outstanding. M10 and M11 are deferred.

## What to open

In the checkout run one of the following with its matching .NET 10 runtime. Each folder is a local framework-dependent development output. The [README](../README.md#build-and-test) covers a fresh checkout.

```powershell
.\artifacts\M9\win-x64\PD.Designer.App.exe
.\artifacts\M9\win-x86\PD.Designer.App.exe
```

Choose **File → New application project…**, then **Structure**. The [user guide](DesignerUserGuide.md#application-structure) walks through the controls. The workspace groups windows, pages, components and resource consumers in a navigable list beside the relevant editors. Use a linked name to change the active design. The [developer reference](AvaloniaDeveloperReference.md#application-structure-in-c) explains the generated classes and handwritten hooks.

## Implementation and boundaries

- **Hierarchy and layout.** Search, collapsible branches, breadcrumbs, layer names, selection locks, design-only hiding and drag reparenting work with the existing session, Inspector, sibling ordering and Z index. Conversion into an arranged Canvas uses local coordinates. Managed containers keep their layout rules. Canvas adds right and bottom anchors. Grid tracks, margins, sizing, Dock and Stack properties use the existing editors. SplitView details use the definition editor. Responsive preview accepts temporary dimensions and simulated scales from 75% to 200%. It cannot qualify real monitor changes.
- **Windows and pages.** Select startup, ownership, modal or modeless opening, shutdown, sizing, chrome, title bar actions, placement and lifecycle connections. A page or component generates an Avalonia UserControl. Buttons and actionable menu items execute commands. An empty Border hosts content history with optional Fade or Slide. A TabControl selects neighboring tabs for Back and Forward. Persistent instances belong to one host. Transient tabs replace their content on a new navigation to that destination. Inheritance is optional. Preview runs page navigation without executing handwritten callbacks or operating real application windows.
- **Reuse.** The library is project-scoped. Start blank or copy a design's control tree. Each empty Border receives an independent instance. A definition edit propagates when a consumer is revisited. An instance may override multiple unbound TextBox and TextBlock values and CheckBox states. Layout and inherited appearance come from the host. Arbitrary custom property declarations, cross-project component catalogs and extraction of just a selected subtree are outside this implementation. Validation rejects cycles, excessive expansion, missing controls, incompatible hosts and conflicting commands.
- **Resources and code.** Copy project resources with their local dependencies, including brushes, colors, typography, themes, styles, mathematical functions, images and vectors. Resource IDs establish scope. The map shows direct consumers. Some complex values still use definition editors. Named application commands share ICommand objects. Optional startup and exit callbacks belong to ProjectForms. Both C# source styles keep generated code separate from handwritten files. After adding members to an existing scaffold, provide the new handwritten constructors and required handlers. Creating a fresh application supplies initial stubs.
- **Persistence.** [Model and codec changes](AvaloniaArchitecture.md#application-structure) extend DesignProjectDocument and DesignProjectForm with view kinds, lifetime, shutdown policy, event names, navigation and component records. The codec keeps v1 for compatible projects and writes a v2 structure object when needed. Studio requests confirmation and backs up the original before upgrading v1. Earlier readers reject v2. New far-edge properties and Opened use v7 forms. Layer annotations use existing metadata. Adding members is a create operation outside Undo. Structure edits participate in project history. No geometry, rendering backend or mathematical version change.
- **Restoration.** The local feed and cache contained a different build under the same version. The original MIT archive was recovered from a local deleted copy and matched the handoff's archive and DLL SHA-256 values. Only the unchanged qualified archive is in the repository. [Provenance, hashes and cache recovery](../third_party/Mathematics/README.md) document the checks. NuGet source mapping, a checkout-local cache and PD.Geometry hash verification protect restore. NuGet.org is still needed for other packages on a new machine.

## Automated qualification

Windows · .NET SDK 10.0.405 · .NET 10 · separate RID outputs. A fresh checkout-local restore and Release solution build succeeded. The solution build and final RID builds reported zero warnings and errors. The regression matrix retained all 189 active M8 cases. The two new generated cases are counted separately.

| Suite | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Debug x64 | 196 | 0 | 0 |
| Release x64 | 196 | 0 | 0 |
| Debug x86 | 196 | 0 | 0 |
| Release x86 | 196 | 0 | 0 |
| Release x64 generated integration | 5 | 0 | 0 |

[Structure tests](../tests/PD.Tests/ApplicationStructureTests.cs) cover project round trips, invalid links, cycle prevention, navigation and component propagation, Undo and Redo, nested Canvas coordinates, precision on resize, design-only flags, host lifetime and shared resource dependencies. M8 includes synthetic v1–v7, Curve Review and scaling checks. Historical coverage limits still apply.

[Generated integration](../tests/PD.Tests/GeneratedAvaloniaApplicationTests.cs) exercised both source styles outside the checkout. The structure fixture checks byte-stable re-export with handwritten changes, independent component state, startup and shared command callbacks, page lifetime, constructor-assigned models and modal ownership. The existing ordinary, mathematical, multi-window and function examples and the external output identity check also ran. Execution used headless Avalonia for the generated GUIs. Compiling transition routes does not verify animation quality or timing.

Release x64 (8664) and x86 (014C) both exited 0 with `--check-startup`, which initializes Win32 and constructs and closes a hidden Studio window. Studio, Designer, Controls, Serialization, mathematics, Skia and HarfBuzz DLLs matched the respective Release test binaries. Verified native architectures, mathematics hash and license, Studio symbols and vendor PDB exclusion from files and dependency manifests. No visible desktop interaction was performed.

Local evidence under `artifacts/M9` includes `results/*-qualification*.trx`, `consumers`, `startup.txt` and architecture SHA-256 inventories. Existing generated examples retain their logs in `artifacts/M8-Avalonia/generated`. Use the [developer checks](../README.md#developer-checks) with the desired RID and a separate build directory per architecture.

## Headless performance and memory

One Release x64 run of [M8RefreshTests](../tests/PD.Tests/M8RefreshTests.cs) with five warmups and 30 changes per size, using the default runtime, a selected TextBox and hidden generated source. The sample preceded the final multiple-field override and page-model changes. It measures ordinary standalone editing. Timings are lower median / nearest-rank p95 in milliseconds. Bytes are median calling-thread allocations across both phases.

| Controls | Edit | Shell refresh | Bytes |
| ---: | ---: | ---: | ---: |
| 10 | 0.0521 / 0.0547 | 0.0405 / 0.0425 | 29,616 |
| 100 | 0.1279 / 0.1603 | 0.0476 / 0.0599 | 71,056 |
| 1,000 | 0.8098 / 8.3351 | 0.0721 / 0.4987 | 485,504 |

Compared with the [M8 checkpoint](M8Qualification.md#github-checkpoint--december-13-2026), median allocations rose **1,272 bytes** at every size. Shell p95 for 1,000 controls was higher than the checkpoint's 0.278 ms. Edit p95 was below 16.094 ms but still much higher than the median. The checkpoint used six runs and a different SDK. This sample cannot establish a general speed change or resolve the M8 timing finding.

After 5 and 20 open/edit/undo/close cycles, private bytes were 89,137,152 and 91,525,120, live managed bytes 27,282,096 and 27,333,240, and handles 377 and 380. The short run leaves sustained use, large component graphs, native leaks, idle CPU, input latency, visible generation and presentation costs unqualified. Raw output is in `artifacts/M9/refresh.txt`.

## Owner acceptance remaining

1. Use copies of representative projects. Cancel a v1 upgrade, compare original bytes, then accept and verify the backup. Reopen, follow resource and component links and exercise Undo and Redo across designs.
2. Reparent nested controls at multiple zooms, including a 144 DPI display. Check offsets, anchors, clipping, snapping, keyboard navigation, lock and hide behavior, Inspector selection and responsive layout. Compare simulated sizes with real resizing.
3. Place two instances, override text and check state on one, then edit the shared definition. Exercise persistent and transient pages, tab changes, both transitions and shared state. Check menu and button activation counts.
4. Build both styles in disposable folders. Check custom title bars, Snap Layouts, modal focus, modeless ownership, cancellable closing and each shutdown policy in real windows. Compare handwritten files after regeneration.
5. Retain the [M8 owner checklist](DesignerUserGuide.md#acceptance-checklist) and [coverage gaps](M8Qualification.md#coverage-reconciliation). The intermittent Debug x86 allocation failure remains unexplained. Genuine mixed DPI, accessibility and screen readers, IME, key layouts, appearance, historical parity and native performance remain open. Windows-only automation provides no Linux or macOS qualification.

Stop for owner review before any distribution or further milestone work.
