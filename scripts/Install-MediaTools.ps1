param(
    [string]$Version = '9.0.2',
    [string]$Destination = (Join-Path $PSScriptRoot '../.tools/ffmpeg')
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'On macOS/Linux, install ffmpeg and ffprobe with your package manager, or set TELEMONOCLE_FFMPEG_DIR.' }
if ($Version -notmatch '^\d+\.\d+(\.\d+)?$') { throw 'Invalid FFmpeg version.' }
$repoRoot = Split-Path -Parent $PSScriptRoot
$toolsRoot = Join-Path $repoRoot '.tools'
$buildName = "ffmpeg-$Version-essentials_build"
$archive = Join-Path $toolsRoot "$buildName.zip"
$uri = if ($Version -eq '9.0.2') {
    "https://github.com/GyanD/codexffmpeg/releases/download/$Version/$buildName.zip"
} else {
    "https://www.gyan.dev/ffmpeg/builds/packages/$buildName.zip"
}
$expected = if ($Version -eq '9.0.2') {
    '60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba'
} else {
    ((Invoke-WebRequest "$uri.sha256").Content.Trim() -split '\s+')[0]
}
if ($expected -notmatch '^[a-fA-F0-9]{64}$') { throw 'The provider did not return a valid SHA-256 checksum.' }
New-Item -ItemType Directory -Path $toolsRoot -Force | Out-Null
if (-not (Test-Path -LiteralPath $archive)) {
    $download = "$archive.$([Guid]::NewGuid().ToString('N')).tmp"
    try {
        Invoke-WebRequest $uri -OutFile $download
        if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne $expected) { throw "Checksum mismatch: $uri" }
        try { [IO.File]::Move($download, $archive) }
        catch [IO.IOException] { if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) { throw } }
    }
    finally {
        if (Test-Path -LiteralPath $download) { Remove-Item -LiteralPath $download }
    }
}
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw "Checksum mismatch: $archive" }
New-Item -ItemType Directory -Path (Join-Path $destination 'bin') -Force | Out-Null
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($file in 'bin/ffmpeg.exe', 'bin/ffprobe.exe', 'LICENSE', 'README.txt') {
        $entry = $zip.GetEntry("$buildName/$file")
        if ($null -eq $entry) { throw "Missing FFmpeg archive member: $file" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $destination $file), $true)
    }
}
finally { $zip.Dispose() }
@{ version = $Version; url = $uri; sha256 = $expected } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'provenance.json')
& (Join-Path $destination 'bin/ffmpeg.exe') -version | Select-Object -First 1
if ($LASTEXITCODE) { throw 'FFmpeg failed to run.' }
