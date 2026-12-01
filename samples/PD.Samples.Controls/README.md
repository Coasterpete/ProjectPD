# ProjectPD Control Gallery

Build and run on Windows with the matching .NET 10 runtime. The gallery uses the existing Win32 retained host and Skia CPU renderer. [ProjectPD restore and build setup](../../README.md#build-and-test)

```powershell
dotnet build samples/PD.Samples.Controls/PD.Samples.Controls.csproj -c Release -r win-x64
samples/PD.Samples.Controls/bin/Release/net10.0/win-x64/PD.Samples.Controls.exe
```

- Activate the command with click, Enter, or Space. Use Tab and Shift+Tab to follow the focus indicators. Use the arrows to change the selected member of the radio group.
- Edit the single-line or multiline field. Ctrl+A, Ctrl+C, Ctrl+X, Ctrl+V, Ctrl+Z, and Ctrl+Y exercise selection, the native text clipboard, Undo, and Redo.
- Edit the number, step with Up or Down, commit with Enter, or restore with Escape. Drag the slider and the scrollbars. The slider updates the progress indicator.
- Choose a list or dropdown item. Escape closes an open dropdown. Scrolling at an inner viewer's edge can propagate to an outer viewer.
- Switch between the light outline and graphite accent appearances. Use **Edit vector** to replace the imported SVG path. The custom control draws an authored weighted spline using the same portable drawing API.

`--smoke` checks that both appearances reach the presented snapshot and closes the gallery. `--verify-desktop` adds state and presented control positions to the window title for the native desktop verification harness. `--benchmark <path>` writes timings and managed allocations for offscreen controls, layout, replay, text editing, continuous slider input, scoped themes, and larger control and item workloads.

Both appearances belong to the sample. Permanent application typography, colors, and artwork remain application choices. [Control APIs and editing limits](../../docs/M4ControlsAndThemes.md)
