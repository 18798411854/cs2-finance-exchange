param(
    [string]$EdgePath = "",
    [switch]$SkipBuild,
    [string]$OutDir = "",
    [string[]]$Shots = @("1024x768:main", "1280x800:main", "1600x900:main", "1920x1080:main", "1920x1080:bank", "3440x1440:main")
)

# Visual screenshots of the MAIN exchange UI (main panel + city bank window).
# Renders the real components in headless Chromium (Microsoft Edge) and writes
# PNGs. Keep this file ASCII-only (PowerShell 5.1 reads .ps1 via system code page).

$ErrorActionPreference = "Stop"

# `shot.cmd -Shots a,b` arrives as ONE string (cmd does not split on commas).
if ($Shots.Count -eq 1 -and $Shots[0] -match ",") {
    $Shots = $Shots[0] -split ","
}

$here = $PSScriptRoot
$uiRoot = (Resolve-Path (Join-Path $here "..\..")).Path
$repo = (Resolve-Path (Join-Path $uiRoot "..")).Path
$node = Join-Path $repo ".tools\node\node.exe"
$webpackCli = Join-Path $uiRoot "node_modules\webpack-cli\bin\cli.js"

if ([string]::IsNullOrWhiteSpace($EdgePath)) {
    $candidates = @(
        "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        "C:\Program Files\Microsoft\Edge\Application\msedge.exe"
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            $EdgePath = $candidate
            break
        }
    }
}

if ([string]::IsNullOrWhiteSpace($EdgePath) -or !(Test-Path -LiteralPath $EdgePath)) {
    Write-Host "Microsoft Edge was not found; pass -EdgePath explicitly."
    exit 2
}

if (!(Test-Path -LiteralPath $node)) {
    Write-Host ("Bundled Node.js was not found at {0}" -f $node)
    exit 2
}

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $here "shots"
}
if (!(Test-Path -LiteralPath $OutDir)) {
    New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
}
$OutDir = (Resolve-Path $OutDir).Path

if (!$SkipBuild) {
    Write-Host "=== bundling the screenshot page (real components + real class hashes) ==="
    $env:PATH = (Join-Path $repo ".tools\node") + ";" + $env:PATH
    Push-Location $here
    try {
        & $node $webpackCli --config (Join-Path $here "webpack.config.js")
        if ($LASTEXITCODE -ne 0) {
            Write-Host "webpack build failed."
            exit 1
        }
    }
    finally {
        Pop-Location
    }
}

$html = Join-Path $here "index.html"

foreach ($shot in $Shots) {
    $parts = $shot -split ":"
    $tier = $parts[0]
    $scene = "main"
    if ($parts.Length -gt 1) { $scene = $parts[1] }

    $dims = $tier -split "x"
    $width = [int]$dims[0]
    $height = [int]$dims[1]

    $query = "?scene=" + $scene
    $name = "{0}-{1}.png" -f $tier, $scene
    $png = Join-Path $OutDir $name
    $uri = ([System.Uri]$html).AbsoluteUri + $query
    $profile = Join-Path $env:TEMP ("fx-shot-" + $tier + "-" + $scene)

    if (Test-Path -LiteralPath $png) { Remove-Item -LiteralPath $png -Force }

    Write-Host ("=== screenshot {0} at {1} ===" -f $scene, $tier)
    $arguments = @(
        "--headless=new",
        "--disable-gpu",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-extensions",
        "--hide-scrollbars",
        "--force-device-scale-factor=1",
        "--user-data-dir=$profile",
        ("--window-size={0},{1}" -f $width, $height),
        "--virtual-time-budget=8000",
        "--run-all-compositor-stages-before-draw",
        ("--screenshot={0}" -f $png),
        $uri
    )

    $process = Start-Process -FilePath $EdgePath -ArgumentList $arguments -Wait -PassThru -NoNewWindow
    if (!(Test-Path -LiteralPath $png)) {
        Write-Host "  screenshot was not written."
        exit 1
    }
    $size = (Get-Item -LiteralPath $png).Length
    Write-Host ("  wrote {0} ({1} bytes)" -f $png, $size)
}

Write-Host ""
Write-Host ("screenshots in: {0}" -f $OutDir)
exit 0
