# M4 Phase A input and interaction

A retained Windows window opts in to input by attaching an `InputManager` with its tree. Layout and drawing still produce an immutable logical snapshot. Windows supplies the exact snapshot associated with successful CPU-side presentation. Live visual ownership governs whether that snapshot can deliver events.

| Assembly | Phase A boundary |
| --- | --- |
| `PD.Platform` | Dependency-free `PointerId`, `PointerSample`, `PointerDeviceKind`, button and modifier flags, `Key`, `KeyInput`, and `CursorShape`. The internal peer contract supplies capture, cursor, and text reset operations. |
| `PD.Core` | Typed routed events on `Visual`, authored focus and cursor properties, tree ownership, and snapshot topology. Uses its existing `PD.Platform` reference. |
| `PD.Input` | References `PD.Core`, `PD.Geometry`, and `PD.Platform`. Owns presentation-based targeting, hover, pressed state, focus, capture policy, and dragging. |
| `PD.Platform.Windows` | Adds a reference to `PD.Input`. Owns Win32 translation, client geometry, pointer tracking, capture, the native cursor, and paint completion. |
| `PD.Layout`, `PD.Rendering`, `PD.Controls` | Layout contributes placements. Rendering consumes immutable drawing commands. Controls can build on the portable interfaces. |

No new packages are required. The same four-argument Windows rendering attachment is available for applications that only need retained rendering. [M3 retained visual architecture](M3RetainedVisuals.md)

## Public entry points

```csharp
using var tree = new VisualTree(backend.Dispatcher) { Root = root };
using var input = new InputManager(tree);
using IDisposable host = WindowsRetainedRendering.Attach(window, tree, renderer, clearColor, input);
root.AddHandler(InputEvents.PointerPressed, (_, e) =>
{
    if (e.TryGetPosition(root, out Point2D local))
    {
        // The local coordinates are from this packet's presented snapshot.
    }
});
```

`RoutedEvent<TArgs>(string name, RoutingStrategy strategy)` creates a descriptor with reference identity. `Visual.AddHandler<TArgs>(RoutedEvent<TArgs>, EventHandler<TArgs>, RoutingPhase? phases = null, bool handledEventsToo = false)` installs a handler. `Visual.RemoveHandler<TArgs>(RoutedEvent<TArgs>, EventHandler<TArgs>)` removes the most recent matching registration. `Visual.RaiseEvent<TArgs>(RoutedEvent<TArgs>, TArgs, Visual? originalSource = null)` raises an application event. Application arguments derive from `RoutedEventArgs`.

```text
InputManager(VisualTree tree)
InputManager.Tree : VisualTree
InputManager.PresentedSnapshot : VisualSnapshot?
InputManager.IsKeyboardActive : bool
InputManager.FocusedVisual : Visual?
InputManager.TryFocus(Visual? visual) -> bool
InputManager.GetPointerState(PointerId id) -> PointerState?
InputManager.GetPressedVisual(PointerId id, PointerButton button) -> Visual?
InputManager.TryCapturePointer(PointerId id, Visual visual) -> bool
InputManager.ReleasePointerCapture(PointerId id, Visual owner) -> bool
InputManager.TryBeginDrag(PointerId id, Visual source, PointerButton button) -> bool
InputManager.CancelDrag(PointerId id, Visual source) -> bool
InputManager.Dispose()
```

| Event group on `InputEvents` | Registered strategy and data |
| --- | --- |
| `PointerMoved`, `PointerPressed`, `PointerReleased`, `PointerWheel` | Tunnel and bubble. `PointerEventArgs` exposes the pointer sample, viewport position, changed button, click count, wheel axes, and snapshot point conversion. |
| `PointerEntered`, `PointerExited`, `PointerCanceled` | Direct. `PointerEventArgs` also exposes the cancellation reason when applicable. Enter and exit follow the hit leaf. |
| `PointerCaptureChanged` | Direct to the old owner and then the current owner, with the pointer ID, owners, and change reason. |
| `KeyPressed`, `KeyReleased` | Tunnel and bubble. `KeyEventArgs.Input` contains logical and physical keys, modifiers, repeat count, and repeat status. |
| `TextInput` | Tunnel and bubble. `TextInputEventArgs` contains committed Unicode text and a repetition count. |
| `FocusGained`, `FocusLost` | Direct with the previous and current effective focus. |
| `DragStarted`, `DragUpdated`, `DragCompleted`, `DragCanceled` | Direct to the drag owner. `DragEventArgs` identifies the pointer and initiating button, start and current viewport positions, local coordinate conversion, and the cancellation reason when applicable. |

## Routing, reentrancy, and failures

Direct delivery visits the source. Tunnel delivery visits root through source. Bubble delivery visits source through root. The combined strategy visits the source once in each phase. Registration defaults to bubble for a combined event, and to the sole phase for other strategies. Detachment, a route ancestry change, or an input eligibility change ends stale ordinary delivery. Unrelated property edits retain the route. The route and handler lists are captured at the start of each dispatch, and handler-list edits apply to later events.

`RoutedEventArgs.Source` is the raising visual. `OriginalSource` is the originating visual, which can be supplied as a descendant when explicitly retargeting an application event. `CurrentTarget` and the handler's sender are the visual currently receiving the event, and `Phase` identifies that delivery. After dispatch, `CurrentTarget` is null and `Phase` returns to `None`. While `Handled` is true, only handlers that requested handled events participate. Such a handler may clear the flag. Arguments are reserved at admission and are single-use.

A UI-thread FIFO serializes nested raises and queued native packets across trees. Current routing and packet defaults finish before queued work begins. Property notification, visual lifecycle delivery, and paint preparation protect their existing transactions. Changes to focus or capture commit before their notifications. Later notifications can describe historical losses, while a superseded gain is omitted. The drain rejects application-originated work after 256 admissions. Native and visual cleanup clears state even after exhaustion. Exceptions suppress the failed event's default action, with continued delivery to eligible handlers and completion of mandatory cleanup. The first failure propagates through the managed caller or the existing Win32 callback failure path.

Application events can be raised within an authored detached subtree. Ordinary native input requires current ownership by the attachment's tree. Loss and cancellation may reach a previously owning visual directly after detachment. They wait until the protected lifecycle operation unwinds, and are discarded if that visual changes attachment again before delivery. [Visual ownership and dispatcher failures](M3RetainedVisuals.md) · [Windows dispatcher](DispatcherArchitecture.md)

## Coordinates and presented snapshots

Windows decodes signed mouse message coordinates and converts wheel positions from screen pixels to client pixels. It divides by the effective viewport scale in binary64, preserving fractional or negative logical positions. Positive wheel deltas mean right or up. The detent values preserve high-resolution fractions. Mouse messages supply button, Shift, and Control state, and Windows supplies the remaining modifiers. Counts use the Windows time and distance settings and a matched release carries its press count.

`VisualTree.Snapshot` reports successful preparation. `InputManager.PresentedSnapshot` reports the snapshot eligible for ordinary native spatial input. Windows retains the candidate frame, exact snapshot, and presentation target generation as a unit. A candidate that changes the snapshot needs a full-client update region before `BeginPaint`. A partial exposure can replay the accepted frame, or can be expanded into a full-client attempt. Full attempts confirm GDI transfer for the visible scan lines and successful paint completion before publishing the candidate. The Windows device context retains its visibility clip. GDI is a CPU-side boundary and desktop composition and physical scanout are outside it.

A preparation or replay failure preserves the earlier eligible snapshot for the same target. A failed or uncertain transfer suspends ordinary targeting until a successful full update. A backing-size or DPI change, suspension, or attachment change invalidates the previous viewport. Native input resumes against compatible successfully presented geometry. Hit selection uses the existing reverse draw order, clipping, transforms, and singular-transform behavior. If the top hit's live path is stale, input at the point is suppressed. Captured input follows its owner's live path. It retains viewport coordinates during same-viewport failures and offers local coordinates only when a compatible snapshot placement exists. `TryGetPosition(null, out point)` returns the logical viewport position. [Win32 presentation](WindowsPresentation.md) · [M3 hit testing](M3RetainedVisuals.md#drawing-hit-testing-and-native-paint)

## Focus, capture, and Windows messages

The authored properties are `Focusable` (false), `IsTabStop` (true), `TabIndex` (zero), and nullable `Cursor`, each with a typed property descriptor. Unhandled primary press finds the nearest eligible focusable visual on its route, provided a handler did not already request focus. Unhandled initial Tab traverses by `TabIndex` and authored preorder, wraps, and reverses with Shift. Hidden or collapsed ancestors, detachment, and loss of focusability invalidate a selection. Deactivation removes effective focus and remembers an eligible selection for reactivation. While inactive, `TryFocus` updates that remembered selection. Native keys and text reach the focused visual, or the live root when focus is empty.

Windows translates physical key positions from scan information and logical keys from virtual keys, using `Unknown` when a mapping is unavailable. Key repeat and keypad distinctions travel with key input. The existing native message pump calls `TranslateMessage`. Unicode `WM_CHAR` sequences combine surrogate pairs and `WM_UNICHAR` supports valid Unicode scalars and the capability probe. The focus at character delivery governs the text target. Focus resets incomplete surrogate pairs. System keys, dead-key composition, AltGr character generation, and menus retain Windows translation and default processing as applicable. Control characters such as Tab and Escape are handled as keys.

Capture is explicit and uses a pressed pointer and an eligible visible visual. The backend confirms native ownership before acquisition. An explicit release that fails while the native owner remains the same preserves the portable owner and can be retried. Captured pointer packets route to the owner outside the window as Windows permits. Hover follows ordinary presented hits, and cursor resolution uses the nearest specified cursor on capture or hover ancestry, with Arrow as fallback. `TryBeginDrag` joins the initiating press to a capture and subsequent direct updates. The initiating button ends the drag, and the last button release releases capture. A transfer cancels the previous drag and clears press ownership assigned to the previous capture owner. Explicit release, capture loss, viewport changes, deactivation, invalidated ownership, and teardown clear the applicable state and terminate the drag once.

Windows-owned move, resize, and menu loops suspend application input gestures. Stable native paint and lifecycle work follow the established Windows rules. Ordinary dispatcher FIFO work resumes at the outer pump. The window, attachment, tree, and manager release native resources through their respective lifetime paths. [Dispatcher and nested loops](DispatcherArchitecture.md#nested-native-message-loops)

## Interactive diagnostic

Run `PD.Samples.Rendering --interactive`. Drag a rotated geometric handle to edit the weighted spline, use the mouse wheel to zoom, and drag empty canvas space or use the middle button to pan. Escape restores the starting state of an active drag. Tab and Shift+Tab show focus traversal. The diagnostic displays hover, routed presses, point and pan updates, completion, cancellation, and translated text.

The authored points replace the previous immutable control-point set for each edit. The same spline definition retains degree, knots, weights, and continuity rules. Scaled and translated replay goes through existing certified geometry conversion and its 0.25 physical-pixel policy. [Rendering sample](../samples/PD.Samples.Rendering/README.md) · [Geometry and conversion](QuantumDynamixLibMathematicsReviewProposal.md)

## Verification and performance

Solution restore, Debug and Release builds, and the RID-specific builds finished with zero warnings and errors. Discovery and execution preserved all 324 M3 test identities and the eight original diagnostic frame hashes. The 29 added cases cover portable routing and reentrancy, pointer and key translation, Unicode, focus, capture, cursor, and presented-frame failure and recovery. The Release x64 asset screenshots and weighted-curve SVG were byte-identical to Phase D. The pinned mathematics package retained SHA-256 `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`.

| Windows configuration | Baseline cases | Added cases | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: | ---: | ---: |
| Debug x64 | 324 | 29 | 353 | 0 | 0 |
| Debug x86 | 324 | 29 | 353 | 0 | 0 |
| Release x64 | 324 | 29 | 353 | 0 | 0 |
| Release x86 | 324 | 29 | 353 | 0 | 0 |

Both standalone samples and `--retained-check` passed in all four configurations. The Release x64 retained layout sample painted its moved grid border while the Windows sizing loop was active. Release x86 native client pixel checks also passed for the curves, zoomed curves, scalar graphs, and asset modes. The Debug x64 scalar-graph screen probe timed out, then a direct client-pixel check passed with a clean exit. Skia and HarfBuzz binaries matched the target machine type in all four sample builds.

Synthetic native messages exercised paint failures, partial-exposure recovery, reentrant resize, DPI changes, focus-relative text delivery, wheel coordinates, click counting, capture stealing, and destruction. On the 96-DPI desktop, automation injected mouse and keyboard input into the Windows input queue and verified transformed handle hover, a routed click, spline dragging, zoom, panning, Escape, Tab and Shift+Tab, standard US layout text, and system Alt+F4. Resizing during a captured drag canceled it, and a fresh pan completed after moving the pointer beyond the client and releasing there. Alternate layouts, desktop dead-key and AltGr sequences, genuine mixed-DPI, ARM64, and non-Windows operation remain unverified.

### Release measurements

The benchmark reused the repository timer, with 30 warm-ups and 150 measured operations per workload after a separate first operation. It used a Core i7-14700KF, Windows build 26300, .NET 10.0.15, affinity mask `0x1`, tiered compilation disabled, and an 860 × 535 client at 96 DPI for the native measurements. Times are CPU-side p50 / p95 / p99 in milliseconds. [Phase D measurement procedure](PhaseDRendering.md#measurement-procedure)

| Workload | x64 ms | x86 ms | Managed bytes/op x64 / x86 |
| --- | ---: | ---: | ---: |
| Geometry hit on transformed handle | 0.1299 / 0.1719 / 0.2708 | 0.1268 / 0.1671 / 0.2245 | 22,936 / 15,648 |
| Pointer move with bounds hit and route | 0.0196 / 0.0390 / 0.0435 | 0.0116 / 0.0315 / 0.0400 | 5,464 / 3,444 |
| Nested routed event | 0.0002 / 0.0047 / 0.0082 | 0.0003 / 0.0055 / 0.0059 | 352 / 208 |
| Programmatic focus change | 0.0004 / 0.0071 / 0.0091 | 0.0004 / 0.0086 / 0.0102 | 920 / 516 |
| Button press capture and release | 0.2617 / 0.3732 / 0.4236 | 0.2559 / 0.3714 / 0.5515 | 49,355 / 33,530 |
| Property invalidation and snapshot build | 0.1420 / 0.2092 / 0.2884 | 0.1376 / 0.2366 / 0.3121 | 32,976 / 22,841 |
| Stable cached spline replay | 0.5740 / 0.7898 / 0.9775 | 0.5842 / 0.8525 / 1.0797 | 169,640 / 99,926 |
| Continuous control-point drag and snapshot build | 0.5758 / 0.8231 / 1.1188 | 0.5102 / 0.6955 / 0.8748 | 101,454 / 78,866 |
| Continuous spline input layout and cold conversion | 5.5639 / 6.0588 / 7.1089 | 3.6430 / 3.9583 / 5.6721 | 772,388 / 503,626 |
| Continuous canvas pan input layout and replay | 5.5787 / 5.9623 / 6.5945 | 3.6775 / 5.5314 / 7.1718 | 813,095 / 526,820 |

The earlier diagonal-edge hit contour stalled the continuous benchmark in certified distance queries. The final handles use an axis-aligned local contour and rotate the visual, so the closest-point search has tight segment bounds while the display and hit are transformed. The existing geometry tolerances and bounds apply. Stable replay created 11 paths and logged 1,980 hits. The continuously edited spline added 551 paths and the panning workload added 1,991 paths, reflecting new geometry and new exact device transforms respectively. Dynamic geometry and replay dominate the combined timings.

| Workload | x64 ms | x86 ms | Managed bytes/op x64 / x86 |
| --- | ---: | ---: | ---: |
| GDI transfer only | 0.0892 / 0.5325 / 0.9248 | 0.0970 / 0.7362 / 0.8636 | 0 / 0 |
| Win32 mouse move spline edit and CPU paint | 5.7707 / 6.4460 / 6.5751 | 3.7205 / 4.2354 / 4.4529 | 646,240 / 419,064 |
| Win32 mouse move canvas pan and CPU paint | 5.6772 / 6.2073 / 6.4843 | 3.6508 / 4.1848 / 4.3913 | 659,104 / 426,413 |

The Win32 rows time synchronous message delivery through native CPU paint. The transfer-only row borrows the client DC and submits complete pixels. Window compositing, scanout, and OS input-queue delay are outside these timings. Full timing and allocation records, cache counters, test TRX files, and desktop evidence are under `artifacts/m4`.

## Changed files

| Area | Added | Updated |
| --- | --- | --- |
| `src/PD.Platform` | `InputContracts.cs` | `PD.Platform.csproj` |
| `src/PD.Core` | `InteractionDispatch.cs`, `RoutedEvents.cs`, `Visual.Routing.cs` | `PD.Core.csproj`, `Properties.cs`, `Visual.cs`, `VisualSnapshot.cs`, `VisualTree.cs` |
| `src/PD.Input` | `InputEvents.cs`, `InputManager.cs`, `InputManager.Focus.cs`, `InputManager.Pointer.cs` | `PD.Input.csproj` |
| `src/PD.Platform.Windows` | `NativeInputMethods.cs`, `Win32InputTranslation.cs`, `Win32Window.Input.cs` | `NativeTypes.cs`, `PD.Platform.Windows.csproj`, `Win32PlatformWindow.cs`, `Win32Window.cs`, `Win32Window.Rendering.cs`, `WindowsRendering.cs`, `WindowsRetainedRendering.cs` |
| `samples/PD.Samples.Rendering` | `InteractiveLaboratory.cs`, `InputBenchmarks.cs` | `PD.Samples.Rendering.csproj`, `Program.cs`, `README.md` |
| `tests/PD.Tests` | `InputRoutingTests.cs`, `WindowsInputTests.cs` | `PD.Tests.csproj` |
| Documentation | `docs/M4InputInfrastructure.md` | `README.md`, `ROADMAP.md`, `docs/DispatcherArchitecture.md`, `docs/M3RetainedVisuals.md`, `docs/WindowsPresentation.md` |

## Remaining work

Phase A verifies a single mouse pointer on Windows. Touch, pen, full IME composition, focus scopes and modal behavior, text editing and selection, and OS drag-and-drop remain future work. Production controls, customizable themes and templates, GraphEditor, TimelineEditor, docking workspaces, property editors, custom window chrome, the visual designer, and deterministic C# generation remain roadmap work. [ProjectPD roadmap](../ROADMAP.md)

