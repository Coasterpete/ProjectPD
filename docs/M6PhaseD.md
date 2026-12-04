# M6 Phase D design system and production readiness

ProjectPD ships light and dark reference themes through `ReferenceControlThemes`. `ApplicationHost` and the new application scaffold use the light reference by default. PD Designer uses a separate dark reference for new preferences. The reference sheets use the existing typed property cascade, with semantic resources for palette, spacing, control dimensions, typography, focus, and elevation. Controls gained rounded treatments, consistent padding and interaction feedback, distinct workspace panels and tabs, and coordinated selector, editor, range, and popup presentation. The review fixture uses vector caption marks. `ControlTheme.WithOverlay` composes a reference and authored styles while the existing property store preserves local and bound values. [Theme architecture](M4ControlsAndThemes.md) · [Reference themes](../src/PD.Controls/ReferenceControlThemes.cs)

`GridAppearance` describes line, dot, cross and combined marks. `GridLayer` is a passive visual in the toolbox, with inspector editing and reusable library entries. Skia replay chooses visible divisions from the device clip, transform and DPI. It uses existing certified shape conversion and caps mark work. The default Designer dot artboard and its snap spacing live in workspace preferences and can be adjusted independently. Authoring, Preview and generated C# share a single runtime configuration. New authored appearance data uses `.pdform` v5 where required. `.pdproject` retains version 1. [Appearance format](PdformV5.md) · [Grid renderer](../src/PD.Rendering.Skia/GridReplay.cs)

Reference plots use measured label spacing, separate horizontal and vertical formatting, axis titles and units, and selectable legends. Shared regions have headers, shading, boundary handles and evaluation readouts. The Designer editor retains sided endpoints and edits channel labels and strokes through existing transactions. Compact numerical presentation is separate from invariant binary64 storage. Numeric editors show the round-trip value in the edit field when focused, and an untouched draft preserves the authoritative value. The original region model, input snapshot targeting, Skia CPU rendering and 0.25 physical-pixel conversion policy continue to apply.

State transitions use the existing animation scheduler and can opt into hover, press, enabled, theme, focus, selection, and expanded states. Generated Windows hosts read the client-animation setting at startup. Windows supplies standard nonclient chrome. ProjectPD supplies the themed custom title bar, caption controls and retained popup surfaces. [Windows client-area animation](https://learn.microsoft.com/en-us/windows/win32/winauto/client-area-animation)

## Generated Build and Run

MSBuild evaluation reproduced all three old fixture references under `C:\src` when `ProjectPDRoot` was empty. The create-new scaffold now resolves references from the project directory, and Designer validates a checkout discovered above the project or the Designer executable. A missing or invalid path yields a diagnostic. Standalone CLI builds outside the checkout can pass `-p:ProjectPDRoot="C:\DEV1\ProjectPD"`. Use the .NET 10 SDK. Build and Run remain explicit actions. Both reference fixtures built without an environment override, passed the Release x64 and x86 application smoke, and used Designer's isolated Build successfully. The default scaffold built from an unrelated working directory. A copy of the original failing fixture built through Designer with its original project file. Regeneration preserved `Application.csproj`, `Program.cs` and `FormAppearance.cs` byte for byte and reproduced both generated C# styles. The generated executables use runtime assemblies. [Light Readable evidence](../artifacts/m6-phase-d/light-readable-evidence.log) · [Dark FullyQualified evidence](../artifacts/m6-phase-d/dark-qualified-evidence.log) · [Default scaffold](../artifacts/m6-phase-d/default-project-build.log) · [Original project build](../artifacts/m6-phase-d/legacy-build.log)

## Windows regression verification

| Configuration | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Debug x64 | 491 | 0 | 0 |
| Debug x86 | 491 | 0 | 0 |
| Release x64 | 491 | 0 | 0 |
| Release x86 | 491 | 0 | 0 |

The matrix retains all 486 Phase C test identities and adds five tests for v5 grid resources and generated C#, grid appearance and clipping under zoom, pan and DPI changes, snap independence, numeric precision during theme replacement, and Preview's application theme inside the opposite Designer theme. All eight original diagnostic frame hash cases passed in each cell. The four approved sample projects built in each cell with zero warnings and errors. The pinned mathematics package matched its recorded SHA-256. [Test logs and TRX files](../artifacts/m6-phase-d/final-matrix/) · [Identity and hash comparison](../artifacts/m6-phase-d/final-matrix/identities.csv) · [Sample build logs](../artifacts/m6-phase-d/matrix/)

The reported Win32 show/hide rectangle assertion passed in isolation using the pre-Phase D binary and in all final matrix cells using the unchanged assertion. The historical failure remains unexplained. The native test checks both window visibility and geometry along with activation and ordering.

## Application Review frames

| Fixture and surface | Phase C replay | Phase D replay |
| --- | --- | --- |
| Light workspace | [Before](../artifacts/m6-phase-d/frames/before-light-MainWindow.png) | [After](../artifacts/m6-phase-d/frames/after-light-MainWindow.png) |
| Dark workspace | [Before](../artifacts/m6-phase-d/frames/before-dark-MainWindow.png) | [After](../artifacts/m6-phase-d/frames/after-dark-MainWindow.png) |
| Light settings and timeline | [Before](../artifacts/m6-phase-d/frames/before-light-SettingsWindow.png) | [After](../artifacts/m6-phase-d/frames/after-light-SettingsWindow.png) |
| Dark settings and timeline | [Before](../artifacts/m6-phase-d/frames/before-dark-SettingsWindow.png) | [After](../artifacts/m6-phase-d/frames/after-dark-SettingsWindow.png) |

These are offscreen frames from the existing Application Review forms. The Phase C main form retains its authored palette in the baseline. On the new Settings forms, generated initialization and Designer Preview produced identical frame bytes for each theme. The main form also exercises sample-only Inspector data and runtime connections, so its Preview and generated initialization frames differ. [Generated light workspace](../artifacts/m6-phase-d/frames/after-light-MainWindow-generated.png) · [Generated dark workspace](../artifacts/m6-phase-d/frames/after-dark-MainWindow-generated.png)

## Performance

The Release x64 realization benchmark used the same 5,000-element workload and five observations per binary. Median initial realization was 1,586.23 ms with the captured baseline and 815.27 ms with Phase D. Median property commit, Inspector refresh, and preparation were 57.78 ms and 25.89 ms. Mean managed allocations increased from 125.86 to 131.74 MB for realization and from 15.32 to 15.49 MB for property commits. The property workload recorded zero full-realization fallbacks in both runs. Initial text layout counts held at 9,998. Property edits averaged 165 and 173 text layouts. These observations characterize the measured workloads and machine. [Baseline CSV](../artifacts/m6-phase-d/baseline-realization.csv) · [Phase D CSV](../artifacts/m6-phase-d/phase-d-realization.csv)

Switching the reference theme and preparing a synthetic 5,000-button tree took a 77.61 ms median and 26.65 MB median managed allocation over 12 observations. Before the final M6 optimization, grid-only replay across the sampled zoom and DPI combinations ranged from 3.17 to 12.64 ms median. At 200% DPI and 2× zoom, the dense combined grid allocated 7.88 MB per replay. [Phase D measurements](../artifacts/m6-phase-d/theme-grid.csv) · [Final M6 matched Release measurements](M6Efficiency.md#release-x64-and-x86-benchmarks)

## Launch and owner acceptance

Launch [PD Designer](../src/PD.Designer.App/bin/Release/net10.0/win-x64/PD.Designer.App.exe). Open the [light Readable project](../artifacts/m6-phase-d/review/light-readable/Application.pdproject) and the [dark FullyQualified project](../artifacts/m6-phase-d/review/dark-qualified/Application.pdproject). The [light application](../artifacts/m6-phase-d/review/light-readable/bin/Release/net10.0/win-x64/Application.exe) and [dark application](../artifacts/m6-phase-d/review/dark-qualified/bin/Release/net10.0/win-x64/Application.exe) can also run independently.

1. Switch PD Designer between its light and dark appearances and open each authored project in Preview. Check keyboard focus, menu, tool and tab states, docking, popup contrast, and comfortable label spacing.
2. Place a Grid overlay on a Canvas. Change styles, origin, subdivisions, and opacity in the inspector. Snap a button at the same position with dots and lines. Resize and move a selection, undo it, and save and reopen the form.
3. Compare the shared graph and timeline. Select a legend entry, toggle it, move a boundary, check both endpoint sides, and edit the channel label and stroke. Compare authored units and full-precision numeric edits with compact readouts.
4. Use Designer's Build and Run with `ProjectPDRoot` unset. Check custom caption controls, ownership of the Settings dialog, and the generated source in both styles.

Owner desktop acceptance is pending. Genuine mixed-DPI monitor transitions, end-to-end screen-reader operation, Snap Layout, and real IME qualification require manual Windows evidence. Linux, macOS, and ARM64 qualification remain outside this phase.

## Owner recording follow-up

The recording showed partially rendered toolbar glyphs and clipped text in the Inspector's Categorized dropdown. The toolbar drew at a fixed size after padding, border, and focus insets had reduced the presented content slot. A shared stroke glyph now measures the path's painted bounds, including round caps and joins, and fits and centers those bounds in the arranged slot with room for antialiasing. The toolbar, dropdown chevron, checkbox tick, property disclosures, and reset glyph use the same drawing path. Compact selectors position shaped ink inside the row. Reference themes use quieter outlines, clearer checks and disclosures, and inline scalar property rows with reset actions beside authored values.

Workspace preference loading now reconstructs binary64 origin, offset, and cross dimensions from the existing JSON fields. The automated checks switch both directions between reference themes, reopen the workspace with custom dot settings, and exercise glyphs and labels at 100%, 125%, 150%, and 200% offscreen scaling. The follow-up passed 74 targeted tests on each Release architecture and retained the eight original hash checks. [x64 results](../artifacts/m6-phase-d/owner-acceptance/final-x64.trx) · [x86 results](../artifacts/m6-phase-d/owner-acceptance/final-x86.trx) · [Light Designer offscreen](../artifacts/m6-phase-d/owner-acceptance/designer-light.png) · [Dark Designer offscreen](../artifacts/m6-phase-d/owner-acceptance/designer-dark.png)

For this acceptance pass, launch the rebuilt Designer, check all eight toolbar marks at your usual display scale, and inspect the Categorized selector and property filters. Toggle **Grid** on to see the dots if your workspace saved it off. Switch themes, close and reopen Designer, and check that the selected theme and saved grid settings restore.
