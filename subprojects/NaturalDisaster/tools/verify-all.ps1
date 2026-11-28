param(
    [switch]$WithInstall
)

# End-to-end verification for the NaturalDisaster sub-project.
#
# This mod is STANDALONE: it never builds or touches the main exchange mod.
# The market link is a reflection bridge that degrades gracefully when the
# main mod is absent, so the whole verification runs without it.
#
# Installation is NOT part of the default run: the author installs and tests
# in game manually. Pass -WithInstall to copy the build into the CS2 user data
# folder and enable it in the active playset.
#
# Keep this file ASCII-only (PowerShell 5.1 reads .ps1 via the system code page).

$ErrorActionPreference = "Continue"

$sub = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path

$failed = @()

function Run-Step([string]$title, [string]$workdir, [string]$command) {
    Write-Host ""
    Write-Host ("=== {0} ===" -f $title)
    Push-Location $workdir
    try {
        $output = cmd /c $command 2>&1
        $code = $LASTEXITCODE
        $output | Select-Object -Last 12 | ForEach-Object { Write-Host ("  " + $_) }
        if ($code -ne 0) {
            Write-Host ("  -> FAILED (exit {0})" -f $code)
            $script:failed += $title
        }
        else {
            Write-Host "  -> OK"
        }
    }
    finally {
        Pop-Location
    }
}

# Same as Run-Step but exit code 2 means "prerequisite missing" (e.g. no Edge),
# which is a SKIP instead of a failure: the real-render measurement is an extra
# guarantee, not a build dependency.
function Run-Step-Optional([string]$title, [string]$workdir, [string]$command) {
    Write-Host ""
    Write-Host ("=== {0} ===" -f $title)
    Push-Location $workdir
    try {
        $output = cmd /c $command 2>&1
        $code = $LASTEXITCODE
        $output | Select-Object -Last 20 | ForEach-Object { Write-Host ("  " + $_) }
        if ($code -eq 2) {
            Write-Host "  -> SKIPPED (prerequisite missing)"
        }
        elseif ($code -ne 0) {
            Write-Host ("  -> FAILED (exit {0})" -f $code)
            $script:failed += $title
        }
        else {
            Write-Host "  -> OK"
        }
    }
    finally {
        Pop-Location
    }
}

Run-Step "contract cross-check" $sub "tools\verify-contract.cmd"
Run-Step "cohtml compliance check" $sub "tools\check-cohtml.cmd"
Run-Step "C# build" $sub "build-csharp.cmd"
Run-Step "domain tests" $sub "tests\run-domain-tests.cmd"
Run-Step "UI build" $sub "build-ui.cmd"
# Guard: the built CSS must not declare font-family (cohtml would fall back to a
# font without CJK glyphs and every Chinese label would become a tofu box).
Run-Step-Optional "dist CSS font-family guard" $sub "tools\check-no-font-family.cmd"

# Real-render proof that the panel cannot clip: bundles the REAL panel
# components, renders them in headless Chromium and asserts, per tab and at
# 2560x1600 / 1920x1080, that "content fits => no scrollbar" and
# "content overflows => scrollbar appears and dragging moves the offset".
# Skipped (not failed) when Microsoft Edge is not installed.
Run-Step-Optional "panel overflow measurement (real Chromium)" $sub "tools\panel-measure\measure.cmd"

# Guard the mistake that already bit once: non-ASCII bytes inside .cmd / .ps1
# files make cmd.exe mis-parse them under an OEM code page (it can even split a
# quoted line in half). Only script files are checked - source files such as
# .cs / .tsx legitimately contain non-ASCII comments.
#
# The scan is intentionally NOT recursive: recursing into the ui folder would
# walk the node_modules junction, which raises UnauthorizedAccessException.
Write-Host ""
Write-Host "=== script encoding check (must stay pure ASCII) ==="
$scriptRoots = @($sub, (Join-Path $sub "tools"), (Join-Path $sub "tests"))
$scripts = @()
foreach ($root in $scriptRoots) {
    if (!(Test-Path -LiteralPath $root)) { continue }
    $scripts += Get-ChildItem -LiteralPath $root -File -ErrorAction SilentlyContinue |
        Where-Object { $_.Extension -eq ".cmd" -or $_.Extension -eq ".ps1" }
}

$nonAsciiFiles = @()
foreach ($file in $scripts) {
    $bytes = [System.IO.File]::ReadAllBytes($file.FullName)
    $count = 0
    foreach ($b in $bytes) { if ($b -gt 127) { $count += 1 } }
    if ($count -gt 0) {
        $nonAsciiFiles += ("{0} ({1} bytes)" -f $file.Name, $count)
    }
}

Write-Host ("  scanned {0} script file(s)" -f $scripts.Count)
if ($nonAsciiFiles.Count -eq 0) {
    Write-Host "  -> OK"
}
else {
    Write-Host ("  -> FAILED: " + ($nonAsciiFiles -join ", "))
    $failed += "script encoding check"
}

if ($WithInstall) {
    Run-Step "install" $sub "tools\install-to-cs2.cmd"
}
else {
    Write-Host ""
    Write-Host "=== install skipped (pass -WithInstall to copy into the CS2 user data folder) ==="
}

Write-Host ""
if ($failed.Count -eq 0) {
    Write-Host "verify-all: PASS"
    Write-Host "In-game check (author runs this manually):"
    Write-Host "  <user data>\Logs\Modding.log          (mods loaded)"
    Write-Host "  <user data>\Logs\UI.log               (UI warnings / console output)"
    Write-Host "  <user data>\Logs\NaturalDisaster.Mod.log (this mod's own log)"
    exit 0
}

Write-Host ("verify-all: {0} step(s) failed:" -f $failed.Count)
$failed | ForEach-Object { Write-Host ("  - " + $_) }
exit 1
