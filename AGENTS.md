# ProjectPD development rules

ProjectPD is an original C# desktop GUI framework designed for multiple platforms, with Windows as the first implementation target. Its goals include a native visual drag-and-drop interface designer.

- The owner has authority over architecture, public APIs, visual design, and implementation decisions. Implement only explicitly authorized boilerplate and infrastructure.
- Explain significant architectural decisions before implementation. Obtain owner approval before selecting a rendering backend or beginning another milestone.
- Design and implement ProjectPD independently. Keep Avalonia, WPF, WinForms, MAUI, and other existing GUI frameworks out of the dependency graph.
- Add NuGet dependencies only when they are necessary for the approved work.
- Preserve existing files and directories. Keep changes within the approved milestone.
- Obtain explicit approval before creating a worktree or committing changes.

## Platform architecture

- Keep Windows-specific APIs and dependencies in `PD.Platform.Windows`. Keep platform-independent projects free of Windows-specific dependencies.
- Design future windowing, input, clipboard, display, DPI, cursor, and system integration APIs around platform-independent abstractions in `PD.Platform`.
- Keep rendering backend selection independent of platform selection.
- Reserve `src/PD.Platform.Linux/` and `src/PD.Platform.MacOS/` for future backends. Implement platform APIs and backends only in approved milestones.

## M0 verification

All eleven projects target `net10.0` with nullable reference types and implicit usings enabled. Keep zero project-to-project references during M0. Restore the solution, build Debug and Release, and verify MSTest discovery and execution. Report warnings, errors, and the files created or modified.
