param(
    [string]$UserDataPath = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$modsRoot = Join-Path $UserDataPath ".cache\Mods"
$backupRoot = Join-Path $UserDataPath "playsets_backup\finance-only-test"
[System.IO.Directory]::CreateDirectory($backupRoot) | Out-Null

$playsetPath = Join-Path $modsRoot "playset_config.json"
$contentLoadPath = Join-Path $UserDataPath "content_load.json"
$continuePath = Join-Path $UserDataPath "continue_game.json"

Copy-Item -LiteralPath $playsetPath -Destination (Join-Path $backupRoot "playset_config.json") -Force
Copy-Item -LiteralPath $contentLoadPath -Destination (Join-Path $backupRoot "content_load.json") -Force
if (Test-Path -LiteralPath $continuePath) {
    Copy-Item -LiteralPath $continuePath -Destination (Join-Path $backupRoot "continue_game.json") -Force
    Remove-Item -LiteralPath $continuePath -Force
}

$config = [System.IO.File]::ReadAllText($playsetPath) | ConvertFrom-Json
$active = @($config.playsets | Where-Object { $_.id -eq $config.activePlaysetId }) | Select-Object -First 1
if ($null -eq $active) {
    throw "Active playset was not found."
}

foreach ($entry in @($active.mods)) {
    $entry.isEnabled = $entry.source -eq "local" -and (
        $entry.sourceId -eq "FinanceExchange" -or
        $entry.sourceId -eq "CitizenFinance")
}

[System.IO.File]::WriteAllText(
    $playsetPath,
    ($config | ConvertTo-Json -Depth 12 -Compress),
    (New-Object System.Text.UTF8Encoding($false)))

$contentLoad = [System.IO.File]::ReadAllText($contentLoadPath) | ConvertFrom-Json
$contentLoad.enabledMods = @(
    $contentLoad.enabledMods | Where-Object {
        $_.path -match "FinanceExchange$" -or $_.path -match "CitizenFinance$"
    })

[System.IO.File]::WriteAllText(
    $contentLoadPath,
    ($contentLoad | ConvertTo-Json -Depth 8 -Compress),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Output "Prepared finance-only test playset."
Write-Output ("Backup: {0}" -f $backupRoot)
