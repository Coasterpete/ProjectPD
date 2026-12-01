# ProjectPD Workspace

The Windows sample demonstrates ProjectPD menus, shortcuts, tools, a dockable workspace, property editing, mathematical curves, timeline regions and custom window chrome.

```powershell
dotnet run --project samples/PD.Samples.Workspace/PD.Samples.Workspace.csproj -c Release -r win-x64
```

- Drag **Interaction guide** onto a document group or toward its edge. The outline shows the proposed docking target. Drag the thin splitters to resize regions.
- Drag a plotted point to edit its authored definition. Press Escape during a drag to restore the original. Use Ctrl+Z and Ctrl+Y for Undo and Redo.
- Use the wheel to zoom and drag with the middle button to pan. Right-click the graph for its context menu. The Fit graph tool restores its starting domain.
- Drag timeline keys and region edges. Horizontal movement snaps in quarter-unit steps. A boundary shared by two regions moves both.
- Select an object in the tree to inspect its properties. Enter applies text edits. Clear removes a local value. Hover the label or source to see the property layers.
- Open the **Modal** or **Owned** inspector from the toolbar or Workspace menu. The modal inspector can open a nested dialog.

The sample accepts `--smoke` for native startup, presented rendering, and mathematical editing and replay checks. Use `--benchmark <csv-path>` for CPU-side construction, layout, and snapshot measurements. `--verify-desktop` adds presented positions and current sample state to the native window title for the desktop test harness. [Architecture and API reference](../../docs/M4WorkspaceArchitecture.md)

