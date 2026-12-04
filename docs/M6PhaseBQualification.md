# M6 Phase B qualification addendum

Phase B remains in the original checkout for owner review. **Manual desktop acceptance is pending owner testing.** Studio was built from an empty project in the Windows Designer. The captured authoring steps and automated runtime checks establish a reproducible starting point for that review. [Original Phase B report](../artifacts/m6-phase-b/CompletionReport.md)

## Performance findings

The matched runs used Release x64, a 1,080 × 550 logical viewport, the same 5,000-element workload, and 15 measured operations per row after warm-up. The initial report used five. Placement and move were slower again before the optimization. Resize was slightly faster in Phase B in the larger run. The property-edit workload rebuilt the inspector twice in both phases, but Phase B measured and arranged 363 elements per operation compared with 339. The inspector now includes opacity, scale, translation, and rotation. Its standalone property-row enumeration added about 2 KiB per call in the instrumented run. [Phase A CSV](../artifacts/m6-phase-b/qualification/a-designer.csv) · [Phase B before CSV](../artifacts/m6-phase-b/qualification/b-before-designer.csv) · [Phase B after CSV](../artifacts/m6-phase-b/qualification/b-after-designer.csv)

| 5,000-element workload | Phase A median | Phase B before → after median | Reverse-run before → after median | Managed allocation before → after |
| --- | ---: | ---: | ---: | ---: |
| Placement and shell preparation | 34.08 ms | 45.39 → 22.02 ms | 18.28 → 26.14 ms | 20.29 → 20.29 MB |
| Move commit and preparation | 10.10 ms | 20.05 → 8.95 ms | 7.14 → 5.17 ms | 9.87 → 9.86 MB |
| Resize commit and preparation | 14.81 ms | 14.02 → 8.42 ms | 5.82 → 5.71 ms | 9.87 → 9.87 MB |
| Property commit, inspector, and preparation | 50.42 ms | 61.91 → 34.33 ms | 30.99 → 28.71 ms | 15.68 → 15.29 MB |
| Initial realization | 1,724.79 ms | 1,755.40 → 849.71 ms | 842.79 → 860.81 ms | 133.11 → 125.90 MB |

The second pair ran the builds in reverse order with another 15 samples per row. In that pair the unchanged before build realized the document in 843 ms, and placement was faster in the before build. This exposes substantial timing variability and prevents attributing the first run's apparent speedup to the code change. Initial realization consistently allocated about **7.2 MB less**. Move and property-edit medians improved in both pairs, with overlapping tail times. [Reverse-run before CSV](../artifacts/m6-phase-b/qualification/b-before-designer-reverse.csv) · [Reverse-run after CSV](../artifacts/m6-phase-b/qualification/b-after-designer-reverse.csv)

The isolated stage profiles showed nearly identical snapshot capture allocation on initial realization, about 32.4 MB per operation in both phases. Before the fix, property transaction preparation allocated roughly 4.3 MB more per initial realization in Phase B. The matched placement and move runs retained the incremental path with zero full candidates. Their snapshot and transaction allocation differences were small, and their timings varied across repetitions. The benchmark uses a standalone Designer session with empty application declarations. It excludes switching tabs, attaching a shared library, and entering a Phase B document's full-realization fallback. The application benchmark measures shared brush publication separately. [Stage profile for Phase A](../artifacts/m6-phase-b/qualification/profile-a-designer.csv.stages.csv) · [Stage profile for Phase B](../artifacts/m6-phase-b/qualification/profile-b-before-designer.csv.stages.csv) · [Application workload CSV](../artifacts/m6-phase-b/qualification/b-after-application.csv)

At 5,000 bound targets, the notification batch dropped from **9,560,136 to 7,080,136 managed bytes** per operation, a 25.9% reduction over 25 samples. Median latency moved from 5.87 ms to 5.10 ms, and p95 moved from 6.26 ms to 7.58 ms. Binding setup and disposal dropped from 20,600,688 to 16,280,688 bytes over 12 samples, while the median rose from 16.39 ms to 26.03 ms in this run. The instrumented notification workload attributed about 82% of allocated bytes to transaction preparation, including the scratch containers. These figures describe the complete workload on this machine, including dispatch and garbage collection. [Before CSV](../artifacts/m6-phase-b/qualification/b-before-application.csv) · [After CSV](../artifacts/m6-phase-b/qualification/b-after-application.csv) · [Binding allocation profile](../artifacts/m6-phase-b/qualification/profile-application.csv.stages.csv)

## Changes made during qualification

- Property transactions now allocate cascade, reservation, commit, and duplicate-recording state when used. Committed reads take a direct path and authored-only transactions skip pending overlay lookups. Binding and animation precedence, binary64 comparisons, effective-value notifications, and staged validation continue through the existing transaction. [Property transaction implementation](../src/PD.Core/PropertyTransactions.cs)
- Designer dialogs now center on their owner. The easing editor reserves room for its action buttons and uses a graph-space stroke width appropriate for a unit plot. During authoring the original preview filled its plot and the graph overlapped part of Apply. The corrected editor awaits owner desktop testing. [Dialog implementation](../src/PD.Designer.App/DesignerWorkspace.Files.cs) · [Easing editor](../src/PD.Designer.App/DesignerWorkspace.Declarations.cs)
- **Application → Project C# style** now edits the existing manifest style. Save All persists the choice, and Export authored project uses it for all forms. [Project style command](../src/PD.Designer.App/DesignerWorkspace.Projects.cs)

## Studio authoring evidence

Studio has Welcome and `StudioWindow`, whose project tab still displays its initial name, NewWindow. Designer created the StackPanel, DockPanel, MenuBar and nested items, owner-attached ContextMenu, ToolBar, StatusBar, WindowTitleBar, WorkspaceHost, PropertyGrid and GraphEditor. The shared palette was imported from the existing resource-only review palette and enabled on Welcome. The easing declaration uses the Width property with Hover and Cubic InOut. A hover style with a different width is required to see that declaration move the button. The full binding and command declaration workflow, interactive pane rearrangement, applying the palette in both forms, and custom chrome hit behavior remain for owner testing. [Studio manifest](../artifacts/m6-phase-b/qualification/visual/Studio.pdproject)

- [Empty project](../artifacts/m6-phase-b/qualification/visual/01-empty-project.jpg) · [StackPanel from the toolbox](../artifacts/m6-phase-b/qualification/visual/02-stack-panel.jpg) · [Reopened project](../artifacts/m6-phase-b/qualification/visual/03-reopened.jpg)
- [Both forms in Designer](../artifacts/m6-phase-b/qualification/visual/04-two-form-shell.jpg) · [Nested menu editor](../artifacts/m6-phase-b/qualification/visual/05-nested-menu.jpg) · [Shared palette import](../artifacts/m6-phase-b/qualification/visual/09-shared-library.jpg)
- [Assigned C# event](../artifacts/m6-phase-b/qualification/visual/08-activation-handler.jpg) · [Caption change in Inspector](../artifacts/m6-phase-b/qualification/visual/10-open-studio-caption.jpg) · [Regenerated Readable export](../artifacts/m6-phase-b/qualification/visual/11-regenerated.jpg)

## Animation and idle rendering

An instrumented copy of the independent generated Review application ran an explicit 400 ms Cubic InOut opacity animation on its real, generated Review button. The probe counted scheduler timer callbacks and Win32 paint calls with an update region. At normalized time `0.22586`, the easing function evaluated to `0.04608`. The live scheduler returned `Completed`, `Superseded`, and `Cancelled` in the scripted sequence. Cancelling restored the underlying opacity to `1`. The minimized case remained suspended and completed after restore. This run exercised the explicit scheduler. Interactive execution of Studio's Designer-authored hover transition remains pending owner testing. [Raw animation trace](../artifacts/m6-phase-b/qualification/animation-events.csv) · [Probe source](../artifacts/m6-phase-b/qualification/make-animation-probe.py)

| Interval | Length | Timer callbacks | Native paints |
| --- | ---: | ---: | ---: |
| Active and settling | 606.29 ms | 14 | 15 |
| Idle after completion | 907.08 ms | 0 | 0 |
| Minimized | 711.24 ms | 0 | 0 |

## Read the generated C#

1. Open the Studio project and select Welcome. `OpenStudioButton` is the Name assigned in the Inspector. The generated class declares `private global::PD.Controls.Button @OpenStudioButton`. The `@` is C# identifier syntax and the field name is `OpenStudioButton`. In `InitializeComponent`, find the constructors, the `.Text = "Open Studio"` assignment from the TextBlock inspector, and `AddChild` that attaches the button to the StackPanel. [Generated Welcome form](../artifacts/m6-phase-b/qualification/visual/Generated/Form_1a46015f94a74d7b923416028ae46847.g.cs)
2. In **Events → Activated**, the authored handler name is `OpenStudio`. The generated form calls `AddHandler` with `ButtonBase.ActivatedEvent` and `this.@OpenStudio`. Open the handwritten `WelcomeWindow.cs` partial to see its implementation. It calls the startup-owned action in `Program.cs`, which uses `CreateStudioWindow` from `ProjectForms`, shows the new main window, then closes Welcome. Add app behavior to the partial class, model, or command handler. [Handwritten partial](../artifacts/m6-phase-b/qualification/visual/WelcomeWindow.cs) · [Startup and navigation](../artifacts/m6-phase-b/qualification/visual/Program.cs) · [Generated factories](../artifacts/m6-phase-b/qualification/visual/Generated/ProjectForms.g.cs)
3. For a typed binding and command example, open the separate generated Review app. Its startup registers `position` with `connections.AddSource`, using a typed getter and setter, and registers `review` in `app.Commands`. The generated form's `ConnectApplication` looks up those symbols, binds the slider, assigns the command to controls, registers Ctrl+R, and owns the registration lifetimes. Studio's sample uses the routed activation event above. [Review startup](../artifacts/m6-phase-b/application-review/Readable/Program.cs) · [Generated Review main form](../artifacts/m6-phase-b/application-review/Readable/Generated/Form_00000002000000000000000000000000.g.cs)
4. Choose **Application → Project C# style → Readable** and use **Save All**, then **Export authored project**. Readable groups initialization and uses aliases in places while retaining qualified API names where the generator emits them. The acceptance run changed the caption and regenerated after `Program.cs`, `Studio.csproj`, and `WelcomeWindow.cs` had been written. SHA-256 hashes matched for all three. Run the independent project with the repository path in `ProjectPDRoot`. [Before hashes](../artifacts/m6-phase-b/qualification/visual/handwritten-before.txt) · [After hashes](../artifacts/m6-phase-b/qualification/visual/handwritten-after.txt)

```powershell
$env:ProjectPDRoot = 'C:\DEV1\ProjectPD'
dotnet run --project C:\DEV1\ProjectPD\artifacts\m6-phase-b\qualification\visual\Studio.csproj -c Release -a x64
```

## Manual acceptance checklist

All rows are **pending owner desktop testing**. Use the Studio project or a fresh disposable project for authoring changes. The Review sample supplies working model registrations for the runtime cases.

| Workflow | Expected behavior |
| --- | --- |
| Create, add, name, and switch forms | Each form opens in its own tab. Changing the C# window name appears in its factory. Changing the display name updates the tab. Switching preserves each form's selection, edits, and Undo history. |
| Place controls and manage layout | Drag a container to an empty form and place child controls in the highlighted slot. ToolBar and StatusBar accept their items. Moving to another slot preserves the element and its edits. |
| Menus and chrome | Add a nested menu leaf and attach a ContextMenu to an owner's `context-menu` slot. Preview opens each from its documented gesture. With Custom chrome and caption actions authored, dragging moves the window and the caption buttons perform their assigned actions. |
| Docked tools | Add PropertyGrid and GraphEditor to WorkspaceHost. Reorder and dock panes in the workspace editor, apply, then reopen the project. Pane placement and the active tab persist. |
| Binding, commands, and shortcuts | Author symbols and register matching typed sources and commands in app startup. A model edit updates both bound controls. Rejected numeric drafts leave the model unchanged. A command runs once per accepted gesture. Cancellation and disablement prevent execution. |
| Shared resource and persistence | Import a resource-only palette, enable it for two forms, and assign the same resource to both. Editing or replacing the palette updates both after validation. Save All and reopen restore form edits and references. |
| Easing and idle rendering | Choose an animatable property, configure a different style value for the chosen state, and select Cubic InOut. The preview shows a curve, Apply is reachable, the generated app eases between style values, and activity settles. Repeated gestures, minimization, and restoration behave consistently. |
| Readable export and independent run | Export after a visible caption edit. The assignment changes in generated C#, and handwritten file hashes stay identical. Build and launch Studio. Open Studio activates the handwritten handler, displays the second form, and closes Welcome. |
| Platform qualification | Evaluate genuine mixed-DPI monitor moves, real IME composition, Snap zone selection, and accessibility on appropriate hardware and input devices. ARM64 and non-Windows execution remain unqualified. |

## Automated regression and build verification

All four Windows configurations passed **471 tests**, preserved every prior Phase B test ID and name, and matched all eight diagnostic hashes. Both solution builds and all independent generated builds reported zero warnings and errors. Dependency inspection found zero authoring assemblies in either generation style or in Studio. Studio's Release x64 smoke exercised its generated event connection and two-window startup. The pinned mathematics package remains `0.1.0-phaseb.1`, SHA-256 `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`. [Regression results](../artifacts/m6-phase-b/qualification/final-matrix/tests.md) · [Generated app builds and isolation](../artifacts/m6-phase-b/qualification/final-matrix/generated-apps.md)
