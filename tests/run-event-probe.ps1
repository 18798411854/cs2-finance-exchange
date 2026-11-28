# Event-effectiveness probe runner (docs/MARKET-EVENT-EXPANSION.md step 3).
#
# Standalone on purpose: tests\DomainSmokeTests.cs is one long Run() chain, so a single
# unrelated red assertion blocks every event check behind it. This probe compiles the
# domain sources (globbed, so new src\Domain\*.cs files are picked up automatically)
# plus EventProbeTests.cs and verifies EVERY catalog event on its own.
#
#   run-event-probe.cmd           -> assertions (exit code 1 if any event is ineffective)
#   run-event-probe.cmd report    -> print the measurement table only (parameter tuning)
#
# Keep this file ASCII-only.
$ErrorActionPreference = 'Stop'

$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}

if (-not (Test-Path $csc)) {
    Write-Host ("csc.exe not found under " + $env:SystemRoot)
    exit 1
}

$sources = @()
$sources += (Get-ChildItem (Join-Path $root 'src\Domain') -Filter '*.cs' -Recurse -File |
    Sort-Object FullName | ForEach-Object { $_.FullName })
$sources += (Join-Path $PSScriptRoot 'EventProbeTests.cs')

$out = Join-Path $PSScriptRoot 'EventProbeTests.exe'
$cscArgs = @('/nologo', '/target:exe', ('/out:' + $out), '/reference:System.dll', '/reference:System.Core.dll') + $sources

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

$runArgs = @()
if ($args.Count -gt 0) {
    $runArgs += [string]$args[0]
}

& $out $runArgs
exit $LASTEXITCODE
