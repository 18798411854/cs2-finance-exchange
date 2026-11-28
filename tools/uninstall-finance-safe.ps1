param(
    [string]$UserDataPath = "",
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$userData = (Resolve-Path -LiteralPath $UserDataPath).Path
$modsRoot = Join-Path $userData ".cache\Mods"
$localRoot = Join-Path $modsRoot "local"
$contentLoadPath = Join-Path $userData "content_load.json"
$playsetPath = Join-Path $modsRoot "playset_config.json"
$launcherDatabase = Join-Path $userData "launcher-v2.sqlite"
$sqliteTool = Join-Path $PSScriptRoot "sqlite-console.ps1"
$backupRoot = Join-Path $ProjectRoot ("uninstall-backups\{0}" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
$mods = @("FinanceExchange", "CitizenFinance")

$runningProcesses = @(Get-Process Cities2,'Paradox Launcher' -ErrorAction SilentlyContinue)
if ($runningProcesses.Count -gt 0) {
    throw "Close Cities: Skylines II and Paradox Launcher before uninstalling."
}

[System.IO.Directory]::CreateDirectory($backupRoot) | Out-Null

foreach ($path in @($contentLoadPath, $playsetPath, $launcherDatabase)) {
    if (Test-Path -LiteralPath $path) {
        Copy-Item -LiteralPath $path -Destination $backupRoot -Force
    }
}

foreach ($mod in $mods) {
    $target = Join-Path $localRoot $mod
    if (!(Test-Path -LiteralPath $target)) {
        continue
    }

    $resolvedTarget = (Resolve-Path -LiteralPath $target).Path
    $expectedTarget = [System.IO.Path]::GetFullPath((Join-Path $localRoot $mod))
    $resolvedLocalRoot = [System.IO.Path]::GetFullPath($localRoot).TrimEnd('\') + '\'

    if (![string]::Equals($resolvedTarget, $expectedTarget, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to remove unexpected path: $resolvedTarget"
    }

    if (!$resolvedTarget.StartsWith($resolvedLocalRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to remove a directory outside the local mod root: $resolvedTarget"
    }

    Copy-Item -LiteralPath $resolvedTarget -Destination (Join-Path $backupRoot $mod) -Recurse -Force
    [System.IO.Directory]::Delete($resolvedTarget, $true)
}

if (Test-Path -LiteralPath $contentLoadPath) {
    $existing = [System.IO.File]::ReadAllText($contentLoadPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    $remainingMods = @($existing.enabledMods | Where-Object {
        $path = [string]$_.path
        $path -notmatch '[\\/]local[\\/]FinanceExchange$' -and
        $path -notmatch '[\\/]local[\\/]CitizenFinance$'
    })

    $contentLoad = [pscustomobject]@{
        disabledDLC = @($existing.disabledDLC)
        enabledMods = $remainingMods
        enabledUGC = @()
    }

    [System.IO.File]::WriteAllText(
        $contentLoadPath,
        ($contentLoad | ConvertTo-Json -Depth 8 -Compress),
        (New-Object System.Text.UTF8Encoding($false)))
}

if (Test-Path -LiteralPath $playsetPath) {
    $playset = [System.IO.File]::ReadAllText($playsetPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    foreach ($entry in @($playset.playsets)) {
        $entry.mods = @($entry.mods | Where-Object {
            !($_.source -eq "local" -and $mods -contains [string]$_.sourceId)
        })
    }

    [System.IO.File]::WriteAllText(
        $playsetPath,
        ($playset | ConvertTo-Json -Depth 12 -Compress),
        (New-Object System.Text.UTF8Encoding($false)))
}

if (Test-Path -LiteralPath $launcherDatabase) {
    $quotedMods = ($mods | ForEach-Object { "'" + $_.Replace("'", "''") + "'" }) -join ", "
    $sql = @"
DELETE FROM playsets_mods
WHERE modId IN (SELECT id FROM mods WHERE name IN ($quotedMods));

DELETE FROM mods
WHERE name IN ($quotedMods);
"@

    & $sqliteTool -Database $launcherDatabase -Sql $sql
}

Write-Output ("Uninstalled mods: {0}" -f ($mods -join ", "))
Write-Output ("Backup directory: {0}" -f $backupRoot)
Write-Output "FINANCE-SAFE UNINSTALL COMPLETE"
