# Display scaling

M1.5 adds per-window scale and effective client dimensions to `PD.Platform`. The scale describes the mapping between logical units and backing pixels for a top-level window. Windows provides the first implementation.

## Coordinate model

| API | Coordinate convention |
| --- | --- |
| `WindowOptions.InitialClientSize` | Requested client width and height in logical units. Both are finite and strictly positive. |
| `IPlatformWindow.ClientSize` | Effective client width and height in logical units. Both are finite and nonnegative. |
| `IPlatformWindow.ClientSizeInPixels` | Effective client width and height in backing pixels. `PixelSize` is an immutable value type with nonnegative integer dimensions and value equality. Either dimension may be zero. |
| `IPlatformWindow.ScaleFactor` | The effective number of backing pixels per logical unit, expressed as a finite, positive `double`. |

Both effective sizes describe the content area inside the native frame. Backing pixels refer to the window's native pixel coordinate space. Logical units are the coordinate convention for future controls, layout, input, interface documents, and generated C#.

`ScaleFactor`, `ClientSizeInPixels`, and `ScaleChanged` are required members of `IPlatformWindow`. External backend implementations compiled against the previous interface must implement these members and recompile. The members follow the existing UI-thread and window lifetime rules. [Platform architecture](PlatformArchitecture.md)

## Windows awareness and thread context

ProjectPD creates top-level Windows windows with Per-Monitor V2 awareness. The sample executable declares the process default using `<dpiAwareness>PerMonitorV2</dpiAwareness>` in its embedded application manifest. The host application owns its process DPI configuration. The library uses the current context if it is already Per-Monitor V2. Otherwise it temporarily enters that context for creation and DPI-sensitive measurements. Windows selects the window's context when entering its window procedure, where the backend applies native DPI changes. [Windows DPI awareness](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows) · [Mixed-mode DPI scaling](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-improvements-for-desktop-applications)

Each temporary override restores the exact context returned by `SetThreadDpiAwarenessContext`, including when the operation fails. A nested call in Per-Monitor V2 uses the active context. A restoration failure is reported directly if it is the first failure, or attached to the original exception through the Windows secondary-failure diagnostics. [Callback failures](DispatcherArchitecture.md#stop-disposal-and-failures)

Per-Monitor V2 requires Windows 10 version 1703 or later. The .NET 10 runtime has its own supported operating-system list. Window creation reports unavailable Per-Monitor V2 support with `PlatformNotSupportedException`. [Windows DPI-awareness contexts](https://learn.microsoft.com/en-us/windows/win32/hidpi/dpi-awareness-context) · [.NET support on Windows](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions)

## Initial window sizing

1. The backend uses `GetDpiForSystem` under Per-Monitor V2 to size the hidden window provisionally. Windows chooses the initial position.
2. The backend reads the created HWND's effective DPI with `GetDpiForWindow`. If it differs from the sizing DPI, the backend recomputes the bounds for the effective scale and applies the corrected size while the window remains hidden. Corrections keep the current position and are bounded to two attempts in case resizing changes the selected monitor again.
3. The backend reads the final effective DPI and uses `GetClientRect` to measure the actual client dimensions. The first public geometry values are available when `CreateWindow()` returns. Internal sizing produces no public notifications.

`AdjustWindowRectExForDpi` calculates the nonclient insets at the relevant DPI. The backend adds them to the requested pixel dimensions with wider arithmetic. Native minimum sizes, placement, and other system constraints may change the effective client dimensions. [Window DPI](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getdpiforwindow) · [Frame adjustment](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-adjustwindowrectexfordpi)

## Windows conversion and rounding

Windows uses 96 DPI as its logical reference. These example sizes omit the outer frame.

| Effective DPI | Scale | 1280 × 720 logical units in backing pixels |
| --- | --- | --- |
| 96 | 1× | 1280 × 720 |
| 120 | 1.25× | 1600 × 900 |
| 144 | 1.5× | 1920 × 1080 |
| 168 | 1.75× | 2240 × 1260 |
| 192 | 2× | 2560 × 1440 |

The backend divides DPI by 96.0 to obtain the scale, multiplies a requested logical dimension by the scale, then rounds to the nearest pixel with midpoint ties away from zero. A positive requested dimension that rounds to zero uses one pixel. The scaled value must be finite and at most `Int32.MaxValue` before rounding. Frame additions and rectangle differences use 64-bit intermediates and must fit the native size range before narrowing. The backend rejects invalid or overflowing dimensions. Screen-space offsets in recommended rectangles may be negative.

The backend divides measured client pixels by the scale without rounding to integer logical units. Measured zero dimensions remain zero. Logical dimensions can differ from the request after pixel rounding or operating-system constraints.

## DPI transitions

Windows sends `WM_DPICHANGED` when the window's effective DPI changes. The backend validates the two positive, matching DPI values and copies the recommended outer rectangle before deferring any work. It applies the bounds with `SetWindowPos` and measures the actual client rectangle. Synchronous `WM_SIZE` messages during that operation are folded into the same update. A newer DPI received during positioning supersedes the pending geometry before publication. [Windows DPI change message](https://learn.microsoft.com/en-us/windows/win32/hidpi/wm-dpichanged)

The backend publishes the effective scale and both client sizes together on the UI thread. `ScaleChanged` carries the previous and new scale factors. It runs first, including for scale-only changes. `SizeChanged` follows when the reported logical size differs. Reentrant geometry messages during that notification pair are processed after the pair. Repeated effective values suppress duplicate notifications.

If positioning fails while the window remains live, ProjectPD reports the failure and publishes geometry based on the new effective DPI and the actual measured pixels. A throwing scale handler still allows an applicable resize handler to run while the window is live. The first failure keeps its original identity and stack when propagated to managed code. Additional failures use the existing secondary-failure diagnostics. The backend rechecks native ownership after positioning. Closure or disposal ends pending geometry work and skips an undelivered paired resize. [Callback failures](DispatcherArchitecture.md#stop-disposal-and-failures)

## Platform portability and limits

A future Wayland backend can map compositor surface scales and backing-buffer dimensions to the shared contract. A future macOS backend can use AppKit points, backing-coordinate conversion, and backing-property notifications. Each backend uses its own source of scale and pixel measurements. [Wayland fractional scale](https://raw.githubusercontent.com/wayland-mirror/wayland-protocols/main/staging/fractional-scale/fractional-scale-v1.xml) · [AppKit backing scale](https://developer.apple.com/documentation/appkit/nswindow/backingscalefactor) · [AppKit backing-property notifications](https://developer.apple.com/documentation/appkit/nswindowdelegate/windowdidchangebackingproperties(_:))

Windows supplies the default recommended transition rectangle. Custom `WM_GETDPISCALEDSIZE` handling is deferred. ProjectPD can report a slightly different logical size after a scale change due to integer pixel rounding and native constraints. The sample leaves its client area unpainted.

## Verification

The solution restored and built under Debug and Release with zero warnings and zero errors using .NET SDK 10.0.404. All four Debug and Release x64/x86 runs passed 134 cases each, including all 95 existing cases and 39 new ones. The new coverage includes 28 headless cases and 11 native integration cases.

Headless tests cover the public value types, validation, conversion in both directions at 100%, 125%, 150%, 175%, and 200%, rounding, overflow, and empty measurements. Native tests verify actual window awareness, DPI, frame and client geometry, thread-context restoration, and ownership under failure. Synthetic DPI messages exercise scale-only changes, nested positioning, event ordering, callback failures, and closure. The injected positioning failure exercises reconciliation with a live HWND using an actual failing Win32 call.

On the interactive x64 Windows build 26300 desktop, all four sample builds were checked for an embedded Per-Monitor V2 manifest and clean shutdown. The title matched native DPI and client dimensions at launch, after resizing, and after moving the window between two monitors through Win32. Both monitors reported 96 DPI. Genuine mixed-DPI movement and initial placement at a DPI different from the system DPI remain unverified, along with ARM64 and other Windows builds. [Test commands](../README.md#build-and-test)
