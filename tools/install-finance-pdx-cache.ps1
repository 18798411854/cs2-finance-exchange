param(
    [string]$UserDataPath = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$projectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$pdxRoot = Join-Path $UserDataPath ".cache\Mods\pdx_mods"

$mapping = @{
    "FinanceExchange" = "900001_1"
    "CitizenFinance" = "900002_1"
}

foreach ($name in $mapping.Keys) {
    $source = Join-Path $projectRoot "dist\$name"
    $destination = Join-Path $pdxRoot $mapping[$name]

    if (!(Test-Path -LiteralPath $source)) {
        throw "Build output not found: $source"
    }

    [System.IO.Directory]::CreateDirectory($destination) | Out-Null
    Get-ChildItem -LiteralPath $source -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $destination -Recurse -Force
    }

    Write-Output ("Installed {0} -> {1}" -f $name, $destination)
}
