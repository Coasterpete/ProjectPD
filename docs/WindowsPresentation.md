# Windows presentation

The Windows attachment owns a CPU surface for one live ProjectPD window. The renderer supplies completed pixels through the [CPU exchange](RenderingFoundation.md#pixel-exchange-and-ownership). The Windows bridge borrows a paint DC and uses a top-down 32-bit `BI_RGB` DIB with `SetDIBitsToDevice`. GDI transfers 1:1 and clips to the paint DC. A fully clipped region waits for another paint trigger. [SetDIBitsToDevice](https://learn.microsoft.com/en-us/windows/win32/api/wingdi/nf-wingdi-setdibitstodevice)

## Attachment and paint

- Attach once, on the owning thread, after native creation returns. Failed registration or initial invalidation rolls the attachment back and leaves the HWND available. Surface allocation occurs on the first eligible paint.
- `SetFrame` replaces the immutable portable frame and advances the requested generation. It accepts new content, a changed scene-to-viewport transform over the same commands, or both. `Invalidate` advances the generation for unchanged content. Repeated requests share one outstanding full-client invalidation. Native exposure can redraw an already presented generation.
- An attached window validates a real update region with paired `BeginPaint` and `EndPaint`. A nested paint validates its region and leaves a newer generation pending. The outer paint is the only active frame. It can schedule a follow-up for newer work. Unattached windows take the default processing path. [BeginPaint](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-beginpaint)
- Draw from one portable frame and one measured viewport. Recheck lifetime, geometry, eligibility, and requested generation before borrowing and submitting pixels. Advance the presented generation after a successful transfer. Discard obsolete frames.
- A minimize-to-restore transition requests an immediate paint and one native follow-up invalidation after 350 ms. On the test desktop, DWM could leave the restored client blank after the first successful GDI transfer. The one-shot timer covers that transition, and cancels on suspension, detach, or a failed frame. Its callback only invalidates. Drawing still runs in `WM_PAINT`.
- A failed allocation, draw, or presentation leaves work dirty. An explicit invalidation, eligible target transition, or real native update region can retry. Failures surface after cleanup through the original M1.6.1 scope or the backend's host-callback boundary. Secondary cleanup failures accompany the primary exception. [Dispatcher failures](DispatcherArchitecture.md#stop-disposal-and-failures)

## DPI, resizing, and teardown

The platform publishes logical size, physical size, and effective scale together. The presenter measures live client pixels in Per-Monitor V2 awareness and uses the effective DPI accepted by the window adapter. It defers work during native positioning or geometry notification delivery. After the geometry drain, the stable target can schedule a repaint. A pixel-size change replaces the surface. A scale-only change rerenders at the same backing dimensions. Hidden, minimized, and zero-size windows suspend drawing and can retain their most recent surface. [Reentrant geometry](WindowsWindowing.md#reentrant-geometry-publication)

Windows can deliver paint during interactive sizing. The presenter draws when the target is stable. The managed dispatcher queue waits for the outer pump. [Nested native message loops](DispatcherArchitecture.md#nested-native-message-loops)

Managed close and forced disposal disable frame admission before `DestroyWindow`. A canceled close retains the attachment. External destruction releases the attachment in `WM_DESTROY`, with `WM_NCDESTROY` as fallback. Destruction that reenters a frame ends its paint DC lease while the HWND is live and defers freeing its CPU storage until the frame exits. Native cleanup continues after a release failure. If destruction fails with the HWND still live, the window can retry or accept a fresh attachment. Backend shutdown disposes outstanding windows. Repeated attachment disposal on its owner thread is harmless.

The prototype uses whole-window rasterization, opaque compositing, and one backing buffer per window in steady state. Transparent top-level windows, continuous animation, and accelerated presentation need separate design work.

## Retained attachment

M3 adds `WindowsRetainedRendering.Attach` for a dispatcher-compatible `VisualTree`. Stable outer paints prepare logical layout and immutable commands before replay. The requested and target generations are checked after preparation and through presentation. The published snapshot tracks successful preparation and the presented generation tracks successful pixel transfer. Draw failures can leave these generations apart. Width and height for layout are always measured logical client dimensions. [Retained scheduling and input implications](M3RetainedVisuals.md#drawing-hit-testing-and-native-paint)

An input-enabled retained attachment stages the exact snapshot with the submitted frame and publishes it after successful transfer and paint completion for the same viewport generation. A new snapshot requires a full-client update, including recovery triggered by a partial exposure. Partial exposure can also replay the accepted frame. Input suppresses ambiguous presentations until a coherent full update succeeds. [M4 presentation and coordinate rules](M4InputInfrastructure.md#coordinates-and-presented-snapshots)

## Verification

[M2 Phase A verification](VectorFidelityTestPlan.md#m2-phase-a-verification) covers the portable attachment and original diagnostic bytes. The results below record M2.2.

Solution restore, RID-neutral Debug and Release builds, MSTest discovery, and all project-level builds succeeded with zero build warnings or errors. The final matrix ran 169 tests in each configuration, including the 145 unchanged baseline cases and 24 new rendering cases. All passed with zero skipped. An earlier native placement assertion in `ShowsAndHidesIndependentlyWithoutMovingResizingActivatingOrReordering` failed intermittently and also reproduced on the untouched M2.1 baseline.

| Configuration | Tests passed | Skia native PE machine |
| --- | ---: | --- |
| Debug x64 | 169 | `0x8664` |
| Debug x86 | 169 | `0x014C` |
| Release x64 | 169 | `0x8664` |
| Release x86 | 169 | `0x014C` |

Offscreen checks exercise exact pixels, top-down BGRA layout and alpha, bounded antialiased and conic coverage, and transforms at 100%, 125%, 150%, and 200%. Native tests verify GDI channel order and orientation, paint invalidation and generation handling, restore and suspension, resize and synthetic scale-only transitions, failure delivery, and resource lifetimes. Release publish output matched the packaged x64 and x86 native DLLs and upstream notices byte for byte. The published executables also passed their offscreen checks. Default publish output includes the matching native PDB from the NuGet package.

All four rendering sample builds passed their standalone offscreen mode and separate native desktop checks. At 96 DPI, client pixels confirmed the initial blue rectangle, its orange replacement after explicit invalidation, the newly exposed area after resizing from 800 × 420 to 912 × 476, the restored frame, and a repaint through a native update region. Each process exited with code 0. A separate Debug x64 check confirmed the final frame at 1060 × 420 after entering and exiting the Windows sizing loop while dragging the right edge. All four standalone windowing sample builds also launched, updated their size title after resize, minimized, restored, and exited with code 0.

Both connected displays, 3440 × 1440 and 1920 × 1080, reported 96 DPI to a Per-Monitor V2 window. Genuine mixed-DPI transitions, ARM64 execution, and non-Windows behavior remain unverified. Display settings were kept as configured.

## M2.2 follow-up register

| Finding | Evidence and next verification | Effect on portable drawing |
| --- | --- | --- |
| Intermittent window-placement assertion | `ShowsAndHidesIndependentlyWithoutMovingResizingActivatingOrReordering` failed intermittently during M2.2 and also reproduced on the untouched M2.1 baseline. The test checks native window placement, activation, Z-order, and visibility. Keep the assertions and retain the original output of any future failure. Record session and display state, configuration, process architecture, and native window rectangles, activation, and Z-order if it recurs. | Track as a native regression. It does not gate portable contracts or offscreen replay. Re-evaluate native acceptance if it recurs during attachment migration. |
| Restore follow-up paint | The first successful GDI transfer sometimes left the restored window blank. The current one-shot invalidation after 350 ms is covered by `RestoreSchedulesOneFollowUpPaintAndLeavesTheWindowIdle`. Verify one follow-up, latest scene, cancellation, and return to idle during migration. | Preserve the current behavior when changing the frame input. The drawing contracts and offscreen replay can proceed independently. |
| Genuine mixed DPI | Native transition tests inject DPI values. Both available monitors reported 96 DPI during M2.2. On a separately configured desktop, verify initial placement and both directions between actual distinct monitor scales, coherent measured geometry, and alignment after resize and re-render. | Synthetic scales exercise portable math. Real monitor results are needed to claim mixed-DPI native behavior. |
| ARM64 | The package includes a Windows ARM64 binary. Execute offscreen and native suites and the sample in a Windows ARM64 process and record the loaded native architecture. | Open for Windows ARM64 deployment claims. The x64/x86 reference slice can proceed. |
| Non-Windows runtime | Linux and macOS platform backends are reserved. Run portable math and recording tests on each target runtime, then qualify native renderer assets and presentation when those integrations are approved. | Open for deployment claims. Windows reference results establish only the exercised runtime behavior. |
| Windows-owned nested loops | Stable native paint can run while Windows owns a sizing loop. Managed FIFO callbacks wait for the outer pump. Verify the final frame after resize or move. Revisit posted-work latency when an approved animation or live designer feature needs progress inside the native loop. | Immutable replay can use existing paint admission and nesting behavior. No windowing rewrite is needed for the first slice. [Dispatcher behavior](DispatcherArchitecture.md#nested-native-message-loops) |

## Preliminary performance

Measured on an Intel Core i7-14700KF with 20 cores and 28 logical processors, 32 GiB RAM, and an NVIDIA GeForce RTX 4070 with driver 32.0.16.1742. The platform was Windows build 26300, .NET SDK 10.0.404, and .NET runtime 10.0.15. The measurement process ran Release x64 at an effective 96 DPI with SkiaSharp 4.158.0.

Each table cell reports p50 / p95 / p99 in milliseconds from 200 operations after 30 warm-up operations per resolution and measurement pass. Allocation times measure surface creation before the first write. Drawing times measure the shared diagnostic scene, including clear and primitive conversion. GDI times measure the same presenter helper using a live window client DC with an already drawn surface. Total elapsed times start at explicit invalidation and end after synchronous native paint, including drawing and transfer. The GDI and total columns come from separate passes and have independent distributions. Total time measures CPU-side completion, before desktop composition.

| Backing pixels | Buffer bytes | Allocate | Draw | GDI transfer | Total |
| --- | ---: | --- | --- | --- | --- |
| 1280 × 720 | 3,686,400 | 0.0030 / 0.0044 / 0.0060 | 0.1287 / 0.1768 / 0.1932 | 0.1453 / 1.0925 / 2.5827 | 0.2991 / 0.4446 / 2.1102 |
| 1920 × 1080 | 8,294,400 | 0.0030 / 0.0032 / 0.0054 | 0.2296 / 0.2805 / 0.3389 | 0.4955 / 1.1827 / 1.6898 | 0.5624 / 1.2071 / 1.3317 |
| 3840 × 2160 | 33,177,600 | 0.0032 / 0.0051 / 0.0073 | 1.1820 / 1.5267 / 1.6671 | 1.2291 / 2.6462 / 2.8443 | 2.5358 / 3.2364 / 3.7199 |

The 4K surface rasterized all 2160 rows. The desktop constrained the GDI clip bounds to 3840 × 1409, so its presentation measurement covers clipped output. A 120-step resize sequence cycling through all three sizes took 2.9791 / 7.9920 / 8.6308 ms per resize and paint. It created 120 replacement surfaces, peaked at 41,472,000 live backing bytes, returned to 3,686,400 bytes at 1280 × 720, and released all tracked backing bytes on detach. The unchanged window submitted zero new frames during a 2.015-second dispatcher idle interval. These timings describe the reduced CPU diagnostic fixture on this desktop.

Phase D repeats the live client transfer and synchronous paint measurements on x64 and x86. It also tests cached path reuse across explicit invalidation, resize, and close with the existing native presenter and bounded restore verification. [Phase D native measurements](PhaseDRendering.md#native-presentation-and-idle)
