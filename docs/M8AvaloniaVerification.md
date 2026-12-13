# M8 Avalonia verification

These are earlier migration results. See the [consolidated M8 qualification record](M8Qualification.md) for the current verdict.

The Windows x64 Release acceptance build is in `artifacts/M8-Avalonia/publish/win-x64/PD.Designer.App.exe`. It uses the Windows x64 .NET 10 runtime. The native executable at `src/PD.Designer.App/bin/Release/net10.0/win-x64/PD.Designer.App.exe` retained its SHA-256 throughout this work. The annotated `pd-native-final` tag and local `main` both point to `011df6b`. The migration branch had no post-tag commits when the handoff began. The implementation was checkpointed locally at `0585eb9`.

## Mathematical function refinement

The verified MIT mathematics package `0.1.1-functions.1` restored first into an isolated cache. The package and embedded DLL SHA-256 hashes matched the handoff. The DLL reports assembly version `0.1.0.0`. The original Phase B package retained its recorded hash. [Package handoff](https://github.com/Coasterpete/QuantumDynamixLib/blob/34ffcdd2360697f156ecca13cbd78e5b9848fd74/docs/ProjectPDMathematicsHandoff.md)

| Windows regression configuration | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Debug x64 | 159 | 0 | 0 |
| Debug x86 | 159 | 0 | 0 |
| Release x64 | 159 | 0 | 0 |
| Release x86 | 159 | 0 | 0 |

The regression cases cover evaluator agreement, parameter validation, sided limits, unavailable derivatives, preservation of shared boundaries, exact persistence, resource links, generated C# and draft Undo/Redo. The existing CPU frame assertions remain in the active suite. The final matrix and Release x64 build reported zero build warnings and errors. An intermediate concurrent build encountered a locked test output. Separate output directories resolved the lock.

Both generated-application integration cases passed. Each source style built and ran four independent fixtures with a separate headless launcher. Those fixtures cover an ordinary Avalonia form, Curve Review, a multi-form project, and the Function Picker with linked graph and timeline definitions, a generated Avalonia transition, and a handwritten event handler. The ordinary form had no mathematics dependency. The specialized fixture loaded one selected mathematics assembly and invoked the handwritten handler once. Earlier fixture failures came from looking for a modal host after docking and assuming both C# styles used the same handler spelling. Current fixtures preserve the original drawing, edit and Undo assertions.

The delivered AMD64 executable passed hidden Win32 startup with exit code 0. It carries the verified mathematics DLL and excludes the vendor native PDBs while retaining managed symbols. The original native Designer, profile and keymap files retained their recorded hashes. The prior Avalonia build and its file manifest were retained. [Verification records](../artifacts/M8-Avalonia/math-integration/verification)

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

The subsequent keyboard and interaction refinement passed all 158 Release x64 tests, including both generated-application integration cases, with zero failures or skips. The acceptance executable was republished at the same path and passed hidden Win32 startup. Headless pointer tests covered separate interface scales of 75%, 125%, and 150% and display scales of 100%, 150%, and 200%. These checks exercised Toolbox and Hierarchy row edges, a splitter drag, a resize-handle offset, Inspector checkbox labels, and single activation of Preview.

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

For the keyboard and interaction refinement, assign an extra shortcut to Undo, resolve a same-scope conflict, and export and reimport the keymap through **Preferences > Keyboard shortcuts**. Confirm that Undo's tooltip updates, Delete affects only the focused editing context, and native text shortcuts work in the Inspector and Preview. In **Preferences > Interface**, change scale, density, and hit areas. Try the edges of Toolbox and Hierarchy rows, an Inspector checkbox label, a splitter, and off-center resize and plot handles. Repeat at another Windows display scale.

For the function refinement, create a Back or Elastic preset and inspect its overshoot and derivatives. Assign the same preset to a scalar graph, a timeline segment, and a Function Picker. Change the preset, then save and reopen the form. Check link updates and use a local definition to disconnect one consumer. In a docked plot, drag two handles and test draft Undo and Redo before using Apply. Then check document Undo. Move a workspace tab, adjust a splitter, edit a gradient stop, and verify the workspace opens with the selected arrangement.

Use definition editing for shared partition topology and detailed legacy declarations. Custom callback evaluators remain in handwritten C#. Mixed-DPI desktop behavior, native accessibility, real IME input, Snap Layouts and comparative performance remain unverified in this refinement. Owner desktop acceptance is pending.
