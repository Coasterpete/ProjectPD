<p align="center">
  <img src="assets/branding/PDV_STUDIO_LOGO1.png" width="132" alt="PDV Studio logo">
</p>

# PDV Studio

**PDV Studio** is a visual C# development environment for Windows desktop applications. Arrange controls, edit mathematical graphics and inspect the C# that builds your interface. **ProjectPD** is the underlying SDK, architecture and repository.

[User guide](docs/DesignerUserGuide.md) · [Tutorial](docs/M5DesignerTutorial.md) · [Build and test](#build-and-test) · [Architecture](docs/AvaloniaArchitecture.md) · [Roadmap](ROADMAP.md)

**[M10 Windows prerelease candidate](docs/M10Qualification.md)** · [Install Studio](docs/WindowsDistribution.md) · [Use the runtime SDK](docs/SDK.md) · [Exchange components](docs/ComponentLibraries.md) · [Plot live data](docs/EngineeringPlots.md)

The local alpha is for owner evaluation. M8 and M9 native acceptance, installer lifecycle and clean-machine checks remain open.

## Use PDV Studio

Start with a blank Canvas or open a `.pdform`. Drag a TextBox from **Toolbox**, change its text in **Inspector**, then open **Generated C#** to see the corresponding property assignment. Switch to **Preview** to try the controls in a separate realization of the form.

| Workspace | What you can do |
| --- | --- |
| Artboard and Hierarchy | Search nested groups, lock or hide branches, drag to reparent, move, resize, align and duplicate selections. Use **Insert into…** or **Move to parent or slot…** to choose a compatible destination. Canvas supports free placement, StackPanel orders children and GridPanel uses cells. |
| Inspector | Search properties and events, check where values come from and edit sizes, margins, grid tracks, fonts, colors and gradients graphically. |
| Resources | Create and assign local resources, search or exchange libraries and share resources and their dependencies across forms. Apply or cancel editor drafts separately from the assignment. |
| Application projects | Open [Structure](docs/DesignerUserGuide.md#application-structure) to connect windows and dialogs, navigate pages, place reusable components and inspect dependencies. Undo and Redo span design, structure and library edits. |

### Mathematical authoring

- **Graph** lets you edit series and control points, inspect coordinates and assign functions.
- **Timeline** lets you edit channels, keys and interpolation, including frame-based snapping.
- **Vector** supports Bézier, rational, B-spline, NURBS and Catmull–Rom paths. Drag control points or inspect detailed definitions such as knots and rational weights.
- **Function Library** lets you preview and edit parameterized functions for graphs, timelines and transitions. Add a **Function Picker** to expose selection in an application.

ProjectPD keeps the authoritative geometry in **binary64** (`double`). Drawing a curve at a particular zoom preserves the original mathematical definition. Explore the [Curve Review sample](samples/PD.Samples.CurveReview/README.md) or follow the [editor guide](docs/DesignerUserGuide.md#docked-editors).

### Make the workspace your own

Open **Preferences > All preferences** to search settings. Choose **Dark**, **Light** or **Low Contrast Dark**, preview individual [Studio colors](docs/DesignerUserGuide.md#studio-colors), adjust interface scale and hit targets, or customize and exchange keyboard shortcuts. Studio appearance stays separate from the application's theme.

The artboard, Graph, Timeline and Vector editors share [grid and snapping tools](docs/DesignerUserGuide.md#grids-and-precise-editing). Share a grid appearance or customize each workspace. Set independent snap intervals and attraction distance, hide the grid while keeping snapping active, or hold Shift to bypass snapping during supported gestures.

## From a form to an application

1. Save the design. Choose **Readable** or **Fully qualified** source and inspect **Generated C#**. Studio generates deterministic, plain C# without requiring AXAML.
2. Use **Code > Create runnable application…** in an empty folder. Keep application logic in your handwritten partial classes and event handlers.
3. After design changes, save and choose **Export generated C#…**. Check the destination. Regeneration protects handwritten files and detects modified generated output.
4. Choose **Build Windows x64…**, check **Output**, then choose **Run last build**. Run uses the verified disk build. Save, export and rebuild to include further edits.

The Studio host is available for x64 and x86. The in-app Build command targets x64. See [Code and applications](docs/DesignerUserGuide.md#code-and-applications) and the [developer reference](docs/AvaloniaDeveloperReference.md).

## Build and test

### Windows prerequisites

Use PowerShell from the repository root on `development/windows-distribution`. Install the .NET 10 SDK or a newer SDK that can target .NET 10. Framework-dependent builds need a matching .NET 10 runtime, including the x86 runtime for 32-bit Studio. The portable ZIPs and installers include the runtime.

[NuGet.Config](NuGet.Config) selects the [qualified mathematics archive](third_party/Mathematics/README.md) and NuGet.org. The checkout uses its own cache under `artifacts/nuget`. No developer feed or QuantumDynamixLib checkout is needed. Leave `NUGET_PACKAGES` unset to use this cache. The build checks both hashes.

On another Windows computer, clone a repository that contains the M10 commits. This development branch is local until the owner shares it. For a transfer from the development computer, enter the path of the accessible Git repository when prompted.

```powershell
$repository = Read-Host 'Repository path or URL'
git clone --branch development/windows-distribution $repository ProjectPD
Set-Location ProjectPD
dotnet build ProjectPD.slnx -c Release
```

### Build and install locally

From the repository root with PowerShell 7.4 or later, use a fresh output directory. The build creates both Windows architectures and a versioned runtime SDK. Keep existing packages immutable. See the [Windows distribution guide](docs/WindowsDistribution.md) for verification.

```powershell
pwsh -File tools/Distribution/Build.ps1
.\artifacts\M10\release\win-x64\portable\PDV.Studio.exe
```

Use `win-x86` in the path for the 32-bit edition. The **downloads** folder contains installers, portable and framework-dependent ZIPs, the SDK archive and SHA256SUMS. A plain `dotnet build` still produces PD.Designer.App.

### Developer checks

```powershell
dotnet build ProjectPD.slnx -c Release
dotnet test tests/PD.Tests -c Release -r win-x64 --artifacts-path artifacts/M10/build/x64 --filter 'TestCategory!=GeneratedIntegration'
dotnet test tests/PD.Tests -c Release -r win-x64 --artifacts-path artifacts/M10/build/x64 --no-build --filter 'TestCategory=GeneratedIntegration'
```

Run the regular test command first to build the test binaries. For other configurations, change `Release` to `Debug` or replace both occurrences of `x64` in the regular command with `x86`. The separate generated application checks build and run temporary projects on Release x64.

## ProjectPD architecture

The SDK uses managed C# and .NET 10. MIT-licensed Avalonia provides desktop controls, layout and input. ProjectPD adds vector drawing commands, Skia replay and mathematical controls backed by QuantumDynamix.Mathematics. Studio and generated applications use the same control implementations. No commercial designer, account or activation is required.

[Geometry](src/PD.Geometry) · [Rendering](src/PD.Rendering) · [Controls](src/PD.Controls) · [Authoring](src/PD.Designer) · [Persistence and C# generation](src/PD.Serialization) · [Studio](src/PD.Designer.App)

## Development status

**M8 — Avalonia stabilization and Windows qualification.** The latest completed run in each Windows configuration passed 189 tests (Debug and Release, x64 and x86). All three Release x64 generated application checks passed. A Debug x86 run failed the zero-allocation assertion before the same binaries passed on rerun. The intermittent measurement and large-form edit latency remain open. Headless checks and hidden startup do not establish [native desktop acceptance](docs/DesignerUserGuide.md#acceptance-checklist).

Studio saves Avalonia forms as `.pdform` v7. Older v1–v6 documents can contain declarations with limited Avalonia equivalents. Review **Output** and save edited standalone legacy forms to a different file. Historical coverage is incomplete. The `pd-native-final` tag preserves the earlier native implementation. See [coverage reconciliation](docs/M8Qualification.md#coverage-reconciliation).

**M9 — Application Structure and Advanced Window Design** adds the [Structure workspace](docs/DesignerUserGuide.md#application-structure), nested editing, page and component composition, project commands and responsive preview. See the [implementation and qualification record](docs/M9Qualification.md). The [roadmap](ROADMAP.md) retains M11 for separately authorized cross-platform qualification.

**M10 — Windows distribution and SDK.** Studio adds the dockable App pane, typed component overrides, component exchange and optional plot creation. ProjectPD.Controls adds a UI-thread telemetry plot. Read the [qualification report](docs/M10Qualification.md) before using these unsigned builds. The existing screenshots illustrate earlier Studio builds.
