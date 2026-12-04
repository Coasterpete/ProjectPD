# Final M6 efficiency optimization

## Release x64 and x86 benchmarks

The Phase D offscreen benchmark replayed the same 740 × 550 logical viewport, artboard configuration, pan, zoom, and DPI on Windows 11 with an Intel Core i7-14700KF. Each cell used four warmups and 15 observations. The matched runs used the same .NET 10 Release probe per architecture, built with the checkout's default SDK 11.0.100. Both revisions ran with tiered compilation disabled. The renderer assembly was the sole binary difference between the baseline and optimized runs. Bytes are managed allocations on the replay thread.

| Dense combined grid at 2× zoom and 200% DPI | Median bytes, before → after | Reduction | Median ms, before → after | P95 ms, before → after |
| --- | ---: | ---: | ---: | ---: |
| Windows x64 | 7,814,160 → 101,232 | 98.7% | 20.25 → 2.51 | 23.88 → 2.60 |
| Windows x86 | 4,843,832 → 63,020 | 98.7% | 18.06 → 2.52 | 19.06 → 2.68 |

The eight grid workloads per architecture reduced median replay time and managed allocation. The x64 dense dots-only run had a 14.97 ms maximum against a 10.76 ms baseline maximum. With 15 observations, the probe's P95 statistic is the maximum. The median for that cell improved from 10.53 to 0.81 ms. [x64 baseline](../artifacts/m6-efficiency/matched-baseline-x64.csv) · [x64 optimized](../artifacts/m6-efficiency/matched-optimized-x64.csv) · [x86 baseline](../artifacts/m6-efficiency/matched-baseline-x86.csv) · [x86 optimized](../artifacts/m6-efficiency/matched-optimized-x86.csv) · [Probe source](../artifacts/m6-phase-d/probe/Metrics.cs)

## Replay and verification

The Skia CPU renderer keeps capped grid coordinates in stack spans and prepares dot edges and cross arms once per axis. An exact residual bound combines both axes, the matrix translation, and the existing stroke certification before the shared-matrix replay. The per-primitive path still handles coordinates that need rebasing or exceed the shared certificate. Each line, dot, and cross arm keeps its original source-over draw and order, including overlaps. Subpixel strokes retain the existing Skia outline conversion. Authored values stay binary64 and use the existing 0.25 physical-pixel policy. The change is internal to CPU replay and retains the existing Designer, snapping, persistence, and public runtime contracts. [Grid replay](../src/PD.Rendering.Skia/GridReplay.cs) · [Conversion checks](../src/PD.Rendering.Skia/DrawingConversion.cs)

| Targeted Release run | Passed | Failed | Skipped | Original diagnostic hashes matched |
| --- | ---: | ---: | ---: | ---: |
| Windows x64 | 17 | 0 | 0 | 8 of 8 |
| Windows x86 | 17 | 0 | 0 | 8 of 8 |

The targeted run covers grid resource persistence and generation, clipping, pan, zoom, DPI, snapping independence, and four byte comparisons against independent translucent primitive draws. The comparisons include skew, reflection, thin strokes, and coordinates up to 2^42. The Designer and both Application Review projects built for each Release architecture with zero warnings and errors. The prior Phase D matrix remains recorded separately. Owner desktop acceptance and the broader platform limits remain as documented for Phase D. [x64 results](../artifacts/m6-efficiency/tests-x64.trx) · [x86 results](../artifacts/m6-efficiency/tests-x86.trx) · [Phase D verification](M6PhaseD.md#windows-regression-verification)

## Storage cleanup

The checkout measured 30.90 GiB before this pass and approximately 31.19 GiB with the new benchmark working outputs. The proposed manifest accounts for 29,513,356,971 logical bytes, or 27.49 GiB. Actual free space recovered may differ with filesystem allocation.

| Proposed category | Files | GiB |
| --- | ---: | ---: |
| Duplicate native PDBs | 394 | 24.479 |
| Obsolete build copies | 4,134 | 2.026 |
| Redundant intermediates | 4,783 | 0.298 |
| Disposable verification binaries | 1,496 | 0.684 |
| **Total** | **10,807** | **27.486** |

Every row records the checkout-relative path, size, last-write time in UTC, and SHA-256. Every duplicate native PDB points to a retained byte-identical copy. The proposal covers only ignored files and excludes reparse points and multiply linked files. It preserves the current Release x64 and x86 Designer and Review outputs, authored projects and forms, working-tree changes, Git history, source snapshots, test fixtures, dependencies and notices, and recorded evidence. The matched baseline and optimized renderer assemblies are retained for repeat comparison. Any approved execution needs to revalidate file identities, checkout containment, and retained symbol matches, then operate on the listed files individually. [Exact deletion manifest](../artifacts/m6-efficiency/cleanup-manifest.csv) · [Inventory totals](../artifacts/m6-efficiency/manifest-totals.tsv)

### Executed cleanup

The approved manifest was revalidated and applied file by file. The cleanup removed **10,805 files** totaling **29,513,032,363 logical bytes**. Free space on C: increased by **29,526,487,040 bytes (27.50 GiB)** during deletion. The checkout's measured logical size went from **31.19 GiB** to **3.71 GiB**.

Windows denied deletion of two older application executables. Both files were left in place.

- `artifacts/m6-phase-b/verified-app/Readable/bin/Debug/net10.0/win-x64/Application.exe`
- `artifacts/m5-phase-c/Independent/Readable/bin/Release/net10.0/win-x64/ProjectPD.Application.exe`

All six current Release executables, covering PD Designer and the light and dark Review applications on x64 and x86, matched their pre-cleanup SHA-256 hashes. The six retained native PDB copies also matched. Git HEAD and working-tree status matched their pre-cleanup values. [Per-file execution log](../artifacts/m6-efficiency/cleanup-execution.csv) · [Measured cleanup results](../artifacts/m6-efficiency/cleanup-results.json)

## Build-artifact retention

- Reuse the normal project output paths for incremental Debug and Release builds. Keep the active Designer and review applications in their current per-architecture output paths.
- Use a single scratch location per configuration and architecture for qualification builds. Keep the run commands, source and fixtures, CSVs, logs, TRX files, traces, captured frames, and any exact baseline binary needed to reproduce a published comparison.
- Retain one SHA-256-verified copy per native symbol identity in the qualification archive, together with the matching binary or package identity. Record the symbol location beside traces that use it. Package and distribution layout changes belong to M7.
- At the end of a qualification run, review superseded build copies and old Designer isolation directories under each project's `bin/ProjectPD-Designer`. Preserve the active build and any output required by evidence or a fixture. Review an exact file list before deleting retired binaries or intermediates.

## Launch the current builds

Use the matching Windows .NET 10 runtime. From `C:\DEV1\ProjectPD`, set `$rid` to `win-x64` or `win-x86` and launch the Designer or an independent Review application.

```powershell
$rid = 'win-x64'
& ".\src\PD.Designer.App\bin\Release\net10.0\$rid\PD.Designer.App.exe"
# Run either review application separately.
& ".\artifacts\m6-phase-d\review\light-readable\bin\Release\net10.0\$rid\Application.exe"
& ".\artifacts\m6-phase-d\review\dark-qualified\bin\Release\net10.0\$rid\Application.exe"
```

To check the desktop workflow, open either review `Application.pdproject`, enable the artboard grid, and pan and zoom. Switch between dots and combined marks, check overlapping translucent lines and marks at your display scale, and place a control at the same snap position with each appearance. [Light project](../artifacts/m6-phase-d/review/light-readable/Application.pdproject) · [Dark project](../artifacts/m6-phase-d/review/dark-qualified/Application.pdproject)
