param(
    [string]$Query = "scene=main",
    [string]$Out = "",
    [int]$Width = 1920,
    [int]$Height = 1080,
    [switch]$DumpDom,
    [switch]$SkipBuild,
    [string]$EdgePath = ""
)

# One screenshot of the panel-shot page for an arbitrary query string.
# Used by the 0.5.5 color line (up / down 分时场景, 滑块改前改后).
# Keep this file ASCII-only.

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

if (!$SkipBuild) {
    Write-Host "=== bundling the screenshot page ==="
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
$uri = ([System.Uri]$html).AbsoluteUri + "?" + $Query
$profile = Join-Path $env:TEMP ("fx-shot-color-" + [guid]::NewGuid().ToString("N"))

$arguments = @(
    "--headless=new",
    "--disable-gpu",
    "--no-first-run",
    "--no-default-browser-check",
    "--disable-extensions",
    "--hide-scrollbars",
    "--force-device-scale-factor=1",
    "--user-data-dir=$profile",
    ("--window-size={0},{1}" -f $Width, $Height),
    "--virtual-time-budget=12000",
    "--run-all-compositor-stages-before-draw"
)

if ($DumpDom) {
    $arguments += "--dump-dom"
}
else {
    if (Test-Path -LiteralPath $Out) { Remove-Item -LiteralPath $Out -Force }
    $arguments += ("--screenshot={0}" -f $Out)
}
$arguments += $uri

if ($DumpDom) {
    $stdout = Join-Path $env:TEMP ("fx-shot-dom-" + [guid]::NewGuid().ToString("N") + ".txt")
    $stderr = Join-Path $env:TEMP ("fx-shot-dom-" + [guid]::NewGuid().ToString("N") + ".err.txt")
    Start-Process -FilePath $EdgePath -ArgumentList $arguments -Wait -NoNewWindow `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr | Out-Null
    $dom = [System.IO.File]::ReadAllText($stdout, [System.Text.Encoding]::UTF8)
    $match = [regex]::Match($dom, 'id="shot-state"[^>]*>(.*?)</pre>', [System.Text.RegularExpressions.RegexOptions]::Singleline)
    if ($match.Success) {
        [System.IO.File]::WriteAllText((Join-Path $here "last-state.json"), $match.Groups[1].Value, (New-Object System.Text.UTF8Encoding($false)))
        Write-Output $match.Groups[1].Value
    }
    else {
        $errMatch = [regex]::Match($dom, "SHOT_ERROR[^<]*")
        if ($errMatch.Success) { Write-Output $errMatch.Value }
        Write-Output "no shot-state marker"
    }
    exit 0
}

Start-Process -FilePath $EdgePath -ArgumentList $arguments -Wait -NoNewWindow | Out-Null
if (!(Test-Path -LiteralPath $Out)) {
    Write-Host "  screenshot was not written."
    exit 1
}
$size = (Get-Item -LiteralPath $Out).Length
Write-Host ("  wrote {0} ({1} bytes)" -f $Out, $size)
exit 0
