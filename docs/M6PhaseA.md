# M6 Phase A architecture

## Authoring and workspace

Designer shell preferences use a versioned file at `%LOCALAPPDATA%/ProjectPD/Designer/workspace.json`. The shell validates the pane tree and unit settings before installing them and saves the file by replacement on shutdown. Tool panes, toolbar groups, and theme choices are independent of the `.pdform` model. Plot presentation and per-layer visibility and locking stay within their editing sessions. Authored layer order, plots, vector definitions, brushes, and appearances still use the existing resource and transaction types.

The inspector projects compatible descriptor intersections from the active selection. Each write is prepared per target and published as one `DesignEdit.Batch`. An unchanged row keeps its editor and draft when another row changes. Compact rows retain the full property name, effective source, and reset action. Component editors apply changes over each original value so a field left alone retains that target's value. Local presence determines the modified-only view and reset semantics.

Artwork transform guides use the same destination and target calculation as declarative rendering. Forced appearance-state flags stay with the preview instance. Artboard annotations use arranged logical bounds, including the selected GridPanel or parent grid's recorded tracks. Drag target calculations continue to be shared by the preview and committed transaction. Graph and timeline axis labels are generated from a bounded tick sequence independently of certified curve replay.

## Added public APIs

| Type | Addition | Default |
| --- | --- | --- |
| `PD.Controls.NumericUpDown` | `string? DisplayFormat { get; set; }` and `static readonly Property<string?> DisplayFormatProperty` | Null uses round-trip formatting. The supported format letters are R, G, F, and E, with an optional precision up to 17 for G, F, and E. `CultureName` determines entry and display culture. |
| `PD.Controls.NumericUpDown` | `bool IsWheelAdjustmentEnabled { get; set; }` and `static readonly Property<bool> IsWheelAdjustmentEnabledProperty` | False. When enabled, the focused numerical editor consumes a vertical wheel event only if it changes the value. |
| `PD.Controls.NumericUpDown` | `double? FineStep { get; set; }` and `static readonly Property<double?> FineStepProperty` | Null. A positive finite value activates Shift Up/Down and Shift-wheel adjustment, subject to the range, with standard step snapping bypassed. |
| `PD.Platform.WindowChromeHitRole` | `MaximizeButton = 3` | The existing attached property's default is unchanged. |
| `PD.Platform.Windows.WindowsRetainedRendering` | `static IDisposable Attach(IPlatformWindow window, VisualTree tree, CpuRenderer renderer, ColorRgba32 clearColor, InputManager input, bool enableAccessibility)` | The existing overloads attach with accessibility disabled. |

NumericUpDown remembers its displayed string independently of the stored binary64 value. Untouched commit and focus loss leave the stored value and history intact. Actual drafts are parsed and validated before assignment. Designer preferences and formatting never change the invariant v1 and v2 persistence or generation grammars.

## Windows pilots

- **Snap Layout.** The hit test checks resize edges before the opt-in `MaximizeButton` role. The role requires a visible and enabled node in the current presented path, a resizable and enabled custom window, and Windows 11. The nonclient down/up path owns pointer activation for the eligible role. Keyboard activation continues to use the retained Button. The client path remains available to applications without the role or on unsupported Windows versions. [Microsoft Win32 Snap Layout guidance](https://learn.microsoft.com/en-us/windows/apps/desktop/modernize/ui/apply-snap-layout-menu)
- **UI Automation.** The opt-in attachment creates an HWND-hosted fragment provider. The portable control bridge exposes immutable descriptions and invokes the existing validated control operations. The Windows layer publishes stable IDs and clipped screen bounds from accepted retained frames. Cross-thread actions dispatch to the UI thread with a bounded wait, and teardown invalidates the provider data. The initial patterns are Invoke, Toggle, Selection and SelectionItem, RangeValue, and Value for the representative controls. [Microsoft server-side provider guide](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-serversideprovider)
- **IMM32.** The native input attachment owns the composition session and transfers preedit text, clause selections, and the caret to the focused editor. The displayed draft uses the existing shaping and caret mapping. A committed result is applied through one text edit. Cancellation clears transient state. Candidate placement uses the accepted caret geometry in HWND client pixels. The user-configured desktop provides only the US keyboard. Synthetic verification covers draft and history behavior, and real IME desktop qualification remains open. [Microsoft composition messages](https://learn.microsoft.com/en-us/windows/win32/intl/wm-ime-composition)

## Verification and limitations

The [Phase A completion report](../artifacts/m6-phase-a/CompletionReport.md) records the Windows matrix, native and synthetic coverage, desktop screenshots, independent application checks, matched performance measurements, and remaining limitations. [Approved scope](M6PhaseAProposal.md)
