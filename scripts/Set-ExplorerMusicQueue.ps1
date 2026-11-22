param(
    [Parameter(Mandatory, ParameterSetName = 'Install')][string]$Executable,
    [Parameter(Mandatory, ParameterSetName = 'Remove')][switch]$Remove
)

$ErrorActionPreference = 'Stop'
$sendTo = [Environment]::GetFolderPath([Environment+SpecialFolder]::SendTo)
if (-not $sendTo) { throw 'This command requires the Windows SendTo folder.' }
$linkPath = Join-Path $sendTo 'Play in TeleMonocle.lnk'
$description = 'TeleMonocle music queue'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($linkPath)
$exists = Test-Path -LiteralPath $linkPath
if ($exists -and $link.Description -ne $description) {
    throw "A different shortcut already exists at '$linkPath'."
}

if ($Remove) {
    if ($exists) { Remove-Item -LiteralPath $linkPath }
    return
}

$app = Get-Item -LiteralPath $Executable
if ($app.PSIsContainer -or $app.Extension -ne '.exe') {
    throw 'Specify the published TeleMonocle executable.'
}
$link.TargetPath = $app.FullName
$link.Arguments = '--play-queue'
$link.WorkingDirectory = $app.DirectoryName
$link.Description = $description
$link.Save()
Write-Output "Installed '$linkPath'."
