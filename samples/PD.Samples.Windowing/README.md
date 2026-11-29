# ProjectPD — Windowing Sample

The sample opens a resizable native Windows window in the normal state with a requested client area of 1280 × 720 logical units. The window uses standard Windows decorations and has an empty client area.

Its executable manifest declares Per-Monitor V2 awareness. The title shows the current scale, effective logical client dimensions, and effective client pixels. The application refreshes the title when the scale or logical size changes. [Display scaling](../../docs/DisplayScaling.md)

## Build and launch

From the repository root on Windows, use the .NET 10 SDK to build and launch the framework-dependent executable. The matching .NET 10 runtime is required on the machine running it.

```powershell
dotnet build samples/PD.Samples.Windowing/PD.Samples.Windowing.csproj -c Debug -a x64
Start-Process -Wait -FilePath .\samples\PD.Samples.Windowing\bin\Debug\net10.0\win-x64\PD.Samples.Windowing.exe
```

Use `-a x86` and the `win-x86` output directory for the x86 executable. Change `Debug` to `Release` in both commands for a release build.

## Application lifecycle

1. `Program.cs` creates and owns the Windows backend through `WindowsPlatform.CreateBackend()`.
2. `WindowingApplication.cs` initializes the backend on the calling UI thread, gets the dispatcher, and creates a hidden, normal window through the platform contracts.
3. The application subscribes to `ScaleChanged`, `SizeChanged`, and `Closed`, sets the initial title, shows the window, and enters `Run()` on the same thread.
4. Closing the window calls `RequestStop()`. When `Run()` returns or execution fails, the application's `using` scopes dispose any acquired window before disposing the backend.

The executable references `PD.Platform.Windows` directly and receives `PD.Platform` through that project. Only the entry point uses the Windows factory. The application logic depends on the platform-independent interfaces.

## Known limitations

The sample leaves the client area unpainted, so the background can appear uneven after resizing or maximizing the window.

Windows may constrain the requested client size. When differently scaled monitors are available, move the sample window between them and compare the scale and pixel dimensions shown in the title. The dispatcher services posted callbacks when its outer loop has control, so callbacks wait during Windows-owned move, resize, and modal loops. [Dispatcher architecture](../../docs/DispatcherArchitecture.md#nested-native-message-loops)
