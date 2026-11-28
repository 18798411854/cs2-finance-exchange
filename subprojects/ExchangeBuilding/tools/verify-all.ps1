param(
    [switch]$WithInstall
)

# Self-check for the ExchangeBuilding PROBE sub-project.
#
# This is a probe, not a product mod: there is no UI, no contract and no cohtml
# surface to verify, so the suite is intentionally small - build + domain tests +
# the script encoding guard. Installation stays opt-in.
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

Run-Step "C# build" $sub "build-csharp.cmd"
Run-Step "domain tests" $sub "tests\run-domain-tests.cmd"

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
    Write-Host ""
    Write-Host "=== install ==="
    Write-Host "  The probe has no installer on purpose; copy dist\\ExchangeBuilding into the CS2 local mods folder manually."
}
else {
    Write-Host ""
    Write-Host "=== install skipped (probe is installed manually by the author) ==="
}

Write-Host ""
if ($failed.Count -eq 0) {
    Write-Host "verify-all: PASS"
    Write-Host "Then load a THROWAWAY save, open the build menu, and read:"
    Write-Host "  <user data>\\Logs\\ExchangeBuilding.Mod.log"
    exit 0
}

Write-Host ("verify-all: {0} step(s) failed:" -f $failed.Count)
$failed | ForEach-Object { Write-Host ("  - " + $_) }
exit 1
