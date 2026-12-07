# Avalonia migration proposal

**Status: approved proposal with owner clarifications.** See [the implementation architecture](AvaloniaArchitecture.md) for current package pins, catalog behavior, and compatibility details. This proposal records the original decision context.

## Summary

Move ProjectPD onto Avalonia (MIT) as one consolidated milestone. Avalonia takes over the windowing, input, layout, general controls, styling, binding and presentation pipeline. ProjectPD keeps the parts that are its own:

- binary64 mathematical geometry
- the certified Skia conversion
- graph, timeline, vector and color editors
- the authored document model and validated edit transactions
- `.pdform` persistence
- deterministic C# generation
- PD Designer itself

PD Designer becomes a code-only Avalonia application. It authors real Avalonia controls and generates plain C# with no AXAML. It uses only MIT packages and needs no account, license key, trial or network connection after the initial package restore. The legacy native implementation is preserved under a Git tag.

The migration changes rules in AGENTS.md that currently exclude Avalonia (§1, §6, §8, §9 and §11). Those sections need the owner's revision as part of approval. See [Governance changes](#governance-changes).

## Licensing boundary

Facts were checked on 2026-12-06.

| Item | Finding | Proposal |
| --- | --- | --- |
| Avalonia framework | MIT. The latest stable version is 12.2.1, released 2026-12-01. Version 12.x targets `net8.0` and `net10.0`. | Use it. Pin exact versions. |
| Visual Studio extension, Developer Tools (`AvaloniaUI.DiagnosticsSupport`), Parcel | Opening Developer Tools requires a license and an Avalonia portal account. Community is free but non-commercial since April 2026. Plus, Pro and Enterprise are paid. | Exclude them. PD Designer's own hierarchy and inspector replace them. |
| Legacy `Avalonia.Diagnostics` | MIT, but Avalonia describes it as an old package that can be removed. | Exclude it. |
| VS Code extension | Free, with no account or sign-in. | Optional for the owner. Not required. |
| `Avalonia.BuildServices`, a transitive dependency of `Avalonia` | Collects anonymous build-time telemetry. Builds without an Avalonia license can always opt out. | Disable it in repository builds and in generated projects. Verify with a build log that the `AvaloniaStats` target does not run. |

Sources: [Retiring Accelerate](https://avaloniaui.net/blog/retiring-accelerate) · [Tools FAQ](https://docs.avaloniaui.net/tools/faq) · [Avalonia on NuGet](https://www.nuget.org/packages/Avalonia) · [Avalonia.BuildServices](https://www.nuget.org/packages/Avalonia.BuildServices)

## Target architecture

```
PD.Geometry          binary64 geometry, splines, graphs     → QuantumDynamix.Mathematics [0.1.0-phaseb.1] (unchanged)
PD.Rendering         portable drawing commands, text, assets, SVG (prototype GDI exchange removed)
PD.Rendering.Skia    certified Skia conversion (0.25 px budget) → SkiaSharp shared with Avalonia
PD.Controls          ProjectPD controls built on Avalonia: PdDrawingPresenter, GraphEditor, TimelineEditor,
                     SharedRegionPlot, VectorView, binary64 NumericUpDown, color/brush editors, PropertyGrid,
                     workspace docking, GridLayer
PD.Themes            light and dark reference themes as Avalonia styles and resources, written in C#
PD.Designer          document model, registry over AvaloniaProperty, edits/history, realization, design surface
PD.Serialization     .pdform v1–v7 codec, .pdproject, clipboard, Avalonia C# generator
PD.Designer.App      Avalonia desktop shell. Composition root: Win32 + Skia (software)
```

**Rendering bridge.** `PdDrawingPresenter` is an Avalonia control. It submits an `ICustomDrawOperation` and obtains the `SKCanvas` through `ISkiaSharpApiLeaseFeature`, which is present in the cached Avalonia.Skia 12.2.0. It then replays ProjectPD `DrawingCommandList`s through the existing certified conversion. Authored curves, knots, weights and conics never pass through Avalonia's float geometry. The 0.25 physical-pixel policy stays in force for all mathematical content. Ordinary controls use Avalonia's own renderer.

**Platform boundary.** Library assemblies reference only the platform-neutral `Avalonia` package. Only executables select `Avalonia.Win32`, `Avalonia.Skia` and `Avalonia.HarfBuzz`. Avalonia's X11 and macOS backends are not referenced until Linux or macOS qualification is approved. `src/PD.Platform.Linux/` and `src/PD.Platform.MacOS/` stay reserved.

### Assembly disposition

The legacy source is about 59,000 lines.

| Disposition | Assemblies | Approx. lines |
| --- | --- | ---: |
| Keep, with small changes | `PD.Geometry`. `PD.Rendering` with the prototype GDI pieces removed. `PD.Rendering.Skia` with the SkiaSharp retarget. | 11,300 |
| Port and retarget, keeping assembly names and namespaces | `PD.Designer`. `PD.Serialization`. The specialized part of `PD.Controls`. `PD.Themes`. `PD.Designer.App`: its logic is reused and its UI is rebuilt. | 29,500 |
| Retire from `main`; preserved at the legacy tag | `PD.Core`: retained tree, properties, bindings, animation. `PD.Layout`. `PD.Input`. `PD.Platform`. `PD.Platform.Windows`. Generic `PD.Controls` widgets. The Windowing, Rendering, Controls and Workspace samples. | 18,000 |

Non-visual pieces of `PD.Core` that the designer and the editors still use move into `PD.Designer` or `PD.Controls`. These are `EditHistory`, edit transactions and callback-failure scopes. `PD.Samples.CurveReview` is migrated as the single runtime sample.

## Key technical decisions

### 1. Avalonia packages and pins

Pin exact `[12.2.1]` versions:

- Repository projects: `Avalonia`, `Avalonia.Win32`, `Avalonia.Skia`, `Avalonia.HarfBuzz` and `Avalonia.Themes.Fluent`.
- `PD.Tests` only: `Avalonia.Headless`.

Deployment implications:

- `Avalonia.Win32` brings ANGLE native DLLs. They are deployed but unused in software mode.
- `Avalonia` ships XAML and previewer support assemblies. They are inert because there are no `.axaml` files.

After one online restore, builds work offline from the global NuGet cache. An optional ignored local feed under `artifacts/` can guarantee offline rebuilds of exported projects.

### 2. SkiaSharp alignment

This is the main dependency conflict:

- Avalonia 12.2.x requires SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3.
- ProjectPD pins SkiaSharp 4.158.0 and HarfBuzzSharp 15.0.0.

Two major versions cannot share one process, so ProjectPD must use Avalonia's versions. `PD.Rendering.Skia` would retarget to `[3.119.4]` and `[8.3.1.3]`. Five `SKPathBuilder` call sites need rewriting, because SkiaSharp 3.119.4 has no `SKPathBuilder`. Both versions are already in the local NuGet cache.

**Stop gate.** The eight `DiagnosticFramesMatchPreMigrationBytes` hashes are offscreen CPU tests and remain applicable. If the downgrade changes any bytes, work stops. The owner then receives pixel-difference evidence before any hash revision. The native symbol store needs the new 3.119.4 PDB identities under the existing `Directory.Build.targets` policy.

### 3. Rendering mode

Use `Win32RenderingMode.Software`. Avalonia's software path is Skia CPU rasterization with GDI presentation, which is the same approach that is already approved. Rendering stays on demand. GPU (ANGLE/Direct3D) stays off until the owner approves the GPU milestone.

### 4. Designer on Avalonia

Design realization instantiates real Avalonia controls from registry descriptors. Each descriptor maps an ID to an `AvaloniaProperty`, a `Func<Control>` factory and slot adapters. This meets the AGENTS.md rule that PD Designer uses the actual framework.

**Artboard layers:**

1. A clipped viewport.
2. A camera layer using a render transform, so zoom stays independent of display scale.
3. The simulated window client.
4. A decoration overlay with the grid, selection, handles, guides and drop outlines.

**Input isolation:**

- In Design mode the overlay receives all pointer input, so realized controls never take focus or run behavior.
- Hit testing walks the realized tree and maps template parts to the nearest authored element through a realization index.
- Preview builds a fresh realization with ordinary input. Authored handlers are never connected.

**Document model.** These parts are reused unchanged: `DesignDocument` and `DesignEdit` records, validation, `EditHistory`, selection, transactions and recovery.

**Realization strategy.** Incremental realization becomes a direct property set on the realized control, which Avalonia controls support. Structural changes rebuild the affected subtree. A full rebuild remains the correctness reference.

**Layout-aware placement.** Placement uses each panel's runtime semantics: `Canvas.Left`/`Canvas.Top`, StackPanel insertion gaps, Grid `RowDefinition`/`ColumnDefinition` actual sizes, `DockPanel.Dock`, Panel z-order and single content slots.

**Theme scoping.** The shell theme and the authored application theme are separated with `ThemeVariantScope` and per-subtree styles.

### 5. Control catalog mapping

Only the existing catalog is migrated. No new controls are added without approval.

| Legacy type ID | Avalonia realization |
| --- | --- |
| button, toggle-button, check-box, radio-button, text-box, slider, scroll-bar, text-block, progress-bar, separator | The Avalonia control of the same name |
| image-view | `Image` |
| border, canvas, stack-panel, grid, overlay-panel, dock-panel, scroll-viewer, grid-splitter | `Border`, `Canvas`, `StackPanel`, `Grid`, `Panel`, `DockPanel`, `ScrollViewer`, `GridSplitter` |
| list-box, combo-box, tab-control, tree-view, menu-bar, menu-item, context-menu | `ListBox`, `ComboBox`, `TabControl`/`TabItem`, `TreeView`, `Menu`, `MenuItem`, `ContextMenu` |
| numeric-up-down | ProjectPD binary64 `NumericUpDown`. Avalonia's version uses `decimal` and would violate §10. |
| graph-editor, timeline-editor, vector-view, grid-layer, property-grid, workspace-host | ProjectPD controls in `PD.Controls` |
| split-view, tool-bar, status-bar, window-title-bar | ProjectPD composites. Avalonia's `SplitView` has different semantics, Avalonia has no ToolBar or StatusBar, and the title bar uses Avalonia's extended client area. |

### 6. Document formats

**`.pdform` version 7.** The format keeps `projectpd.form`, the GUID identities, value envelopes, resources, assets, events, bindings, commands and the mathematical definitions. Version 7 records the Avalonia catalog and Avalonia property IDs. The writer still uses the lowest version that can represent the design. Version 7 is required for any document realized on Avalonia.

**Legacy import, versions 1 to 6.** A schema-level reader decodes v1–v6 without the retired runtime. An explicit mapping table converts types, properties and events. Values with no Avalonia equivalent are preserved verbatim in a `legacy` extension and listed in an import report. Nothing is silently discarded. Examples are declarative vector state appearances and native color interpolation outside sRGB.

**File safety.** Opening never rewrites the file. Saving a legacy document requires Save As or an explicit, confirmed upgrade that keeps a backup.

**Other formats.** `.pdproject` stays at version 1. If a change becomes necessary, work stops for approval. `.pdtheme` and the clipboard format are ported.

### 7. Generated C#

Generation produces code-only Avalonia source in the existing Readable and FullyQualified styles. The ownership manifest, staged publication, conflict detection, and the explicit Build and Run steps are reused.

```csharp
// MainWindow.g.cs (generated; regenerated on export)
partial class MainWindow : Window
{
    private Button saveButton = null!;

    private void InitializeComponent()
    {
        Title = "Curve Lab";
        Width = 740;
        Height = 550;
        var canvas = new Canvas();
        saveButton = new Button { Content = "Save" };
        Canvas.SetLeft(saveButton, 24);
        Canvas.SetTop(saveButton, 16);
        canvas.Children.Add(saveButton);
        Content = canvas;
        saveButton.Click += OnSaveClick;
    }
}

// MainWindow.cs (developer-owned; created once, never overwritten)
public partial class MainWindow
{
    public MainWindow() => InitializeComponent();
    private void OnSaveClick(object? sender, RoutedEventArgs e) { }
}
```

**Project scaffold.** The create-only `Program.cs` and `App.cs` configure Win32, Skia, software rendering and the selected reference theme in plain C#. The project file pins Avalonia, disables build telemetry, and references `PD.Controls`, `PD.Geometry` and `PD.Rendering.Skia` only when the form uses ProjectPD controls. Generated applications never reference the authoring or serialization assemblies.

**Bindings, commands, shortcuts and animations.** Authored items emit the Avalonia binding, `ICommand`, `KeyBinding` and transition APIs.

**Compatibility.** Projects already exported for the legacy runtime keep building against the legacy tag. Re-exporting them for Avalonia regenerates `*.g.cs`, but developer-owned handlers must be updated by hand to Avalonia event signatures. The designer will list each affected handler. `CurveReview` becomes the worked example.

### 8. PD Designer shell

The application is rebuilt in code-only Avalonia on top of the reused logic:

- settings and preferences store, keymap, command palette
- project and document files, safe replacement, recovery
- exporter, build runner, generated publication
- benchmarks and acceptance probes

**Workspace and docking.** Docking reuses ProjectPD's own workspace model, with Avalonia `Grid`, `GridSplitter` and `TabControl` as the presentation. No new docking dependency is added. The MIT-licensed Dock.Avalonia is the alternative.

**Panes and editors.** These are ported:

- Panes: toolbox, hierarchy, inspector, Resources, Output, Generated Source
- Editors: vector, graph, timeline, theme, typography and brush

**Appearance and preferences.**

- Overpass Mono is embedded as an Avalonia resource.
- Independent interface scaling uses a root layout transform.
- The dark default and light mode use the owner's existing palettes, mapped onto Fluent resource keys. No new visual design is introduced.
- File pickers use Avalonia's `StorageProvider`.

### 9. Verification approach

MSTest stays. Headless verification uses `Avalonia.Headless` through an MSTest session fixture, so no desktop interaction is needed. Headless Skia rendering allows offscreen frame checks of realized forms.

Generated projects are compiled and run headlessly in tests. The Debug and Release x64/x86 matrix runs at milestone completion.

The 424 current test methods split as follows:

| Group | Count | Treatment |
| --- | ---: | --- |
| Geometry, fidelity, offscreen rendering, text, image and vector tests, including the 8 frame hashes | 89 | Kept as is |
| Designer, persistence, publication, authoring and codegen tests | 111 | Ported with the same identities. Assertions change only where the runtime type changes. |
| Retained tree, PD input, PD controls and workspace, Win32 backend, GDI, DPI and lifecycle tests | 224 | Retired with their subjects and preserved at the tag. Headless tests of the ported controls and surface replace them. |

## Legacy preservation and Git workflow

1. The working tree has the owner's uncommitted symbol-retention work: the AGENTS.md section, `Directory.Build.targets` and `tools/`. Proposal: commit it on `main` as its own commit before tagging.
2. Create the annotated tag `pd-native-final` on that commit, and push the tag when authorized.
3. Implement on a local branch, `avalonia-migration`, with local checkpoint commits per work package. Nothing is pushed or merged into `main` until the owner accepts the result.
4. `artifacts/` and its historical evidence are left untouched.

## Implementation checklist

All items belong to one milestone, M8 Avalonia migration. Stop gates are marked ⛔.

1. Preservation: commit the pending owner work, tag it, create the branch, and draft the AGENTS.md revision for the owner.
2. Dependency foundation:
   - Add the Avalonia pins and disable telemetry.
   - Retarget SkiaSharp and HarfBuzzSharp, and replace the `SKPathBuilder` call sites.
   - Run the geometry and rendering tests. ⛔ Stop if any of the 8 frame hashes differ.
3. Assembly restructuring: remove the retired projects from the solution and relocate the non-visual pieces of `PD.Core`.
4. `PD.Controls` on Avalonia: `PdDrawingPresenter`, plots, graph and timeline editors, shared regions, vector view, binary64 numeric editor, color and brush editors, PropertyGrid, docking and GridLayer.
5. `PD.Designer` retarget: registry, catalog, realization (incremental plus full reference), surface and gestures, placement and Preview.
6. `PD.Serialization`: the v7 codec, the legacy v1–v6 import and report, the Avalonia C# generator, scaffold, clipboard and `.pdtheme`.
7. `PD.Designer.App` shell: all panes, editors, preferences, themes, file lifecycle, Build and Run.
8. Migrate the CurveReview sample. Update README, ROADMAP, the Designer tutorial and the architecture document.
9. Verification:
   - Headless suite and the Debug/Release x64/x86 matrix.
   - Performance against the M7 baselines: realization, edit latency and software frame time.
   - A concise owner checklist for manual testing, then one consolidated completion report.

## Governance changes

These need owner approval, and the owner makes the final wording.

| AGENTS.md section | Proposed change |
| --- | --- |
| §1 identity | ProjectPD becomes a mathematical, designer and code-generation framework built on Avalonia. |
| §6 independence | Avalonia (MIT packages only) becomes the approved base. WPF, WinForms and MAUI remain excluded. Account-gated, licensed or trial tooling is excluded. |
| §8 platform | Platforms are selected only at executable composition roots. Linux and macOS qualification happens through Avalonia backends when approved. |
| §9 rendering | Avalonia renders in software mode. Mathematical content goes through the certified Skia bridge. GPU still requires approval. |
| §11 designer | "The actual framework" means Avalonia controls plus ProjectPD controls. |
| §20 verification | Retired test identities are listed in the completion report. Frame hashes are revised only after the stop gate and owner approval. |
| ROADMAP | Insert M8 Avalonia migration. M7 Phase B packaging moves after it. GPU, Linux and macOS become qualification milestones for Avalonia's existing backends. |

## Risks and known limitations

- **SkiaSharp downgrade.** Rasterization bytes may change. Mitigated by the stop gate.
- **Feature fidelity.** Declarative drawing appearances with vector state layers, variable font instances, and custom chrome with Snap Layout have no direct Avalonia equivalent. Their authored data is preserved. Where full parity is not reached, the gap is reported rather than hidden.
- **Platform claims.** Native UI Automation and IME now come from Avalonia. Their behavior must not be claimed until verified on the desktop.
- **Software rendering cost.** Rendering large Designer windows at high DPI costs CPU time. Performance is measured against M7. GPU remains a separate decision.
- **Avalonia 12 API surface.** The code-only binding API and the custom-draw API are verified by compilation and headless tests before use in generated code.
- **Size.** Most of the shell UI is rewritten. Manual desktop acceptance by the owner remains essential.

## Decisions requested

1. **Full adoption.** Avalonia owns the runtime UI stack, as described above. The rejected alternative is hosting the legacy retained engine inside an Avalonia window, which would keep two control systems.
2. **Packages.** Exact `[12.2.1]` MIT packages, the exclusions listed, and telemetry disabled.
3. **SkiaSharp.** SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3, with the frame-hash stop gate.
4. **Rendering.** Software rendering as the only enabled mode.
5. **Formats.** `.pdform` v7 with a non-destructive legacy import. `.pdproject` stays at v1.
6. **Generated code.** Code-only Avalonia C#. Legacy handwritten handlers are migrated manually.
7. **Assemblies.** The assembly disposition, keeping the `PD.Controls` and `PD.Themes` names.
8. **Theme.** A Fluent base theme carrying the owner's existing palettes.
9. **Docking.** ProjectPD's own docking model rather than Dock.Avalonia.
10. **Git.** Commit the pending work, tag `pd-native-final`, and use a local `avalonia-migration` branch with local commits and no push.
11. **Milestone.** M8 Avalonia migration, with the roadmap reordering above.
