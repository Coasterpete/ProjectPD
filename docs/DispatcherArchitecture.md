# Windows dispatcher architecture

> Historical native design. See the [preserved checkout](https://github.com/Coasterpete/ProjectPD/tree/pd-native-final) and [current Avalonia architecture](AvaloniaArchitecture.md).

## Starting the backend

`WindowsPlatform.CreateBackend()` returns an uninitialized `IPlatformBackend`. Initialize it on the Windows UI thread, create any initial windows, and enter the dispatcher on that thread.

```csharp
using PD.Platform;
using PD.Platform.Windows;

using IPlatformBackend backend = WindowsPlatform.CreateBackend();
backend.Initialize();

using IPlatformWindow window = backend.CreateWindow(new WindowOptions { Title = "ProjectPD" });
IPlatformDispatcher dispatcher = backend.Dispatcher;
window.Closed += (_, _) => dispatcher.RequestStop();
window.IsVisible = true;
dispatcher.Run();
```

The application chooses when to stop. The example requests shutdown in `Closed` for a single-window application. Closing the final window by itself leaves the dispatcher running.

The standalone sample follows this pattern and selects the Windows backend at its entry point. [Windowing sample guide](https://github.com/Coasterpete/ProjectPD/blob/pd-native-final/samples/PD.Samples.Windowing/README.md)

## Ownership and cleanup

Initialization binds the backend to its calling thread and consumes its only attempt. The backend claims that thread's Win32 message queue, registers the window class, and creates a dispatcher and its wake event. Each UI thread can hold one backend claim. Separate threads can hold independent claims. A dispatcher that has exited still holds its claim through the backend.

If initialization fails, the backend rolls back what it acquired. `Dispose()` retries partial cleanup if any resources survive. The backend releases its own claim after it has released all its resources. A rejected competing backend cannot release the current owner's claim.

The backend owns the dispatcher and class registration. The caller owns each returned window. The backend tracks each window until it is disposed. On the UI thread, backend disposal releases the dispatcher and its wake event, force-disposes outstanding windows in creation order, then unregisters the class. It continues across independent cleanup failures. A native window that survives a failed destruction remains tracked, the class stays registered, and a later `Dispose()` can retry. Disposing an unused backend and repeating a completed disposal are harmless.

Backend disposal is rejected during initialization, window creation, active `Run()`, and unsafe window callback reentrancy. If a callback reenters disposal during an existing cleanup attempt, that attempt continues to own cleanup.

## Scheduling and waiting

`CheckAccess()`, `Post(Action)`, and `RequestStop()` are callable from any thread until dispatcher disposal. `CheckAccess()` compares the caller with the owning UI thread. `Run()` can be entered once from the application's top-level UI flow. Calls from active native window callbacks or managed window event handlers throw `InvalidOperationException` before any callbacks execute or the run or stop state changes. Reentrant and subsequent calls also throw `InvalidOperationException`.

`Post(Action)` accepts work before and during `Run()`. It queues work in FIFO order by admission under one lock and always returns without invoking the callback inline. The UI thread also uses this lock to claim work. Native message processing and callback invocation happen after releasing the lock.

Each pass gives Win32 an opportunity to dispatch messages and then claims at most one managed callback. `PeekMessageW` can deliver synchronous sent messages while checking for a queued message. A retrieved message is translated and dispatched through Win32, except `WM_QUIT`, which requests a dispatcher stop. Win32 controls message category priority. A long-running callback, native handler, or nested loop can delay the next pass.

With no work or message to process, the dispatcher blocks in `MsgWaitForMultipleObjectsEx` with `QS_ALLINPUT` and `MWMO_INPUTAVAILABLE`. A private auto-reset event wakes the wait on the first post to an empty queue or on a stop request. Signaling and publishing state happen under the same lock. A signal set before the UI thread waits persists, and the loop only waits when it has found no work to claim. Native wait failures surface as `Win32Exception`. The event is released under the lock after the loop has exited or before it enters, so worker calls cannot race with handle destruction.

## Stop, disposal, and failures

`RequestStop()` returns without waiting for the UI thread. It rejects subsequent work admission, clears the queued references, and wakes an idle loop. Taking a callback from the queue is its start for shutdown purposes. That callback may finish. A pre-run stop makes the first `Run()` skip the loop after checking for pending host callback failures. Repeated stop requests and requests after exit have no effect while the dispatcher is live. A post after stopping begins throws `InvalidOperationException` for a non-null callback.

After dispatcher disposal, `CheckAccess()`, `Post(Action)`, `RequestStop()`, and `Run()` all throw `ObjectDisposedException` on every thread, including a null post. Dispatcher disposal starts backend resource cleanup, so these rules apply even if a later resource requires another cleanup attempt.

An exception from a posted callback faults `Run()`, clears the queue, and propagates the same exception. The native window procedure catches managed failures before returning to Win32. Each managed-to-native operation that can deliver window notifications has its own pending-failure scope. A nested operation sees its own failures and restores the enclosing operation's pending failure on return. The pump checks after message retrieval even when `PeekMessageW` returns no queued message, and checks again after dispatch.

When a host calls Win32 directly on the UI thread, such as with `SendMessageW`, a callback can fail outside a ProjectPD operation scope. The backend that owns the window retains the failure. `Run()` checks at entry, before it pumps messages or runs queued work, and again when a posted callback returns or throws. A pending failure faults the run even if a stop was requested. A posted callback's subsequent failure is attached as a secondary diagnostic. Other window operations keep their own failure scopes.

Backend `Dispose()` reports any pending host failure after attempting all cleanup and recording whether retry is needed. Cleanup failures accompany the earlier host failure as diagnostics. Each report consumes the pending exception before rethrowing it. A replacement backend starts with its own failure state. Applications still use ProjectPD's dispatcher for queue and loop ownership.

The first captured exception is rethrown with its original identity and stack once the operation's bookkeeping has run. Additional failures from the operation or subsequent cleanup are recorded in order on the original exception's `Data["PD.Platform.Windows.SecondaryFailures"]` as a list of exceptions. A native operation failure accompanying a captured callback appears as a secondary diagnostic. If an exception's data cannot be written, the original exception still propagates. Independent cleanup failures use the same reporting rule.

## Nested native message loops

During interactive movement, resizing, and native modal operations, Windows may temporarily run its own message loop. Windows can continue sending window notifications. The ProjectPD callback FIFO waits for the outer `Run()` pump to regain control.

M3 retained layout can prepare during a stable, eligible native paint. Other work posted to the dispatcher, including future designer refreshes and animation callbacks, waits for the outer pump. [Retained paint scheduling](M3RetainedVisuals.md#drawing-hit-testing-and-native-paint) `RequestStop()` immediately closes admission and discards unclaimed callbacks, and the dispatcher exits when control returns from the nested loop. An OS-owned modal loop can continue until its native exit condition occurs.

M4 Phase A suspends application gestures during Windows-owned menu and move or resize loops. Native focus, capture loss, and teardown still reconcile state. Input delivery uses its own bounded UI-thread drain for reentrant event raises and never pumps the posted dispatcher work queue inside a native loop. [Input reentrancy](M4InputInfrastructure.md#routing-reentrancy-and-failures)

Servicing arbitrary managed callbacks in a Windows-owned loop could reenter window operations while a native drag or modal operation is active. M1.4 defers that change. Revisit it when a rendering or designer feature has a concrete requirement for updates during a native loop.

See [Windows windowing](WindowsWindowing.md) for the window contract, native association, and closure details.

