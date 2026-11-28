param(
    [string]$EdgePath = "",
    [string[]]$Tiers = @("1280x800", "1920x1080", "2560x1600"),
    [string[]]$Scenes = @("main", "bank")
)

# Per-tier screenshots of the REAL panel (same bundle as measure.ps1).
# Needs entry.tsx shot mode: index.html?shot=main / ?shot=bank
# Keep this file ASCII-only.

$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here "..\..\..")).Path

if ([string]::IsNullOrWhiteSpace($EdgePath)) {
    foreach ($candidate in @(
            "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            "C:\Program Files\Microsoft\Edge\Application\msedge.exe")) {
        if (Test-Path -LiteralPath $candidate) { $EdgePath = $candidate; break }
    }
}
if (!(Test-Path -LiteralPath $EdgePath)) { Write-Host "Edge not found"; exit 2 }

$html = Join-Path $here "index.html"

foreach ($tier in $Tiers) {
    $parts = $tier -split "x"
    $width = [int]$parts[0]
    $height = [int]$parts[1]
    foreach ($scene in $Scenes) {
        $uri = ([System.Uri]$html).AbsoluteUri + "?shot=" + $scene
        $png = Join-Path $here ("_shot_{0}_{1}.png" -f $tier, $scene)
        $profile = Join-Path $env:TEMP ("fx-shot-" + $tier + "-" + $scene)
        $arguments = @(
            "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
            "--disable-extensions", "--hide-scrollbars",
            ("--user-data-dir=" + $profile),
            ("--window-size={0},{1}" -f $width, $height),
            "--virtual-time-budget=30000",
            "--run-all-compositor-stages-before-draw",
            ("--screenshot=" + $png),
            $uri
        )
        if (Test-Path -LiteralPath $png) { Remove-Item -LiteralPath $png -Force }
        Start-Process -FilePath $EdgePath -ArgumentList $arguments -Wait -NoNewWindow | Out-Null
        if (Test-Path -LiteralPath $png) {
            Write-Host ("shot {0} {1} -> {2} bytes" -f $tier, $scene, (Get-Item -LiteralPath $png).Length)
        }
        else {
            Write-Host ("shot {0} {1} FAILED" -f $tier, $scene)
        }
    }
}