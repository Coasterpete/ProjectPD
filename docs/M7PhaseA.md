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

## Resource authoring and discovery

Resources can be found and edited from the places where they are used. Every create, assign, edit, and disconnect action is a `DesignerSession` transaction. Creating a resource for a control and connecting it is one Undo step. [Resource authoring](../src/PD.Designer.App/DesignerWorkspace.ResourceAuthoring.cs) · [Catalog and filters](../src/PD.Designer.App/ResourceCatalog.cs)

- **Artboard.** Double-click a GraphEditor, TimelineEditor, VectorView, or ImageView in Design mode. A connected resource opens in its editor. For a graph, timeline, or vector view with no compatible resource, the Designer creates one, connects it, and opens the editor. Otherwise a menu offers New or Import, Assign, and Disconnect. An unassigned placeholder badge shows a hand cursor. Clicking the badge does the same as a double-click, and dragging it still moves the control. The menu opens below the badge. A connected but empty plot shows *Double-click to add graph series* or *Double-click to add timeline channels*. Other controls keep their ordinary double-click selection. [Activation](../src/PD.Designer/DesignerGestures.cs)
- **Context menus.** The artboard and Hierarchy menus include **Resources** for a single selected control. It holds that control's resource commands and **Edit resources used here**, which lists library resources the control references.
- **Inspector.** Graph and timeline controls show a resource selector with **New** and **Edit**. A resource key row, such as *Background key*, adds **New** to create a compatible resource and use it, and **Edit** to open the referenced resource. Edit gives a legacy key a stable identity before it opens.
- **Resources menu.** It contains the browser, the Resource Manager, **New** for every creatable kind, **Import**, **Edit** (all resources grouped by category), **Edit selected control's resource**, **New resource for selected control**, asset licenses, and the editor placement. New and import connect the result to the selected control when that control's matching slot is empty. These are registered commands, so the command palette and keymap include them.
- **Resources browser.** **View → Panes → Resources** is a dockable tool pane. It opens as a tab beside Hierarchy. Arrangements saved earlier receive it there, or hidden if Hierarchy was hidden. It provides search by name, type, or category, and filters for category, *Unused*, *Used by selection*, and *Legacy keys*. It shows a preview, a description of the kind, and where the resource is used. **Edit**, **Assign**, **Manage**, and **New** act on the selection, and double-click or Enter edits. The Resource Manager uses the same search, filters, and kind descriptions, adds **Assign to selection**, and edits on double-click.
- **Docked editors.** Graph, timeline, and vector editors open in a **Resource Editor** document pane below the artboard by default. The pane reuses the existing editor pages. It follows Undo, Redo, and renames made elsewhere, closes when its resource is removed or the document changes, and is disabled during Preview. Its tab can be dragged beside the artboard or into the artboard group. **Open in window** shows the same editor in its owned window. A window shows **Dock below artboard**. Set the default under **Resources → Editor placement** or **Preferences → Workspace → Resource editors** (setting `ResourceEditorPlacement`, `Docked` or `Window`). Shared-region plots and the color, brush, typography, appearance, theme, and grid editors remain in owned windows. Keys pressed in the docked editor run shell commands and Undo or Redo, but not artboard clipboard, duplicate, or delete commands.

When compatible resources already exist, a click on the badge opens the menu. The menu lets presses on the artboard through, so the second click of a double-click reaches the control and reopens the menu instead of only dismissing it. Other menus keep their usual light dismissal. [Owner pass-through](../src/PD.Controls/WorkspacePopups.cs) Earlier Designer builds reset an arrangement that contains the resource panes. This build adds the panes back to arrangements saved by earlier builds.

Graph and vector commits now start from the current resource entry, so a rename made while an editor is open is kept. The document formats, generated C#, and public APIs are unchanged. The added Designer surface members are internal. Nine targeted tests drive the workspace through real pointer input and the settings store. They cover double-click creation and its single Undo, placeholder clicks with the hand cursor and drag, the docked editor after Undo and rename, Inspector selectors, catalog filters, saved-arrangement migration, and setting validation. [Tests](../tests/PD.Tests/ResourceAuthoringTests.cs)

### Brush editing

Brush properties use one visual editor in the Inspector, the graph, timeline, and shared-region editors, the vector editor, and the shared brush resource editor. A brush row shows a swatch and a summary, such as `#2667A3FF`, *Linear gradient · 3 stops*, or *Accent · shared brush*. In the Inspector the swatch opens a brush page in place of the property list, and **Back to properties** returns. In the other editors the swatch expands the editor inline. [Brush editor](../src/PD.Designer.App/DesignerWorkspace.BrushEditing.cs)

- **Editing.** Choose None, Solid, Linear, or Radial. Drag the color plane, hue, and alpha strips, gradient stops, and the gradient geometry handles, or type exact values. An opacity slider sets the alpha of the solid color or of every gradient stop. For a vector fill or stroke the slider sets the paint's own binary64 opacity, which is stored exactly. Color swatches offer palette colors, recent colors, and basic colors.
- **Shared brushes.** Shared brush swatches link the property to a brush resource. A linked property shows *Uses shared brush 'Name' (n uses)*, and its color editor stays hidden until you choose **Edit shared brush** or **Unlink**. While the shared brush is being edited, the heading reads *Editing shared brush 'Name'. Changes apply to all n uses*. **Unlink** gives the property its own copy and leaves the resource unchanged. **Save as shared brush** creates a brush resource from the current brush and links the property in one transaction. **Reset to default** removes the property's value. Inspector rows also offer legacy keyed brushes. In the shared brush resource editor, palette colors keep linking the solid color or the selected gradient stop to the color resource, as before.
- **Live preview and Undo.** During a picker, stop, geometry, or opacity drag the document is updated on every move, so the artboard, plots, and vector surface show the draft. Releasing records one Undo entry. Escape restores the original without a history entry. Typed values, swatch choices, link, unlink, and reset are one entry each. `DesignerSession.BeginEditGesture` provides this through the existing `EditTransaction`: each update replaces the gesture's previous preview, and any other edit, Undo, Redo, or selection change completes a pending gesture first. The color and brush editors raise internal preview notifications. Both APIs are internal. [Edit gestures](../src/PD.Designer/DesignerSession.cs) · [Preview notifications](../src/PD.Controls/ColorBrushEditors.cs)
- **Graph and timeline editors.** The sidebar is grouped into **Series** (or **Channels**), **Selected series**, **Plot area**, **Grid and labels**, and **Editor display**. Stroke, grid line, and axis label brushes use brush fields. Stroke width, spline parameters, domains, evaluation position, and grid line width each commit on Enter or when the field loses focus, and only when the text changed. An unchanged field therefore never rewrites a stored value. Stroke width keeps the existing cap, join, and miter limit. Titles, tick format, minor grid, and units apply immediately to the editor. The previous **Apply display options**, **Apply plot settings**, and **Apply curve style** buttons are removed. Legend entries show brush swatches.
- **Other editors.** The vector editor's **Paint** section holds Fill and Stroke above its inspector and stays in place while the inspector rebuilds. Its Apply button now covers only transform, opacity, clipping, stroke style, and fill rule. The shared-region stroke brush uses a brush field, and its Apply button covers label and width. Brush and color resources edit live in a window with **Done** instead of Apply and Cancel.

Inspector rows whose type is `DrawingBrush` no longer show a separate *… key* row, because the brush page links shared brushes with swatches. Brush values are stored in the same authored forms as before, so document formats and generated C# are unchanged. Theme style setters, appearance template layers, `ColorRgba32` properties, and Designer shell theme tokens keep their existing editors. Preview cost depends on the incremental realization of each move. It was not measured on large documents. Six targeted tests cover the gesture's commit, cancel, and interleaving semantics. They also cover a real color-picker drag that previews on the artboard and undoes in one step, the link, shared-edit, unlink, and reset sequence, and the graph stroke's save-as-shared transaction. The remaining two cover exact vector paint opacity, and the double-click on a placeholder that has choices. [Tests](../tests/PD.Tests/BrushEditingTests.cs)

### Fixed-width plot strokes

Graph series, timeline channels, and shared-region channels have a **Width mode** next to their stroke brush.

- **Fixed.** The width is in the control's display-independent units and is scaled for DPI. It stays the same while the plot zooms its axes independently, pans, or resizes.
- **Graph coordinates.** The width keeps the earlier behavior: it is in graph units and follows each axis scale.
- **Defaults.** New graph series and timeline channels start as Fixed at 2 units. Existing documents and the shared-region example keep graph coordinates.
- **Editing.** The width label names the current unit. Changing the mode resets the width to that mode's default, and the change is one Undo step. In the shared-region editor the mode applies immediately, and width keeps its Apply.

The behavior is the same in the Designer, Preview, and generated applications, because all three use the runtime `GraphEditor` and `TimelineEditor`. [Width mode UI](../src/PD.Designer.App/PlotWorkspace.cs)

- **Public API.** `PlotStrokeWidthMode { GraphCoordinates, Fixed }` and an init-only `PlotAppearance.WidthMode` that defaults to `GraphCoordinates`. Controls reject undefined modes. `DesignPlotStroke.WidthMode` carries the authored mode. [Plot appearance](../src/PD.Controls/PlotSurface.cs)
- **Rendering.** The plot controls draw Fixed strokes inside an internal geometry scope, `DrawingContext.PushGeometryTransform`. Geometry, fills, clips, and gradient coordinates map through the plot transform as before. The Skia replay builds the outline source with the existing exact conversion and adaptive curve and scalar approximation. It maps the source to device coordinates with the same native matrix and strokes it there at the logical width times the frame scale. A frame that scales both axes equally gives that scale exactly. Another frame uses the geometric mean of its axis scales. The width conversion has its own bound inside the existing numerical budget. Plots whose strokes all use graph coordinates record the same commands as before. The PD.Rendering public surface is unchanged. [Geometry scope](../src/PD.Rendering/DrawingContext.cs) · [Replay](../src/PD.Rendering.Skia/DrawingReplay.cs) · [Width bound](../src/PD.Rendering.Skia/DrawingConversion.cs)
- **Persistence and C#.** Fixed strokes are stored in `.pdform` v6, and generated C# sets the mode only for them. [Form version 6](PdformV6.md)

Five targeted tests cover the following. [Tests](../tests/PD.Tests/PlotStrokeWidthTests.cs)

- Measured stroke coverage at 1× and 2× scale: Fixed stays 4 px on both axes under a 100:20 axis ratio, while the graph-coordinate pen does not.
- Fixed scalar plots at two vertical scales, and gradients that keep geometry coordinates.
- Geometry scopes recorded only for Fixed series, and undefined modes rejected.
- The v6 choice, rejection of a v5 request, round trip, and width-mode emission in both source styles.
- New-series defaults and mode switching with Undo.

A generated form with one Fixed and one graph-coordinate series compiled in both source styles against the runtime projects with zero warnings.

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
7. Place a GraphEditor. Hover its *Assign a graph resource* badge and check the hand cursor, then double-click the control. Add a series in the docked editor, press **Ctrl+Z** in the main window, and confirm that the editor follows. Rename the resource in **Manage**, edit the graph again, and confirm that the name is kept. Undo until the resource disappears. Place a VectorView, click its badge, and assign or create artwork. Use the Resources browser search and filters, the Inspector **New** and **Edit** buttons on a Background key, and **Open in window** and **Dock below artboard**. Drag the Resource Editor tab beside the artboard.
8. Select a Button and click its Background swatch. Drag the color plane and watch the artboard update during the drag, then press **Ctrl+Z** once and check that the whole drag is undone. Switch to Linear, drag a stop and a geometry handle, and use the opacity slider. Choose **Save as shared brush**, select a second Button, link the same swatch, and use **Edit shared brush** to see both change. **Unlink** one, then **Reset to default**. In the docked graph editor expand Stroke, Grid lines, and Axis labels, and change a domain with Enter. Repeat a picker drag in a vector shape's Fill. Double-click a VectorView badge when a vector resource exists and check that the menu stays open.
9. In a graph editor add a series and check **Width mode** is Fixed. Use Ctrl+Wheel and Ctrl+Shift+Wheel to zoom each axis, pan, and resize the editor and the artboard control, and confirm the curve keeps the same thickness. Switch the series to Graph coordinates and see the stroke follow the axes, then press **Ctrl+Z**. Repeat with a timeline channel and a shared-region channel. Save, reopen, use Preview, and export and run the application to check the same thickness. Open the saved file and confirm `"version": 6` only when a Fixed stroke exists.

Manual desktop acceptance, real IME, screen-reader use, mixed-DPI multi-monitor placement, and the Windows 10 frame appearance remain to be qualified. Persistent ruler guides and Phase B SDK work are deferred.
