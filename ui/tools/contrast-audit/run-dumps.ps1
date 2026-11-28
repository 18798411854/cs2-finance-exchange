param(
    [string]$EdgePath = "",
    [switch]$SkipBuild,
    [switch]$MainOnly,
    [string]$OutDir = ""
)

# Step 1 of the contrast audit: capture computed styles from the REAL rendered panels.
#
# For every project the already-built harness bundle (panel-shot / panel-measure) is
# loaded in headless Chromium through tools\contrast-audit\dump.html, which walks the
# live DOM and records the computed text colour, the composited backdrop (all ancestor
# background layers, rgba included), font size/weight and any inline colour literals.
#
# Output: ui\tools\contrast-audit\dumps\<project>.json  (+ the raw --dump-dom capture)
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
        if (Test-Path -LiteralPath $candidate) { $EdgePath = $candidate; break }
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
    $OutDir = Join-Path $here "dumps"
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path

$dumpPage = Join-Path $here "dump.html"
$dumpUri = ([System.Uri]$dumpPage).AbsoluteUri

# project = @{ name; harnessDir; js; css; scenes }
$projects = @(
    @{
        name = "main"
        harness = "ui\tools\panel-shot"
        js = "build/shot.js"
        css = "build/shot.css"
        scenes = @("main", "tab0", "tab1", "tab2", "tab3", "tab4", "tab5", "tab6", "tab7", "tab8", "bank")
    },
    @{
        name = "extension"
        harness = "subprojects\ExchangeExtension\tools\panel-measure"
        js = "build/measure.js"
        css = "build/measure.css"
        scenes = @("default")
    },
    @{
        name = "disaster"
        harness = "subprojects\NaturalDisaster\tools\panel-measure"
        js = "build/measure.js"
        css = "build/measure.css"
        scenes = @("default")
    },
    @{
        name = "citizen"
        harness = "citizen-ui\tools\panel-measure"
        js = "build/measure.js"
        css = "build/measure.css"
        scenes = @("default")
    }
)

function Invoke-Dump {
    param([string]$Query, [string]$OutFile, [string]$Profile, [string]$Width, [string]$Height)

    $uri = $dumpUri + "?" + $Query
    if (Test-Path -LiteralPath $OutFile) { Remove-Item -LiteralPath $OutFile -Force }
    $arguments = @(
        "--headless=new",
        "--disable-gpu",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-extensions",
        "--hide-scrollbars",
        "--force-device-scale-factor=1",
        ("--user-data-dir=" + $Profile),
        ("--window-size=" + $Width + "," + $Height),
        "--virtual-time-budget=25000",
        "--run-all-compositor-stages-before-draw",
        "--dump-dom",
        $uri
    )
    Start-Process -FilePath $EdgePath -ArgumentList $arguments -Wait -NoNewWindow -RedirectStandardOutput $OutFile | Out-Null
    return (Test-Path -LiteralPath $OutFile)
}

$failed = @()

foreach ($project in $projects) {
    if ($MainOnly -and $project.name -ne "main") { continue }
    $harnessDir = Join-Path $repo $project.harness
    if (!(Test-Path -LiteralPath $harnessDir)) {
        Write-Host ("[{0}] harness folder missing: {1}" -f $project.name, $harnessDir)
        $failed += $project.name
        continue
    }

    if (!$SkipBuild) {
        Write-Host ("=== rebuilding harness bundle for {0} ===" -f $project.name)
        $env:PATH = (Join-Path $repo ".tools\node") + ";" + $env:PATH
        Push-Location $harnessDir
        try {
            & $node $webpackCli --config (Join-Path $harnessDir "webpack.config.js") | Out-Null
            if ($LASTEXITCODE -ne 0) {
                Write-Host ("  webpack failed for {0}" -f $project.name)
                $failed += $project.name
                continue
            }
        }
        finally { Pop-Location }
    }

    $bundleJs = Join-Path $harnessDir $project.js
    $bundleCss = Join-Path $harnessDir $project.css
    if (!(Test-Path -LiteralPath $bundleJs)) {
        Write-Host ("[{0}] bundle missing: {1}" -f $project.name, $bundleJs)
        $failed += $project.name
        continue
    }
    # NOTE: the base URI must end with a separator, otherwise the last segment is
    # treated as a file name and the relative path loses its "../".
    $hereUri = [System.Uri]($here.TrimEnd("\") + "\")
    $relJs = $hereUri.MakeRelativeUri([System.Uri]$bundleJs).ToString()
    $relCss = $hereUri.MakeRelativeUri([System.Uri]$bundleCss).ToString()

    $rows = New-Object System.Collections.ArrayList
    $meta = @()
    foreach ($scene in $project.scenes) {
        $query = "js=" + [uri]::EscapeDataString($relJs) + "&css=" + [uri]::EscapeDataString($relCss)
        if ($scene -ne "default") {
            if ($scene -like "tab*") {
                $query += "&scene=main&tab=" + $scene.Substring(3)
            }
            else {
                $query += "&scene=" + $scene
            }
        }
        $raw = Join-Path $OutDir ($project.name + "__" + $scene + ".dom.txt")
        $profile = Join-Path $env:TEMP ("fx-contrast-" + $project.name + "-" + $scene)
        Write-Host ("  [{0}] scene {1} ..." -f $project.name, $scene)
        Invoke-Dump -Query $query -OutFile $raw -Profile $profile -Width "1920" -Height "1080" | Out-Null
        if (!(Test-Path -LiteralPath $raw)) {
            Write-Host ("    no dump written for {0}/{1}" -f $project.name, $scene)
            continue
        }
        $text = [System.IO.File]::ReadAllText($raw, [System.Text.Encoding]::UTF8)
        $markerIndex = $text.LastIndexOf("AUDIT_JSON_PAYLOAD ")
        if ($markerIndex -lt 0) {
            Write-Host ("    no AUDIT_JSON_PAYLOAD marker for {0}/{1}" -f $project.name, $scene)
            Remove-Item -LiteralPath $raw -Force
            continue
        }
        $start = $markerIndex + "AUDIT_JSON_PAYLOAD ".Length
        $end = $text.IndexOf("</pre>", $start)
        if ($end -lt 0) { $end = $text.Length }
        $json = $text.Substring($start, $end - $start)
        try {
            $payload = $json | ConvertFrom-Json
        }
        catch {
            Write-Host ("    payload was not valid JSON for {0}/{1}" -f $project.name, $scene)
            continue
        }
        $rowCount = @($payload.rows).Count
        Write-Host ("    json={0} payloadType={1} rows={2}" -f $json.Length, $payload.GetType().Name, $rowCount)
        foreach ($row in @($payload.rows)) {
            $row | Add-Member -NotePropertyName scene -NotePropertyValue $scene -Force
            [void]$rows.Add($row)
        }
        $meta += ("{0}:{1}" -f $scene, $rowCount)
        Remove-Item -LiteralPath $raw -Force
    }

    $outFile = Join-Path $OutDir ($project.name + ".json")
    $document = [pscustomobject]@{
        project = $project.name
        captured = (Get-Date).ToString("s")
        scenes = $meta
        rows = $rows
    }
    $jsonOut = $document | ConvertTo-Json -Depth 6 -Compress
    [System.IO.File]::WriteAllText($outFile, $jsonOut, (New-Object System.Text.UTF8Encoding($false)))
    Write-Host ("  -> {0} rows={1}  scenes={2}" -f $outFile, $rows.Count, ($meta -join " "))
}

Write-Host ""
if ($failed.Count -gt 0) {
    Write-Host ("dump: FAIL (" + ($failed -join ", ") + ")")
    exit 1
}
Write-Host "dump: PASS"
exit 0
