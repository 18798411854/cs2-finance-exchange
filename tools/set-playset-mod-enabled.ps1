param(
    [Parameter(Mandatory = $true)]
    [string]$Source,
    [Parameter(Mandatory = $true)]
    [string]$SourceId,
    [Parameter(Mandatory = $true)]
    [int]$Enabled,
    [string]$UserDataPath = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$playsetPath = Join-Path $UserDataPath ".cache\Mods\playset_config.json"
$backupPath = Join-Path $UserDataPath (".cache\Mods\playset_config.backup-{0}.json" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
Copy-Item -LiteralPath $playsetPath -Destination $backupPath -Force

$config = [System.IO.File]::ReadAllText($playsetPath) | ConvertFrom-Json
$active = @($config.playsets | Where-Object { $_.id -eq $config.activePlaysetId }) | Select-Object -First 1
if ($null -eq $active) {
    throw "Active playset was not found."
}

$entry = @($active.mods | Where-Object {
    $_.source -eq $Source -and $_.sourceId -eq $SourceId
}) | Select-Object -First 1

if ($null -eq $entry) {
    throw "Mod entry '$Source/$SourceId' was not found in the active playset."
}

$entry.isEnabled = $Enabled -ne 0
[System.IO.File]::WriteAllText(
    $playsetPath,
    ($config | ConvertTo-Json -Depth 12 -Compress),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Output ("Set {0}/{1} enabled={2}" -f $Source, $SourceId, $entry.isEnabled)
Write-Output ("Backup: {0}" -f $backupPath)
