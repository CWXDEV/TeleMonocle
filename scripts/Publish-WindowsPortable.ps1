param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/portable'),
    [string]$ArchiveName = 'TeleMonocle-win-x64-dev.zip',
    [ValidatePattern('^v?(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$')]
    [string]$ReleaseVersion = '0.0.0'
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Build the Windows x64 archive from x64 PowerShell on Windows.'
}
if ($ArchiveName -notmatch '^[\w.-]+\.zip$') { throw 'ArchiveName must be a simple .zip filename.' }
$version = $ReleaseVersion.TrimStart('v')

$root = Split-Path -Parent $PSScriptRoot
$archive = Join-Path ([IO.Path]::GetFullPath($OutputDirectory)) $ArchiveName
if (Test-Path -LiteralPath $archive) { throw "Archive already exists: $archive" }
New-Item -ItemType Directory -Path (Split-Path -Parent $archive) -Force | Out-Null
$work = [IO.Directory]::CreateTempSubdirectory('TeleMonocle-portable-')
$stagedArchive = $archive + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'

try {
    $publish = Join-Path $work.FullName 'publish'
    $stage = Join-Path $work.FullName 'stage'
    $project = Join-Path $root 'src/TeleMonocle.Desktop/TeleMonocle.Desktop.csproj'
    dotnet publish $project -c Release -r win-x64 -p:PublishAot=true "-p:Version=$version" '-p:NuGetLockFilePath=obj/packages.windows.aot.lock.json' -o $publish
    if ($LASTEXITCODE) { throw 'Native AOT publish failed.' }

    $vlc = Join-Path $publish 'libvlc/win-x64'
    $exe = Join-Path $publish 'TeleMonocle.exe'
    foreach ($required in $exe, (Join-Path $vlc 'libvlc.dll'), (Join-Path $vlc 'plugins/plugins.dat')) {
        if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "Missing runtime file: $required" }
    }

    New-Item -ItemType Directory -Path (Join-Path $stage 'libvlc') | Out-Null
    Get-ChildItem -LiteralPath $publish -File | Where-Object Extension -In '.exe', '.dll', '.json' |
        Copy-Item -Destination $stage
    Copy-Item -LiteralPath $vlc -Destination (Join-Path $stage 'libvlc/win-x64') -Recurse
    Get-ChildItem -LiteralPath (Join-Path $stage 'libvlc') -Recurse -File |
        Where-Object Extension -In '.lib', '.pdb' | Remove-Item
    foreach ($document in 'LICENSE', 'CREDITS.md', 'THIRD-PARTY-NOTICES.md') {
        Copy-Item -LiteralPath (Join-Path $root $document) -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $root 'LICENSES') -Destination $stage -Recurse
    $ffmpeg = Join-Path $work.FullName 'ffmpeg'
    & (Join-Path $PSScriptRoot 'Install-MediaTools.ps1') -Destination $ffmpeg
    Copy-Item -LiteralPath (Join-Path $ffmpeg 'bin') -Destination (Join-Path $stage 'tools') -Recurse
    $ffmpegNotices = New-Item -ItemType Directory -Path (Join-Path $stage 'LICENSES/FFmpeg')
    foreach ($document in 'LICENSE', 'README.txt', 'provenance.json') {
        Copy-Item -LiteralPath (Join-Path $ffmpeg $document) -Destination $ffmpegNotices.FullName
    }
    @'
TeleMonocle for Windows x64 (development build)

Extract the entire ZIP and open TeleMonocle.exe. Keep the DLLs and
the libvlc and tools folders beside the executable. No .NET SDK or runtime
install is needed.
Use Ctrl+O to open a file. For a smaller memory footprint, run the executable
with --low-memory. The default uses GPU rendering for the UI.

The tools folder contains FFmpeg and ffprobe for trimming and cropping.
See LICENSES/FFmpeg for the build information and license.

This unsigned archive is for local evaluation. See LICENSE, CREDITS.md, and
THIRD-PARTY-NOTICES.md for terms and the public redistribution checklist.
'@ | Set-Content -LiteralPath (Join-Path $stage 'Read me.txt') -Encoding utf8

    $files = Get-ChildItem -LiteralPath $stage -File -Recurse | ForEach-Object {
        [IO.Path]::GetRelativePath($stage, $_.FullName).Replace('\', '/')
    } | Sort-Object
    @($version) + $files | Set-Content -LiteralPath (Join-Path $stage 'telemonocle-package.txt') -Encoding utf8

    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $stagedArchive, [IO.Compression.CompressionLevel]::Optimal, $false)
    & (Join-Path $PSScriptRoot 'Test-WindowsPortable.ps1') -Archive $stagedArchive -ExpectedVersion $version
    [IO.File]::Move($stagedArchive, $archive)
    Get-FileHash -LiteralPath $archive -Algorithm SHA256
}
finally {
    if (Test-Path -LiteralPath $stagedArchive) { Remove-Item -LiteralPath $stagedArchive }
    if ($work.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $work.Name.StartsWith('TeleMonocle-portable-', [StringComparison]::Ordinal)) {
        Remove-Item -LiteralPath $work.FullName -Recurse
    }
}
