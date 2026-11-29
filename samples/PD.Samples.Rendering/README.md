# ProjectPD rendering sample

The Windows sample uses ProjectPD windowing with a Skia CPU surface and GDI presentation. The title reports the logical client size, backing-pixel size, and display scale. The fixture draws a filled rectangle, rounded rectangle, ellipse, thin line, quadratic and cubic curves, a rational quarter circle, and overlapping translucent fills.

Install the .NET 10 SDK and matching Windows x64 or x86 runtime. Build and launch on an interactive desktop.

```powershell
dotnet build samples/PD.Samples.Rendering/PD.Samples.Rendering.csproj -c Release -a x64
& samples/PD.Samples.Rendering/bin/Release/net10.0/win-x64/PD.Samples.Rendering.exe
```

The rectangle changes from blue to orange after about two seconds to demonstrate explicit invalidation. Drag a window edge and check the final size in the title. Minimize and restore, or cover and expose the sample, then close it to release the surface and stop the dispatcher.

For offscreen verification use `--offscreen`. This mode exits 0 after checking dimensions and selected background and fill pixels at 100%, 125%, 150%, and 200% scale.

```powershell
$exe = 'samples/PD.Samples.Rendering/bin/Release/net10.0/win-x64/PD.Samples.Rendering.exe'
$p = Start-Process -FilePath $exe -ArgumentList '--offscreen' -WindowStyle Hidden -PassThru -Wait
$p.ExitCode
```

Repeat for `Debug` and `Release` using `-a x64` or `-a x86` at the project level. RID-specific outputs use the matching native `libSkiaSharp.dll` and include the upstream license and native notices in `ThirdParty/SkiaSharp/`. [Rendering foundation](../../docs/RenderingFoundation.md) · [Windows presentation](../../docs/WindowsPresentation.md)
