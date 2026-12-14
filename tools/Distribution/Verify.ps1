#Requires -Version 7.4
[CmdletBinding()]
param([string]$Output='artifacts/M10/release', [string]$Wix='artifacts/M10/wix/wix.exe')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$out=(Resolve-Path $Output).Path
$downloads="$out/downloads"
$evidence="$out/work/check-$([guid]::NewGuid().ToString('N').Substring(0,8))"
[void][IO.Directory]::CreateDirectory($evidence)
function Test-Sums([string]$path) {
    $lines=Get-Content -LiteralPath "$path/SHA256SUMS"
    foreach ($line in $lines) {
        $hash,$file=$line -split '  ',2
        if ($hash -ne (Get-FileHash -LiteralPath "$path/$file").Hash) { throw "Hash mismatch for $file." }
    }
    if ($lines.Count -ne (Get-ChildItem $path -Recurse -File).Count - 1) { throw "Incomplete inventory for $path" }
    Write-Output "$path verified $($lines.Count) SHA-256 entries"
}
function Test-Architecture([string]$path,[int]$machine) {
    $file=[IO.BinaryReader]::new([IO.File]::OpenRead($path))
    try {
        $file.BaseStream.Position=60
        $file.BaseStream.Position=$file.ReadInt32()+4
        if ($file.ReadUInt16() -ne $machine) { throw "Wrong architecture in $path" }
    } finally { $file.Dispose() }
}
Test-Sums $downloads
$installer=New-Object -ComObject WindowsInstaller.Installer
foreach ($arch in 'x64','x86') {
    $rid="win-$arch"
    $machine=if ($arch -eq 'x64') { 0x8664 } else { 0x014c }
    $msi=(Get-Item "$downloads/*$rid.msi").FullName
    $db=$installer.OpenDatabase($msi,0)
    $view=$db.OpenView('SELECT * FROM InstallExecuteSequence')
    $view.Execute()
    $actions=@{}
    while ($row=$view.Fetch()) { $actions[$row.StringData(1)]=$row.IntegerData(3) }
    if ($actions.RemoveExistingProducts -le $actions.InstallInitialize -or
        $actions.RemoveExistingProducts -ge $actions.ProcessComponents) { throw 'Unexpected upgrade sequence' }
    $view.Close()
    & $Wix msi decompile -x "$evidence/$rid" -o "$evidence/$rid.wxs" $msi
    [xml]$package=Get-Content "$evidence/$rid.wxs" -Raw
    if ($package.Wix.Package.UpgradeCode -ne '{4784781B-1886-4573-BBB0-0434E26F704C}' -or
        $package.SelectNodes("//*[local-name()='Shortcut' and @Target='[INSTALLFOLDER]PDV.Studio.exe']").Count -ne 2 -or
        !$package.SelectSingleNode("//*[local-name()='Feature' and @Id='Desktop' and @Level='2']") -or
        !$package.SelectSingleNode("//*[local-name()='Feature' and @ConfigurableDirectory='INSTALLFOLDER']")) { throw 'Unexpected MSI structure.' }
    foreach ($edition in 'portable','developer') {
        $folder="$evidence/$rid-$edition"
        [IO.Compression.ZipFile]::ExtractToDirectory((Get-Item "$downloads/*$rid-$edition.zip").FullName,$folder)
        Test-Sums $folder
        foreach ($file in 'PDV.Studio.exe','libSkiaSharp.dll','libHarfBuzzSharp.dll') { Test-Architecture "$folder/$file" $machine }
        if ($edition -eq 'portable') {
            Test-Architecture "$folder/coreclr.dll" $machine
            $files=$package.SelectNodes("//*[local-name()='File']")
            if ($files.Count -ne (Get-ChildItem $folder -Recurse -File).Count) { throw 'MSI payload count mismatch.' }
            foreach ($file in $files) {
                $path=$file.Name
                $dir=$file.ParentNode.ParentNode
                while ($dir -and $dir.Id -ne 'INSTALLFOLDER') { $path="$($dir.Name)/$path"; $dir=$dir.ParentNode }
                if (!$dir -or (Get-FileHash "$folder/$path").Hash -ne (Get-FileHash "$evidence/$rid/File/$($file.Id)").Hash) {
                    throw "MSI mismatch for $path"
                }
            }
            Write-Output "$rid MSI matches all $($files.Count) portable files"
        }
        $start=[Diagnostics.ProcessStartInfo]::new("$folder/PDV.Studio.exe",'--check-startup')
        $start.WorkingDirectory=$folder
        $start.UseShellExecute=$false
        $start.CreateNoWindow=$true
        $start.Environment['DOTNET_HOST_TRACE']='1'
        $start.Environment['DOTNET_HOST_TRACEFILE']="$folder/host.log"
        if ($edition -eq 'portable') {
            foreach ($key in 'DOTNET_ROOT','DOTNET_ROOT_X86','DOTNET_ROOT_X64','DOTNET_ROOT(x86)') { $start.Environment[$key]="$folder/absent" }
            $start.Environment['PATH']="$env:SystemRoot\System32"
        }
        $proc=[Diagnostics.Process]::Start($start)
        if (!$proc.WaitForExit(30000) -or $proc.ExitCode -ne 0) { throw "Hidden startup failed for $folder" }
        if ($edition -eq 'portable' -and !(Select-String -LiteralPath "$folder/host.log" -SimpleMatch ("Loaded library from " + [IO.Path]::GetFullPath("$folder/coreclr.dll")) -Quiet)) {
            throw 'Local CoreCLR was not found in the host trace.'
        }
        Write-Output "$rid $edition hidden startup exit $($proc.ExitCode)"
        $proc.Dispose()
    }
}
