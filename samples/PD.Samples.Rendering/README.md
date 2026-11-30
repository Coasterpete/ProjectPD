# ProjectPD rendering sample

The Windows sample uses ProjectPD windowing with a Skia CPU surface and GDI presentation. The title reports the active view, logical client size, backing-pixel size, and display scale. The default laboratory shows solid, linear, and radial fills, transparent compositing, quadratic and cubic curves, and a rational quarter circle. The lower right panel shows a transformed compound path with an even-odd hole and nested clipping.

Install the .NET 10 SDK and matching Windows x64 or x86 runtime. Build and launch on an interactive desktop.

```powershell
dotnet build samples/PD.Samples.Rendering/PD.Samples.Rendering.csproj -c Release -a x64
& samples/PD.Samples.Rendering/bin/Release/net10.0/win-x64/PD.Samples.Rendering.exe
```

| Argument | View |
| --- | --- |
| `--zoom` | 125% view zoom about logical position (64, 64). |
| `--pan` | Fractional panning by (28.5, 17.25) logical units at identity zoom. |
| `--zoom-pan` | Both view transforms. Display scale still comes from the window. |
| `--curves` | Bézier, B-spline, NURBS, Catmull–Rom, exact circular conic references, arcs, and control polygons. The sheet includes repeated knots and a closed periodic curve. |
| `--curves-zoom` | The same authored curves at 300% zoom and fractional pan, centered near the degree-five NURBS fixture. |
| `--graphs` | Linear and cubic eased keyframes, a scalar quadratic spline, and two scalar regions separated by a value jump. |
| `--assets` | Pinned font and script fixtures, PNG crop and sampling comparisons, SVG graphics, and native spline export. |
| `--assets-zoom` | The asset laboratory under 145% scene zoom and fractional positioning, with display scale still read from the window. |
| `--diagnostic` | Original fixture. The rectangle changes from blue to orange after about two seconds through frame replacement. |
| `--diagnostic-alternate` | Original alternate fixture immediately. |
| `--retained` | Nested grids, stacks, and canvas with live resize, a fixed geometric hit probe, and two timed visibility edits. |
| `--retained-check` | Automated native paint, property burst, hit, command reuse, and resize checks. Exits after verification. |
| `--interactive` | Weighted spline handles, captured canvas panning, wheel zoom, geometric hits, and routed input diagnostics. |

Capture the two Phase C variants and the exported SVG with `--capture-assets <directory>`. Capture uses the same CPU frame, at 100% display scale for the full sheet and 150% for the zoom view. Run `--benchmark-assets <report-path>` in Release to write the local workload measurements. [Asset fixtures and limits](../../docs/PhaseCAssets.md)

Use `--benchmark-rendering <report-path>` for Phase D offscreen timings and replay resource counts. The fixture set includes a high-zoom rational quartic, dense primitives, mathematical paths and graphs, repeated mixed-script labels, raster crops, transformed SVG icons, and a zoom and pan cycle on two independent surfaces. Use `--benchmark-rendering-native <report-path>` on an interactive desktop for live GDI transfer, synchronous paint, and idle monitoring. Run one benchmark process at a time. The native mode opens a diagnostic window and closes it after the idle measurement. [Measurement procedure and baselines](../../docs/PhaseDRendering.md)

In the retained view the title reports logical size, prepared snapshot version, and the fixed probe’s hit result. The child tagged “Visible child” first becomes hidden and keeps its place. It then collapses and releases the slot while a burst of canvas edits moves the polygon away from the probe. Drag a window edge to see the grid redistribute its star tracks. [Retained visual architecture](../../docs/M3RetainedVisuals.md)

Use `--benchmark-retained <report-path>` for portable tree, layout, recording, hit, cache reuse, and replay timings. Use `--benchmark-retained-native <report-path>` on the desktop for matched diagnostic paints, a property burst, native resize, and idle and detach checks. Run Release x64 and x86 separately with the Phase D timing settings. [M3 verification and performance](../../docs/M3RetainedVisuals.md#verification-and-performance)

Drag a window edge and check the final size in the title. Minimize and restore, or cover and expose the sample, then close it to release the surface and stop the dispatcher.

In `--interactive`, drag a diamond to edit its control point. Drag empty canvas space or use the middle button to pan. Scroll to zoom, traverse focus with Tab and Shift+Tab, and press Escape to cancel a gesture. The status line and window title display event counts. Use `--benchmark-input <report-path>` for portable input and offscreen work and `--benchmark-input-native <report-path>` for Windows message processing, CPU paint, and GDI transfer. [Interaction design and verification](../../docs/M4InputInfrastructure.md)

For offscreen verification use `--offscreen`. This mode checks dimensions and selected pixels for both original variants and all laboratory views at 100%, 125%, 150%, and 200% scale. The mathematics views also check for visible curve ink.

```powershell
$exe = 'samples/PD.Samples.Rendering/bin/Release/net10.0/win-x64/PD.Samples.Rendering.exe'
$p = Start-Process -FilePath $exe -ArgumentList '--offscreen' -WindowStyle Hidden -PassThru -Wait
$p.ExitCode
```

Repeat for `Debug` and `Release` using `-a x64` or `-a x86` at the project level. RID-specific outputs use the matching native `libSkiaSharp.dll` and include the upstream license and native notices in `ThirdParty/SkiaSharp/`. [Rendering foundation](../../docs/RenderingFoundation.md) · [Windows presentation](../../docs/WindowsPresentation.md)
