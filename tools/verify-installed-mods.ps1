param(
    [string]$UserDataPath = "",
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$modsRoot = Join-Path $UserDataPath ".cache\Mods"
$localRoot = Join-Path $modsRoot "local"
$pdxRoot = Join-Path $modsRoot "pdx_mods"
$mods = @("FinanceExchange", "CitizenFinance")
$cacheDirectories = @{
    "FinanceExchange" = "900001_1"
    "CitizenFinance" = "900002_1"
}

foreach ($mod in $mods) {
    $sourceDir = Join-Path $ProjectRoot "dist\$mod"
    $targetDir = Join-Path $pdxRoot $cacheDirectories[$mod]
    if (!(Test-Path -LiteralPath $targetDir)) {
        $targetDir = Join-Path $localRoot $mod
    }

    $sourceFiles = Get-ChildItem -LiteralPath $sourceDir -Recurse -File
    foreach ($sourceFile in $sourceFiles) {
        $relative = $sourceFile.FullName.Substring($sourceDir.Length).TrimStart('\')
        $targetFile = Join-Path $targetDir $relative
        if (!(Test-Path -LiteralPath $targetFile)) {
            throw "Installed file is missing: $targetFile"
        }

        $sourceHash = (Get-FileHash -LiteralPath $sourceFile.FullName -Algorithm SHA256).Hash
        $targetHash = (Get-FileHash -LiteralPath $targetFile -Algorithm SHA256).Hash
        if ($sourceHash -ne $targetHash) {
            throw "Installed file differs from build output: $targetFile"
        }
    }

    Write-Output ("VERIFIED FILES: {0}" -f $mod)
}

$contentLoadPath = Join-Path $UserDataPath "content_load.json"
$contentLoad = [System.IO.File]::ReadAllText($contentLoadPath) | ConvertFrom-Json
foreach ($mod in $mods) {
    $expectedPaths = @(
        (Join-Path $pdxRoot $cacheDirectories[$mod]).ToLowerInvariant(),
        (Join-Path $localRoot $mod).ToLowerInvariant()
    )
    $found = @($contentLoad.enabledMods | Where-Object {
        $expectedPaths -contains $_.path.ToLowerInvariant()
    }).Count -gt 0

    if (!$found) {
        throw "$mod is not present in content_load.json"
    }

    Write-Output ("VERIFIED ENABLED: {0}" -f $mod)
}

$playsetPath = Join-Path $modsRoot "playset_config.json"
$playset = [System.IO.File]::ReadAllText($playsetPath) | ConvertFrom-Json
$active = @($playset.playsets | Where-Object { $_.id -eq $playset.activePlaysetId }) | Select-Object -First 1
foreach ($mod in $mods) {
    $found = @($active.mods | Where-Object {
        $_.source -eq "local" -and $_.sourceId -eq $mod -and $_.isEnabled
    }).Count -gt 0

    if (!$found) {
        throw "$mod is not enabled in the active playset"
    }

    Write-Output ("VERIFIED PLAYSET: {0}" -f $mod)
}

Write-Output "INSTALL VERIFICATION PASSED"
