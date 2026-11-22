param(
    [string]$Executable = (Join-Path $PSScriptRoot '../src/TeleMonocle.Desktop/bin/Release/net11.0/TeleMonocle.Desktop.exe'),
    [string]$MediaPath,
    [switch]$LowMemory,
    [ValidateRange(5, 60)][int]$Seconds = 15
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'This script records Windows process counters. Use OS-native tools elsewhere.' }
$startInfo = [System.Diagnostics.ProcessStartInfo]::new((Resolve-Path -LiteralPath $Executable).Path)
$startInfo.UseShellExecute = $false
$startInfo.CreateNoWindow = $true
if ($LowMemory) { $startInfo.ArgumentList.Add('--low-memory') }
if ($MediaPath) { $startInfo.ArgumentList.Add((Resolve-Path -LiteralPath $MediaPath).Path) }
$viewerProcess = [System.Diagnostics.Process]::Start($startInfo)
try {
    Start-Sleep -Seconds 5
    $viewerProcess.Refresh()
    if ($viewerProcess.HasExited) { throw 'Viewer exited before measurements began.' }
    $initialCpu = $viewerProcess.TotalProcessorTime.TotalSeconds
    $previousCpu = $initialCpu
    $previousSeconds = 0
    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $samples = for ($index = 0; $index -lt $Seconds; $index++) {
        $viewerProcess.Refresh()
        $elapsedSeconds = $timer.Elapsed.TotalSeconds
        $currentCpu = $viewerProcess.TotalProcessorTime.TotalSeconds
        [pscustomobject]@{
            elapsedSeconds = $elapsedSeconds
            privateMiB = $viewerProcess.PrivateMemorySize64 / 1MB
            workingSetMiB = $viewerProcess.WorkingSet64 / 1MB
            cpuPercentOfOneCore = if ($index) { 100 * ($currentCpu - $previousCpu) / ($elapsedSeconds - $previousSeconds) } else { $null }
        }
        $previousCpu = $currentCpu
        $previousSeconds = $elapsedSeconds
        Start-Sleep -Seconds 1
    }
    $timer.Stop()
    $viewerProcess.Refresh()
    $cpuSeconds = $viewerProcess.TotalProcessorTime.TotalSeconds - $initialCpu
    $modules = @($viewerProcess.Modules | ForEach-Object ModuleName)
    [pscustomobject]@{
        executable = $startInfo.FileName
        media = $MediaPath
        lowMemory = [bool]$LowMemory
        os = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
        processor = (Get-CimInstance Win32_Processor | Select-Object -First 1 -ExpandProperty Name)
        measurementSeconds = [Math]::Round($timer.Elapsed.TotalSeconds, 2)
        meanPrivateMiB = [Math]::Round(($samples.privateMiB | Measure-Object -Average).Average, 1)
        maxPrivateMiB = [Math]::Round(($samples.privateMiB | Measure-Object -Maximum).Maximum, 1)
        meanWorkingSetMiB = [Math]::Round(($samples.workingSetMiB | Measure-Object -Average).Average, 1)
        cpuPercentOfOneCore = [Math]::Round(100 * $cpuSeconds / $timer.Elapsed.TotalSeconds, 2)
        managedRuntimeLoaded = [bool]($modules -contains 'coreclr.dll')
        nativeVlcLoaded = [bool]($modules -contains 'libvlc.dll')
        overlayModules = @($modules | Where-Object { $_ -match 'RTSS|Overlay|GameBar' })
        samples = @($samples)
    } | ConvertTo-Json -Depth 4
}
finally {
    if (-not $viewerProcess.HasExited) {
        $viewerProcess.CloseMainWindow() | Out-Null
        if (-not $viewerProcess.WaitForExit(5000)) { $viewerProcess.Kill() }
    }
    $viewerProcess.Dispose()
}
