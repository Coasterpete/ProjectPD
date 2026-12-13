# ProjectPD

ProjectPD is a Windows-first C# framework for mathematical interfaces and visual authoring. PD Designer uses the open-source MIT Avalonia UI stack and ProjectPD's binary64 graph, timeline, shared-region, and vector controls. Applications are written in readable C#. AXAML is optional and the Designer requires no account, subscription, or activation.

[M8 stabilization and Windows qualification](docs/M8Qualification.md) remains open for owner acceptance.

## Use PD Designer

Open a form or start with the empty Canvas, then drag controls from **Toolbox** onto the artboard. Use **Hierarchy**, **Properties and events**, and **Resources** to author the interface. **Preview** runs an independent realization of the design with interactive controls. The **Generated C#** pane updates when visible. Opening it or copying source generates current code. Create an application with **Code > Create runnable application**, then use **Build Windows x64** and **Run last build** as separate actions.

Use **Preferences > Keyboard shortcuts** to assign, reassign, or exchange Designer keymaps. **Preferences > Interface** lets you adjust interface scale, font size, density, toolbar targets, handle selection radii, and splitter hit width. Both sets of preferences apply during the current session and persist per user.

Open **Resources > Function Library** to browse, preview and save exact mathematical definitions. Assign them to graph series, timeline segments or regions, and supported control transitions. Toolbox includes **Function Picker** for authored applications. Resource Manager searches and exchanges resource libraries.

The Designer reads older `.pdform` versions and reports preserved values with limited Avalonia equivalents in **Output**. Save an older standalone form as a new file. Existing native exports and desktop binaries are preserved at the legacy baseline and in their original output folders. [Designer tutorial](docs/M5DesignerTutorial.md) · [Developer reference](docs/AvaloniaDeveloperReference.md) · [Migration architecture](docs/AvaloniaArchitecture.md)

## Build and test

Use the .NET 10 SDK or later on Windows. Restore QuantumDynamix.Mathematics `0.1.1-functions.1` from the approved local feed or a cache seeded from that feed. [Mathematics handoff](https://github.com/Coasterpete/QuantumDynamixLib/blob/34ffcdd2360697f156ecca13cbd78e5b9848fd74/docs/ProjectPDMathematicsHandoff.md)

```powershell
dotnet build ProjectPD.slnx -c Release
dotnet test tests/PD.Tests/PD.Tests.csproj -c Release

dotnet publish src/PD.Designer.App/PD.Designer.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/M8-Avalonia/publish/win-x64
```

Launch `artifacts/M8-Avalonia/publish/win-x64/PD.Designer.App.exe` with the Windows x64 .NET 10 runtime. Build and publish outputs use `artifacts/` so they remain separate from the legacy `src/*/bin` outputs.

[Curve Review sample](samples/PD.Samples.CurveReview/README.md) · [Release verification and owner checklist](docs/M8AvaloniaVerification.md) · [Roadmap](ROADMAP.md) · [Native symbol maintenance](tools/NativeSymbolStorage/README.md)

## Solution

| Project | Responsibility |
| --- | --- |
| `PD.Geometry` | Binary64 splines, paths, functions and shared geometry |
| `PD.Rendering` and `PD.Rendering.Skia` | Portable drawing commands and certified Skia replay |
| `PD.Controls` | ProjectPD mathematical and specialized controls for Avalonia |
| `PD.Themes` | Avalonia-based Designer appearance |
| `PD.Designer` | Authoring model, registry, realization, transactions, and artboard |
| `PD.Serialization` | Document codecs and deterministic C# export |
| `PD.Designer.App` | Windows desktop Designer, file lifecycle, and build commands |
| `PD.Samples.CurveReview` | Code-only runtime example with authored graph, timeline, and vector artwork |
| `PD.Tests` | MSTest, CPU fidelity fixtures, Avalonia headless tests, and generated application verification |

The annotated `pd-native-final` tag preserves M7 and the original native framework, applications, screenshots, and tests. Windows is the qualified build target for this migration. Native desktop acceptance and other platforms require their own verification.
