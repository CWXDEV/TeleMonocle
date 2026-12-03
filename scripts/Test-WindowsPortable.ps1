param(
    [Parameter(Mandatory)][string]$Archive,
    [string]$ExpectedVersion
)

$ErrorActionPreference = 'Stop'
$work = [IO.Directory]::CreateTempSubdirectory('TeleMonocle-portable-test-')
try {
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $Archive).Path, $work.FullName)
    foreach ($file in 'TeleMonocle.exe', 'libvlc/win-x64/plugins/plugins.dat', 'tools/ffmpeg.exe', 'tools/ffprobe.exe', 'LICENSES/FFmpeg/LICENSE', 'LICENSES/FFmpeg/README.txt', 'LICENSES/FFmpeg/provenance.json') {
        if (-not (Test-Path -LiteralPath (Join-Path $work.FullName $file) -PathType Leaf)) {
            throw "Missing file in the Windows ZIP: $file"
        }
    }
    $manifest = Get-Content -LiteralPath (Join-Path $work.FullName 'telemonocle-package.txt')
    if ($ExpectedVersion -and $manifest[0] -cne $ExpectedVersion) { throw 'The portable package version does not match the release tag.' }
    $actual = Get-ChildItem -LiteralPath $work.FullName -File -Recurse | Where-Object Name -ne 'telemonocle-package.txt' |
        ForEach-Object { [IO.Path]::GetRelativePath($work.FullName, $_.FullName).Replace('\', '/') }
    if (Compare-Object ($manifest | Select-Object -Skip 1) $actual) { throw 'The portable package manifest does not match its contents.' }

    $ffmpeg = Join-Path $work.FullName 'tools/ffmpeg.exe'
    $ffprobe = Join-Path $work.FullName 'tools/ffprobe.exe'
    $inputVideo = Join-Path $work.FullName 'input.mp4'
    $clip = Join-Path $work.FullName 'clip.mp4'
    & $ffmpeg -v error -f lavfi -i 'testsrc2=size=160x90:rate=25' -f lavfi -i 'sine=frequency=440' `
        -t 2 -c:v libx264 -c:a aac $inputVideo
    if ($LASTEXITCODE) { throw 'Bundled FFmpeg could not create the test video.' }
    & $ffmpeg -v error -ss 0.4 -i $inputVideo -t 1 -c:v libx264 -c:a aac $clip
    if ($LASTEXITCODE) { throw 'Bundled FFmpeg could not export the clip.' }
    $metadata = & $ffprobe -v error -show_entries 'stream=codec_name,nb_frames' -of json $clip
    if ($LASTEXITCODE) { throw 'Bundled ffprobe could not read the clip.' }
    $streams = ($metadata | ConvertFrom-Json).streams
    if (-not ($streams | Where-Object { $_.codec_name -eq 'h264' -and $_.nb_frames -eq '25' }) -or
        'aac' -notin $streams.codec_name) {
        throw 'Expected a one-second H.264 clip with AAC audio.'
    }
    Write-Output 'Verified a one-second clip using FFmpeg and ffprobe from the extracted Windows ZIP.'
}
finally {
    if ($work.Parent.FullName -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        $work.Name.StartsWith('TeleMonocle-portable-test-', [StringComparison]::Ordinal)) {
        Remove-Item -LiteralPath $work.FullName -Recurse
    }
}
