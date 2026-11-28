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

$modsRoot = Join-Path $UserDataPath ".cache\Mods"
$config = [pscustomobject]@{
    disabledDLC = @()
    enabledMods = @(
        [pscustomobject]@{ path = (Join-Path $modsRoot "pdx_mods\129142_2") },
        [pscustomobject]@{ path = (Join-Path $modsRoot "pdx_mods\160391_2") },
        [pscustomobject]@{ path = (Join-Path $modsRoot "pdx_mods\900001_1") },
        [pscustomobject]@{ path = (Join-Path $modsRoot "pdx_mods\900002_1") }
    )
}

[System.IO.File]::WriteAllText(
    $contentLoadPath,
    ($config | ConvertTo-Json -Depth 8 -Compress),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Output "Updated content_load with PDX-cache financial mods."
Write-Output ("Backup: {0}" -f $backupPath)
