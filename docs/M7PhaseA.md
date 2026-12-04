# M7 Phase A — Designer professionalization, preferences, and customization

PD Designer now uses an internal command registry and scoped keymap for shell commands, a per-user settings store with a Preferences draft, and an appearance service shared by the main window and owned Designer panels. These services live in `PD.Designer.App`. The artboard and Preview retain their authored settings, runtime controls, and application theme. The clipboard, editor camera, and plot navigation use the existing Designer transactions and ProjectPD controls.

## Launch PD Designer

Use the Windows .NET 10 runtime matching the executable architecture. From the original checkout, launch the Release build as shown below. Set `$rid` to `win-x86` for the 32-bit build.

```powershell
Set-Location C:\DEV1\ProjectPD
$rid = 'win-x64'
& ".\src\PD.Designer.App\bin\Release\net10.0\$rid\PD.Designer.App.exe"
```

The Release executables use the normal project outputs. [x64 executable](../src/PD.Designer.App/bin/Release/net10.0/win-x64/PD.Designer.App.exe) · [x86 executable](../src/PD.Designer.App/bin/Release/net10.0/win-x86/PD.Designer.App.exe) · [Build commands](../README.md#build-and-test)

## Preferences and file formats

Open **Edit → Preferences** or press **Ctrl+,**. Search by label, description, or setting ID. Appearance, font, interface-scale, and artboard display edits can be previewed while the dialog is open. **Apply** saves a draft and leaves the dialog open. **Cancel** restores the last committed appearance. Select **Keyboard** to edit, record, import, or reset shortcuts. **View → Workspaces** saves or restores the dock tree, pane visibility, and toolbar order. **File → Open Recent** lists forms and projects and can remove unavailable files.

| File under `%LOCALAPPDATA%\ProjectPD\Designer` | Format |
|---|---|
| `settings.json` | `ProjectPD.DesignerSettings` v1. The `entries` object contains setting IDs, named workspaces, placement tokens, recent files, and selected theme and font descriptions. |
| `keybindings.json` | `ProjectPD.DesignerKeymap` v1. The `entries` object maps command IDs to overrides, with a gesture, context, and logical or physical key kind. An empty override disables a command's defaults. |
| `workspace.json` | Existing v1 preferences. The new store migrates valid entries and retains this file for earlier Designer builds. |
| `Themes\<sha256>.pdtheme` | `ProjectPD.DesignerTheme` v1. The envelope contains `format`, `version`, `name`, `base`, and `tokens`. Valid legacy resource-only style forms can be kept as managed overlays. |
| `Fonts\<sha256>.<extension>` | Locally installed Designer UI fonts, validated by the existing font loader. Theme files carry font descriptions by family and style. |

Settings writes hold a cross-process file lock for read, merge, and atomic replacement. Each instance writes its local edits and keeps entries it read on disk, including unfamiliar entries. A newer version can supply readable entries and is preserved on disk. A bad entry falls back individually. Corrupt JSON is retained in a timestamped file and the store recovers a valid backup when available. Same-directory temporary files are flushed before replacement. Workspace and keymap files are limited to 1 MiB and 256 KiB respectively. Theme files are limited to 1 MiB. The settings and theme JSON readers limit nesting to 32 levels. [Settings store](../src/PD.Designer.App/SettingsStore.cs) · [Settings migration](../src/PD.Designer.App/DesignerSettings.cs) · [Keymap](../src/PD.Designer.App/DesignerKeymap.cs)

The reference shell themes support Light, Dark, High contrast, and System appearance. System mode follows Windows app appearance and high contrast. A Designer theme can override public reference resources and shell-specific tokens for brushes, icons, spacing, typography, workspace, artboard, rulers, selection, guides, hints, and generated C# highlighting. Colors use `#RRGGBBAA`. Gradients, vector artwork, and inset values use the existing v5 value shapes. Font descriptions include family, size, weight, slant, and stretch. The theme editor accepts SVG artwork for toolbar and category icon tokens. Select Designer-local fonts from Preferences and import fonts for authored controls separately through **File → Import → Font face**. [Theme format and tokens](../src/PD.Designer.App/ShellTheme.cs)

The shell applies interface scale inside `ControlRoot` so layout, hit testing, menus, and popups share a scaled coordinate space. The Designer camera compensates for that scale. At 100% artboard zoom, each authored unit occupies one display-independent unit at the monitor's DPI. Physical alignment thresholds and handle sizes account for the transforms. The existing Skia CPU grid replay consumes the artboard's binary64 geometry. [Shell scale](../src/PD.Controls/ComboBox.cs) · [Artboard camera](../src/PD.Designer/DesignerSurface.cs)

### Designer typography

The Designer embeds five upstream Overpass Mono TrueType weights, from Light through Bold. Menus, toolbars, inspectors, preferences, source and output panes, artboard adornments, and Designer-owned plot labels resolve through the shell's text services with Noto Sans as a glyph fallback. Explicit interface, heading, and code preferences and any theme Heading token retain their precedence. The authored form and its generated application keep their own typography and existing Noto Sans defaults. Build and publish output include the SIL Open Font License notice under `ThirdParty/Fonts`. [Official font source](https://github.com/RedHatOfficial/Overpass/tree/c580d28bfab7f39013568e684a65eeb23eff588d/fonts/ttf_mono) · [Bundled OFL 1.1 notice](../src/PD.Designer.App/Assets/Fonts/Overpass-OFL.txt)

The README gallery uses native Windows window captures from the Curve Lab demonstration and its generated executable. The workspace and Preferences were checked at 100%, 150%, and 200% Designer interface scale on a 96-DPI display. The Windows DPI transition test covers synthetic messages separately. Nineteen targeted tests passed in each Windows Debug and Release configuration on x64 and x86. [README showcase](../README.md#pd-designer)

## Commands, clipboard, and mathematical editors

Open the command palette with **Ctrl+Shift+P**. It searches registered commands by label, category, and ID. Artboard and hierarchy shortcuts take precedence over global assignments. The root dispatches after the focused control and menu handlers, and text editing keeps its own clipboard and Undo shortcuts. Open **View → Designer Output** or **View → Generated Source** to reveal and dock the panels. Readable and FullyQualified C# share the same generated declarations, and the source pane keeps declaration lookup, change comparison, and API reference. [Command registry and default shortcuts](../src/PD.Designer.App/DesignerWorkspace.Commands.cs)

The clipboard uses UTF-8 JSON content in Windows text clipboard storage. Its `ProjectPD.DesignerClipboard` v1 envelope carries the lowest compatible form version, source identities, selection roots in the existing element grammar, referenced resources, and hashed assets. The envelope is limited to 8 MiB. Cut applies its Delete edit only after the clipboard accepts the fragment. Paste validates into one edit transaction, refreshes element identities, resolves resource conflicts, and drops incompatible slot properties. Across forms, handler names have to exist in the destination to be retained. Canvas paste offsets by 16 units by default, supports placement at the context pointer, and offers Paste in Place. Undo covers the complete paste, including its resource additions. [Clipboard codec](../src/PD.Serialization/DesignerClipboardCodec.cs) · [Clipboard editing](../src/PD.Designer.App/DesignerWorkspace.Clipboard.cs)

Snap spacing defaults to independent horizontal and vertical values. Match Visible Grid uses its authored origin, offset, and subdivisions for translated Canvas parents. Rotated or scaled parents use the local lattice. Alignment, independent nudge steps, and wheel behavior are customizable. Designer graph and timeline tools support axis-specific wheel zoom, horizontal wheel pan, middle drag, and framing. Graph point snapping can use the grid or explicit intervals. The navigation options stay internal and can be evaluated for runtime exposure in Phase B. [Lattice and alignment](../src/PD.Designer/DesignPlacement.cs) · [Plot navigation](../src/PD.Controls/PlotSurface.cs)

## Portable platform additions

- `IPlatformAppearanceService` reports color scheme, high contrast, and accent through a UI-thread change event. The Windows backend refreshes these values in response to native settings and appearance messages.
- `WindowOptions.FrameColorScheme` and `IPlatformWindowFrameAppearance` allow an initial or updated frame scheme. Windows uses the supported DWM dark-caption attribute.
- `IPlatformWindowPlacement` captures or restores an opaque, versioned token. Windows checks the stored normal rectangle against current monitor work areas and restores maximized state.

Platform-specific code lives in `PD.Platform.Windows`. Phase A uses the existing ProjectPD framework, approved package versions, document formats, and renderer. [Portable contracts](../src/PD.Platform/PlatformAppearance.cs) · [Windows implementation](../src/PD.Platform.Windows/Win32DesignerPlatformServices.cs)

## Completion verification

| Windows configuration | Passed | Failed | Skipped | Native integration | Original diagnostic hashes | Build warnings and errors |
|---|---:|---:|---:|---:|---:|---:|
| Debug x64 | 510 | 0 | 0 | 118 | 8 of 8 | 0 |
| Debug x86 | 510 | 0 | 0 | 118 | 8 of 8 | 0 |
| Release x64 | 510 | 0 | 0 | 118 | 8 of 8 | 0 |
| Release x86 | 510 | 0 | 0 | 118 | 8 of 8 | 0 |

All 491 identities in the recorded Phase D matrix are present in each final run. The four sample projects built in the four Windows configurations with zero warnings or errors. The pinned mathematics package matched its recorded SHA-256. The Release x64 and x86 Designer smoke runs reached presentation, exercised Design and Preview, and exited successfully. Automated native coverage includes placement and ownership. The synthetic tests cover concurrent settings merges, backups and newer versions, shortcut conflicts, failed Cut and paste Undo, theme codec round trips, artboard scaling, and plot modifiers. [Matrix summary](../artifacts/m7-phase-a/final-matrix/summary.csv) · [TRX and logs](../artifacts/m7-phase-a/final-matrix/) · [Sample builds and initial matrix](../artifacts/m7-phase-a/matrix/) · [x64 smoke](../artifacts/m7-phase-a/smoke-x64.log) · [x86 smoke](../artifacts/m7-phase-a/smoke-x86.log)

The first matrix recorded one native wheel test failure in each cell. Blender covered the point used by the test fixture. The test can now use another monitor's work area when the first point is occluded. It retains the original click-count, native hit-target, and translated wheel-coordinate assertions. The complete matrix passed after that test setup change. [Initial failure](../artifacts/m7-phase-a/matrix/Debug-x64-test.log) · [Test setup](../tests/PD.Tests/WindowsInputTests.cs)

### Document and generated C# compatibility

The existing Application Review fixture generator reproduced 18 byte-identical files across the Light Readable and Dark FullyQualified fixtures. The comparison covers eight generated C# files, eight forms or libraries, and two project manifests. The checkout's normal Release binaries and the retained M6 fixture outputs supplied the two sides of the comparison. [SHA-256 comparison](../artifacts/m7-phase-a/compatibility/comparison.csv)

### Performance

The existing Release incremental-realization harness ran the 100-, 1,000-, and 5,000-element fixtures at a 1,080 × 550 logical viewport under .NET 10.0.15. The 5,000-element rows have five observations per workload. These are dispatcher-side preparation results.

| 5,000-element workload | Recorded M6 x64 median | M7 x64 median | M7 x86 median |
|---|---:|---:|---:|
| Initial realization | 815.27 ms | 798.72 ms | 1,941.43 ms |
| Property commit, Inspector refresh, and preparation | 25.89 ms | 27.93 ms | 58.51 ms |

The x64 property-edit median increased 2.04 ms. Managed allocation per x64 operation rose from 131.74 MB to 132.63 MB for initial realization and from 15.49 MB to 15.56 MB for property edit. The property-edit workload recorded zero full candidates. The x86 results characterize the current build. Startup-to-first-frame, appearance transition latency, clipboard throughput, plot frame times, and idle frame counts were outside these measurements. [Recorded M6 realization CSV](../artifacts/m6-phase-d/phase-d-realization.csv) · [M7 x64](../artifacts/m7-phase-a/performance/realization-x64.csv) · [M7 x86](../artifacts/m7-phase-a/performance/realization-x86.csv)

The qualification files retain the prior failure logs, final TRX files, fixture hash comparisons, and benchmark CSVs. Builds reused the standard project output directories. [Artifact retention policy](M6Efficiency.md#build-artifact-retention)

## Owner acceptance checklist

Use a form or a copy of an existing design. The Preferences file is per-user, so a settings change can be visible when the other architecture is launched.

1. Set appearance to **System** and change Windows app light/dark mode. Check the main and owned window frames. Open Light, Dark, and High contrast, switch to Preview, and confirm the authored application's theme still matches the form.
2. From **Preferences**, preview another family, accent, and interface scale. Try 100%, 150%, and 200%, including menus, ComboBox popups, and tooltips. At every scale use **Ctrl+1** and check that the artboard returns to 100%. Exercise Apply, then make another change and cancel it. Reopen Preferences to verify persistence.
3. Create and export a `.pdtheme` with a custom accent, ruler, selection color, and imported SVG icon. Reimport it and switch among the installed themes. Change the artboard grid marks and compare snap behavior with Match Visible Grid off and on.
4. Search the palette with **Ctrl+Shift+P**. Rebind a command, try a conflicting gesture, and restore its default. Check Copy, Paste, and Undo inside an Inspector text editor. Check the same operations on selected artboard controls. Paste across two forms, test Paste in Place, and use Undo and Redo.
5. Nudge a Canvas selection with arrows and Shift+arrows. Try alignment snapping and Shift bypass. On a Designer plot exercise Wheel, Ctrl+Wheel, Ctrl+Shift+Wheel, Shift+Wheel, middle drag, Home, and F. Confirm that framing changes the view while the edited definition keeps its values.
6. Dock Output and Generated Source. Save the workspace, change the arrangement, and restore it. Close and reopen with the main window maximized. On Generated Source check declaration lookup, Readable and FullyQualified styles, and comparison after one Inspector edit.

Manual desktop acceptance, real IME, screen-reader use, mixed-DPI multi-monitor placement, and the Windows 10 frame appearance remain to be qualified. Persistent ruler guides and Phase B SDK work are deferred.
