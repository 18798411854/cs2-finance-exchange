param(
    [switch]$SkipInstall
)

# End-to-end verification for the sub-project and the main mod it bridges to.
#   contract cross-check -> main build/tests -> sub build/tests -> install
# It does NOT restart the game; run tools\restart-game-safely.cmd when you want
# the new build to take effect.
#
# Keep this file ASCII-only (PowerShell 5.1 reads .ps1 via the system code page).

$ErrorActionPreference = "Continue"

$sub = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$repo = (Resolve-Path (Join-Path $sub "..\..")).Path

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

Run-Step "contract cross-check" $sub "tools\verify-contract.cmd"
Run-Step "cohtml compliance check" $sub "tools\check-cohtml.cmd"
Run-Step "main mod C# build" $repo "build-csharp.cmd"
Run-Step "main mod domain tests" $repo "tests\run-domain-tests.cmd"
Run-Step "sub-project C# build" $sub "build-csharp.cmd"
Run-Step "sub-project domain tests" $sub "tests\run-domain-tests.cmd"
Run-Step "sub-project UI build" $sub "build-ui.cmd"
Run-Step "offline panel render (all tabs)" $sub "tools\panel-repro.cmd"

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

if (!$SkipInstall) {
    Run-Step "install main mods" $repo "tools\install-to-cs2.cmd"
    Run-Step "install sub-project" $sub "tools\install-to-cs2.cmd"
}
else {
    Write-Host ""
    Write-Host "=== install skipped (-SkipInstall) ==="
}

Write-Host ""
if ($failed.Count -eq 0) {
    Write-Host "verify-all: PASS"
    Write-Host "Run tools\restart-game-safely.cmd to load the new build, then check the logs:"
    Write-Host "  <user data>\Logs\Modding.log       (mods loaded)"
    Write-Host "  <user data>\Logs\UI.log            (UI warnings / console output)"
    Write-Host "  <user data>\Logs\ExchangeExtension.Mod.log (this mod's own log)"
    exit 0
}

Write-Host ("verify-all: {0} step(s) failed:" -f $failed.Count)
$failed | ForEach-Object { Write-Host ("  - " + $_) }
exit 1
