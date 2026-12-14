# Proposed GitHub prerelease

**Title** PDV Studio 0.10.0-alpha.1 for Windows · ProjectPD SDK preview

**Proposed tag** `pdv-studio-v0.10.0-alpha.1`

**Status** Local draft for owner review. No tag, release, push or publication has been made. Do not distribute until the owner reviews the remaining gates and terms.

## Description

Design Windows desktop applications visually, inspect the generated C# and build independently. This alpha adds a dockable application navigator, reusable component exchange, typed instance settings, optional graph and timeline creation, a live telemetry control and a package-based runtime SDK.

Choose the standalone MSI for setup or the portable ZIP for an extracted folder. Both include .NET 10. The developer ZIP uses the installed runtime. Use the SDK ZIP for NuGet packages, XML documentation, notices and sample applications. The SDK requires a .NET 10 SDK and NuGet.org access for development. Standard Avalonia exports do not require ProjectPD.

| Candidate assets | Purpose |
| --- | --- |
| `PDV-Studio-0.10.0-alpha.1-win-x64.msi`, `PDV-Studio-0.10.0-alpha.1-win-x86.msi` | Graphical setup |
| `PDV-Studio-0.10.0-alpha.1-win-x64-portable.zip`, `PDV-Studio-0.10.0-alpha.1-win-x86-portable.zip` | Standalone folders |
| `PDV-Studio-0.10.0-alpha.1-win-x64-developer.zip`, `PDV-Studio-0.10.0-alpha.1-win-x86-developer.zip` | Framework-dependent builds |
| `ProjectPD-SDK-0.10.0-preview.1.zip` | Runtime SDK with unchanged QuantumDynamix.Mathematics 0.1.1-functions.1 |
| `SHA256SUMS` | SHA-256 of all seven downloads |

**Known limitations.** Unsigned evaluation builds. Isolated setup, upgrade, repair, uninstall, clean Windows and graphical acceptance remain pending. Use copies of important projects. M9 readers reject numeric instance overrides. Libraries import as local definitions. Telemetry uses ordered samples and linear axes. Full-width recordings, large design changes and memory use need further profiling. One x86 allocation check failed intermittently. See [qualification](M10Qualification.md), [installation](WindowsDistribution.md), [SDK](SDK.md) and [owner checklist](DesignerUserGuide.md#acceptance-checklist).

## Owner release preparation

Review the unsigned candidates locally, qualify the lifecycle, resolve release rights for ProjectPD and branding, and decide signing and version policy. A changed SDK package requires a new version. If signing changes a file, regenerate and verify the matching inventory. Keep debug symbols and test workspaces private. No artwork or screenshot has been created for this draft.
