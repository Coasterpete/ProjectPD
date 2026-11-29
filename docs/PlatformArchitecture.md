# Platform architecture

M1.1 defines the platform-independent windowing API and shared data types in `PD.Platform`. M1.2 establishes internal Windows windowing primitives. M1.3 implements the contracts on Windows through a backend, dispatcher, and window adapter. M1.4 hardens their lifecycle behavior and exercises the public contracts through a standalone sample. M1.5 adds effective backing-pixel dimensions and per-window scaling. M1.6.1 hardens publication of reentrant Windows geometry changes and gives host-driven Windows callback failures a managed reporting boundary. The shared rules below apply across platform implementations.

## Responsibilities and dependencies

| Type | Responsibility |
| --- | --- |
| `IPlatformBackend` | Initializes a platform connection, exposes its dispatcher, creates windows, and releases platform resources. |
| `IPlatformDispatcher` | Runs the UI event loop, accepts callbacks, reports UI thread access, and coordinates loop exit. |
| `IPlatformWindow` | Exposes a window's title, client dimensions, scale, visibility, and state. Provides scale, resize, and close notifications. |
| `WindowOptions` | Holds the initial title, requested logical client size, and interactive resizing setting. |
| `WindowSize` | Holds a logical width and height with value equality and hashing. |
| `PixelSize` | Holds a nonnegative integer width and height in backing pixels with value equality and hashing. |
| `WindowState` | Defines `Normal`, `Minimized`, and `Maximized` with values `0`, `1`, and `2`, respectively. |
| `WindowSizeChangedEventArgs` | Carries immutable `PreviousSize` and `NewSize` values. |
| `WindowScaleChangedEventArgs` | Carries immutable, finite, positive `PreviousScaleFactor` and `NewScaleFactor` values. |
| `WindowClosingEventArgs` | Carries a mutable `Cancel` flag inherited from `CancelEventArgs`. |

`PD.Platform` targets plain `net10.0` and uses .NET base libraries. Its public contracts use managed types. `PD.Platform.Windows` references `PD.Platform` for window creation options and keeps handles and interop types internal. `PD.Tests` references both projects for headless and Windows integration verification.

The `src/PD.Platform.Linux/` and `src/PD.Platform.MacOS/` directories are reserved for their respective implementations. Rendering backend selection is independent of the platform backend.

## Backend initialization and ownership

- `Initialize()` binds the backend to the calling UI thread. The platform may require this to be the process main thread. Before successful initialization, obtaining `Dispatcher` or calling `CreateWindow()` throws `InvalidOperationException`.
- An initialization attempt on the permitted UI thread consumes the instance's single attempt, even if initialization fails. Repeated initialization throws `InvalidOperationException`. `Dispose()` can release partial initialization and can also be called on an unused backend.
- The backend owns its dispatcher. The caller owns each `IPlatformWindow` returned by `CreateWindow()` and is responsible for disposing it. Backend disposal also disposes outstanding windows.
- After initialization begins, backend and window operations, window event subscriptions, and event delivery use the UI thread. Calls requiring UI thread access throw `InvalidOperationException` from any other thread. The dispatcher explicitly permits `CheckAccess()`, `Post()`, and `RequestStop()` from any thread while its backend is initialized and live.
- Dispose the backend on the UI thread before entering `Run()` or after it exits. Disposal while `Run()` is active throws `InvalidOperationException`. Disposal of a backend or window is idempotent. Operations on a disposed backend or window and on a dispatcher whose backend has been disposed throw `ObjectDisposedException`, with repeated disposal as the exception to this rule.

On Windows, `WindowsPlatform.CreateBackend()` returns the backend before initialization. One live backend owns each UI thread's native message queue. The claim is released after backend resources have been cleaned up. [Windows dispatcher architecture](DispatcherArchitecture.md)

## Event loop

- `CheckAccess()` reports whether the calling thread is the UI thread. `Run()` blocks that thread while dispatching events and queued callbacks. Call it from the application's top-level UI flow. A call from an active window callback throws `InvalidOperationException` without consuming the first run or altering the stop state. A repeated `Run()` call throws `InvalidOperationException`, including after an earlier call exited or faulted.
- `Post()` accepts work before or during `Run()` and always schedules it asynchronously on the UI thread. A null callback throws `ArgumentNullException`.
- `RequestStop()` is thread-safe and idempotent. It returns without waiting for the loop and wakes the loop if it is waiting. A stop request made before the first `Run()` skips the event loop. Windows still reports any pending host callback failure on entry. A stop requested after the loop exits has no effect while the backend remains live. [Windows failure reporting](DispatcherArchitecture.md#stop-disposal-and-failures)
- Once a stop is requested, `Post()` throws `InvalidOperationException`. A `Post()` racing with `RequestStop()` is accepted only if it is queued before the stop takes effect. Previously accepted callbacks may be discarded, and a callback already executing may finish.
- If a dispatched callback throws, the loop stops and `Run()` propagates the original exception to its caller on the UI thread. Subsequent posts throw `InvalidOperationException`. The caller can then dispose the backend.

## Window creation, state, and dimensions

`WindowOptions` defaults to an empty title, a requested initial client size of 800 × 600 logical units, and interactive resizing enabled. Its properties are set during initialization of the options object. `CreateWindow()` creates a window that starts hidden in the `Normal` state. Null options throw `ArgumentNullException`.

`Title` is mutable on an open window. `IsVisible` describes whether the window is shown and is independent of `State`. The `State` setter requests a state change and the getter reports the effective state. The platform may decline a state request or adjust the actual client size. `IsResizable` in `WindowOptions` configures interactive user resizing where the platform permits it.

`WindowSize` describes the client area in device-independent logical units. The client area is the region available to the application's content. `ClientSize` and `ClientSizeInPixels` describe its effective dimensions in logical units and backing pixels, respectively. `ScaleFactor` expresses backing pixels per logical unit. [Display scaling](DisplayScaling.md)

Each dimension in a `WindowSize` must be finite and nonnegative. Negative values, `NaN`, and either infinity throw `ArgumentOutOfRangeException` with the offending `width` or `height` parameter. `default(WindowSize)` represents zero width and height and is a valid measured size. Equality compares both dimensions, and equal sizes have equal hash codes.

`WindowOptions.InitialClientSize` requires two strictly positive dimensions. A zero dimension, including either axis of a default `WindowSize`, throws `ArgumentOutOfRangeException` for the assigned `value`. A null `WindowOptions.Title` throws `ArgumentNullException` for the assigned `value`. An empty title is valid. A null `IPlatformWindow.Title` throws `ArgumentNullException`. Undefined `State` values throw `ArgumentOutOfRangeException`.

The backend publishes effective client dimensions and scale before returning a new window. `ScaleChanged` is raised for an effective scale change, including when the logical size is identical. When both values change in a single update, the backend publishes the effective scale and both sizes together, then raises `ScaleChanged` before `SizeChanged`. `SizeChanged` carries the previous and new logical sizes and fires only when that size changes.

During reentrant geometry operations on Windows, `ClientSize`, `ClientSizeInPixels`, and `ScaleFactor` describe the published snapshot for the active notifications. Native dimensions and `State` may already reflect a nested operation. The backend finishes the active delivery before publishing deferred geometry for a still-live window. [Windows geometry publication](WindowsWindowing.md#reentrant-geometry-publication)

`ScaleFactor`, `ClientSizeInPixels`, and `ScaleChanged` are required interface members. Third-party implementations compiled against the earlier contract must add the members and recompile against M1.5.

## Window close and disposal

1. An application call to `Close()` or a user close request begins a cancellable close. The backend raises `Closing` on the UI thread with `Cancel` initially `false`. The value after event delivery determines whether the window stays open.
2. Recursive or overlapping close requests are ignored while a close is in progress. A cancelled request leaves the window available for a later close request. An accepted request proceeds to closure.
3. The backend records logical closure before raising `Closed`, including when disposal forces closure. ProjectPD guarantees that `Closed` captures the invocation list when delivery begins and invokes each subscription once, in order, even if a subscriber throws or removes another subscription. The first failure propagates with its original stack after closure and disposal bookkeeping. The backend retains subsequent failures for diagnostics. Repeated `Close()` calls on a closed, undisposed window have no effect.
4. The window can still hold resources after logical closure. `Dispose()` releases those resources. Disposal of an open window forces closure without a `Closing` notification and takes precedence over a cancellable close in progress. A disposal request made during native teardown completes when the window closes.

Closing or disposing the last window leaves the dispatcher running. `RequestStop()` ends the event loop while outstanding windows remain available for disposal. Backend disposal completes platform cleanup.

## Vector geometry and presentation

Future interface geometry belongs in backend-independent logical coordinates. The logical drawing layer consumes mathematical geometry, and the renderer converts it at tolerances appropriate to transforms, designer zoom, and backing scale. The selected rendering backend rasterizes the visible output. Native platform adapters own windowing and supply presentation resources through an approved internal boundary. Portable assets, editable interface documents, and generated C# preserve the authoritative geometry independently of raster output and renderer objects. [Vector geometry requirements](VectorGeometryRequirements.md) · [Rendering requirements](RenderingRequirements.md)

## Verification and deferred work

Headless MSTest coverage exercises the concrete options, dimensions, state values, and event arguments. M1.2 adds headless ABI, style, and dimension checks and a separate bounded Windows integration suite for native window behavior, thread ownership, and failure recovery. See [Windows windowing](WindowsWindowing.md) for the native resource and callback rules.

M1.3 adds Windows coverage for the public lifecycle, event delivery, dispatch ordering, wake-up, shutdown, and cleanup retry. M1.4 adds regressions for native teardown, exception-safe closure delivery, state recovery, and dispatcher entry and cleanup under contention. The standalone windowing sample demonstrates application-owned shutdown with the current contracts. [Windowing sample guide](../samples/PD.Samples.Windowing/README.md)

Advanced nested-loop handling, platform services beyond initial windowing, rendering, controls, layout, the visual designer, interface serialization, C# code generation, and application lifecycle APIs belong to future milestones.
