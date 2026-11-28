param(
    [string]$UserDataPath = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$contentLoadPath = Join-Path $UserDataPath "content_load.json"
$backupPath = Join-Path $UserDataPath ("content_load.backup-{0}.json" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
Copy-Item -LiteralPath $contentLoadPath -Destination $backupPath -Force

$config = [System.IO.File]::ReadAllText($contentLoadPath) | ConvertFrom-Json
$entries = @($config.enabledMods)
$localRoot = Join-Path $UserDataPath ".cache\Mods\local"

foreach ($mod in @("FinanceExchange", "CitizenFinance")) {
    $path = Join-Path $localRoot $mod
    if (@($entries | Where-Object { $_.path -eq $path }).Count -eq 0) {
        $entries += [pscustomobject]@{ path = $path }
    }
}

$config.enabledMods = $entries
[System.IO.File]::WriteAllText(
    $contentLoadPath,
    ($config | ConvertTo-Json -Depth 8 -Compress),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Output "Added local financial mods to content_load."
Write-Output ("Backup: {0}" -f $backupPath)
