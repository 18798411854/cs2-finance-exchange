param(
    [string]$UserDataPath = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$modsRoot = Join-Path $UserDataPath ".cache\Mods"
$backupRoot = Join-Path $UserDataPath "playsets_backup\finance-only-test"
$playsetPath = Join-Path $modsRoot "playset_config.json"
$contentLoadPath = Join-Path $UserDataPath "content_load.json"
$continuePath = Join-Path $UserDataPath "continue_game.json"

Copy-Item -LiteralPath (Join-Path $backupRoot "playset_config.json") -Destination $playsetPath -Force
Copy-Item -LiteralPath (Join-Path $backupRoot "content_load.json") -Destination $contentLoadPath -Force

$continueBackup = Join-Path $backupRoot "continue_game.json"
if (Test-Path -LiteralPath $continueBackup) {
    Copy-Item -LiteralPath $continueBackup -Destination $continuePath -Force
}

Write-Output "Restored original playset and continue-game configuration."
