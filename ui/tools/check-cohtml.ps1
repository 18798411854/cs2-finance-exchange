param(
    [string]$UiRoot = ""
)

# Static compliance check for the cohtml UI engine over BUILT artifacts.
#
# The subproject checker (subprojects\ExchangeExtension\tools\check-cohtml.ps1)
# only scans that subproject folder, so the root ui\ product needs its own pass.
# Rules are the same ones proven the hard way in docs\PLAYBOOK.md section 2/3:
# cohtml drops these declarations silently, so a static check is cheaper than
# discovering them in game.
#
# Keep this file ASCII-only.

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UiRoot)) {
    $UiRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
}

$dist = Join-Path $UiRoot "..\dist\FinanceExchange"
$mjs = Join-Path $dist "FinanceExchange.mjs"
$css = Join-Path $dist "FinanceExchange.css"

if (!(Test-Path -LiteralPath $mjs)) { throw "Built bundle not found: $mjs" }
if (!(Test-Path -LiteralPath $css)) { throw "Built stylesheet not found: $css" }

$rules = @(
    @("native range input", "<input[^>]*range|type\s*:\s*[""']range[""']"),
    @("toLocaleString", "toLocaleString"),
    @("bindTriggerWithArgs", "bindTriggerWithArgs"),
    @("CSS Grid", "display\s*:\s*grid|grid-template"),
    @("grid track 1fr", "(^|[^\w])1fr"),
    @("minmax()", "minmax\s*\("),
    @("repeat()", "repeat\s*\("),
    @("display:inline-block", "display\s*:\s*inline-block"),
    @("CSS order property", "(^|[;{\s])order\s*:\s*-?\d"),
    @("align-self", "align-self\s*:"),
    @(":disabled selector", ":disabled"),
    @("font shorthand", "(^|[;{\s])font\s*:"),
    @("CSS min()/max()/clamp()", "(^|[;:(\s])(min|max|clamp)\s*\("),
    @("-webkit-scrollbar", "-webkit-scrollbar"),
    @("word-break", "word-break\s*:"),
    @("font-variant-numeric", "font-variant-numeric"),
    @("scrollbar-width/color", "scrollbar-width|scrollbar-color"),
    @("font-size:inherit", "font-size\s*:\s*inherit"),
    @("align-items:baseline", "align-items\s*:\s*baseline")
)

$targets = @(
    @("mjs", $mjs),
    @("css", $css)
)

Write-Host ("cohtml compliance check over built artifacts in {0}" -f $dist)
Write-Host ("  mjs = {0} bytes" -f (Get-Item -LiteralPath $mjs).Length)
Write-Host ("  css = {0} bytes" -f (Get-Item -LiteralPath $css).Length)
Write-Host ""

$violations = 0

foreach ($rule in $rules) {
    $name = $rule[0]
    $regex = [regex]$rule[1]
    $total = 0
    $samples = @()

    foreach ($target in $targets) {
        $label = $target[0]
        $path = $target[1]
        # Read whole-file: the built output is minified, so line-by-line
        # scanning would miss every declaration sharing one giant line.
        $text = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
        $matches = $regex.Matches($text)
        $total += $matches.Count
        foreach ($m in $matches) {
            if ($samples.Count -ge 3) { break }
            $start = [Math]::Max(0, $m.Index - 40)
            $length = [Math]::Min(90, $text.Length - $start)
            $samples += ("{0}: ...{1}..." -f $label, $text.Substring($start, $length).Replace("`r", " ").Replace("`n", " "))
        }
    }

    if ($total -eq 0) {
        Write-Host ("  {0,-34} OK (0)" -f $name)
    }
    else {
        $violations += $total
        Write-Host ("  {0,-34} {1} hit(s)" -f $name, $total)
        $samples | ForEach-Object { Write-Host ("      " + $_) }
    }
}

Write-Host ""
# ---- v3.22: duplicated section-header guard (player screenshot) ----
# The bank panel rendered the loan-approval header twice (once with the count and the
# approval-mode toggle, once as a bare line). That header may only be rendered from
# exactly ONE place (ui\src\exchange\LoanApprovalSection.tsx), so the built module must
# contain the title string exactly once:
#   0  => the whole block was removed (players lose the pending-approval UI),
#   2+ => a second render crept back in (the reported duplicate).
# The title is written with [char] codes to keep this file ASCII-only.
$mjsText = [System.IO.File]::ReadAllText($mjs, [System.Text.Encoding]::UTF8)
$loanHeader = -join ([char[]]@(0x5F85, 0x5BA1, 0x8D37, 0x6B3E, 0x7533, 0x8BF7))
$loanHeaderHits = ([regex]::Matches($mjsText, [regex]::Escape($loanHeader))).Count
Write-Host ("  {0,-34} {1} hit(s)" -f "duplicate section header", $loanHeaderHits)
if ($loanHeaderHits -ne 1) {
    $violations += 1
    Write-Host ("      loan-approval header must appear exactly once, got " + $loanHeaderHits)
}

Write-Host ""
if ($violations -eq 0) {
    Write-Host "cohtml compliance (root ui product): PASS"
    exit 0
}

Write-Host ("cohtml compliance (root ui product): {0} violation(s)" -f $violations)
exit 1
