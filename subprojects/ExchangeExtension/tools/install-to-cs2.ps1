param(
    [string]$UserDataPath = "",
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path,
    [string[]]$Mods = @("ExchangeExtension")
)

# Non-destructive installer for the ExchangeExtension sub-project.
#   * copies the built mod into <user data>\.cache\Mods\local\<ModId>
#   * makes a timestamped backup of playset_config.json before touching it
#   * enables the mod in the currently active playset
# It never deletes or overwrites any other mod.
#
# Keep this file ASCII-only: Windows PowerShell 5.1 reads .ps1 files using the
# system code page unless a UTF-8 BOM is present.

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$modsRoot = Join-Path $UserDataPath ".cache\Mods"
$localRoot = Join-Path $modsRoot "local"
$playsetPath = Join-Path $modsRoot "playset_config.json"

if (!(Test-Path -LiteralPath $UserDataPath)) {
    throw "Cities: Skylines II user data directory was not found: $UserDataPath"
}

[System.IO.Directory]::CreateDirectory($localRoot) | Out-Null

foreach ($mod in $Mods) {
    $source = Join-Path $ProjectRoot "dist\$mod"
    $destination = Join-Path $localRoot $mod

    if (!(Test-Path -LiteralPath $source)) {
        throw "Built mod directory was not found: $source"
    }

    [System.IO.Directory]::CreateDirectory($destination) | Out-Null
    Get-ChildItem -LiteralPath $source -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $destination -Recurse -Force
    }

    Write-Output ("Installed {0} -> {1}" -f $mod, $destination)
}

if (!(Test-Path -LiteralPath $playsetPath)) {
    throw "Playset configuration was not found: $playsetPath"
}

$timestamp = Get-Date -Format "yyyyMMdd-HHmmss"
$backupPath = Join-Path $modsRoot ("playset_config.backup-{0}.json" -f $timestamp)
Copy-Item -LiteralPath $playsetPath -Destination $backupPath -Force

$json = [System.IO.File]::ReadAllText($playsetPath)
$config = $json | ConvertFrom-Json
$active = @($config.playsets | Where-Object { $_.id -eq $config.activePlaysetId }) | Select-Object -First 1

if ($null -eq $active) {
    throw "Active playset '$($config.activePlaysetId)' was not found."
}

$entries = @($active.mods)
foreach ($mod in $Mods) {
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
$updatedJson = $config | ConvertTo-Json -Depth 12 -Compress
[System.IO.File]::WriteAllText(
    $playsetPath,
    $updatedJson,
    (New-Object System.Text.UTF8Encoding($false)))

Write-Output ("Enabled local mods in playset: {0}" -f $config.activePlaysetId)
Write-Output ("Playset backup: {0}" -f $backupPath)
