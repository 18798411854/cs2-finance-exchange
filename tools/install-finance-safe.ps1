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
$pdxRoot = Join-Path $modsRoot "pdx_mods"
$contentLoadPath = Join-Path $userData "content_load.json"
$playsetPath = Join-Path $modsRoot "playset_config.json"
$launcherDatabase = Join-Path $userData "launcher-v2.sqlite"
$pdxCachePath = Join-Path $modsRoot "pdx_mods_cache.json"
$disabledRoot = Join-Path $ProjectRoot "disabled-pdx-mods"
$backupRoot = Join-Path $ProjectRoot ("launcher-backups\{0}" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
$sqliteTool = Join-Path $PSScriptRoot "sqlite-console.ps1"
$mods = @("FinanceExchange", "CitizenFinance")
$pdxIdsToDisable = @("140690", "147728", "131635", "126620", "129142", "160391")
$pdxDirectoriesToDisable = @(
    "140690_2",
    "147728_2",
    "131635_1",
    "126620_3",
    "129142_2",
    "160391_2",
    "900001_1",
    "900002_1"
)

if (!(Test-Path -LiteralPath $userData)) {
    throw "Cities: Skylines II user data directory was not found: $userData"
}

$runningProcesses = @(Get-Process Cities2,'Paradox Launcher' -ErrorAction SilentlyContinue)
if ($runningProcesses.Count -gt 0) {
    throw "Close Cities: Skylines II and Paradox Launcher before running this installer."
}

[System.IO.Directory]::CreateDirectory($localRoot) | Out-Null
[System.IO.Directory]::CreateDirectory($disabledRoot) | Out-Null
[System.IO.Directory]::CreateDirectory($backupRoot) | Out-Null

foreach ($path in @($contentLoadPath, $playsetPath, $launcherDatabase, $pdxCachePath)) {
    if (Test-Path -LiteralPath $path) {
        Copy-Item -LiteralPath $path -Destination $backupRoot -Force
    }
}

foreach ($mod in $mods) {
    $source = Join-Path $ProjectRoot "dist\$mod"
    $destination = Join-Path $localRoot $mod

    if (!(Test-Path -LiteralPath $source)) {
        throw "Built mod directory was not found: $source"
    }

    [System.IO.Directory]::CreateDirectory($destination) | Out-Null
    Get-ChildItem -LiteralPath $source -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $destination -Recurse -Force
    }
}

foreach ($directoryName in $pdxDirectoriesToDisable) {
    $source = Join-Path $pdxRoot $directoryName
    if (!(Test-Path -LiteralPath $source)) {
        continue
    }

    $resolvedSource = (Resolve-Path -LiteralPath $source).Path
    if (!$resolvedSource.StartsWith($pdxRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to move a directory outside the PDX mod root: $resolvedSource"
    }

    $destination = Join-Path $disabledRoot $directoryName
    if (Test-Path -LiteralPath $destination) {
        $destination = Join-Path (Join-Path $disabledRoot "launcher-reinstalled") ("{0}-{1}" -f $directoryName, (Get-Date -Format "yyyyMMdd-HHmmss"))
        [System.IO.Directory]::CreateDirectory((Split-Path -Parent $destination)) | Out-Null
    }

    Move-Item -LiteralPath $resolvedSource -Destination $destination
}

if (Test-Path -LiteralPath $pdxCachePath) {
    $pdxCache = [System.IO.File]::ReadAllText($pdxCachePath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
    $pdxCache.items = @($pdxCache.items | Where-Object {
        $pdxIdsToDisable -notcontains [string]$_.id
    })
    $pdxCacheJson = $pdxCache | ConvertTo-Json -Depth 20 -Compress
    [System.IO.File]::WriteAllText(
        $pdxCachePath,
        $pdxCacheJson,
        (New-Object System.Text.UTF8Encoding($false)))
}

$downloadingPath = Join-Path $pdxRoot ".downloading"
if (Test-Path -LiteralPath $downloadingPath) {
    $downloadingBackup = Join-Path $disabledRoot ("downloading-{0}" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
    Move-Item -LiteralPath $downloadingPath -Destination $downloadingBackup
}

$existingContentLoad = [System.IO.File]::ReadAllText($contentLoadPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
$contentLoad = [pscustomobject]@{
    disabledDLC = @($existingContentLoad.disabledDLC)
    enabledMods = @(
        foreach ($mod in $mods) {
            [pscustomobject]@{ path = (Join-Path $localRoot $mod) }
        }
    )
    enabledUGC = @()
}
$contentLoadJson = $contentLoad | ConvertTo-Json -Depth 8 -Compress
[System.IO.File]::WriteAllText(
    $contentLoadPath,
    $contentLoadJson,
    (New-Object System.Text.UTF8Encoding($false)))

$playset = [System.IO.File]::ReadAllText($playsetPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
$active = @($playset.playsets | Where-Object { $_.id -eq $playset.activePlaysetId }) | Select-Object -First 1
if ($null -eq $active) {
    throw "The active playset was not found: $($playset.activePlaysetId)"
}

$entries = @($active.mods | Where-Object { $_.source -ne "pdx_mods" })

foreach ($mod in $mods) {
    $existing = @($entries | Where-Object {
        $_.source -eq "local" -and $_.sourceId -eq $mod
    }) | Select-Object -First 1

    if ($null -eq $existing) {
        $entries += [pscustomobject]@{
            source = "local"
            sourceId = $mod
            isEnabled = $true
        }
    }
    else {
        $existing.isEnabled = $true
    }
}

$active.mods = $entries
$playsetJson = $playset | ConvertTo-Json -Depth 12 -Compress
[System.IO.File]::WriteAllText(
    $playsetPath,
    $playsetJson,
    (New-Object System.Text.UTF8Encoding($false)))

$localFinancePath = (Join-Path $localRoot "FinanceExchange").Replace("'", "''")
$localCitizenPath = (Join-Path $localRoot "CitizenFinance").Replace("'", "''")
$playsetId = $playset.activePlaysetId.Replace("'", "''")
$sql = @"
UPDATE mods
SET source = 'local',
    displayName = 'FinanceExchange',
    name = 'FinanceExchange',
    dirPath = '$localFinancePath',
    status = 'ready_to_play',
    version = '0.1.0'
WHERE name = 'FinanceExchange';

UPDATE mods
SET source = 'local',
    displayName = 'CitizenFinance',
    name = 'CitizenFinance',
    dirPath = '$localCitizenPath',
    status = 'ready_to_play',
    version = '0.1.0'
WHERE name = 'CitizenFinance';

DELETE FROM playsets_mods WHERE playsetId = '$playsetId';

INSERT OR REPLACE INTO playsets_mods (playsetId, modId, enabled, position)
SELECT '$playsetId', id, 1, CASE name
    WHEN 'FinanceExchange' THEN 0
    ELSE 1
END
FROM mods
WHERE name IN ('FinanceExchange', 'CitizenFinance');

DELETE FROM mods
WHERE pdxId IN (140690, 147728, 131635, 126620, 129142, 160391, 900001, 900002);
"@

& $sqliteTool -Database $launcherDatabase -Sql $sql

Write-Output ("Installed financial mods: {0}" -f ($mods -join ", "))
Write-Output ("Disabled PDX asset mods: {0}" -f ($pdxDirectoriesToDisable -join ", "))
Write-Output ("Backup directory: {0}" -f $backupRoot)
Write-Output "FINANCE-SAFE INSTALL COMPLETE"
