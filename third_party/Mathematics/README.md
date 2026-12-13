# QuantumDynamix.Mathematics

The local feed contains the original MIT [licensed](LICENSE) .NET 10 archive, version `0.1.1-functions.1`. Assembly version is `0.1.0.0`. The [handoff record](https://github.com/Coasterpete/QuantumDynamixLib/blob/34ffcdd2360697f156ecca13cbd78e5b9848fd74/docs/ProjectPDMathematicsHandoff.md) identifies the qualified build by content.

| SHA-256 | File |
| --- | --- |
| `0D20FD780F8312D77FB14EF786EA900F23F0D2A27EA50CA32515583FAEDBF292` | QuantumDynamix.Mathematics.0.1.1-functions.1.nupkg |
| `502F15682FD029171CC9DF4F464BEE2F34BAC3ECCB9C400A469899D1800466B0` | lib/net10.0/QuantumDynamix.Mathematics.dll |

A same-version local rebuild had different archive and DLL hashes. The exact original archive was recovered from a local deleted copy, checked against both handoff hashes and copied unchanged. The separate LICENSE is extracted from that archive. Keep the archive intact. A changed build needs its own approved version.

The root NuGet configuration maps this package ID to this directory. The PD.Geometry build verifies both restored files. If a cache override selects different bytes, use a fresh directory for the current PowerShell session and restore again.

```powershell
$env:NUGET_PACKAGES = Join-Path $PWD ("artifacts/restore-" + [guid]::NewGuid().ToString("N"))
dotnet restore ProjectPD.slnx --force
dotnet build ProjectPD.slnx -c Release --no-restore
```
