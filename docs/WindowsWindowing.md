# Windows windowing

M6 Phase A adds opt-in native maximize-button hit testing, a retained UI Automation attach option, and a bounded text composition path within the Windows backend. [M6 Phase A Windows pilots](M6PhaseA.md#windows-pilots)

M1.2 implements internal Win32 windowing primitives in `PD.Platform.Windows`. M1.3 uses those primitives to implement the platform window contract. The project uses direct C# interop and depends on `PD.Platform` for `WindowOptions` and its logical dimensions. Native registration requires Windows desktop APIs. It throws `PlatformNotSupportedException` on other operating systems. Windows handles and interop structures are internal to the Windows library and accessible to its friend test assembly.

## Interop and creation

- `NativeMethods` uses `LibraryImport` with explicit UTF-16 marshalling for Win32 string parameters. `NativeTypes` mirrors `WNDCLASSEXW`, `CREATESTRUCTW`, and `RECT` in sequential layout. Win32 `BOOL`, `LONG`, and `DWORD` fields keep their 32-bit widths. Handles and pointer-valued fields follow the test process's pointer width. `NativeConstants` defines the styles, flags, and messages used by the implementation.
- `Win32WindowClass.Register` borrows the current executable's module handle and uses `RegisterClassExW` to register a uniquely named class. Several independent top-level windows on that thread can share the registration.
- `CreateWindowExW` creates a hidden window with standard Windows decorations and an initial Unicode title. Windows treats an embedded U+0000 as the end of the title. Resizable windows have a sizing frame and maximize box. Fixed-size windows keep the caption, system menu, and minimize box.
- `Win32Window.Show` and `Hide` use `SetWindowPos` with flags preserving position, size, activation, and Z-order. `GetClientSizeInNativePixels` measures the client area via `GetClientRect`.

## Callback lifetime and message handling

The registered window procedure is a static `UnmanagedCallersOnly` entry point with the Win32 calling convention. Its address is independent of individual managed windows and delegates. Complete window destruction and class unregistration before unloading managed code that supplies the callback.

Each synchronous creation call passes a temporary `GCHandle` through `CREATESTRUCTW.lpCreateParams`. `WM_NCCREATE` associates the corresponding window with its `HWND` in a thread-local map. The map roots the window while the handle is live. Nested creation restores the caller's creation token, and each call frees its own temporary handle in a `finally` block.

`WM_DESTROY` marks both the primitive and the managed adapter as being destroyed before default message handling. Managed properties and native handle access are blocked throughout teardown. `WM_NCDESTROY` removes the association and invalidates the stored handle before `Closed` delivery. Unhandled messages go to `DefWindowProcW`. For a standalone M1.2 primitive, the default `WM_CLOSE` behavior destroys the window. For a backend window, the procedure routes `WM_CLOSE` to the adapter's cancellable close path. Closing the final window leaves the dispatcher running.

## Thread affinity, cleanup, and errors

Create, query, show, hide, and dispose windows on the thread that registered their class. Incorrect-thread calls throw `InvalidOperationException` before accessing Win32. Keep the creating thread alive until all its windows and registrations have been disposed. Native destruction is driven by explicit disposal or native close on that thread.

- Each returned `Win32Window` owns its `HWND`. Dispose it before disposing the registration. Repeated disposal on the creating thread is harmless. A reentrant disposal during destruction leaves the active attempt in control.
- A failed `DestroyWindow` preserves the window's ownership for retry when the native window is still live. A failed `UnregisterClassW` similarly preserves registration ownership. Windows rejects unregistration while a window of that class exists.
- Creation rolls back incomplete work before propagating the failure. If Windows aborts creation, the factory clears any remaining managed handle association. If rollback of a successfully returned native handle fails, the registration keeps the unreturned window for the next cleanup attempt.
- Fallible Win32 calls capture their extended error immediately and report the operation via `Win32Exception`. APIs that fail without supplying an extended code still identify the failed operation. Window procedure exceptions are captured on the owning thread and rethrown with their original stack at the corresponding managed boundary. A callback entered by a host outside a managed scope reports through the owning backend's dispatcher or disposal. A creation callback failure can reject `WM_NCCREATE` with zero or abort `WM_CREATE` with minus one. [Exception propagation](DispatcherArchitecture.md#stop-disposal-and-failures)

## DPI-aware dimensions and ABI verification

`WindowSize` expresses requested or effective logical units. ProjectPD creates Per-Monitor V2 windows. The standalone executable declares its process default in its application manifest. The backend scopes any necessary thread override to window creation and native geometry operations, then restores the previous context. [Awareness and version requirements](DisplayScaling.md#windows-awareness-and-thread-context)

`GetDpiForWindow` supplies the initial effective DPI. The primitive converts logical client sizes to pixels and adds the frame calculated by `AdjustWindowRectExForDpi`. The adapter uses `GetClientRect` to report effective client geometry. Windows can constrain the actual size. [Sizing and conversion](DisplayScaling.md#initial-window-sizing)

The headless ABI tests check structure sizes and field offsets against the Win32 layouts for the running process's pointer width. The native suite checks calling convention behavior with real Win32 callbacks. Verification used x64 and x86 test processes on x64 Windows. ARM64 verification remains pending.

See [README](../README.md#build-and-test) for the headless and native test commands. Each native scenario uses a background test thread with a ten-second join deadline. The native command also starts a VSTest per-test watchdog. Failure injection uses hooks scoped to the native test thread. Tests report the desktop prerequisite as inconclusive when it is unavailable.

## Platform window behavior

The backend creates hidden, normal windows. Once Win32 creation succeeds, the internal adapter takes an initial client measurement and attaches to the live primitive. A window published to the application has its own handle and lifecycle, including when creation reenters to create another window. Failed creation rolls back before the backend returns, with retry ownership retained if native cleanup fails.

`Title` reads and writes the native Unicode caption. `IsVisible` reports whether the window is shown. `State` reports Win32's effective normal, minimized, or maximized state. A state request on a hidden window supersedes any earlier hidden request. Reading `State` while hidden reports the effective native state. A state request can use Win32's standard native activation behavior.

After a successful native show, the adapter applies the latest pending request once if the window remains live and visible. It completes this step even when a synchronous callback during show has failed, then reports the original callback failure. Any failure from applying the state is recorded as a secondary diagnostic when a primary failure already exists. A request made while hidden during state recovery waits for the next show.

### Reentrant geometry publication

`WM_SIZE` requests a fresh client rectangle measurement. `WM_DPICHANGED` supplies the recommended outer rectangle and folds synchronous size messages into the same update. Both messages use the same per-window processing loop. The adapter publishes logical size, pixel size, and scale together, then delivers `ScaleChanged` before an applicable `SizeChanged`. [DPI transition ordering and failures](DisplayScaling.md#dpi-transitions)

A subscriber can change native state synchronously while delivery is in progress. For example, restoring a window from a maximized `SizeChanged` handler can immediately change the Win32 client rectangle. `State` reads the effective native state. The three public geometry properties continue to describe the snapshot for the event in progress. After that delivery, the loop measures the latest live geometry and publishes the next snapshot. This coalesces superseded changes and suppresses notifications for repeated values. A nested operation that queues geometry can therefore return before the event for that change runs.

Geometry events retain normal multicast exception behavior within each event. A throwing subscriber ends that invocation list. The backend records the original exception, then completes any applicable paired event and deferred update while the window is live. Failures from deferred delivery belong to the boundary draining the update. Closure or disposal cancels further geometry work and the loop checks the HWND association before measuring again. [Exception propagation](DispatcherArchitecture.md#stop-disposal-and-failures)

## Closure and disposal

Application `Close()` and native `WM_CLOSE` use one cancellable path. Recursive close requests during closing or destruction are ignored. A forced `Dispose()` bypasses `Closing` and takes precedence over cancellation if called from a `Closing` handler. Disposal requested during native teardown is completed when the window closes. If native destruction fails and the HWND survives, the previous usable lifetime and native ownership are retained for retry, along with any disposal request. A failure in a `Closing` handler leaves the window open unless it has already been closed by forced disposal.

Successful destruction detaches the HWND association and marks the window closed before raising `Closed`. The invocation list is captured at the start of delivery. Each subscription runs once in order, including when an earlier subscriber fails or removes a subscription. The adapter completes closure and any requested disposal before reporting the first exception with its original stack. Subsequent exceptions are attached through the Windows callback diagnostics. This delivery guarantee applies to `Closed`. [Exception propagation](DispatcherArchitecture.md#stop-disposal-and-failures)

Once closed, `Close()` is a no-op, existing subscriptions can be removed, and properties and new subscriptions throw `InvalidOperationException`. Disposal also releases event references and backend tracking. Calls to contract members on the owner thread after disposal throw `ObjectDisposedException`, with repeated disposal remaining harmless. Window operations, event subscriptions, and event delivery belong to the owning UI thread. [Dispatcher architecture](DispatcherArchitecture.md)

M2.2 adds an internal renderer-independent Windows attachment. See [Windows presentation](WindowsPresentation.md) for the paint, frame scheduling, and teardown rules. Custom decorations, controls, input routing, application lifecycle, additional platform backends, and visual designer integration remain future work.
