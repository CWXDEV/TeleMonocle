param([Parameter(Mandatory)][string]$Tag)

$ErrorActionPreference = 'Stop'
$windowsName = 'TeleMonocle-win-x64-aot.zip'
$metadataName = "$windowsName.update.json"
$linuxName = 'TeleMonocle-linux-x64-aot.tar.gz'

$releaseJson = gh release view $Tag --json isDraft,assets,url
if ($LASTEXITCODE -ne 0) { throw "Could not read release $Tag." }
$release = $releaseJson | ConvertFrom-Json
$assets = $release.assets | Where-Object { $_.state -eq 'uploaded' -and $_.size -gt 0 }
foreach ($name in $windowsName, $metadataName, $linuxName) {
    if ($name -notin $assets.name) { throw "Release $Tag is missing $name." }
}

$metadataJson = gh release download $Tag --pattern $metadataName --output -
if ($LASTEXITCODE -ne 0) { throw "Could not read update metadata for $Tag." }
$metadata = $metadataJson | ConvertFrom-Json
$windows = $assets | Where-Object name -eq $windowsName
if ($metadata.size -ne $windows.size -or $metadata.sha256 -notmatch '^[a-fA-F0-9]{64}$' -or
    "sha256:$($metadata.sha256)" -ne $windows.digest) {
    throw "The update metadata for $Tag does not match the uploaded Windows ZIP."
}

if ($release.isDraft) {
    $prerelease = if ($Tag -cmatch '^v(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$') { 'false' } else { 'true' }
    $url = gh release edit $Tag --verify-tag --draft=false "--prerelease=$prerelease"
    if ($LASTEXITCODE -ne 0) { throw "Could not publish release $Tag." }
} else {
    $url = $release.url
}
Write-Output "::notice::Published release: $url"
