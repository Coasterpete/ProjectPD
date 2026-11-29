# Windowing foundation review through M1.6.1

The Windows foundation provides a native top-level window, an application-owned event loop, effective client dimensions in logical units and pixels, and per-window scale. M1.6 reproduced two edge cases in ordinary resize reentrancy and host-driven native callbacks. M1.6.1 corrected both and prepared vector-first requirements for owner review. Genuine mixed-DPI behavior still needs a desktop with different monitor scales.

## Completed milestones

| Milestone | Foundation delivered |
| --- | --- |
| M0 | Ten framework libraries and an MSTest project targeting `net10.0`. Linux and macOS directories reserve future platform implementations. |
| M1.1 | Backend, dispatcher, and window contracts with managed window options, sizes, state, and event data. |
| M1.2 | Internal Win32 interop, class registration, hidden HWND creation, native measurements, and cleanup. |
| M1.3 | Windows backend factory, one dispatcher per UI thread, asynchronous FIFO work, and the Windows window adapter. |
| M1.4 | Reentrant lifecycle and cleanup hardening, ordered `Closed` delivery, and the standalone windowing sample. |
| M1.5 | Per-Monitor V2 window creation, effective client pixels and scale, scoped DPI awareness, and coordinated DPI and size notifications. |
| M1.6 | Windowing foundation review, native verification, and reproducible findings for reentrant resize and host callback failures. |
| M1.6.1 | Ordered reentrant geometry publication, backend-owned host callback failures, and vector-first architecture requirements. |

The milestone history and behavioral contracts are available in the [roadmap](../ROADMAP.md), [platform architecture](PlatformArchitecture.md), [Windows windowing](WindowsWindowing.md), [dispatcher architecture](DispatcherArchitecture.md), and [display scaling](DisplayScaling.md) documents.

## Architecture review

| Area | Reviewed behavior |
| --- | --- |
| Native ownership | The backend owns the dispatcher and window class. The class borrows the module handle. The primitive owns each HWND, the thread-local association roots it while live, and the creation call frees its temporary `GCHandle`. Failed destruction and failed creation rollback retain ownership for retry. |
| Initialization and disposal | Initialization binds to the caller and claims its native queue once. Acquisition failures roll back. Disposal releases the dispatcher, cleans outstanding windows, then unregisters the class. Cleanup continues across independent failures and the queue claim is released after cleanup completes. |
| Window lifecycle | Application and native close share a cancellable path. Forced disposal bypasses cancellation. Native teardown invalidates the HWND association before `Closed`. The handler snapshot runs in subscription order even when subscribers fail. Resize and DPI notifications complete their active delivery before a deferred geometry update. |
| Dispatcher and shutdown | One lock serializes FIFO admission, work claims, stop, and wake-handle disposal. The auto-reset event wakes idle work or shutdown. Shutdown drops unclaimed work. Windows-owned nested loops can delay completion and queued callbacks until control returns. |
| Managed failures | ProjectPD-initiated native operations and the dispatcher propagate failures after bookkeeping. Nested operations preserve the outer pending exception. The owning Windows backend retains failures captured outside those scopes until `Run()` or backend disposal. Failures retain identity and stack, with secondary errors recorded where possible. |
| DPI awareness | The implementation scopes Per-Monitor V2 around creation and DPI-sensitive measurements and restores the previous context. Native tests verify restoration after successful and failed creation. The restore-call failure path is accounted for in code and lacks a native failure reproduction. |
| Coordinates | Effective client pixels come from `GetClientRect`. Logical sizes divide those pixels by the effective scale. Creation uses a bounded correction when the actual window DPI differs from the provisional DPI. DPI transitions publish scale and both sizes together. |
| Public API and dependency boundaries | The shared contracts use managed types and the Win32 implementation keeps HWNDs and interop private to its assembly, with friend access for tests. The Windows title limitation below is documented in the native guide. |

### Reentrant ordinary resize could deliver the older event after the newer event

On the UI thread, show a normal resizable window. Subscribe handler A to `SizeChanged` and have it set `State = WindowState.Normal` on its first invocation. Subscribe handler B afterward and record `e.NewSize` and `window.ClientSize`. Then set `State = WindowState.Maximized`.

In the M1.6 x64 Debug probe, B first received the restored size with both values at 800 × 600. It then received the outer maximized event with `NewSize` at 3440 × 1369 while `ClientSize` was already 800 × 600. The ordinary `WM_SIZE` path published immediately. The DPI transition path already deferred reentrant geometry during its notification pair.

M1.6.1 routes ordinary resize through the same coalescing loop as DPI transitions. Both subscribers receive the maximized snapshot before the restored snapshot. During the first delivery, Win32 can already report a restored rectangle while the published properties still describe the maximized geometry. Tests cover superseded or duplicate geometry, original exception identity and stack, and disposal before a queued update can access the HWND. [Windows geometry publication](WindowsWindowing.md#reentrant-geometry-publication)

### Host-driven synchronous callbacks could leave a stranded exception

On the backend UI thread, create a window with a `Closing` handler that throws a recognizable exception. Before `Run()`, call Win32 `SendMessageW(hwnd, WM_CLOSE, 0, 0)` directly on that thread using the HWND through an internal diagnostic. Then post `RequestStop()` and call `Run()`.

In the M1.6 x64 Debug probe, the handler ran and the window remained open. The dispatcher ran the posted callback and exited normally. The thread-local failure was still pending after backend cleanup and replacement initialization. Each new ProjectPD scope saved the failure as if an enclosing operation owned it, then restored it on exit. This case concerns same-thread native calls made by a host outside ProjectPD's managed operation and pump scopes. [Win32 SendMessageW](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendmessagew)

M1.6.1 records an unscoped failure on the owning backend and raises it once at `Run()` before unrelated work, or after backend disposal has attempted all cleanup. Tests verify original identity and stack, multiple failures in capture order, cleanup after a pending failure, and a fresh backend on the same UI thread. Existing scoped callback failures retain their nested ordering. Unrestricted host-owned event-loop integration remains deferred. [Dispatcher failure boundaries](DispatcherArchitecture.md#stop-disposal-and-failures)

### Windows title round trips are limited by the native string terminator

Setting `window.Title = "before\0after"` returned `"before"` in the x64 Debug probe. The managed setter accepts the string and Win32 stops at U+0000. The same native string convention applies to initial titles. Retain the documented Windows behavior unless the owner wants the shared API to reject embedded NUL consistently for both creation and assignment. [Windows title behavior](WindowsWindowing.md#interop-and-creation)

## Public API inventory

The built `PD.Platform` assembly exports ten types and `PD.Platform.Windows` exports the factory type. The window, dispatcher, event data, and value types can be used through `PD.Platform` alone.

| Type | Public contract |
| --- | --- |
| `IPlatformBackend` | `Initialize()`, `Dispatcher`, `CreateWindow(WindowOptions)`, and inherited `Dispose()`. |
| `IPlatformDispatcher` | `CheckAccess()`, `Post(Action)`, `Run()`, and `RequestStop()`. |
| `IPlatformWindow` | Read/write `Title`, `IsVisible`, and `State`. Read-only `ClientSize`, `ClientSizeInPixels`, and `ScaleFactor`. Events `SizeChanged`, `ScaleChanged`, `Closing`, and `Closed`. `Close()` and inherited `Dispose()`. |
| `WindowOptions` | Public parameterless constructor and init-only `Title`, `InitialClientSize`, and `IsResizable`. |
| `WindowSize` | `WindowSize(double width, double height)`, read-only dimensions, and record value semantics. |
| `PixelSize` | `PixelSize(int width, int height)`, read-only dimensions, and record value semantics. |
| `WindowState` | `Normal = 0`, `Minimized = 1`, and `Maximized = 2`. |
| `WindowSizeChangedEventArgs` | Constructor accepting the previous and new `WindowSize` values. Read-only `PreviousSize` and `NewSize`. |
| `WindowScaleChangedEventArgs` | Constructor accepting the previous and new scale factors. Read-only `PreviousScaleFactor` and `NewScaleFactor`. |
| `WindowClosingEventArgs` | Public parameterless constructor and inherited `Cancel` property. |
| `WindowsPlatform` | Static `CreateBackend()` returning an uninitialized `IPlatformBackend`. |

## Repository and dependency verification

- All twelve solution projects target `net10.0` with nullable reference types and implicit usings enabled. The sample accounts for the additional project since M0.
- The complete direct project-reference graph is `PD.Platform.Windows → PD.Platform`, `PD.Samples.Windowing → PD.Platform.Windows`, and `PD.Tests → PD.Platform, PD.Platform.Windows`. The sample consumes the transitive `PD.Platform` reference. The other libraries, including `PD.Rendering`, have zero project references.
- `PD.Platform` references .NET base libraries. Windows interop lives in `PD.Platform.Windows`. The restored package graph contains test tooling only, with direct package references in `PD.Tests`. It is free of Avalonia, WPF, WinForms, and MAUI. Linux and macOS contain placeholder files.
- `git check-ignore` confirmed coverage for build directories, test output, coverage, binary logs, artifacts, and IDE state. The README links to this review and uses the verified project-level matrix. M1.6.1 kept all project files, package references, and exported API signatures.

## Build and test verification

M1.6.1 was verified on interactive x64 Windows build 26300 using .NET SDK 10.0.404 and the x64 and x86 .NET 10.0.15 runtimes. Solution restore, RID-neutral Debug and Release solution builds, and all architecture-specific sample and test project builds succeeded. Builds reported zero warnings and zero errors. MSTest discovery succeeded. Each architecture run executed all 134 baseline cases and 11 new native regression cases. The first eight new cases failed before the corrections and passed afterward. Three more cases cover direct native sends from posted callbacks, including stop and subsequent callback failure.

| Configuration | Test process | Headless passed | Native passed | Failed or skipped | Sample |
| --- | --- | ---: | ---: | ---: | --- |
| Debug x64 | X64 | 67 | 78 | 0 | Passed |
| Debug x86 | X86 | 67 | 78 | 0 | Passed |
| Release x64 | X64 | 67 | 78 | 0 | Passed |
| Release x86 | X86 | 67 | 78 | 0 | Passed |

### Reproduce the matrix

Use a .NET 10 SDK on interactive x64 Windows with the matching runtimes. Run from the repository root. When a newer SDK is also installed, exact SDK selection can be reproduced by using a temporary working directory containing a `global.json` with `{"sdk":{"version":"10.0.404","rollForward":"disable"}}` and supplying absolute solution and project paths. That was the procedure used for this review.

```powershell
dotnet --version
dotnet restore ProjectPD.slnx
dotnet build ProjectPD.slnx -c Debug --no-restore
dotnet build ProjectPD.slnx -c Release --no-restore
dotnet test ProjectPD.slnx -c Debug --no-build --list-tests

$sampleProject = 'samples/PD.Samples.Windowing/PD.Samples.Windowing.csproj'
$testProject = 'tests/PD.Tests/PD.Tests.csproj'
foreach ($configuration in 'Debug', 'Release') {
    foreach ($architecture in 'x64', 'x86') {
        dotnet build $sampleProject -c $configuration -a $architecture
        dotnet build $testProject -c $configuration -a $architecture
        dotnet test $testProject -c $configuration -a $architecture --no-build `
            --logger "trx;LogFileName=$configuration-$architecture.trx" `
            --blame-hang-timeout 30s --blame-hang-dump-type none
    }
}
```

The M1.6 review reproduced `NETSDK1134` with `dotnet build ProjectPD.slnx -c Debug -a x64`. On this host, the architecture switch sets a single Windows runtime identifier such as `win-x64` or `win-x86`. Apply it at the project build level, then use the same architecture when testing those outputs. [SDK error reference](https://learn.microsoft.com/en-us/dotnet/core/tools/sdk-errors/) · [CLI architecture switch](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-build)

### Native sample and DPI

All four framework-dependent sample executables launched with the expected process architecture, an embedded Per-Monitor V2 manifest, and a visible Per-Monitor V2 HWND. The initial title reported 1× scale and 1280 × 720 for both logical and pixel client size. A native move and resize sequence took each window to the other monitor and back. Its title matched `GetDpiForWindow` and `GetClientRect` after each step. Each sample minimized, restored, and exited with code 0 after `WM_CLOSE`. [Sample guide](../samples/PD.Samples.Windowing/README.md)

Both connected monitors reported 96 DPI. Display settings were preserved. Initial creation at a DPI different from the system DPI, genuine mixed-DPI `ScaleChanged` and `SizeChanged` delivery, client dimensions across scale changes, repeated mixed-DPI transitions, and closure or disposal after such transitions remain unverified. The native integration suite checks actual HWND awareness, DPI, and sizing on the available desktop. Its injected `WM_DPICHANGED` cases verify transition logic, including scale-only changes, notification order, duplicates, failures, and teardown. The injected DPI values are synthetic.

ARM64, other Windows builds, noninteractive native execution, and non-Windows runtime behavior were outside the verified configurations. Linux and macOS platform implementations are reserved for future milestones.

## Rendering handoff

Window creation, effective geometry, UI-thread ownership, and destruction are available for rendering integration. M2 still needs an approved surface attachment boundary, native paint and invalidation handling, presentation eligibility, and scheduling that accounts for Windows-owned loops. Proposed M2.1 work compares rendering candidates using common geometry, fidelity, typography, deployment, and native presentation criteria. Candidate evaluation and a later prototype remain subject to owner approval. [Vector geometry requirements](VectorGeometryRequirements.md) · [Proposed M2.1 evaluation](RenderingRequirements.md#proposed-m21-candidate-evaluation)
