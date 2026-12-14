# M10 implementation and qualification

December 13, 2026 · Windows · **Local alpha for owner evaluation. Beta qualification remains open.**

Branch `development/windows-distribution` starts at main merge `452501c`, which includes `49f7590` and has the same source tree. The runtime SDK and initial Studio implementation are in `6d909e4`. Windows packages use `1d0537f`, which corrects structure history after import and isolates installer builds. The tested SDK archive is unchanged. No push, merge, tag, public release or M11 implementation occurred.

## What to open

Launch `artifacts\M10\release\win-x64\portable\PDV.Studio.exe` or substitute win-x86. The [installation guide](WindowsDistribution.md) covers setup and build reproduction. Use only `artifacts\M10\release\downloads` for candidates. The trial and stage-one folders hold earlier diagnostic outputs. The downloads directory contains seven artifacts and SHA256SUMS. The [prerelease draft](M10Prerelease.md) lists the names.

| Identity | Version |
| --- | --- |
| PDV Studio | 0.10.0-alpha.1, MSI 0.10.1, Windows file version 0.10.1.0 |
| ProjectPD runtime | 0.10.0-preview.1 |
| QuantumDynamix.Mathematics | 0.1.1-functions.1, assembly 0.1.0.0, [original hashes](../third_party/Mathematics/README.md) |
| Environment | Windows 10.0.26200 x64, .NET SDK 10.0.405, runtime 10.0.16, x86 processes on the same host |

## Implementation

- **Distribution.** Build.ps1 publishes Windows apphosts with the approved icon, product metadata, notices, separate managed symbols, SHA-256 inventories and architecture-specific installers. Only the distributed apphost changes its name. The private runtime needs servicing through subsequent releases. The installer includes a configurable destination, Start entry, optional desktop shortcut, same-version detection, downgrade prevention and transactional major upgrade. Settings remain in the independent user profile.
- **Tool choice.** WiX 5.0.2 SDK and UI extension are MS-RL build tools. The feature tree and [Windows Installer major upgrade model](https://learn.microsoft.com/en-us/windows/win32/msi/major-upgrades) meet the requirement without custom application maintenance code. [NSIS Modern UI](https://nsis.sourceforge.io/Docs/Modern%20UI/Readme.html) was a viable wizard alternative with more scripted lifecycle ownership. WiX 5 predates the [later maintenance fee](https://docs.firegiant.com/wix/osmf/). Review tool support, license obligations and signing before distribution. No WiX dependency enters the application or runtime NuGet graph.
- **SDK.** [Five packages](SDK.md) include managed libraries and available XML comments. ProjectPD.Themes is an optional Fluent helper. Neither Designer nor Serialization is required. The generated props prefer a selected source checkout, otherwise use ProjectPD.Controls. Plain Avalonia forms omit both references. A transitive build target verifies the mathematics archive and assembly.
- **Studio.** [Application Structure](DesignerUserGuide.md#application-structure) can be docked. Its App tab links definitions, owners and component instances. The editor filters owners and destinations, guards startup assignments and provides identifier feedback. Automatic graph/timeline creation is opt-in and part of the placement edit. The Function Picker groups fields. Validation avoids rebuilding unchanged selection paths.
- **Components.** [Versioned exchange](ComponentLibraries.md) includes nested links, resource localization and collision checks. Field aliases and exposure use element metadata. Typed instance values cover string, Boolean and binary64. Earlier v2 manifests still load. Older readers reject new numeric overrides. Links owned by later additions survive Undo of earlier structure changes. Imports are local copies. Project-specific destination links require disconnection.
- **Plotting.** [TelemetryPlot](EngineeringPlots.md) is a runtime API with independent linear ranges, units, presentation, legend toggles, styled series, batch submission, coordinate inspection, crosshairs and optional vertical point edits. It shares plotting and replay with GraphEditor. No simulation dependency, analytical resampling, alternative renderer or new Designer plot format was introduced.

## Automated evidence

The full regression runs used the initial implementation plus the new workloads. All 196 existing active cases remain. The final structure correction was exercised in all four configurations by the 14-case subset covering M10, Application Structure and dense-grid allocation. The full suites and generated integration were not repeated after that targeted shell correction. Generated source and runtime code were unchanged.

| Run | Pass | Fail | Skip |
| --- | ---: | ---: | ---: |
| Debug x64 | 202 | 0 | 0 |
| Release x64 | 202 | 0 | 0 |
| Debug x86 | 202 | 0 | 0 |
| Release x86 first run | 201 | 1 | 0 |
| Release x86 same binaries, full repeat | 202 | 0 | 0 |
| Release x64 generated, source references | 5 | 0 | 0 |
| Release x64 generated, SDK packages | 5 | 0 | 0 |
| Final focused checks per configuration | 14 | 0 | 0 |

The failed x86 measurement counted 1,752 bytes against the unchanged zero threshold. The repeat and final focused checks measured zero. [Before and after performance](M10Performance.md) covers allocations, edit timing, startup, idle CPU, private and managed memory, repeated activation and live plots. The large-form allocation reduction did not resolve tail latency or higher private memory. Native-only attribution remains outstanding.

Both final installer builds reported zero warnings and errors. No warnings or errors appeared in the final Studio publish, package, consumer or test build logs. Older APIs have incomplete XML coverage and CS1591 is excluded for runtime documentation generation. During development MSI validation identified shortcut registry key paths, a version lookup created an invalid staging name and reused WiX intermediate files produced stale or missing artifacts. These were corrected before qualification. The first plot test used an incorrect layout midpoint and exception type. The corrected test retains exact domain and tolerance checks. A failing nested import/Undo case was reproduced, corrected and retained.

- **Distribution inspection.** All seven download hashes and 32 internal SDK hashes matched. WiX validation and read-only MSI inspection checked the folder, shortcuts, upgrade detection and execution order. RemoveExistingProducts follows InstallInitialize at 1501. Extraction matched all 243 x64 and 242 x86 portable files. PE checks covered the apphost, native rendering and text libraries and bundled CoreCLR. All four extracted ZIP editions exited 0 after hidden Win32 construction and close. Host traces confirmed the portable processes loaded their own CoreCLR with redirected runtime roots and a restricted process PATH. The host has .NET installed.
- **Independent applications.** Restored the extracted SDK examples outside the checkout with an empty NuGet folder and disabled HTTP cache. Ran the Geometry console example and published Telemetry for both architectures. Generated integration exercised Readable and FullyQualified exports, independent state including numeric overrides, handwritten file preservation and headless runtime behavior. The SDK variant starts with separate caches and omits ProjectPDRoot. Curve Review also published self-contained for x64 and x86 outside the checkout without its source form. Both outputs contain the verified math DLL and no authoring assemblies. Visible execution of these publishes remains pending.
- **Compatibility.** Synthetic v1–v7 round trips, v1/v2 project validation, Curve Review, publication conflict handling, settings, shortcuts, workspace and mathematical tests remain active. The historical [M8 coverage reconciliation](M8Qualification.md#coverage-reconciliation) and [M9 checklist](M9Qualification.md#owner-acceptance-remaining) still apply. The native-era tag and original diagnostic assertions are unchanged.

Evidence is in `artifacts/M10/results` (including the failed TRX), `windows-final.log`, `verify-final.log`, `release/work/check-*`, `examples` and the performance files. Generated tests retain the existing M8-Avalonia/generated and M9/consumers log locations. Set PD_SDK_CONFIG to the absolute extracted NuGet.Config path to select the SDK variant of the generated test command in the README.

## Owner gates and handoff

No isolated Windows installation environment was available. Actual installation, repair, upgrade, rollback, removal, shortcut operation, settings and project preservation through setup, runtime-free Windows and a clean machine are unverified. No foreground interaction, screen capture or OS configuration changes were performed. Use the [isolated checklist](WindowsDistribution.md#isolated-windows-acceptance) and [desktop checklist](DesignerUserGuide.md#acceptance-checklist). Confirm usability, mixed DPI, accessibility, keyboard layouts, IME, window management, typography, long-running memory behavior and historical projects. Existing screenshots illustrate earlier builds only.

Keep the candidate at alpha pending native and installer evidence, x86 investigation, performance review, signing and owner approval of distribution terms. The [M11 handoff](M11Handoff.md) records future work only.
