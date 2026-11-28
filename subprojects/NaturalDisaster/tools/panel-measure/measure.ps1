param(
    [string]$EdgePath = "",
    [switch]$SkipBuild
)

# Real-render measurement for the panel (clipping + scrollbar).
#
# Why: the player reported "panel content is cut off". Guessing by row heights is
# not evidence, so this script bundles the REAL panel components together with a
# tiny fake `cs2/api`, loads the bundle in headless Chromium (Microsoft Edge,
# already installed on Windows), lets the page measure itself with
# getBoundingClientRect(), and prints the numbers plus PASS/FAIL assertions for
# every tab at 2560x1600 and 1920x1080.
#
# Keep this file ASCII-only (PowerShell 5.1 reads .ps1 via the system code page).

$ErrorActionPreference = "Stop"

$here = $PSScriptRoot
$sub = (Resolve-Path (Join-Path $here "..\..")).Path
$repo = (Resolve-Path (Join-Path $sub "..\..")).Path
$node = Join-Path $repo ".tools\node\node.exe"
$webpackCli = Join-Path $repo "ui\node_modules\webpack-cli\bin\cli.js"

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

if (!$SkipBuild) {
    Write-Host "=== bundling the measurement page ==="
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
if (!(Test-Path -LiteralPath $html)) {
    Write-Host ("index.html missing: {0}" -f $html)
    exit 1
}

$uri = ([System.Uri]$html).AbsoluteUri
$stdout = Join-Path $here "_dom.txt"
$stderr = Join-Path $here "_dom.err.txt"
$profile = Join-Path $env:TEMP "nd-panel-measure"

Write-Host ""
Write-Host "=== rendering in headless Chromium (real layout) ==="

$arguments = @(
    "--headless=new",
    "--disable-gpu",
    "--no-first-run",
    "--no-default-browser-check",
    "--user-data-dir=$profile",
    "--window-size=2600,1700",
    "--virtual-time-budget=60000",
    "--run-all-compositor-stages-before-draw",
    "--dump-dom",
    $uri
)

$process = Start-Process -FilePath $EdgePath -ArgumentList $arguments -Wait -PassThru -NoNewWindow `
    -RedirectStandardOutput $stdout -RedirectStandardError $stderr

$dom = ""
if (Test-Path -LiteralPath $stdout) {
    $dom = [System.IO.File]::ReadAllText($stdout, [System.Text.Encoding]::UTF8)
}

if ($dom -notmatch "MEASURE_RESULT") {
    Write-Host "The page did not report a result."
    if ($dom -match "MEASURE_ERROR[^<]*") {
        Write-Host $Matches[0]
    }
    if (Test-Path -LiteralPath $stderr) {
        $err = [System.IO.File]::ReadAllText($stderr, [System.Text.Encoding]::UTF8)
        if ($err.Trim().Length -gt 0) {
            Write-Host "--- stderr (tail) ---"
            ($err -split "`n" | Select-Object -Last 10) | ForEach-Object { Write-Host $_ }
        }
    }
    exit 1
}

$match = [regex]::Match($dom, "MEASURE_RESULT (\{.*?\})\s*</pre>", [System.Text.RegularExpressions.RegexOptions]::Singleline)
if (!$match.Success) {
    Write-Host "Result block could not be parsed."
    exit 1
}

$payload = $match.Groups[1].Value | ConvertFrom-Json

Write-Host ""
Write-Host "=== measurements (panel vs viewport) ==="
Write-Host ("{0,-20} {1,-9} {2,7} {3,7} {4,8} {5,8} {6,8} {7,4} {8,8}" -f `
    "scenario", "tab", "stageH", "panelH", "bottom", "contentH", "viewH", "sb", "maxOff")

foreach ($row in $payload.measurements) {
    Write-Host ("{0,-20} {1,-9} {2,7} {3,7} {4,8} {5,8} {6,8} {7,4} {8,8}" -f `
        $row.scenario, $row.tab, $row.stageH, $row.panelH, $row.panelBottom, `
        $row.contentH, $row.viewH, $(if ($row.scrollbar) { "YES" } else { "no" }), $row.maxOffset)
}

Write-Host ""
Write-Host ("=== assertions: {0} total, {1} failed ===" -f $payload.assertions, $payload.failed)

$hard = @()
if ($payload.violations) { $hard = @($payload.violations) }

Write-Host ""
Write-Host ("=== layout violations (text overlap / squeeze): {0} total, {1} unique ===" -f $hard.Count, @($hard | Group-Object key).Count)
if ($hard.Count -gt 0) {
    $groups = $hard | Group-Object key | Sort-Object -Property @{ Expression = { $_.Count }; Descending = $true }
    foreach ($group in $groups) {
        $first = $group.Group[0]
        $tiers = ($group.Group | Select-Object -ExpandProperty tier -Unique) -join ","
        Write-Host ""
        Write-Host ("[{0}] x{1}  tiers={2}" -f $first.kind, $group.Count, $tiers)
        Write-Host ("   class/path : {0}" -f $first.path)
        Write-Host ("   where      : {0}" -f (($group.Group | Select-Object -ExpandProperty scenario -Unique) -join "; "))
        Write-Host ("   detail     : {0}" -f $first.detail)
        Write-Host ("   text       : {0}" -f $first.text)
    }
}

if ($payload.failed -gt 0 -or $hard.Count -gt 0) {
    if ($payload.failed -gt 0) {
        foreach ($failure in $payload.failures) {
            Write-Host ("  FAIL  {0}  [{1}]" -f $failure.name, $failure.detail)
        }
    }
    Write-Host ""
    Write-Host "panel measurement: FAIL"
    exit 1
}

Write-Host "  all assertions passed"
Write-Host ""
Write-Host "panel measurement: PASS"
exit 0
