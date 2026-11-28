param(
    [string]$UiRoot = ""
)

# Static compliance check for the cohtml UI engine.
#
# Every rule here was proven the hard way: cohtml either drops the declaration
# silently or the interaction simply never fires (see docs\PLAYBOOK.md). Because
# these failures are SILENT, a static check is far cheaper than finding them in
# game.
#
# Only "Unsupported CSS property / Unable to parse declaration" cases and the
# two silent JS/API traps are checked. Keep this file ASCII-only.

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UiRoot)) {
    $UiRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\ui\src")).Path
}

if (!(Test-Path -LiteralPath $UiRoot)) {
    throw "UI source folder was not found: $UiRoot"
}

$files = Get-ChildItem -LiteralPath $UiRoot -Recurse -File -Include *.ts, *.tsx, *.css

# name, regex, applies to (all | css)
$rules = @(
    @("CSS Grid", "display\s*:\s*grid|grid-template", "all"),
    @("grid track 1fr", "(^|[^\w])1fr", "all"),
    @("minmax()", "minmax\s*\(", "all"),
    @("repeat()", "repeat\s*\(", "all"),
    @("native range input", 'type\s*=\s*"range"|type\s*=\s*\{\s*"range"', "all"),
    @("native select/option", "<select|<option", "all"),
    @("display:inline-block", "display\s*:\s*inline-block", "all"),
    @("CSS order property", "(^|[;{\s])order\s*:\s*-?\d", "css"),
    @("align-self", "align-self\s*:", "css"),
    @(":disabled selector", ":disabled", "all"),
    @("font shorthand", "(^|[;{\s])font\s*:", "css"),
    @("CSS min()/max()/clamp()", "(^|[;:(\s])(min|max|clamp)\s*\(", "css"),
    @("-webkit-scrollbar", "-webkit-scrollbar", "all"),
    @("word-break", "word-break\s*:", "css"),
    @("font-variant-numeric", "font-variant-numeric", "all"),
    @("scrollbar-width/color", "scrollbar-width|scrollbar-color", "css"),
    @("font-size:inherit", "font-size\s*:\s*inherit", "css"),
    @("align-items:baseline", "align-items\s*:\s*baseline", "css"),
    @("toLocaleString (silently prints raw floats)", "toLocaleString", "all"),
    @("bindTriggerWithArgs (mismatches RawTriggerBinding)", "bindTriggerWithArgs", "all")
)

Write-Host ("cohtml compliance check over {0} file(s)" -f $files.Count)
$violations = 0

foreach ($rule in $rules) {
    $name = $rule[0]
    $regex = [regex]$rule[1]
    $scope = $rule[2]
    $hits = @()

    foreach ($file in $files) {
        $isCss = $file.Extension -eq ".css"
        if ($scope -eq "css" -and !$isCss) { continue }

        # Track block comments so that explanatory text in a comment (for example
        # a note saying "do not use <select> here") is not reported as a
        # violation. Line numbers are preserved because state is tracked per line.
        $inBlockComment = $false
        $lineNumber = 0
        foreach ($line in [System.IO.File]::ReadAllLines($file.FullName, [System.Text.Encoding]::UTF8)) {
            $lineNumber += 1
            $trimmed = $line.Trim()

            if ($inBlockComment) {
                if ($trimmed -match '\*/') { $inBlockComment = $false }
                continue
            }

            $text = $line
            $blockStart = $trimmed.IndexOf("/*")
            if ($blockStart -ge 0) {
                if ($trimmed.IndexOf("*/", $blockStart) -lt 0) { $inBlockComment = $true }
                $text = $line.Substring(0, $line.IndexOf("/*"))
            }

            $code = $text
            if (!$isCss) {
                $lineComment = $code.IndexOf("//")
                if ($lineComment -ge 0) { $code = $code.Substring(0, $lineComment) }
            }

            if ($code.Trim().Length -eq 0) { continue }
            if ($regex.IsMatch($code)) {
                $hits += ("{0}:{1}  {2}" -f $file.Name, $lineNumber, $code.Trim())
            }
        }
    }

    if ($hits.Count -eq 0) {
        Write-Host ("  {0,-46} OK" -f $name)
    }
    else {
        $violations += $hits.Count
        Write-Host ("  {0,-46} {1} hit(s)" -f $name, $hits.Count)
        $hits | Select-Object -First 3 | ForEach-Object { Write-Host ("      " + $_) }
    }
}

Write-Host ""
if ($violations -eq 0) {
    Write-Host "cohtml compliance: PASS"
    exit 0
}

Write-Host ("cohtml compliance: {0} violation(s)" -f $violations)
exit 1
