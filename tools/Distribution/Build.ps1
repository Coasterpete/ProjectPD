#Requires -Version 7.4
[CmdletBinding()]
param([string]$Output = 'artifacts/M10/release', [switch]$WindowsOnly, [switch]$SdkOnly, [switch]$InstallerOnly)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
if (!$IsWindows -or ($WindowsOnly -and $SdkOnly)) { throw 'Choose one build mode on Windows.' }
$root = (Resolve-Path "$PSScriptRoot/../..").Path
Set-Location $root
$versions = ([xml](Get-Content Directory.Build.props -Raw)).SelectSingleNode('/Project/PropertyGroup[PdSdkVersion]')
$product = $versions.PdStudioVersion
$version = $versions.PdSdkVersion
$out = [IO.Path]::GetFullPath($Output)
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$root/artifacts/nuget" }
$downloads = "$out/downloads"
$work = "$out/work"
$sdk = "$out/ProjectPD-SDK-$version"
function New-Folder([string]$path) { [void][IO.Directory]::CreateDirectory($path) }
function Write-Checksums([string]$folder) {
    $lines = Get-ChildItem -LiteralPath $folder -File -Recurse | Sort-Object FullName | ForEach-Object {
        $relative = [IO.Path]::GetRelativePath($folder, $_.FullName).Replace('\','/')
        if ($relative -ne 'SHA256SUMS') { "$( (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant() )  $relative" }
    }
    Set-Content -LiteralPath "$folder/SHA256SUMS" -Value $lines -Encoding utf8NoBOM
}
function Write-Zip([string]$folder, [string]$name) {
    [IO.Compression.ZipFile]::CreateFromDirectory($folder,"$downloads/$name.zip",[IO.Compression.CompressionLevel]::Optimal,$false)
}
function Add-Notices([string]$folder) {
    New-Folder "$folder/ThirdParty"
    Copy-Item "$PSScriptRoot/Notices.txt" "$folder/ThirdParty/"
    Copy-Item "$packages/avalonia.angle.windows.natives/2.1.27548.20260419/LICENSE" "$folder/ThirdParty/ANGLE.txt"
}
function Test-Math([string]$folder) {
    if ((Get-FileHash "$folder/QuantumDynamix.Mathematics.dll").Hash -ne '502F15682FD029171CC9DF4F464BEE2F34BAC3ECCB9C400A469899D1800466B0') {
        throw 'Unqualified mathematics assembly.'
    }
}
New-Folder $downloads
if (!$WindowsOnly -and !$InstallerOnly) {
    if (Test-Path $sdk) { throw 'SDK version already staged. Preserve it and assign a new version to changed packages.' }
    $feed = "$sdk/feed"
    New-Folder $feed
    New-Folder "$sdk/lib/net10.0"
    $runtime = 'Geometry','Rendering','Rendering.Skia','Controls','Themes'
    foreach ($part in $runtime) {
        dotnet pack "src/PD.$part" -c Release --artifacts-path "$work/sdk" -o $feed
        $bin = "$work/sdk/bin/PD.$part/release"
        Copy-Item "$bin/PD.$part.dll","$bin/PD.$part.xml" "$sdk/lib/net10.0/"
        if (!(Test-Path "$feed/ProjectPD.$part.$version.nupkg")) { throw "Missing package $part" }
    }
    $math = Get-Item third_party/Mathematics/*.nupkg
    if ((Get-FileHash $math).Hash -ne '0D20FD780F8312D77FB14EF786EA900F23F0D2A27EA50CA32515583FAEDBF292') { throw 'Unqualified mathematics archive.' }
    Copy-Item $math $feed
    Copy-Item "$work/sdk/bin/PD.Controls/release/ThirdParty" $sdk -Recurse
    Copy-Item third_party/Mathematics/README.md "$sdk/ThirdParty/QuantumDynamix.Mathematics/"
    Copy-Item docs/SDK.md "$sdk/README.md"
    Copy-Item "$PSScriptRoot/examples" "$sdk/examples" -Recurse -Exclude bin,obj
    Add-Notices $sdk
    $config = (Get-Content NuGet.Config -Raw).Replace('third_party/Mathematics','feed').Replace('artifacts/nuget','.packages')
    $config.Replace('<package pattern="QuantumDynamix.Mathematics" />','<package pattern="QuantumDynamix.Mathematics" /><package pattern="ProjectPD.*" />') |
        Set-Content "$sdk/NuGet.Config" -Encoding utf8NoBOM
    Write-Checksums $sdk
    Write-Zip $sdk "ProjectPD-SDK-$version"
}
if (!$SdkOnly) {
    foreach ($arch in 'x64','x86') {
        $rid = "win-$arch"
        $name = "PDV-Studio-$product-$rid"
        foreach ($edition in 'portable','developer') {
            if ($InstallerOnly) { break }
            $standalone = $edition -eq 'portable'
            $dest = "$out/$rid/$edition"
            if (Test-Path $dest) { throw "Fresh output required for $dest" }
            dotnet publish src/PD.Designer.App -c Release -r $rid --self-contained $standalone.ToString().ToLowerInvariant() --artifacts-path "$work/$rid-$edition" -o $dest
            Rename-Item -LiteralPath "$dest/PD.Designer.App.exe" -NewName 'PDV.Studio.exe'
            $symbols = "$out/symbols/$rid/$edition"
            New-Folder $symbols
            foreach ($file in Get-ChildItem $dest -Filter '*.pdb') {
                if ($file.Name -match '^lib(SkiaSharp|HarfBuzzSharp)') { throw 'Native PDB in publish output.' }
                Move-Item -LiteralPath $file.FullName -Destination $symbols
            }
            if (Select-String -Path "$dest/*.deps.json" -Pattern 'lib(SkiaSharp|HarfBuzzSharp)\.pdb' -Quiet) { throw 'Native symbol manifest entry.' }
            Add-Notices $dest
            if ($standalone) {
                $runtimeVersion = ((Get-Content "$dest/PD.Designer.App.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks |
                    Where-Object name -eq 'Microsoft.NETCore.App').version
                $runtimePack = "$packages/microsoft.netcore.app.runtime.$rid/$runtimeVersion"
                New-Folder "$dest/ThirdParty/DotNet"
                Copy-Item "$runtimePack/LICENSE.TXT","$runtimePack/THIRD-PARTY-NOTICES.TXT" "$dest/ThirdParty/DotNet/"
            }
            Test-Math $dest
            Write-Checksums $dest
            Write-Zip $dest "$name-$edition"
        }
        Test-Math "$out/$rid/portable"
        if (!(Test-Path "$out/$rid/portable/PDV.Studio.exe") -or !(Test-Path "$out/$rid/portable/coreclr.dll")) { throw 'Expected self-contained payload.' }
        if (Test-Path "$downloads/$name.msi") { throw 'Preserve the existing installer and use a new release directory.' }
        dotnet build tools/Distribution/Studio.wixproj -c Release "-p:IntermediateOutputPath=$work/wix-$rid/" -t:Rebuild "-p:InstallerPlatform=$arch" "-p:Payload=$out/$rid/portable" -o "$work/msi-$rid"
        Copy-Item "$work/msi-$rid/$name.msi" $downloads
        Copy-Item "$work/msi-$rid/$name.wixpdb" "$out/symbols/$rid/"
    }
}
Write-Checksums $downloads
