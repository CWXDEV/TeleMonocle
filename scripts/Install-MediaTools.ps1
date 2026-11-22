param([string]$Version = '9.0.2')
$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'On macOS/Linux, install ffmpeg and ffprobe with your package manager, or set TELEMONOCLE_FFMPEG_DIR.' }
if ($Version -notmatch '^\d+\.\d+(\.\d+)?$') { throw 'Invalid FFmpeg version.' }
$repoRoot = Split-Path -Parent $PSScriptRoot
$toolsRoot = Join-Path $repoRoot '.tools'
$archiveName = "ffmpeg-$Version-essentials_build.zip"
$archive = Join-Path $toolsRoot $archiveName
$uri = "https://www.gyan.dev/ffmpeg/builds/packages/$archiveName"
New-Item -ItemType Directory -Path $toolsRoot -Force | Out-Null
Invoke-WebRequest "$uri.sha256" -OutFile "$archive.sha256"
$expected = ((Get-Content -LiteralPath "$archive.sha256" -Raw).Trim() -split '\s+')[0]
if ($expected -notmatch '^[a-fA-F0-9]{64}$') { throw 'The provider did not return a valid SHA-256 checksum.' }
if (-not (Test-Path -LiteralPath $archive)) { Invoke-WebRequest $uri -OutFile $archive }
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw "Checksum mismatch: $archive" }
$extracted = Join-Path $toolsRoot "ffmpeg-$Version-essentials_build"
if (-not (Test-Path -LiteralPath $extracted)) { Expand-Archive -LiteralPath $archive -DestinationPath $toolsRoot }
$destination = Join-Path $toolsRoot 'ffmpeg'
New-Item -ItemType Directory -Path (Join-Path $destination 'bin') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $extracted 'bin/ffmpeg.exe'), (Join-Path $extracted 'bin/ffprobe.exe') -Destination (Join-Path $destination 'bin') -Force
Copy-Item -Path (Join-Path $extracted 'LICENSE*'), (Join-Path $extracted 'README*') -Destination $destination -Force
@{ version = $Version; url = $uri; sha256 = $expected } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'provenance.json')
& (Join-Path $destination 'bin/ffmpeg.exe') -version | Select-Object -First 1
