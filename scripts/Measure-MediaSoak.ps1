param(
    [ValidateRange(20, 100000)][int]$Switches = 1000,
    [switch]$LowMemory,
    [string]$FFmpeg = (Join-Path $PSScriptRoot '../.tools/ffmpeg/bin/ffmpeg.exe'),
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/soak')
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'This soak records Windows process and GUI counters.' }
if ([Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') { throw 'Run this script in x64 PowerShell.' }
if ($Switches % 20) { throw 'Switches must be a multiple of 20.' }
$mediaTool = (Resolve-Path -LiteralPath $FFmpeg).Path
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $output -Force | Out-Null
$video = Join-Path $output 'video.mp4'
$audio = Join-Path $output 'audio.flac'
$image = Join-Path $output 'image.jpg'
$secondImage = Join-Path $output 'second-image.jpg'
if (-not (Test-Path -LiteralPath $video)) {
    & $mediaTool -hide_banner -loglevel error -n -f lavfi -i 'testsrc2=size=1280x720:rate=30' -f lavfi -i 'anullsrc=r=48000:cl=stereo' -t 5 -c:v libx264 -preset ultrafast -pix_fmt yuv420p -c:a aac $video
    if ($LASTEXITCODE) { throw 'Video fixture generation failed.' }
}
if (-not (Test-Path -LiteralPath $audio)) {
    & $mediaTool -hide_banner -loglevel error -n -f lavfi -i 'anullsrc=r=48000:cl=stereo' -t 5 -c:a flac $audio
    if ($LASTEXITCODE) { throw 'Audio fixture generation failed.' }
}
foreach ($fixture in @(@($image, 'testsrc2=size=4000x3000'), @($secondImage, 'smptebars=size=4000x3000'))) {
    if (Test-Path -LiteralPath $fixture[0]) { continue }
    & $mediaTool -hide_banner -loglevel error -n -f lavfi -i $fixture[1] -frames:v 1 -q:v 2 -update 1 $fixture[0]
    if ($LASTEXITCODE) { throw 'Image fixture generation failed.' }
}
$project = Join-Path $PSScriptRoot 'TeleMonocle.Soak/TeleMonocle.Soak.csproj'
dotnet build $project -c Release --nologo
if ($LASTEXITCODE) { throw 'Soak build failed.' }
$desktop = Join-Path $PSScriptRoot '../src/TeleMonocle.Desktop/bin/Release/net11.0/TeleMonocle.Desktop.exe'
& $desktop --generate-plugin-cache
if ($LASTEXITCODE) { throw 'Plugin cache generation failed.' }
$cache = Join-Path $PSScriptRoot '../src/TeleMonocle.Desktop/bin/Release/net11.0/libvlc/win-x64/plugins/plugins.dat'
$soakDirectory = Join-Path $PSScriptRoot 'TeleMonocle.Soak/bin/Release/net11.0'
Copy-Item -LiteralPath $cache -Destination (Join-Path $soakDirectory 'libvlc/win-x64/plugins/plugins.dat') -Force
$report = Join-Path $output ("soak-{0:yyyyMMdd-HHmmss}.json" -f (Get-Date))
$soakArguments = @($Switches, $report, $video, $audio, $image, $secondImage)
if ($LowMemory) { $soakArguments += '--low-memory' }
& (Join-Path $soakDirectory 'TeleMonocle.Soak.exe') @soakArguments
if ($LASTEXITCODE) { throw "Soak failed. See $report" }
