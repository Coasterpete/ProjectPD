# M10 performance findings

December 13, 2026 · Windows x64 host, .NET SDK 10.0.405, runtime 10.0.16. Evidence is local under `artifacts/M10`. These figures are workload-specific. Background load, scheduling and processor frequency were uncontrolled.

## Editing

The [refresh fixture](../tests/PD.Tests/M8RefreshTests.cs) used a selected TextBox, hidden generated source, five warmups and 30 changes per size. Four fresh Release x64 hosts per revision, default runtime. Baseline `452501c` has the same tree as M9. Candidate `6d909e4` precedes the final imported-link history correction. Cells show the median across runs of each run's lower median / nearest-rank p95 in ms. Bytes are median thread allocations for edit and shell together. The candidate also sampled collection counts outside the timed edit. Raw data is in before.txt and final.txt.

| Controls | Baseline edit | Candidate edit | Baseline shell | Candidate shell | Bytes before → after |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 10 | .0368 / .0413 | .0337 / .0391 | .0313 / .0336 | .0269 / .0290 | 29,616 → 26,152 |
| 100 | .1079 / .1170 | .0884 / .0949 | .0370 / .0421 | .0336 / .0406 | 71,056 → 39,448 |
| 1,000 | .7978 / 8.7528 | .8427 / 11.7163 | .0690 / .3539 | .0782 / .1412 | 485,504 → 174,424 |

The M9 baseline reproduced the reported 1,272-byte increase over the M8 checkpoint. M9 added unconditional breadcrumb construction and selection traversal. These now run on hierarchy or selection changes. Validation pre-sizes the node and name indexes from the last model, avoids slot counters for leaves and avoids per-child predicate captures. Even the smallest reduction, 3,464 bytes, exceeds the earlier increase. This combined measurement cannot attribute every byte to an individual change. Full relationship checks and the fallback realization remain. Hidden source stays lazy. No evidence justified broader layout or generation changes.

**The large edit timing regression remains open.** Candidate p95 ranged from 8.1843 to 17.2007 ms against 7.9689 to 14.5884 ms at baseline. The worst candidate exceeds the 16.094 ms M8 checkpoint. No gen-0 collections were counted across measured candidate edits. In two diagnostic pairs with the same fixture, tiering enabled gave 7.8010 and 7.8502 ms p95 versus .3195 and .3187 with tiering disabled (profile.txt). Additional paired comparisons in comparison.txt gave the following 1,000-control edit p95 values.

| DOTNET_TieredCompilation | Baseline ms | Candidate ms |
| --- | --- | --- |
| 1 | 14.9793, 10.7965 | 11.8015, 16.5948 |
| 0 | 1.1149, 1.1611 | .8272, .3160 |

This points to sensitivity to runtime tiering during short warmups. It does not isolate the responsible methods or justify changing runtime settings for every user. Measure longer sessions with runtime compilation events before considering that tradeoff.

## Allocation assertion

The unmodified 100,000 two-axis snap query assertion ran with the standard 1,000-query warmup and 10,000 landmarks. Five isolated Debug x86 runs per tiering setting recorded zero bytes in all ten processes (16.48–18.23 ms, alloc.log). The full Release x86 suite then measured **1,752 bytes** in 32.43 ms. The same binary repeated the full suite at zero bytes in 9.48 ms. The other configurations passed. The failure can occur outside Debug. Tiering alone does not explain it. The [M8 cross-thread probe](M8Qualification.md#intermittent-x86-allocation) also failed to isolate the cause. Retain the failed TRX and the unchanged zero threshold. A failing-host allocation stack trace is still needed.

## Lifetime and startup

Median of four refresh-fixture processes after dispatcher drain and forced managed collection. Private bytes include managed and native commitments.

| Build / cycles | Private bytes | Managed live bytes | Handles |
| --- | ---: | ---: | ---: |
| Baseline 5 | 89,425,920 | 27,301,080 | 379 |
| Baseline 20 | 92,043,264 | 27,342,056 | 382 |
| Candidate 5 | 101,941,248 | 27,422,024 | 381 |
| Candidate 20 | 101,328,896 | 27,421,164 | 381 |

The candidate used about 9.3 MB more private memory at cycle 20. Managed live bytes increased by 79,108 relative to baseline. Flat short-run counts cannot establish native leak freedom.

[Measure.ps1](../tools/Distribution/Measure.ps1) alternated fresh hidden process launches, one warmup then five observations per x64 configuration. Median process start through setup, hidden window construction, close and exit was 1,269 ms for the M9 test-build apphost, 1,324 ms for the framework-dependent candidate and 1,329 ms for the self-contained candidate (measure.log). The baseline and published layouts differ. This omits first visible frame and user input. A separate hidden dispatcher run sampled after two seconds. Over about three seconds the portable x64 process used 15.625 ms CPU, 36,859,904 private bytes, 408 handles. The x86 process used 62.5 ms CPU, 25,296,896 private bytes, 429 handles. These short hidden samples include startup work. Visible idle utilization remains unknown.

## Component and plot workloads

[Focused tests](../tests/PD.Tests/M10Tests.cs), Release x64, bench.log. Initial activation of 100 independent component instances took 79.63 ms. Ten trips to the definition and back took 195.26 ms after three warmups. The final candidate indexes links by owner during population. Its focused run while packaging took 12.29 ms initial and 296.55 ms for ten trips. These are noisy single samples and do not establish a speedup.

For a 1,000 × 480 command recording, appending 100,000 ordered points in batches of 100 took 1.85 ms. After five warmups, 30 recordings of a cached window of about 1,000 points took 6.29 ms total. One full 100,000-point recording took 34.80 ms. Thirty scrolling updates with append and recording took 7.20 ms total after five warmups. The final focused test measured 2.75, 8.63, 59.00 and 9.03 ms respectively. There is no M9 telemetry equivalent. These timings exclude live rasterization, native presentation and producer scheduling. A moving window is advisable for a long stream.

## Reproduction

Use separate architecture and revision outputs. Build the Release tests once per source revision. Set PD_REFRESH_REPORT to a fresh absolute text path, run the command below four times, then remove the process-local variable. Repeat paired diagnostics with DOTNET_TieredCompilation set to 0 and 1 in separate processes. Use a fresh report for each comparison. The harness appends results.

```powershell
dotnet test tests/PD.Tests -c Release -r win-x64 --artifacts-path artifacts/M10/build/x64 --no-build --filter 'FullyQualifiedName~RefreshWorkloads'
dotnet test tests/PD.Tests -c Release -r win-x64 --artifacts-path artifacts/M10/build/x64 --no-build --filter 'FullyQualifiedName~M10Tests' --logger 'console;verbosity=detailed'
```
