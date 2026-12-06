# Native symbol maintenance

Both repositories filter the Windows SkiaSharp and HarfBuzzSharp native PDBs from normal build and publish outputs and generated dependency manifests. Package references, native DLLs, notices, and managed C# symbol settings follow the existing project and SDK rules.

## Debugging and explicit symbol copies

Use the indexed store `C:\DEV1\NativeSymbols`. For example, set WinDbg's symbol path with `.sympath+ srv*C:\DEV1\NativeSymbols`. Use `symchk <DLL-without-adjacent-PDB> /s "srv*C:\DEV1\NativeSymbols" /v` to verify that the indexed PDB resolves and matches. The key is the PDB basename, GUID, and age. A different package version or architecture may use the same basename.

Use `-p:CopyVendorNativeDebugSymbols=true` only for an output that needs local vendor PDBs. Give that build a fresh `--artifacts-path`, or give a publish-only invocation a fresh publish directory. The opt-in checks refuse to overwrite an existing vendor PDB or request an output link to a package file.

## Measure and review

Run from the ProjectPD checkout with Windows Python 3.12 or later and Git. Use the actual NuGet global-packages directory from `dotnet nuget locals global-packages --list`. The report directory must already exist. Use a fresh directory for each snapshot.

```powershell
$tools = 'C:\DEV1\ProjectPD\tools\NativeSymbolStorage'
$store = 'C:\DEV1\NativeSymbols'
$cache = 'C:\Users\coast\.nuget\packages'
$report = 'C:\DEV1\ProjectPD\artifacts\symbol-audit-new'
New-Item -ItemType Directory -Path $report
$repos = '--repo', 'C:\DEV1\ProjectPD', '--repo', 'C:\DEV1\QuantumDynamixLib'

python -B "$tools\measure_storage.py" @repos --nuget-cache $cache --symbol-store $store --output $report
$manifest = Join-Path $report 'cleanup-manifest.json'
Get-FileHash -LiteralPath $manifest -Algorithm SHA256
python -B "$tools\remove_native_symbol_copies.py" @repos --manifest $manifest --symbol-store $store --deduplicate-runtime
```

`storage-inventory.csv` reports logical bytes by directory. `symbol-audit.json` also counts each distinct Windows file ID once across the selected checkouts and store. Distinct-file bytes use file lengths. Use the actual free-space measurement to account for filesystem allocation and other concurrent disk activity. Pass `--exclude` for a known audit fixture directory when comparing snapshots with the same scope.

The manifest separately lists removals and vendor PDB paths that local `.deps.json` files reference. A matching NuGet copy alone does not make those launch paths disposable. Review both lists and record the approved manifest SHA-256.

## Apply and recover

Stop builds, publishes, and debugging sessions that use the listed outputs during maintenance. Seed the store from the reviewed manifest, including separate physical anchors for legacy paths. The preparation tool verifies the SHA-256 of the extracted PDB and the same member in its original NuGet archive, confirms the DLL's CodeView identity, and stages independent files before adding them to the store.

```powershell
python -B "$tools\prepare_symbol_store.py" --manifest $manifest --manifest-sha256 $approvedHash --nuget-cache $cache --symbol-store $store --legacy-anchors
python -B "$tools\remove_native_symbol_copies.py" @repos --manifest $manifest --symbol-store $store --deduplicate-runtime
python -B "$tools\remove_native_symbol_copies.py" @repos --manifest $manifest --symbol-store $store --deduplicate-runtime --apply --manifest-sha256 $approvedHash
```

Omit `--deduplicate-runtime` to leave all runtime-referenced paths alone. The apply command verifies the complete plan before any replacement, stages each new link on the same volume, and atomically replaces one directory entry at a time. An interrupted run can be retried with the exact same manifest and hash. The script verifies completed links and skips completed removals. Keep the reviewed manifest and run log. If an individual path needs an independent file again, copy its canonical PDB to a temporary sibling and atomically replace the destination directory entry. Copying over the existing link would overwrite every link to that anchor.

Keep canonical symbols independent of both legacy anchors and NuGet files. Keep historical dependency manifests and binaries with their matching launch paths. When adopting another package version, add and verify its new symbol identities while retaining the versions still used by preserved binaries.
