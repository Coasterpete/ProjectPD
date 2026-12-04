# M6 Phase B runtime and authoring

## Properties and application models

Effective precedence is animation, validated binding, authored local value, style, theme, inheritance, and registered default. `SetValue` and `ClearValue` edit local provenance. `PropertyValueInspection` exposes that provenance separately from bound and animated values. `BindingSource<T>.Select` observes replacement of intermediate objects through typed accessors. Explicit source and target updates use the returned `BindingHandle`. CLR notifications can originate from a worker, and the dispatcher coalesces their refreshes. Model getters run during binding evaluation on the dispatcher. A model setter owns its own transaction and must leave its state unchanged when it rejects a value or throws. [Property and binding APIs](../src/PD.Core/Bindings.cs) · [Editor entry points](../src/PD.Core/PropertyBindings.cs)

Numeric and text drafts are distinct from model values. An unchanged formatted numeric value retains its exact bits and bypasses the model setter. A bound slider previews a pointer gesture and submits at its accepted boundary. A failed observable collection delta retains the accepted projection and reports the failed operation. The next notification reconciles from the source. Item IDs retain selection across moves and compatible replacements. Controls retain projection data across the collection while limiting visible drawing where supported. [Collection adapter](../src/PD.Controls/ObservableItems.cs)

## Commands, animation, and windows

`IControlCommand` remains the control command contract. `ControlCommands.FromCommand` adapts the base .NET interface. The active root considers unhandled shortcuts after editor and popup handling. Registrations use focused, ancestor, window and application scope. Active IME and native system-key processing retain their existing routes. Cancellable activation precedes dispatch. [Command and shortcut APIs](../src/PD.Controls/ApplicationCommands.cs)

`AnimationScheduler` computes progress with a monotonic clock. Temporarily hidden trees resume at the elapsed position. Release exposes the underlying value, and Hold retains its terminal overlay. Playback stops on detachment. Visual transform components apply scale, then rotation, then translation after the existing local transform and before layout placement. Group opacity uses a Skia CPU layer bounded by the device clip. Replay permits at most eight nested backing layers and 128 MiB of concurrent BGRA backing pixels. Zero opacity clips the subtree and unit opacity uses the existing commands. [Scheduler](../src/PD.Core/AnimationScheduler.cs) · [CPU replay](../src/PD.Rendering.Skia/DrawingReplay.cs)

The optional `ApplicationHost` owns its backend connection, dispatcher, window set and scheduler. With last-window shutdown, create and show the destination before closing Welcome. With main-window shutdown, assign the new `MainWindow` before closing the previous one. With explicit shutdown, call `RequestShutdown` when application work ends. An owned modal task completes when native modality is released, including owner or host shutdown. Failure to show the modal propagates from the platform API. Startup and navigation remain developer-owned. [Application host](../src/PD.Controls/ApplicationHost.cs) · [Native owner contract](../src/PD.Platform.Windows/Win32PlatformWindow.Ownership.cs)

## Compatibility and evidence

Project generation uses `.pdproject` v1 and `.pdform` v3 where required. Existing callers retain the original 27-entry `CreateBuiltIn().Search()` catalog. Designer, the built-in codecs and the generators use the expanded application catalog. Generated output uses the existing runtime assemblies in both source styles. [Project format](PdprojectV1.md) · [Version 3 form format](PdformV3.md) · [Tutorial](M5DesignerTutorial.md#author-a-multi-window-project) · [Verification evidence](../artifacts/m6-phase-b/CompletionReport.md)

The qualification addendum records the performance review, Studio source walkthrough, and acceptance checklist. Manual desktop acceptance awaits owner testing. [Phase B qualification](M6PhaseBQualification.md)
