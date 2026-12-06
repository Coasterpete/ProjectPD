# ProjectPD on Avalonia

The migration uses the [approved proposal](AvaloniaMigrationProposal.md) and the owner's approval clarifications. The local annotated `pd-native-final` tag points to `011df6b4ed1e4dec116f3f108ad23320364b6299`. It preserves the native source and symbol policy. The migration branch started at that commit.

## Dependency graph

PD Designer uses exact open-source Avalonia 12.2.1 packages for Win32, Skia, HarfBuzz and Fluent. Tests add Avalonia.Headless. The Win32 composition roots request software rendering. `Directory.Build.targets` clears the build telemetry marker. The generated project scaffold clears the same marker in its own project file. No commercial designer package is referenced.

The Avalonia package metadata declares SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3 as minimum dependencies. ProjectPD retains its existing compatible SkiaSharp 4.158.0 and HarfBuzzSharp 15.0.0 pins. The rendering bridge leases the Skia canvas through Avalonia and replays the same ProjectPD drawing commands used by the offscreen CPU renderer. The legacy diagnostic frame hashes remain part of the regression suite. Geometry, transforms, parameter domains, and edits retain binary64 definitions. Renderer conversion uses the 0.25 physical-pixel budget.

ProjectPD retains QuantumDynamix.Mathematics `[0.1.0-phaseb.1]` from its established source. The migration does not change the external mathematics repository. Existing native vendor PDB exclusion targets and the verified retained symbol paths remain in place.

## Authoring, preview, and execution

`DesignDocument` is the authored model. Session edits go through validation and Undo/Redo. `DesignerSurface` hosts real Avalonia controls with a clipped camera and separate editing adornments. Design mode owns pointer interaction. Preview builds a fresh control tree with sample values and draft interactions. Application callbacks are wired only in generated runtime source.

The application catalog maps the established ProjectPD type, property and slot IDs to Avalonia and the retained mathematical controls. Workspace groups render as Avalonia tabs. Authored splits render as grids with splitters in realization and generated C#. Plots use the same control-local geometry for drawing, pointer conversion, and grab-offset calculations. Headless tests exercise pointer paths with asymmetric borders and multiple render scales.

## Persistence and C# export

`.pdform` v7 adds `"catalog": "avalonia"` to the established envelope. It keeps the same stable IDs and portable value vocabulary as earlier versions. The codec retains v1–v6 reading and explicit writing, and chooses the lowest compatible version in automatic codec mode. Desktop form saves use v7. `.pdproject` stays at v1. Unsupported legacy values stay in their original authored fields and are reported instead of being removed from the design.

The standalone app entry point selects Win32, Skia and HarfBuzz in C#. Standard-control applications depend on Avalonia. Exports with mathematical controls reference the ProjectPD runtime projects using the checkout or `ProjectPDRoot`. Neither kind requires authoring or serialization assemblies.

A generated file starts with the ProjectPD ownership notice. The publisher checks file paths and the hash manifest before replacing output. The native v1 export manifests are protected from Avalonia regeneration. Existing handwritten partial classes, `Program.cs`, `App.cs` and project files remain developer owned. New scaffolding uses create-only writes.

## Compatibility limits

Avalonia applies its closest equivalents for inherited design values. The compatibility report flags preserved vector appearance variants, hidden-layout semantics, some typography and shortcut behavior, tab header treatments, and native custom chrome behavior. Workspace layouts and detailed authoring declarations can be edited through their validated definitions. The legacy source and original tests are available at the preservation tag for comparison.
