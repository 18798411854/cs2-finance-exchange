param(
    [string]$EdgePath = "",
    [switch]$SkipBuild,
    [switch]$Diag,
    [string[]]$Tiers = @("800x600", "1024x768", "1280x800", "1366x768", "1600x900", "1920x1080", "2560x1080", "3440x1440", "3840x2160")
)

# Real-render layout audit for the MAIN exchange UI.
#
# Why: "text overlapping / squeezed / clipped" cannot be judged by reading CSS.
# This script bundles the REAL panel components (same css-loader module hashing as
# the game build) and loads the bundle in headless Chromium (Microsoft Edge, already
# installed on Windows) at representative viewport tiers, then reports every violation found
# by tools\panel-measure\audit.ts. Default tiers cover small windows, laptops,
# standard desktops, ultrawide and 4K; pass -Tiers to narrow the run.
#
# Keep this file ASCII-only (PowerShell 5.1 reads .ps1 via the system code page).

$ErrorActionPreference = "Stop"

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

if (!$SkipBuild) {
    Write-Host "=== bundling the audit page (real components + real class hashes) ==="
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
$uri = ([System.Uri]$html).AbsoluteUri

$allViolations = @()
$allDiag = @()
$totalAssertions = 0
$failedAssertions = @()
$tierRows = @()

foreach ($tier in $Tiers) {
    $parts = $tier -split "x"
    $width = [int]$parts[0]
    $height = [int]$parts[1]

    $stdout = Join-Path $here ("_dom_{0}.txt" -f $tier)
    $stderr = Join-Path $here ("_dom_{0}.err.txt" -f $tier)
    $profile = Join-Path $env:TEMP ("fx-layout-audit-" + $tier)

    Write-Host ""
    Write-Host ("=== rendering at {0} (real layout engine) ===" -f $tier)

    $arguments = @(
        "--headless=new",
        "--disable-gpu",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-extensions",
        "--user-data-dir=$profile",
        ("--window-size={0},{1}" -f $width, $height),
        "--virtual-time-budget=120000",
        "--run-all-compositor-stages-before-draw",
        "--dump-dom",
        $uri
    )

    if (Test-Path -LiteralPath $stdout) { Remove-Item -LiteralPath $stdout -Force }
    if (Test-Path -LiteralPath $stderr) { Remove-Item -LiteralPath $stderr -Force }

    $process = Start-Process -FilePath $EdgePath -ArgumentList $arguments -Wait -PassThru -NoNewWindow `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr

    $dom = ""
    if (Test-Path -LiteralPath $stdout) {
        $dom = [System.IO.File]::ReadAllText($stdout, [System.Text.Encoding]::UTF8)
    }

    if ($dom -notmatch "MEASURE_RESULT") {
        Write-Host ("  the page did not report a result at {0}" -f $tier)
        if ($dom -match "MEASURE_ERROR[^<]*") { Write-Host ("  " + $Matches[0]) }
        if ($dom -match "MEASURE_REJECT[^<]*") { Write-Host ("  " + $Matches[0]) }
        if (Test-Path -LiteralPath $stderr) {
            $err = [System.IO.File]::ReadAllText($stderr, [System.Text.Encoding]::UTF8)
            if ($err.Trim().Length -gt 0) {
                Write-Host "  --- stderr (tail) ---"
                ($err -split "`n" | Select-Object -Last 12) | ForEach-Object { Write-Host ("  " + $_) }
            }
        }
        exit 1
    }

    $match = [regex]::Match($dom, "MEASURE_RESULT (\{.*?\})\s*</pre>", [System.Text.RegularExpressions.RegexOptions]::Singleline)
    if (!$match.Success) {
        Write-Host "  result block could not be parsed."
        exit 1
    }

    $payload = $match.Groups[1].Value | ConvertFrom-Json
    $jsonPath = Join-Path $here ("_tier_{0}.json" -f $tier)
    [System.IO.File]::WriteAllText($jsonPath, $match.Groups[1].Value, (New-Object System.Text.UTF8Encoding($false)))

    $totalAssertions += [int]$payload.assertions
    foreach ($failure in $payload.failures) {
        $failedAssertions += [pscustomobject]@{ tier = $tier; name = $failure.name; detail = $failure.detail }
    }

    $count = 0
    if ($payload.violations) { $count = @($payload.violations).Count }
    $ellipsis = 0
    if ($payload.info) { $ellipsis = [int]$payload.info.ellipsis }

    $tierRows += [pscustomobject]@{
        tier = $tier
        viewport = ("{0}x{1}" -f $payload.viewport.width, $payload.viewport.height)
        scenarios = @($payload.scenarios).Count
        violations = $count
        ellipsis = $ellipsis
    }

    if ($payload.violations) {
        foreach ($item in $payload.violations) {
            $allViolations += [pscustomobject]@{
                tier = $tier
                kind = $item.kind
                scenario = $item.scenario
                path = $item.path
                text = $item.text
                detail = $item.detail
                key = $item.key
            }
        }
    }

    if ($payload.diag) {
        foreach ($item in $payload.diag) {
            $allDiag += [pscustomobject]@{
                name = $item.name
                tier = $tier
                scenario = $item.scenario
                w = $item.w
                h = $item.h
                scrollW = $item.scrollW
                clientW = $item.clientW
                scrollH = $item.scrollH
                clientH = $item.clientH
            }
        }
    }
}

Write-Host ""
Write-Host "=== per-tier totals ==="
Write-Host ("{0,-12} {1,-12} {2,10} {3,12} {4,10}" -f "tier", "viewport", "scenarios", "violations", "ellipsis")
foreach ($row in $tierRows) {
    Write-Host ("{0,-12} {1,-12} {2,10} {3,12} {4,10}" -f $row.tier, $row.viewport, $row.scenarios, $row.violations, $row.ellipsis)
}

if ($Diag) {
    Write-Host ""
    Write-Host "=== key container geometry (X = content wider than box, Y = content taller than box) ==="
    Write-Host ("{0,-16} {1,-11} {2,-10} {3,10} {4,10} {5,8} {6}" -f "name", "tier", "scenario", "w/clientW", "h/clientH", "flags", "note")
    foreach ($row in $allDiag) {
        $flags = ""
        if ($row.scrollW -gt $row.clientW + 1) { $flags += "X" }
        if ($row.scrollH -gt $row.clientH + 1) { $flags += "Y" }
        $note = ""
        if ($flags -ne "") { $note = ("scrollW={0} scrollH={1}" -f $row.scrollW, $row.scrollH) }
        Write-Host ("{0,-16} {1,-11} {2,-10} {3,10} {4,10} {5,8} {6}" -f `
            $row.name, $row.tier, $row.scenario, `
            ("{0}/{1}" -f $row.w, $row.clientW), ("{0}/{1}" -f $row.h, $row.clientH), $flags, $note)
    }
}

Write-Host ""
Write-Host ("=== assertions: {0} total, {1} failed ===" -f $totalAssertions, @($failedAssertions).Count)
foreach ($failure in $failedAssertions) {
    Write-Host ("  FAIL  [{0}] {1}  ({2})" -f $failure.tier, $failure.name, $failure.detail)
}

$hard = @($allViolations | Where-Object { $_.kind -ne "ellipsis" })

if (@($hard).Count -gt 0) {
    Write-Host ""
    Write-Host ("=== violations (grouped): {0} total, {1} unique ===" -f @($hard).Count, @($hard | Group-Object key).Count)
    $groups = $hard | Group-Object key | Sort-Object -Property @{ Expression = { $_.Count }; Descending = $true }
    foreach ($group in $groups) {
        $first = $group.Group[0]
        $tiers = ($group.Group | Select-Object -ExpandProperty tier -Unique) -join ","
        $scenarios = ($group.Group | Select-Object -ExpandProperty scenario -Unique) -join "; "
        Write-Host ""
        Write-Host ("[{0}] x{1}  tiers={2}" -f $first.kind, $group.Count, $tiers)
        Write-Host ("   class/path : {0}" -f $first.path)
        Write-Host ("   where      : {0}" -f $scenarios)
        Write-Host ("   detail     : {0}" -f $first.detail)
        Write-Host ("   text       : {0}" -f $first.text)
    }
    Write-Host ""
    Write-Host "layout audit: FAIL"
    exit 1
}

if (@($failedAssertions).Count -gt 0) {
    Write-Host ""
    Write-Host "layout audit: FAIL (assertions)"
    exit 1
}

Write-Host ""
Write-Host "  no clipping / overlap / vertical-text / viewport overflow found"
Write-Host ""
Write-Host "layout audit: PASS"
exit 0
