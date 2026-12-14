#Requires -Version 7.4
[CmdletBinding()]
param([string]$Output='artifacts/M10/release',[string]$Baseline='artifacts/M10/baseline/bin/PD.Designer.App/release_win-x64/PD.Designer.App.exe')
$ErrorActionPreference='Stop'
function Start-HiddenStudio([string]$path, [string]$mode) {
    $start=[Diagnostics.ProcessStartInfo]::new((Resolve-Path $path).Path,$mode)
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    [Diagnostics.Process]::Start($start)
}
$paths=[ordered]@{
    baseline=$Baseline
    developer="$Output/win-x64/developer/PDV.Studio.exe"
    portable="$Output/win-x64/portable/PDV.Studio.exe"
}
for ($i=-1; $i -lt 5; $i++) {
    foreach ($edition in $paths.Keys) {
        $timer=[Diagnostics.Stopwatch]::StartNew()
        $process=Start-HiddenStudio $paths[$edition] '--check-startup'
        if (!$process.WaitForExit(30000) -or $process.ExitCode) { throw 'Startup failed.' }
        $timer.Stop()
        $process.Dispose()
        Write-Output "$edition run=$i ms=$($timer.Elapsed.TotalMilliseconds)"
    }
}
foreach ($arch in 'x64','x86') {
    $process=Start-HiddenStudio "$Output/win-$arch/portable/PDV.Studio.exe" '--measure-startup'
    Start-Sleep -Milliseconds 2000
    $process.Refresh()
    $initial=$process.TotalProcessorTime
    $timer=[Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Milliseconds 3000
    $process.Refresh()
    $cpu=($process.TotalProcessorTime-$initial).TotalMilliseconds
    Write-Output "$arch idle elapsedMs=$($timer.Elapsed.TotalMilliseconds) cpuMs=$cpu private=$($process.PrivateMemorySize64) working=$($process.WorkingSet64) handles=$($process.HandleCount)"
    if (!$process.WaitForExit(30000) -or $process.ExitCode) { throw 'Hidden dispatcher failed.' }
    $process.Dispose()
}
