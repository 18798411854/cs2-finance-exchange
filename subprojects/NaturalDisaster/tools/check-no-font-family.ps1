param()

# Guard: the built CSS must never declare font-family.
#
# Why: cohtml resolves `font-family: inherit` on elements like <button> onto a font
# that has no CJK glyphs, which turns every Chinese label into tofu boxes (main mod
# hit exactly this: 8 Chinese characters became 8 boxes). The correct approach is to
# declare NO font-family at all and let the game's CJK-capable default apply.
#
# Exit codes: 0 = clean, 1 = found declarations, 2 = nothing to check (skip).
# Keep this file ASCII-only.

$ErrorActionPreference = "Continue"

$sub = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$dist = Join-Path $sub "dist\NaturalDisaster"

if (!(Test-Path -LiteralPath $dist)) {
    Write-Host "  dist folder not found, nothing to check: $dist"
    exit 2
}

$cssFiles = @(Get-ChildItem -LiteralPath $dist -Filter *.css -File -Recurse -ErrorAction SilentlyContinue)
if ($cssFiles.Count -eq 0) {
    Write-Host "  no built CSS found under $dist"
    exit 2
}

$total = 0
$violations = @()

foreach ($file in $cssFiles) {
    $text = [System.IO.File]::ReadAllText($file.FullName)
    # "font-family" also matches inside other identifiers, which is fine: any hit is suspicious.
    $count = ([regex]::Matches($text, "font-family", [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)).Count
    $weight = ([regex]::Matches($text, "[^-]font\s*:", [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)).Count
    $total += $count

    $status = "ok"
    if ($count -gt 0) { $status = "FONT-FAMILY x$count" }
    Write-Host ("  {0}: {1} bytes, font-family={2}, font-shorthand={3} -> {4}" -f $file.Name, $text.Length, $count, $weight, $status)

    if ($count -gt 0) {
        $violations += ("{0} ({1} hit(s))" -f $file.Name, $count)
    }
}

Write-Host ("  scanned {0} built CSS file(s), font-family total = {1}" -f $cssFiles.Count, $total)

if ($violations.Count -gt 0) {
    Write-Host ("  -> FAILED: " + ($violations -join ", "))
    Write-Host "  Remove every font-family declaration; do not replace it with another family."
    Write-Host "  Cohtml then inherits the game's CJK-capable font and Chinese stays readable."
    exit 1
}

Write-Host "  -> OK (no font-family in the built CSS)"
exit 0
