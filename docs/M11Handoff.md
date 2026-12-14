# M11 cross-platform engineering handoff

**Planning record only. M11 has not begun.** The supported qualification effort remains Windows-first. No Linux or macOS result can be inferred from compiling portable assemblies or running headless tests.

- Preserve the Avalonia control stack, software rendering boundary, certified Skia replay, binary64 source geometry and physical-pixel conversion policy. Keep `src/PD.Platform.Linux` and `src/PD.Platform.MacOS` reserved until separately authorized.
- Review executable composition in AvaloniaProgram and CSharpProjectScaffold, Windows-only build and run targets, installer tooling, runtime identifiers and native assets. The shipped rendering package currently brings Win32 native packages. Plan platform-specific packaging and license review before introducing any dependencies.
- Carry forward [M8](M8Qualification.md) and [M9](M9Qualification.md) native acceptance, historical compatibility and [M10 performance](M10Performance.md). Obtain actual native environments before qualifying display scaling, text shaping, pointer capture, keyboard layouts, IME, screen readers, clipboard, file selection, ownership and lifetime.
- Start from the recorded package hashes and independent consumer tests. Check clean restore, both source styles, SDK and generated application startup, distribution notices, permissions, case-sensitive resource paths and settings migration on each authorized target. Keep platform qualification and beta decisions separate.

The owner decides scope, native targets, platform policy and dependencies before implementation.
