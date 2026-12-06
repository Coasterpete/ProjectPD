# M8 Avalonia verification

The Windows x64 Release acceptance build is in `artifacts/M8-Avalonia/publish/win-x64/PD.Designer.App.exe`. It uses the Windows x64 .NET 10 runtime. The native executable at `src/PD.Designer.App/bin/Release/net10.0/win-x64/PD.Designer.App.exe` retained its SHA-256 throughout this work. The annotated `pd-native-final` tag and local `main` both point to `011df6b`. The migration branch had no post-tag commits when the handoff began. The implementation was checkpointed locally at `0585eb9`.

## Build and execution

- Release solution build passed with zero warnings and errors.
- Windows x64 Release publish produced an AMD64 app host and passed hidden Win32 initialization with exit code 0. This check creates and closes the Designer before showing its window.
- Native Skia and HarfBuzz DLLs and managed PDBs are present. The two vendor native PDB names are absent from the published files and dependency manifest. The publish diagnostic log records an empty Avalonia telemetry marker.
- The retained SkiaSharp and HarfBuzzSharp packages pass the original eight CPU frame comparisons. QuantumDynamix.Mathematics remains pinned.
- Build logs, this publish's hashes, and the test records are under `artifacts/M8-Avalonia/verification/`.

## Regression matrix

| Windows configuration | Passed | Failed | Skipped by runner |
| --- | ---: | ---: | ---: |
| Release x64, final suite including exported application verification | 149 | 0 | 0 |
| Debug x64, desktop-independent regression suite | 146 | 0 | 0 |
| Release x86, desktop-independent regression suite | 146 | 0 | 0 |
| Debug x86, desktop-independent regression suite | 146 | 0 | 0 |

The matrix runs the two export integration cases on Release x64. A final desktop-independent Release x64 regression rerun passed 147 tests. A targeted Release x86 rerun passed all six Designer cases on the final source. An earlier test run was interrupted after a child build retained redirected process handles. The verification and Designer build runner now disable MSBuild worker reuse for subprocess builds.

## Generated application verification

Separate application folders were published with the .NET SDK outside the checkout. A separate headless process then constructed and rendered the exported windows.

| Fixture | Readable | Fully qualified | Runtime checks |
| --- | --- | --- | --- |
| Standard form | Passed | Passed | Authored text reached the runtime control. Its dependency manifest has Avalonia and no ProjectPD assemblies. |
| Curve Review | Passed | Passed | Graph, timeline and vector controls rendered in the exported window. |
| Multi-form project | Passed | Passed | Binding data resolved, the command ran once, docking produced a splitter and two tab groups, and the secondary window was owned by the startup window. |

The exports' runtime dependency manifests exclude the Designer, serialization, and headless test assemblies. The verification process supplies its own headless platform. It also checks that regeneration preserves the handwritten bytes. The native application startup path and these headless application runs provide separate evidence.

## Regression coverage after retiring the native UI stack

- Original geometry, rendering, typography, asset, vector fidelity, and diagnostic frame tests continue on the retained CPU path.
- The migrated persistence and publication suites retain their file-safety and numerical assertions. C# assertions map to Avalonia placement, member assignments, and event connections.
- The Avalonia suite exercises real toolbox pointer placement, property transactions, Undo/Redo, clipboard duplication, preview, and graph/timeline drag coordinates at three render scales. It verifies that moving a vector control point preserves the conic weight and that a solid brush edit is undoable.
- Retained-tree and native platform suites still exist for comparison at `pd-native-final`. Their Win32, old input manager, native accessibility, and legacy control tests are outside the active Avalonia test project. Several legacy Designer-specific suites also remain excluded pending individual ports.

## Owner desktop acceptance

1. Launch the migrated executable and open `samples/PD.Samples.CurveReview/CurveReview.pdform`. Check that **Output** lists the legacy appearance notes. Save an edited copy to a separate path.
2. Drag two controls onto a new Canvas, move and resize them, edit a property and a handler name, then test Undo/Redo and Preview.
3. Drag a graph point and timeline key from slightly off center, including at a second Windows display scale. Check the marker and pointer relationship through the drag.
4. Create a runnable application in an empty folder. Build and run the generated C# application. Change a design property, regenerate, and check that the handwritten file keeps its changes.

The shell offers split panes, a command palette, a theme definition editor, and visual graph, timeline, and vector editing. Some legacy authoring conveniences still need parity, including dock rearrangement, the full keymap editor, visual gradient editing, and shared-library authoring. Current definition editors expose detailed resource and application values through validated data. Some native styling, shortcut, and custom chrome declarations are retained with compatibility notes. Mixed-DPI desktop behavior, native accessibility, real IME input, Snap Layouts, and comparative M7 performance are pending. Owner acceptance is pending.
