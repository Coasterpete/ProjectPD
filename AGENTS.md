# ProjectPD — Development Rules

## 1. Project identity and purpose

ProjectPD is a C#/.NET framework for mathematical desktop interfaces and visual authoring built on the MIT Avalonia UI framework. Windows is the first qualification target.

The project provides:

- Desktop windows and general controls through Avalonia.
- Vector-first rendering.
- Portable layout and input through Avalonia.
- Customizable controls and appearances.
- Mathematical vector and graph editing.
- Data binding, commands, and animation.
- Multi-window application development.
- Visual drag-and-drop GUI authoring.
- Deterministic C# generation.

The visual development application is publicly named **PD Designer**.

Retain ProjectPD as the repository and development project name. Preserve existing assembly names, namespaces, and established file-format identifiers.

PD Designer is intended to serve both as a professional visual C# development environment and as a tool for helping the owner learn C#.

## 2. Owner authority

The owner retains final authority over:

- Architecture.
- Public APIs.
- Implementation decisions.
- Development priorities.
- Dependencies.
- Mathematical requirements.
- Interface layouts.
- Visual design.
- Colors and typography.
- Themes and artwork.
- Product identity.
- Application functionality.

Implement only explicitly authorized functionality and infrastructure.

Explain significant architectural decisions before implementation.

Do not independently introduce permanent design decisions, additional project requirements, or unrelated functionality.

Obtain owner approval before making material changes to architecture, dependencies, public contracts, numerical methods, document formats, or milestone scope.

## 3. Development and milestone policy

Organize development into substantial, meaningful functional milestones.

Do not create separate numbered milestones for:

- Individual controls.
- Minor defects.
- Small visual improvements.
- Individual implementation tasks.
- Routine regression corrections.
- Documentation changes.
- Ordinary performance adjustments.

Avoid milestone spam.

Use internal implementation checklists within each approved milestone.

Consolidate related functionality, usability improvements, architecture refinements, and defect corrections.

A milestone should deliver a meaningful capability or coherent improvement to the framework.

Do not artificially fragment related development work into numerous approval stages.

After the owner approves a consolidated architecture and implementation proposal, proceed with the authorized scope without requesting unnecessary intermediate approvals.

Return for approval only when a material architectural, dependency, public API, mathematical, platform, document-format, or scope deviation becomes necessary.

Do not automatically begin the next milestone.

## 4. Efficient development and AI usage

Use computational resources and Codex usage efficiently.

Prioritize:

- Correct implementation.
- Targeted source-level investigation.
- Relevant regression tests.
- Measured performance improvements.
- Clear technical documentation.
- Meaningful completed functionality.

Avoid:

- Repeatedly reviewing unchanged architecture.
- Redundant verification.
- Unnecessary demonstration applications.
- Excessively long implementation reports.
- Repeated full-solution builds without justification.
- Repeated performance benchmarks that provide no additional useful evidence.
- Unnecessary graphical desktop interaction.
- Unrelated refactoring.
- Speculative implementation.

Keep proposals and reports concise without sacrificing technical correctness.

Reference existing architecture documents rather than repeatedly reproducing their entire contents.

Do not reduce implementation quality merely to conserve usage.

## 5. Manual desktop testing

The owner is responsible for ordinary manual graphical desktop testing.

Do not use Computer Use, automated mouse movements, graphical desktop interaction, screen capture, or repeated foreground-window recovery unless the owner explicitly authorizes it.

The owner may provide:

- Screenshots.
- Screen recordings.
- Reproduction steps.
- Error messages.
- Usability feedback.
- Visual design references.

Use these materials to investigate reproducible issues.

Provide concise manual acceptance checklists when appropriate.

Report manual desktop verification as pending when it has not been performed.

Do not claim successful graphical behavior solely from automated tests or programmatically generated fixtures.

Automated code-level tests, native integration tests, and offscreen rendering verification remain permitted within the approved scope.

## 6. Avalonia foundation

Use the approved open-source MIT Avalonia packages for windowing, layout, input, general controls, binding, styling, and presentation. Keep WPF, WinForms, MAUI, and unapproved UI frameworks out of the dependency graph.

Keep PD Designer usable without commercial tools, accounts, license activation, trials, or mandatory AXAML. Keep ProjectPD's mathematical controls, document model, and generation independent of commercial authoring tools.

Evaluate licenses and obtain approval where necessary before incorporating third-party implementations. Preserve the retired native framework at the annotated `pd-native-final` tag.

## 7. Dependencies

Preserve existing approved dependency versions.

Add or upgrade NuGet packages only when necessary for authorized work.

Before introducing a dependency, explain:

- Its purpose.
- Its license.
- Platform compatibility.
- Deployment implications.
- Maintenance requirements.
- Relevant alternatives.

Do not introduce unnecessary dependencies.

Preserve the pinned QuantumDynamix.Mathematics package and its established provenance unless the owner explicitly approves an update.

Do not modify QuantumDynamixLib as part of ProjectPD development without separate authorization.

## 8. Platform architecture

ProjectPD is Windows-first and cross-platform by design.

Select the Avalonia Windows backend at executable composition roots. Keep operating-system APIs and native handles out of portable ProjectPD libraries.

Keep platform-independent assemblies free of Windows-specific dependencies.

Design windowing, input, clipboard, display scaling, cursors, accessibility semantics, and system integration around portable contracts.

Keep rendering backend selection independent of platform selection.

Preserve the reserved directories:

- `src/PD.Platform.Linux/`
- `src/PD.Platform.MacOS/`

Linux and macOS implementation remains deferred until explicitly approved and suitable testing environments are available.

Do not install additional operating systems, WSL distributions, virtual machines, language packs, keyboard layouts, or system components without authorization.

Do not modify the owner's operating-system configuration without authorization.

Distinguish compilation, synthetic verification, virtual-machine testing, and genuine native platform qualification.

Never claim support for an operating system or architecture that has not been appropriately verified.

## 9. Rendering architecture

Preserve the existing vector-first rendering architecture.

Maintain clear separation between:

- Authoritative mathematical geometry.
- Portable drawing commands.
- Retained visual snapshots.
- Renderer-specific conversion.
- Rasterization.
- Native presentation.

Avalonia software rendering and ProjectPD's certified Skia replay bridge are the approved baseline. Preserve the supported Avalonia rendering boundary for future backend qualification.

Do not replace the renderer or introduce GPU acceleration, Vulkan, DirectX, Metal, OpenGL, or a rendering hardware interface without explicit approval.

Preserve on-demand rendering.

Idle applications must not continuously redraw without a legitimate reason.

Maintain immutable published snapshots, coherent resource ownership, clipping, transformation behavior, and presented-frame-consistent input targeting.

Preserve deterministic cleanup of managed and native rendering resources.

## 10. Mathematical precision and geometry

ProjectPD is a mathematically oriented, vector-first GUI framework.

Preserve binary64 numerical precision throughout authoritative geometry, layout, editing, graph definitions, and mathematical resources.

Maintain the established 0.25 physical-pixel geometry conversion policy.

Preserve original mathematical definitions, including applicable:

- Bézier control points.
- Rational weights.
- B-spline knots and degree.
- NURBS definitions.
- Catmull–Rom definitions.
- Circular and elliptical geometry.
- Parameterization.
- Closure and periodicity.
- Continuity.
- Scalar functions.
- Mathematical easing functions.
- Graph and timeline definitions.

Do not permanently replace authoritative mathematical curves with sampled polylines.

Adaptive approximation belongs to rendering and explicitly approved geometric operations.

Preserve the distinction between stored numerical values, displayed numerical formatting, and temporary editing drafts.

Opening, inspecting, focusing, or leaving an unchanged editor must not alter its stored numerical value.

Do not silently reduce precision, round authored values, or modify mathematical definitions to improve visual appearance or performance.

## 11. Designer architecture

PD Designer must realize the same Avalonia controls and ProjectPD mathematical controls that generated applications use.

Do not create a separate incompatible designer-only control or layout system.

Maintain the authored design document as the authoritative source of interface definitions.

Preserve the distinction between:

- Authored documents.
- Design-time realization.
- Interactive preview.
- Runtime application behavior.
- Editor preferences.
- Generated source code.
- Handwritten application code.

Designer-only decorations, selection handles, placement guides, rulers, placeholders, and diagnostics must not unintentionally enter generated application content.

Keep design-time interactions independent of runtime application callbacks.

Do not load or execute arbitrary application assemblies, handwritten getters, commands, converters, or event handlers merely to display an authored document.

Preserve validated editing transactions, Undo/Redo, and recoverable failure handling.

## 12. Visual authoring and usability

PD Designer should provide an intuitive, practical graphical authoring experience.

New forms should provide an appropriate freeform design surface by default.

Support multiple independently placed controls without requiring unnecessary manual container setup.

Preserve existing authored layouts when opening older documents.

Maintain appropriate behavior for:

- Drag-and-drop placement.
- Direct mouse movement.
- Single and multiple selection.
- Marquee selection.
- Group movement.
- Resizing.
- Alignment.
- Duplication.
- Snapping.
- Layer ordering.
- Layout-aware placement.
- Specialized control slots.
- Undo and Redo.

Keep managed layout containers consistent with their runtime layout semantics.

Do not implement arbitrary positioning that silently contradicts the selected layout container.

Provide helpful design-time placeholders for controls requiring data or configuration.

Do not advertise a control as fully supported by Designer until its supported authoring lifecycle includes validation, editing, preview, persistence, and C# generation.

Prioritize actual owner usability over merely passing diagnostic demonstrations.

## 13. Appearance, themes, and typography

The owner retains creative authority over permanent visual design.

PD Designer should support a professional, customizable desktop editor appearance.

Provide a cohesive dark reference appearance while retaining light mode and theme customization.

Keep the Designer application's own appearance independent of authored application themes.

Avoid hardcoding unnecessary colors, fonts, spacing, control shapes, or other visual treatments.

Use existing theme, resource, typography, vector, and appearance infrastructure.

Preserve the ability to customize:

- Control backgrounds and foregrounds.
- Borders and outlines.
- Typography.
- Vector icons.
- Colors and gradients.
- Interaction-state appearances.
- Focus indicators.
- Scrollbars.
- Window chrome.
- Workspace presentation.

Custom font importing, embedded fonts, advanced typography, and related vector capabilities may be implemented within approved milestone scopes.

Respect font and asset licensing requirements.

Do not establish permanent branding or application artwork without owner approval.

Do not assume that a particular reference appearance is the only acceptable visual style.

## 14. Application development infrastructure

Preserve portable application infrastructure, including:

- Typed property systems.
- Data binding.
- Observable collections.
- Commands.
- Keyboard shortcuts.
- Animation.
- Application lifetime management.
- Window ownership.
- Modal dialogs.
- Shared resources.
- Multi-window application projects.

Maintain predictable property precedence and authored-value provenance.

Preserve the separation between committed model values, bound values, temporary animation values, and editing drafts.

Invalid or unchanged editor drafts must not unintentionally modify application models.

Maintain deterministic subscription ownership and disposal.

Do not execute commands more than once for a single accepted activation.

Keep low-level framework composition APIs available alongside higher-level application services.

Do not force developers to adopt a particular application architecture or mandatory view-model base class.

## 15. Document formats and compatibility

Preserve existing supported ProjectPD document formats and their compatibility guarantees.

Maintain:

- `.pdform` v7 and the legacy v1–v6 formats.
- `.pdproject` application projects.
- Stable document and element identities.
- Shared resource identities.
- Explicit null values.
- Explicit default values.
- Mathematical definitions.
- Resource references.
- Authored events, bindings, commands, and transitions.

Use the lowest compatible format version for automatic codec writes. Designer saves Avalonia forms as v7. Require a distinct file for edited standalone legacy forms and preserve a backup before an approved in-place legacy project upgrade.

Do not rewrite existing documents merely because they are opened.

Do not silently discard unsupported data.

Require explicit approval for material document-format changes.

Validate documents, paths, ownership relationships, resource references, and containment before publication.

Preserve safe file replacement, recovery, and conflict detection.

Never silently overwrite externally modified or developer-owned files.

## 16. Generated C# and handwritten code ownership

PD Designer generates GUI construction and approved runtime connection code.

The developer owns application functionality.

Preserve deterministic C# generation through actual public ProjectPD APIs.

Maintain supported Readable and FullyQualified source styles.

Generated application interfaces should remain understandable and usable independently of PD Designer.

Runtime applications must not require authoring or serialization assemblies merely to display generated interfaces.

Preserve strict ownership boundaries between generated and handwritten files.

Never overwrite developer-owned:

- `Program.cs`
- Handwritten partial classes.
- Application models.
- Event-handler implementations.
- Command implementations.
- Existing project files.
- Application-specific functionality.

Create scaffolding only through approved create-new behavior.

Regeneration must preserve handwritten source.

Build and Run remain explicit developer actions.

## 17. C# learning objective

PD Designer is intended to help the owner learn C# through practical application development.

Prioritize understandable generated source and clear public APIs.

Provide concise explanations of how visual authoring operations correspond to:

- Classes.
- Objects.
- Constructors.
- Properties.
- Methods.
- Events.
- Delegates.
- Interfaces.
- Generics.
- Collections.
- Data binding.
- Commands.
- Resource ownership.
- Application lifecycles.

Where approved, improve navigation between authored controls and their generated declarations.

Provide understandable event-handler signatures, API documentation, and practical learning examples.

Do not unnecessarily conceal application behavior behind generated abstractions.

For the owner's application development, act primarily as a tutor and reviewer rather than automatically implementing entire applications.

Explain errors and relevant C# concepts.

Use small examples and guided exercises where appropriate.

Allow the owner to write and understand their own application functionality.

## 18. Application project boundaries

ProjectPD is general-purpose framework infrastructure.

Intended applications include QUANTUM DYNAMIX and SOUNDWAVE#.

Do not implement their application-specific functionality within ProjectPD.

Do not modify the owner's existing application projects without separate authorization.

Keep coaster simulation, vehicle physics, audio processing, digital audio workstation behavior, and other application-domain functionality outside ProjectPD.

The owner remains responsible for application identity, interface design, functionality, and product decisions.

Neutral demonstration applications may be created when necessary for approved framework verification.

Avoid unnecessary new demonstrations when existing samples can exercise the required capabilities.

## 19. Performance and reliability

Measure performance before claiming improvements.

Use comparable workloads, configurations, architectures, and environments.

Distinguish:

- Initial realization.
- Incremental editing.
- Layout.
- Property inspection.
- Drawing-command preparation.
- Rasterization.
- Native presentation.
- Input latency.
- Resource updates.
- Managed allocations.
- Native resource usage.

Retain full realization as the correctness reference and fallback where applicable.

Preserve staged validation, transactional publication, immutable snapshots, rollback, and resource ownership.

Investigate measured bottlenecks before introducing broad optimizations.

Do not weaken mathematical fidelity, validation, safety, or compatibility to improve benchmark results.

Report measured regressions and limitations accurately.

Avoid claiming general performance improvements from isolated or insufficiently controlled measurements.

## 20. Verification policy

Use targeted automated tests during ordinary implementation and defect correction.

Run the complete approved regression matrix at meaningful milestone completion or when substantial architectural changes justify it.

Preserve applicable regression identities and their assertions. Retired native framework tests remain available at `pd-native-final`. Document replacement coverage for migrated authoring and runtime paths and record any missing coverage.

Do not remove, weaken, skip, or replace failing assertions merely to report success.

Preserve the established original diagnostic frame hashes unless an approved rendering change explicitly requires revision.

Maintain Windows Debug and Release verification for supported x64 and x86 configurations.

Report:

- Passing tests.
- Failed tests.
- Skipped tests.
- Build warnings.
- Build errors.
- Intermittent failures.
- Unverified functionality.
- Platform limitations.

Distinguish automated verification from manual owner testing.

Do not claim that passing regression tests establishes complete usability, accessibility, international input support, or native desktop qualification.

Avoid repeating the full regression matrix for every minor source change.

## 21. Accessibility and international input

Preserve accessibility semantics and keyboard navigation through Avalonia. Windows UI Automation and international input require native qualification on the migrated build.

Keep native accessibility and input implementation details within the appropriate platform boundaries.

Do not claim comprehensive screen-reader compatibility without appropriate verification.

Do not claim real IME support solely from synthetic composition tests.

Preserve Unicode handling, grapheme boundaries, bidirectional text, validated numerical input, and normal control behavior.

Keep genuine mixed-DPI, native accessibility, Snap Layout, international input, and unsupported platform qualification accurately documented.

## 22. Repository and checkout policy

Use the original ProjectPD checkout:

`C:\DEV1\ProjectPD`

Repository:

`https://github.com/Coasterpete/ProjectPD`

Preserve existing files and directories.

Keep changes within the approved development scope.

Do not create additional worktrees, branches, repositories, or alternative permanent checkouts without explicit approval.

Do not commit changes, push to GitHub, publish packages, create releases, or distribute binaries without explicit owner authorization.

Temporary build and verification artifacts may use appropriate ignored artifact directories.

### Build output and symbol retention

- Keep the repository's native symbol policy in `Directory.Build.targets`. Ordinary builds and publishes exclude the approved vendor native PDBs from copy lists and generated dependency manifests. Preserve the native DLLs, managed C# symbols, and package versions, notices, and provenance.
- Retain one independently verified debugger copy per PDB name, CodeView GUID, and age in `C:\DEV1\NativeSymbols`. Preserve legacy symbol paths required by retained outputs. Use separate same-volume hard-link anchors for those paths and never overwrite shared file contents in place.
- Use a fresh, isolated output directory for `CopyVendorNativeDebugSymbols=true`. Keep benchmark evidence, launchable historical outputs, local feeds, and approved verification records. Reuse representative build outputs when verifying changes.
- Measure storage before cleanup and review an exact path-and-hash manifest. Verify the manifest and retained copies again before applying it. Follow the [native symbol maintenance guide](tools/NativeSymbolStorage/README.md).

Do not overwrite the owner's unrelated work.

Review the working-tree state before beginning substantial changes.

## 23. Documentation and reporting

Keep README.md, ROADMAP.md, the Designer tutorial, and applicable architecture documents synchronized with implemented functionality.

Document:

- Significant architectural decisions.
- Public API changes.
- Dependency changes.
- Mathematical requirements.
- Document-format changes.
- Compatibility implications.
- Verified behavior.
- Known limitations.

Use one consolidated completion report for each meaningful milestone.

For ordinary defect corrections, provide a concise summary of the issue, the correction, relevant verification, and manual testing instructions.

Avoid generating separate milestone reports for trivial implementation details.

Provide executable paths and practical launch instructions when useful.

Do not fabricate results, measurements, screenshots, or verification evidence.

## 24. Roadmap and completion

Follow the approved ROADMAP.md.

Development remains Windows-first until the owner approves additional platform implementation.

Consolidate related work into meaningful development phases.

Do not advance automatically to the next milestone.

At milestone completion:

- Summarize implemented capabilities.
- Identify material architectural or public API changes.
- Report relevant regression results.
- Report performance findings where applicable.
- Identify remaining limitations.
- Provide any necessary owner testing instructions.
- Stop for owner review.

The purpose of ProjectPD is to provide a reliable, independent, customizable C# GUI framework and visual development environment that enables its owner to create original applications, retain creative control, and learn C# through practical development.

Development should prioritize meaningful functionality, technical correctness, usability, maintainability, and efficient use of resources.
