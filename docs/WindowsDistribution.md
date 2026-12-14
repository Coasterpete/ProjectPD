# PDV Studio for Windows

The local 0.10.0-alpha.1 builds are unsigned owner-evaluation candidates. The [qualification report](M10Qualification.md) lists outstanding checks. All download files are under `artifacts\M10\release\downloads`. Check the SHA-256 in `SHA256SUMS` before use. Only use packages from a trusted source. A checksum alongside a file detects accidental changes and does not establish the publisher.

| Edition | Installation and launch |
| --- | --- |
| MSI | Choose win-x64 for 64-bit Windows or win-x86 for a 32-bit process. Run the MSI with administrator approval. In the feature tree select PDV Studio to choose its folder. Enable **Desktop shortcut** if desired. Start from **PDV Studio** in Start or run `PDV.Studio.exe`. |
| Portable ZIP | Extract the entire archive to a new folder. Run `PDV.Studio.exe` there. Both portable and installed editions include .NET 10. No SDK is needed for design and export. |
| Developer ZIP | Extract as above. Install the matching architecture of the .NET 10 runtime first. A .NET 10 SDK is needed to compile generated projects in any edition. |
| ProjectPD SDK | Follow [SDK setup](SDK.md). This is a separate archive for developers. |

**Settings and projects.** Keep projects and generated source outside the installation tree. All Windows editions use `%LOCALAPPDATA%\ProjectPD\Designer` for preferences, themes and keyboard assignments. Portable describes deployment. Preferences still follow the Windows user. Back up important files before evaluation.

**Upgrade.** Close Studio before setup. Run an MSI with a higher three-field installer version. Keep the same destination and confirm feature choices. The Windows Installer major upgrade uses a shared upgrade code and schedules removal of the older package inside the installation transaction. Uninstall before switching architectures at the same version. For ZIPs extract to a fresh location so old assemblies cannot linger.

**Uninstall.** Use Windows Settings → Apps → Installed apps → PDV Studio → Uninstall. The package owns application files, setup markers and shortcuts. It contains no project or preference cleanup action. For a ZIP retire the extracted files only after confirming no personal data is stored there. Native lifecycle acceptance remains pending.

## Reproduce the release

From the repository root, use the .NET 10 SDK, PowerShell 7.4 or later, NuGet.org access and a new output path. WiX is build-time only. Application builds do not require WiX. The SDK and UI extension are pinned to 5.0.2 (MS-RL). The optional verification CLI must match.

```powershell
pwsh -File tools/Distribution/Build.ps1 -Output artifacts/M10/fresh
dotnet tool install wix --version 5.0.2 --tool-path artifacts/M10/wix --allow-roll-forward
pwsh -File tools/Distribution/Verify.ps1 -Output artifacts/M10/fresh
```

The pipeline stages standalone and framework-dependent folders, a local package source, SDK examples and XML, separates managed symbols, builds two embedded-cabinet MSIs and writes SHA-256 inventories. Each installer has an isolated intermediate directory and a forced rebuild. Verify decompiles each MSI, compares every payload file against its extracted portable counterpart, checks setup metadata and PE architectures, and starts each ZIP edition hidden. Host tracing verifies the local CoreCLR path. Verification does not install software. See [Measure.ps1](../tools/Distribution/Measure.ps1) for an optional comparison with an existing baseline.

Use `-SdkOnly` or `-WindowsOnly` to build one family. `-InstallerOnly` requires both self-contained folders in a staging area with no existing MSIs. Preserve signed or previously qualified assets separately. Set PdSdkVersion, PdStudioVersion and PdInstallerVersion in Directory.Build.props for their respective releases. Update example references and documentation alongside package changes. Never publish changed package contents under a previously used version. Reuse the exact staged SDK for Windows-only revisions. Increment the numeric MSI version for every upgrade candidate. Symbols stay under `symbols` and the shared native symbol policy continues to apply.

## Isolated Windows acceptance

Use a clean disposable Windows environment per architecture with no .NET runtime or SDK. Record OS, DPI and architecture. Keep an independent backup of test inputs.

1. Verify hashes and open the portable build. Confirm the title, icon and menus. Open a disposable project. Change a shortcut, grid spacing and appearance. Close Studio. Compare project hashes and record the profile hashes.
2. Install using a custom directory and the optional shortcut. Verify the Start entry, desktop link, Installed apps metadata, launch, per-user preferences and project state. Check the architecture of the running process.
3. Exercise repair, cancellation, a newer test MSI, downgrade refusal and the opposite architecture at the same version. Check for duplicate entries and orphaned files. Capture verbose Windows Installer logs in the disposable environment.
4. Uninstall. Confirm application files and shortcuts are removed. Compare project, settings and keyboard files with the saved copies. Reinstall without the desktop shortcut. Verify retained settings, editing, Save As, Undo and Redo.
5. Install developer prerequisites separately. Check the developer ZIP and package-consuming examples with an empty cache. Build a generated application outside the checkout and run it on the runtime-free test image.
