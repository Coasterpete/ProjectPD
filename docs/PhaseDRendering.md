# M2 Phase D rendering optimization

Phase D consolidates the CPU replay path before work on retained visual trees and controls. The portable command list, Skia CPU adapter, and Windows paint attachment remain the integration points.

## Conversion and resource ownership

Cold conversion uses the same B-spline blossom, Bernstein chord certificate, and topology checks. Each knot span computes the two interval ratios for each interpolation position once. Subdivision reuses the outward-rounded chord ratios for degrees through the existing spline limit of 16. The arithmetic order for a single result is unchanged. The adapter still uses the pinned QuantumDynamix.Mathematics package.

The certified handoff retains the **0.25 physical-pixel limit** with separate **0.1875 px approximation** and **0.0625 px numerical** budgets. The finite range, narrowing, rebasing, topology, iteration, and subdivision checks still apply. Matrix and stroke validation run when submitting a cached path. Gradient conversion computes its own residual bounds even when it starts from the same submitted matrix as the shape.

| Surface-owned resource | Reuse key | Residency limit |
| --- | --- | --- |
| Native path | Authoritative path identity, exact device transform including scale and translation, rebase origin, and fill or stroke topology mode | 512 entries, 4 MiB of estimated charge based on verbs and points |
| Gradient shader | Brush identity, exact device transform, rebase origin, submitted matrix, and interpolation mode | 128 entries, 1 MiB of estimated charge based on stop count |
| Positioned text blob | Immutable layout identity and exact device transform including the label origin | 512 entries, 2 MiB of estimated charge based on glyph and run counts |
| Raster image and crop | Canonical pixel and dimension digest plus pixel crop | 64 entries, 64 MiB of decoded payload charge. Each crop is charged for the full source because a subset can retain that allocation. |
| Typeface | Immutable face ID | 64 entries and 64 MiB measured from encoded font data, retaining the Phase C admission policy |

The new caches evict in insertion order and hold weak identity keys for authored paths, brushes, and layouts. An oversized realization is used for the current draw and released immediately. A failed realization leaves no cache entry. A replay that fails after earlier successful commands keeps those valid resources and exposes no completed pixels. Canvas state unwinds in the same draw. A resize with new backing dimensions, detach, or window shutdown releases resources with the old surface. Surfaces on distinct windows or offscreen targets have independent caches and keep their existing thread affinity.

Vector nodes continue through the same path and paint replay as ordinary commands. Isolated opacity groups still use transient layers, with the existing 128 MiB live-layer payload limit. The original prototype definitions remain the fixture for the eight diagnostic frames and feed the portable replay path through the existing translation.

## Measurement procedure

The test machine used an Intel Core i7-14700KF, Windows 11 build 26300, .NET SDK 11.0.100, .NET 10.0.15, and SkiaSharp 4.158.0 CPU. Phase B and C controls were built from the committed sources in ignored benchmark artifacts. The checkout stayed on its original branch. The Phase A resolution series reused its original 300 warm-ups and 1,000 timed frames per resolution. The Phase B control used the original five batch means, original command list and transforms, 800 × 420 backing at 100%, tiered compilation disabled, and the harness’s affinity mask 0x10. The Phase C and D asset comparison used the same five batch means and original fixtures on affinity mask 0x1. Phase D’s additional harness uses that same affinity and tiering setting, records a separate first operation, and collects 150 samples after 30 warm-ups. The same new workload code ran against the Phase C control with cache-counter reporting disabled.

The first-operation times include native realization and any work first used by that operation. Font layout, PNG decoding, SVG parsing, certified conversion, and repeated replay have separate timing rows. Private bytes are process-wide samples collected outside the timed intervals. Resource counts are successful creations tracked by ProjectPD. They cover the backing buffer, admitted or temporary paths, ramp realizations, text blobs, typefaces, image realizations and crops, and transient isolation surfaces. Skia, HarfBuzz, GDI, and allocator-internal heap activity remain unmeasured. Residency charges estimate allocation payloads for bounded caching.

Build the rendering sample in Release for the target Windows architecture, then run one measurement process at a time. Use an interactive desktop with a visible client area for the native pass.

```powershell
$env:DOTNET_TieredCompilation = '0'
$exe = 'samples/PD.Samples.Rendering/bin/Release/net10.0/win-x64/PD.Samples.Rendering.exe'
Start-Process -FilePath $exe -ArgumentList '--benchmark-rendering phase-d-offscreen.csv' -PassThru -Wait
Start-Process -FilePath $exe -ArgumentList '--benchmark-rendering-native phase-d-native.csv' -PassThru -Wait
Remove-Item Env:DOTNET_TieredCompilation
```

## Historical controls and bottlenecks

The two matched Phase B and Phase C rebuilds put x86 high-zoom replay at **7.034–7.036 ms** and **7.074–7.107 ms** respectively. Managed allocations remained approximately 638.6 KB/draw. The historical 6.60 to 8.10 ms gap did not reproduce. One Phase C batch reached 11.06 ms, and the other recheck’s slowest batch was 7.16 ms. On x64 the rebuilds measured 8.477–8.563 ms for Phase B and 8.466–8.506 ms for Phase C. The earlier Phase B and C observations remain useful as individual runs. [Phase B baseline](VectorFidelityTestPlan.md#projectpd-performance) · [Phase C baseline](PhaseCAssets.md#performance)

Certified subdivision dominated the high-zoom quartic. Chord bounds, interval subdivision, candidate narrowing, and topology account for nearly all conversion time. Native verb emission and the single initial span are small for this clamped fixture. Knot extraction contributes more on the multi-span cubic. The dense primitive case still spends time in per-shape conversion and rasterizing large translucent gradients. Solid drawing sets the packed color directly on the existing paint. Image resampling dominates the Phase C cropped-image fixture, even after the cache removes repeated native image copies. The mixed-script layout cost remains distinct from replay of already positioned glyphs.

An instrumented Phase C build timed the stages below on the high-zoom quartic before switching to the cache path. Timers were placed around existing operations and counters were reset after warm-up. These means diagnose relative costs, including timer overhead.

| Advanced conversion stage | x64 µs | x86 µs |
| --- | ---: | ---: |
| Initial homogeneous span | 10.8 | 9.8 |
| Chord residual calculation | 2,484 | 2,556 |
| Interval subdivision | 1,602 | 1,694 |
| Candidate preparation, narrowing, and acceptance | 1,927 | 1,591 |
| Topology verification | 1,820 | 433 |
| Native verb emission | 5.2 | 4.4 |
| Entire conversion | 7,862 | 6,307 |

With the Phase D interval ratio reuse, chord residual calculation fell to about 1,501 µs on x64 and 221 µs on x86 in the instrumented high-zoom probe. In the separate multi-span cubic probe, span extraction went from about 42 to 36 µs on x64 and 40 to 32 µs on x86. The high-zoom quartic had one initial span and 93 submitted vertices under the established Phase B fixture. The eight original frames still matched byte for byte.

### Earlier workload replay

The Phase A control and Phase D used 300 warm-ups and 1,000 draws per size. Median original-diagnostic replay at 1280 × 720, 1920 × 1080, and 3840 × 2160 was 0.271, 0.327, and 0.970 ms in the Phase A rerun and 0.250, 0.308, and 0.997 ms in Phase D. The 4K run remains sensitive to timing variance. Managed bytes per 1280 × 720 draw fell from 27,748 to 26,412. The Phase A laboratory measured 1.27 and 3.41 ms at 800 × 420 and 1600 × 840, and Phase D recorded 0.65 and 3.38 ms, with managed allocations falling from about 113 KB to 88 KB per draw. The historical Phase A laboratory runs were faster than the rebuilt control at 1600 × 840. [Phase A resolution series](VectorFidelityTestPlan.md#cpu-replay-measurements)

The original Phase C asset harness measured median batch means with the same fixtures and call counts. Results are CPU milliseconds per operation, rounded to three decimal places.

| Workload | x64 Phase C → D | x86 Phase C → D |
| --- | ---: | ---: |
| HarfBuzz shaping with realized face | 0.0067 → 0.0071 | 0.0087 → 0.0087 |
| Repeated text drawing | 0.181 → 0.038 | 0.175 → 0.039 |
| Image realization and linear crop | 0.492 → 0.490 | 0.506 → 0.509 |
| Imported SVG drawing | 2.171 → 0.589 | 2.336 → 0.718 |
| Combined asset laboratory | 11.002 → 2.396 | 9.756 → 1.847 |
| Certified SVG export | 57.795 → 56.453 | 24.206 → 22.310 |

Combined asset replay fell from 2.93 MB to 0.76 MB managed per frame on x64 and from 1.88 MB to 0.46 MB on x86. Certified export remains a one-time conversion cost. It benefits from reusing interval ratios during conversion, with managed allocations falling from about 1.47 MB to 1.21 MB per export on x64 and from 1.00 MB to 0.83 MB on x86.

## Representative workloads

Times are p50 / p95 / p99 in CPU milliseconds. Managed allocations are rounded bytes per measured operation. The final row processes both independent surfaces in one operation.

### Release x64

| Workload | Phase C (ms) | Phase D (ms) | Managed B/op, C → D |
| --- | --- | --- | ---: |
| Mixed-script layout | 0.611 / 0.762 / 0.805 | 0.664 / 1.153 / 2.057 | 47,096 → 47,096 |
| PNG decode | 0.031 / 0.069 / 0.084 | 0.029 / 0.081 / 0.258 | 17,176 → 17,178 |
| SVG import | 0.066 / 0.133 / 0.397 | 0.075 / 0.180 / 0.352 | 58,017 → 57,816 |
| Quartic certified conversion high zoom | 8.452 / 9.769 / 19.919 | 7.622 / 8.729 / 9.471 | 990,868 → 850,322 |
| Quartic high zoom | 8.658 / 9.384 / 11.157 | 0.082 / 0.217 / 0.327 | 992,201 → 4,296 |
| 320 primitives with gradient and clip | 5.332 / 6.851 / 7.424 | 4.902 / 5.676 / 6.613 | 1,222,138 → 1,135,016 |
| Mathematical paths | 8.124 / 11.372 / 18.536 | 0.686 / 1.043 / 2.472 | 911,404 → 180,884 |
| Graph curves | 0.525 / 0.835 / 1.386 | 0.374 / 0.632 / 0.859 | 104,153 → 77,292 |
| 32 repeated mixed-script labels | 3.444 / 4.931 / 5.412 | 0.471 / 0.725 / 0.882 | 1,502,104 → 92,088 |
| Raster crops and filtering | 0.680 / 0.898 / 1.223 | 0.707 / 1.076 / 1.319 | 32,136 → 30,424 |
| Transformed SVG icons | 16.907 / 18.629 / 21.135 | 2.517 / 3.372 / 5.812 | 4,999,970 → 487,750 |
| Combined 1280x720 at 100% | 29.537 / 31.952 / 32.854 | 7.631 / 8.676 / 9.622 | 8,226,722 → 1,737,985 |
| Combined 1920x1080 at 150% | 34.989 / 38.037 / 43.766 | 10.480 / 12.345 / 13.489 | 8,539,913 → 1,761,006 |
| Zoom and pan on two surfaces (pair) | 67.102 / 74.287 / 79.181 | 21.199 / 26.096 / 46.775 | 16,636,067 → 3,510,362 |

### Release x86

| Workload | Phase C (ms) | Phase D (ms) | Managed B/op, C → D |
| --- | --- | --- | ---: |
| Mixed-script layout | 0.586 / 0.881 / 1.084 | 0.601 / 0.771 / 0.990 | 35,333 → 35,333 |
| PNG decode | 0.039 / 0.114 / 0.265 | 0.039 / 0.104 / 0.256 | 16,989 → 16,989 |
| SVG import | 0.058 / 0.148 / 0.211 | 0.060 / 0.150 / 0.191 | 41,121 → 40,981 |
| Quartic certified conversion high zoom | 7.137 / 8.148 / 8.768 | 4.742 / 5.861 / 6.899 | 637,899 → 550,058 |
| Quartic high zoom | 7.651 / 9.946 / 11.162 | 0.093 / 0.322 / 0.494 | 638,722 → 2,408 |
| 320 primitives with gradient and clip | 5.424 / 8.884 / 10.952 | 4.782 / 6.122 / 7.266 | 740,703 → 662,596 |
| Mathematical paths | 6.652 / 9.847 / 10.632 | 0.577 / 0.762 / 1.797 | 584,550 → 108,303 |
| Graph curves | 0.498 / 0.851 / 1.733 | 0.359 / 0.573 / 0.731 | 64,852 → 45,173 |
| 32 repeated mixed-script labels | 3.295 / 4.912 / 5.389 | 0.472 / 0.801 / 1.698 | 932,204 → 49,004 |
| Raster crops and filtering | 0.741 / 1.216 / 1.449 | 0.685 / 1.185 / 1.254 | 19,480 → 18,540 |
| Transformed SVG icons | 18.220 / 21.558 / 23.009 | 2.397 / 3.659 / 4.480 | 3,277,686 → 293,879 |
| Combined 1280x720 at 100% | 29.668 / 35.117 / 38.947 | 7.533 / 9.259 / 10.636 | 5,279,026 → 1,018,924 |
| Combined 1920x1080 at 150% | 34.566 / 40.202 / 52.648 | 11.252 / 12.908 / 13.403 | 5,479,653 → 1,033,440 |
| Zoom and pan on two surfaces (pair) | 67.229 / 73.271 / 76.187 | 20.972 / 22.713 / 23.537 | 10,656,009 → 2,062,536 |

The 1920 × 1080 combined case took 38.11 → 23.83 ms on first operation in x64, and 41.52 → 25.88 ms in x86. Raw reports give first-operation times for every row. The standalone geometry conversion row creates a new native path every time. In the repeated quartic replay row, the first submission populated one path and the next 180 draws reused it.

At 1920 × 1080, sampled process-private growth after creating the backing surface was 1.98 → 2.05 MiB on x64 and 1.56 → 2.00 MiB on x86. Process sampling includes allocator and managed-heap effects. Each backing buffer itself occupies 8,294,400 bytes. Phase D created six paths, two shaders, two image realizations, 32 text blobs, and four typefaces for this workload. Over 181 draws the path cache recorded 7,415 hits, text recorded 5,760 hits, and image reuse recorded 2,171 hits. Vector compositing still allocated 3,077 transient layers, peaking at 336,592 bytes of concurrent layer payload.

The 12-view cycle used 402 and 427 path entries at 100% and 150%, and 384 text blobs per surface. Both path and text caches stayed within their limits without eviction in this cycle. Two backing buffers remained live with 11,980,800 bytes of combined payload. New transforms require fresh validation and can reduce the hit rate during continuous motion.

At 60 Hz, 16.67 ms is a useful frame reference. At 120 Hz the reference is 8.33 ms. The stable 150% combined case stayed below 16.67 ms at p99 on both architectures. The paired-surface median exceeded 16.67 ms. On these workloads, the references leave different amounts of time for layout, input, presentation, and desktop composition.

## Native presentation and idle

The original diagnostic used a 1280 × 720 native client at 96 DPI. The transfer rows borrow a live client DC and transfer an already completed frame. The paint rows run from explicit invalidation through synchronous WM_PAINT return. These are independent CPU-side measurements. Desktop composition and presentation to the display were outside the timed boundary.

| Architecture and workload | Phase C p50 / p95 / p99 (ms) | Phase D p50 / p95 / p99 (ms) | Managed B/op, C → D |
| --- | --- | --- | ---: |
| x64 GDI transfer | 0.192 / 0.935 / 1.953 | 0.190 / 0.914 / 11.864 | 0 → 0 |
| x64 paint | 0.425 / 0.782 / 1.370 | 0.415 / 1.010 / 2.144 | 28,968 → 26,936 |
| x86 GDI transfer | 0.198 / 0.886 / 2.489 | 0.201 / 3.055 / 9.810 | 0 → 0 |
| x86 paint | 0.469 / 0.808 / 0.966 | 0.440 / 0.816 / 1.155 | 17,824 → 15,760 |

Both architectures used one 3,686,400-byte attachment backing allocation, drew zero additional frames during the two-second idle interval, and released all tracked attachment backing bytes on detach. The GDI transfer medians were close across phases. Phase D transfer p99 in an earlier pass was 2.834 ms on x64 and 1.361 ms on x86. The later pass reached 11.864 and 9.810 ms respectively. The transfer implementation is shared by both phases.

## Verification

Solution restore, Debug and Release builds, and the rendering sample, windowing sample, and test RID builds completed with zero warnings or errors. Discovery retained all 289 Phase C test names and found six additional cases. The existing test assertions and eight SHA-256 frame fixtures were preserved.

| Windows configuration | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Debug x64 | 295 | 0 | 0 |
| Debug x86 | 295 | 0 | 0 |
| Release x64 | 295 | 0 | 0 |
| Release x86 | 295 | 0 | 0 |

The additional cases cover path identity and exact-map reuse, scale and translation changes, fill and stroke topology, eviction and byte budgets, crop and blob reuse, failed replay recovery, and native invalidation through resize and close. The placement assertion and the timed one-shot restore-paint test passed in all four runs. The pinned mathematics package still reports SHA-256 `36EF1E8C6F54D83230FE57D96346FA4510AFA5ACA4CD94B9F63BFBAF60D41FCA`.

The Release x64 Phase C and Phase D controls also produced byte-identical asset laboratory PNGs and weighted-curve SVG exports. Both connected monitors reported 96 DPI.

Both standalone samples passed in all four configurations. Windowing covered launch, resize and title reporting, minimize, restore, and clean close. Rendering covered offscreen checks at 100%, 125%, 150%, and 200%, plus native diagnostic paint, timed replacement, resize, repeated minimize and restore, exposure, and close at 96 DPI. The Release x86 mathematics screen-capture probe timed out on its first run. A client-pixel retry confirmed the curve accent in all three mathematics modes and also verified the asset view. Both Skia and HarfBuzz native binaries had the expected PE machine in every RID output.

## M3 handoff

The retained tree now reuses these command and surface boundaries. The M3 report compares direct and retained replay of the original diagnostic and tracks retained layout, hit tests, and native resize separately. [M3 verification and performance](M3RetainedVisuals.md#verification-and-performance)

## Readiness for the next milestone

- Introduce a dispatcher-owned retained visual tree with parentage, z-order, transforms, clipping, and immutable recording boundaries. Reuse the current drawing context and retain unchanged command lists across paints.
- Keep measure and arrange in logical units. Publish a complete geometry snapshot before painting or hit testing, with display scale applied at the surface. Coalesce invalidation and defer partial repaint policy until measured.
- Start with typed property metadata and explicit effects on measurement, arrangement, rendering, and hit testing. Decide inheritance, styling precedence, and serialization with owner review before committing to a public property API.
- Keep native input capture and translation in the platform backend. Use the retained snapshot for portable hit testing and define route construction, focus, capture, and reentrancy rules before adding controls. Review dispatcher delivery during Windows-owned nested loops when interactive behavior requires it.

Continuous zoom and pan with novel transforms, expensive isolation groups, and dense primitives still require workload-specific profiling. Genuine mixed-DPI transitions, ARM64 and non-Windows execution, and desktop composition timing remain unverified. The SDK quadrature regression remains a separate SDK optimization item.

## Changed files

| Area | Added | Updated |
| --- | --- | --- |
| Geometry | | CertifiedSpans.cs, SplineCurve2D.cs |
| Skia CPU adapter | PathReplayCache.cs, ReplayResourceCache.cs | AssetReplay.cs, DrawingConversion.cs, DrawingReplay.cs, GradientShaders.cs, SkiaCpuRenderer.cs |
| Windows backend | | NativePainting.cs |
| Rendering sample | RenderingBenchmarks.cs | Program.cs, sample README.md |
| Tests | ReplayResourceTests.cs | WindowsRenderingTests.cs |
| Documentation | PhaseDRendering.md | root README.md, ROADMAP.md, PhaseCAssets.md, RenderingFoundation.md, VectorFidelityTestPlan.md, WindowsPresentation.md |

Raw benchmark CSVs, test results, and standalone verification logs are in the ignored `artifacts/phase-d` directory.
