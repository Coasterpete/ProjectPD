# ProjectPD on Avalonia

The migration uses the [approved proposal](AvaloniaMigrationProposal.md) and the owner's approval clarifications. The local annotated `pd-native-final` tag points to `011df6b4ed1e4dec116f3f108ad23320364b6299`. It preserves the native source and symbol policy. The migration branch started at that commit.

## Dependency graph

PD Designer uses exact open-source Avalonia 12.2.1 packages for Win32, Skia, HarfBuzz and Fluent. Tests add Avalonia.Headless. The Win32 composition roots request software rendering. `Directory.Build.targets` clears the build telemetry marker. The generated project scaffold clears the same marker in its own project file. No commercial designer package is referenced.

The Avalonia package metadata declares SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3 as minimum dependencies. ProjectPD retains its existing compatible SkiaSharp 4.158.0 and HarfBuzzSharp 15.0.0 pins. The rendering bridge leases the Skia canvas through Avalonia and replays the same ProjectPD drawing commands used by the offscreen CPU renderer. The legacy diagnostic frame hashes remain part of the regression suite. Geometry, transforms, parameter domains, and edits retain binary64 definitions. Renderer conversion uses the 0.25 physical-pixel budget.

ProjectPD pins the MIT-licensed QuantumDynamix.Mathematics `[0.1.1-functions.1]` for .NET 10. The package and embedded DLL were verified against the handoff before restore into an isolated NuGet cache. The assembly identity is `QuantumDynamix.Mathematics, Version=0.1.0.0`. The native vendor PDB exclusion targets and retained symbol paths continue to apply. [Mathematics handoff](https://github.com/Coasterpete/QuantumDynamixLib/blob/34ffcdd2360697f156ecca13cbd78e5b9848fd74/docs/ProjectPDMathematicsHandoff.md)

## Authoring, preview, and execution

`DesignDocument` is the authored model. Session edits go through validation and Undo/Redo. `DesignerSurface` hosts real Avalonia controls with a clipped camera and separate editing adornments. Design mode owns pointer interaction. Preview builds a fresh control tree with sample values and draft interactions. Application callbacks are wired only in generated runtime source.

The application catalog maps the established ProjectPD type, property and slot IDs to Avalonia and the retained mathematical controls. Workspace groups render as Avalonia tabs. Authored splits render as grids with splitters in realization and generated C#. Plots use the same control-local geometry for drawing, pointer conversion, and grab-offset calculations. Headless tests exercise pointer paths with asymmetric borders and multiple render scales.

The Designer shell registers commands by stable ID. Menus, toolbar and editor buttons, context menus, the command palette, and the routed keyboard handler invoke those commands. The keymap validates the full candidate before replacing the persisted map. Same-scope conflicts require explicit reassignment. Focus selects the contextual scope before the Designer-wide fallback. Resource dialogs dispatch only their own targets. Text editors retain their native editing keys, and Preview uses only its explicitly assigned Designer shortcuts.

Interface preferences scope control metrics and font size to Designer chrome and owned editor windows. The artboard cancels the shell layout scale before applying its own camera. Display scaling remains a property of the Avalonia top level. Resize and plot handle selection use controller-local radii, while mathematical coordinates and draft commits use the existing binary64 transforms and transactions.

`FunctionDefinition` stores parameters and child definitions. `MathematicalScalarFunction` adapts the shared `MathFunction` evaluator to the existing graph and timeline contracts. Picker previews sample around exact breakpoints using sided evaluation. Runtime Skia plots use certified subdivision and the physical-pixel tolerance. The picker reports mathematical enclosures separately from its sampled traces.

## Persistence and C# export

`.pdform` v7 includes `"catalog": "avalonia"` and supports declarative function definitions, composition contacts and shared function IDs. Optional timeline and control-transition function fields retain compatibility with earlier v7 documents. The codec retains v1–v6 reading and writing and chooses the lowest compatible version in automatic mode. Desktop form saves use v7. `.pdproject` stays at v1. Custom C# evaluators stay in application code.

The standalone app entry point selects Win32, Skia and HarfBuzz in C#. Standard-control applications depend on Avalonia. Exports with mathematical controls reference the ProjectPD runtime projects using the checkout or `ProjectPDRoot`. Neither kind requires authoring or serialization assemblies.

A generated file starts with the ProjectPD ownership notice. The publisher checks file paths and the hash manifest before replacing output. The native v1 export manifests are protected from Avalonia regeneration. Existing handwritten partial classes, `Program.cs`, `App.cs` and project files remain developer owned. New scaffolding uses create-only writes.

Designer keymaps and interaction preferences are stored in the per-user Designer profile using separate settings envelopes. Authored application shortcuts continue to use form declarations and are emitted through the existing Avalonia C# generation path.

## M8 editing and publication

DesignerWindow coordinates a bounded project edit history. A successful session edit records a corresponding project action. Shared edits validate closed documents and stage open realizations before installation. All sessions receive the replacement before change notification. Inactive surfaces check the revision when reattached. Shared history replays the same validation and publication path. Standalone sessions retain their existing history.

The shell compares hierarchy structure, reuses compatible Inspector rows against the current inspection and generates hidden source on demand. The full rebuild remains available on document replacement. Generated forms route shortcuts from the focused visual up to the window, test text-editor and repeat permissions, and forget held keys on release or deactivation. Physical mappings are shared with compatibility diagnostics. See the [qualification record](M8Qualification.md).

## Compatibility limits

Avalonia applies its closest equivalents for inherited design values. The compatibility report flags preserved vector appearance variants, hidden-layout semantics, some typography and shortcut behavior, tab header treatments, and native custom chrome behavior. Workspace layouts and detailed authoring declarations can be edited through their validated definitions. The legacy source and original tests are available at the preservation tag for comparison.
