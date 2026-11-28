param(
    [string]$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..\..")).Path
)

# Cross-checks the frozen contract against the actual code on both sides.
# This is the guard against the main risk of parallel development: silent
# name mismatches between the reflection bridge caller and the implementation,
# or between the C# snapshot writer and the TypeScript contract.
#
# Keep this file ASCII-only (Windows PowerShell 5.1 reads .ps1 using the
# system code page unless a UTF-8 BOM is present).

$ErrorActionPreference = "Stop"

$sub = Join-Path $RepoRoot "subprojects\ExchangeExtension"
$mainStore = Join-Path $RepoRoot "src\Domain\ExchangeStore.cs"
$bridge = Join-Path $sub "src\Game\ExchangeBridge.cs"
$writer = Join-Path $sub "src\UI\ExtensionSnapshotWriter.cs"
$types = Join-Path $sub "ui\src\extension\types.ts"

function Read-Text([string]$path) {
    if (!(Test-Path -LiteralPath $path)) { return "" }
    return [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
}

# Contract section 1: methods the main mod must expose and the bridge must call.
$bridgeMethods = @(
    "SuspendAsset",
    "ResumeAsset",
    "SetMarketHalted",
    "SetPriceLimitPercent",
    "SetRegulatorStampDutyPercent",
    "SetRegulatorLeverageCap",
    "RegisterListedCompany",
    # player-defined listed company name (REGULATION-CONTRACT.md section 3, v0.5.4)
    "RenameListedCompany"
)

$bridgeProperties = @(
    "IsMarketHalted",
    "ListedCompanyCount",
    "RegulatorCollectedTotal",
    # debt-death enforcement (FINANCIAL_LAW-CONTRACT.md section 1, v1.2)
    "LiquidationCount",
    "LiquidationLoss",
    "LastLiquidationDay"
)

# Contract section 2: snapshot fields the writer must emit and TypeScript must declare.
$snapshotFields = @(
    "inflation", "regulator", "policies", "listings", "panelCompact",
    "index", "pressure", "injected", "drained", "net", "level",
    "priceLimitPercent", "leverageCap", "stampDutyPercent",
    "circuitBreakerThreshold", "circuitBroken", "circuitBrokenUntilDay",
    "suspendedCount", "suspended", "collectedTotal", "alertCount", "tradingSessionState", "tradingSessionLabel", "tradingSessionNextOpen",
    "tradingSessionEnabled", "closeOnWeekends", "tradingSessionToggleAvailable",
    # NOTE (data-wiring audit 0.5.5 section 5-R1): the root copy (src\ExchangeExtension, the one
    # that ships in dist) now also emits mainMarketHalted / mainHaltReason / haltActive.
    # This checker reads the SUBPROJECT copy (subprojects\ExchangeExtension\src), which is a
    # documented fork (docs\SOURCE-DUPLICATION-NOTE.md) and intentionally did not get the change,
    # so those three keys are deliberately NOT listed here.
    "remainingDays", "totalDays", "direction",
    "ipoOpen", "threshold", "pending", "listed",
    "companyId", "suggestedSymbol", "suggestedPrice", "eligible", "reason",
    "dayIndex", "changePercent",
    # financial law contract (FINANCIAL_LAW-CONTRACT.md section 3)
    "law", "crackdownActive", "suspicionThreshold", "jailDays", "confiscationPercent",
    "scannedToday", "convictedTotal", "jailedNow", "confiscatedTotal", "lastSweepDay",
    "articles", "convicted", "citizenId", "articleId", "articleName",
    "suspicion", "householdResources", "released",
    # pre-release additions: bulk approval progress + law presets
    "bulkActive", "bulkApproved", "bulkSkipped", "bulkPending", "presets",
    # debt-death enforcement (FINANCIAL_LAW-CONTRACT.md section 7)
    "debtDeathEnabled", "debtDeathsToday", "debtDeathsTotal",
    "liquidationReady", "liquidationCount", "liquidationLoss",
    "cause", "debtAmount", "deceased",
    # price-abnormal panel + forecast (ABNORMAL-TAB-CONTRACT.md section 2 / 2.4)
    # abnormal = the already-triggered list mirrored from the main mod's snapshot panel;
    # abnormalForecast = the per-asset "how much more to trigger" distances (5 existing
    # main-mod AssetQuote fields -> no new main-mod snapshot keys needed).
    "abnormal", "abnormalForecast", "ready", "failureReason", "rows",
    "moveLevel", "percentToUpTrigger", "percentToDownTrigger",
    "forecastTriggerKind", "lockedUntilDay",
    "severity", "trigger", "windowDays", "cumulativeDeviationPercent",
    "detectedDay", "releaseDay", "announcementTitle", "announcementBody"
)

$mainText = Read-Text $mainStore
$bridgeText = Read-Text $bridge
$writerText = Read-Text $writer
$typesText = Read-Text $types

Write-Host "=== Contract cross-check ==="
Write-Host ("  main ExchangeStore.cs : {0}" -f $(if ($mainText) { "found" } else { "MISSING" }))
Write-Host ("  sub  ExchangeBridge.cs: {0}" -f $(if ($bridgeText) { "found" } else { "MISSING" }))
Write-Host ("  sub  writer          : {0}" -f $(if ($writerText) { "found" } else { "MISSING" }))
Write-Host ("  sub  types.ts        : {0}" -f $(if ($typesText) { "found" } else { "MISSING" }))
Write-Host ""

$failures = 0

Write-Host "--- section 1: bridge API ---"
Write-Host ("  registered items: {0} methods + {1} properties = {2}" -f `
    $bridgeMethods.Count, $bridgeProperties.Count, ($bridgeMethods.Count + $bridgeProperties.Count))
foreach ($name in $bridgeMethods) {
    $declared = $mainText -match ("public\s+static\s+[^\r\n]*\b" + [regex]::Escape($name) + "\s*\(")
    $called = $bridgeText -match ('"' + [regex]::Escape($name) + '"')
    $mark = if ($declared -and $called) { "OK" } else { "MISMATCH" }
    if ($mark -ne "OK") { $failures += 1 }
    Write-Host ("  {0,-32} main={1,-5} bridge={2,-5} {3}" -f $name, $declared, $called, $mark)
}

Write-Host "--- section 1b: bridge properties ---"
foreach ($name in $bridgeProperties) {
    $declared = $mainText -match ("public\s+static\s+[^\r\n]*\b" + [regex]::Escape($name) + "\b")
    $called = $bridgeText -match ('"' + [regex]::Escape($name) + '"')
    $mark = if ($declared -and $called) { "OK" } else { "MISMATCH" }
    if ($mark -ne "OK") { $failures += 1 }
    Write-Host ("  {0,-32} main={1,-5} bridge={2,-5} {3}" -f $name, $declared, $called, $mark)
}

Write-Host "--- section 2: snapshot fields (writer vs types.ts) ---"
$missingWriter = @()
$missingTypes = @()
foreach ($field in $snapshotFields) {
    $inWriter = $writerText -match ('"' + [regex]::Escape($field) + '"')
    $inTypes = $typesText -match ("\b" + [regex]::Escape($field) + "\s*[?:]")
    if (-not $inWriter) { $missingWriter += $field }
    if (-not $inTypes) { $missingTypes += $field }
}
Write-Host ("  fields checked            : {0}" -f $snapshotFields.Count)
Write-Host ("  missing in writer         : {0}" -f $(if ($missingWriter.Count) { $missingWriter -join ", " } else { "none" }))
Write-Host ("  missing in types.ts       : {0}" -f $(if ($missingTypes.Count) { $missingTypes -join ", " } else { "none" }))
if ($missingWriter.Count -or $missingTypes.Count) { $failures += 1 }

Write-Host "--- section 3: triggers (C# vs TS) ---"
$triggers = @(
    "approveListing", "rejectListing", "issuePolicy",
    "suspendAsset", "resumeAsset", "setPriceLimit", "setStampDuty",
    "setLeverageCap", "resetRegulation", "reset", "setEnabled",
    # financial law contract (FINANCIAL_LAW-CONTRACT.md section 4)
    "setLawEnabled", "setSuspicionThreshold", "setJailDays", "setConfiscationPercent",
    "launchCrackdown", "releaseConvict", "toggleArticle", "clearConvictions",
    # pre-release additions
    "approveAllEligible", "applyLawPreset", "setTradingHours", "setPanelCompact",
    # player-defined listed company name (v0.5.4): trigger + C# handler + TS wrapper
    "renameListedCompany"
)
foreach ($name in $triggers) {
    $inCs = $writerText -match ('"' + [regex]::Escape($name) + '"') -or ((Read-Text (Join-Path $sub "src\UI\ExtensionUISystem.cs")) -match ('"' + [regex]::Escape($name) + '"'))
    $inTs = (Read-Text (Join-Path $sub "ui\src\extension\bindings.ts")) -match ('"' + [regex]::Escape($name) + '"')
    Write-Host ("  {0,-20} cs={1,-5} ts={2}" -f $name, $inCs, $inTs)
}

Write-Host "--- section 4: currency symbol (single source) ---"
$currencyCs = Join-Path $sub "src\Domain\MoneyFormat.cs"
$formatsFile = Join-Path $sub "ui\src\extension\format.ts"
$sharedFormatsFile = Join-Path $RepoRoot "ui\src\shared\format.ts"
$csText = Read-Text $currencyCs
$tsText = Read-Text $formatsFile

$csSymbol = ""
$csMatch = [regex]::Match($csText, 'Symbol\s*=\s*"([^"]*)"')
if ($csMatch.Success) { $csSymbol = $csMatch.Groups[1].Value }

# The TS side may be a plain literal OR a re-export of the shared layer:
#     export const CURRENCY_SYMBOL = SHARED_CURRENCY_SYMBOL;
# (that is what format.ts does today, so the shared constant is the single source).
#
# Why we FOLLOW the re-export instead of "skip when not a literal": skipping would
# silently disable this guard -- a real mismatch (someone changes the shared symbol
# to EUR) must still FAIL. We also never edit format.ts back to a literal, because
# that would duplicate the constant and break the shared single source.
#
# Why not grep the built bundle instead: the bundle is minified webpack output where
# the symbol appears inside template concatenation, and it may be stale or absent when
# this check runs -- it cannot attribute the value to CURRENCY_SYMBOL. Following the
# import chain checks the same value and always points at the file to fix.
$tsSymbol = ""
$tsSource = "ui\src\extension\format.ts"
$tsMatch = [regex]::Match($tsText, 'CURRENCY_SYMBOL\s*=\s*"([^"]*)"')
if ($tsMatch.Success) {
    $tsSymbol = $tsMatch.Groups[1].Value
} else {
    $isReExport = $tsText -match 'CURRENCY_SYMBOL\s*=\s*SHARED_CURRENCY_SYMBOL'
    if ($isReExport) {
        $tsSource = "ui\src\shared\format.ts (re-exported by extension\format.ts)"
        $sharedText = Read-Text $sharedFormatsFile
        $sharedMatch = [regex]::Match($sharedText, 'CURRENCY_SYMBOL\s*=\s*"([^"]*)"')
        if ($sharedMatch.Success) { $tsSymbol = $sharedMatch.Groups[1].Value }
    } else {
        $tsSource = "ui\src\extension\format.ts (no literal and no re-export found)"
    }
}

if ($csSymbol -eq "" -or $tsSymbol -eq "") {
    $failures += 1
    Write-Host ("  currency symbol            cs='{0}' ts='{1}' MISMATCH (constant missing; ts source: {2})" -f $csSymbol, $tsSymbol, $tsSource)
} elseif ($csSymbol -ne $tsSymbol) {
    $failures += 1
    Write-Host ("  currency symbol            cs='{0}' ts='{1}' MISMATCH (ts source: {2})" -f $csSymbol, $tsSymbol, $tsSource)
} elseif ($csSymbol -ne '$') {
    $failures += 1
    Write-Host ("  currency symbol            '{0}' MISMATCH (expected dollar sign)" -f $csSymbol)
} else {
    Write-Host ("  currency symbol            '{0}' OK (cs == ts, matches contract)" -f $csSymbol)
    Write-Host ("  ts declaration site        {0}" -f $tsSource)
}

Write-Host ""
if ($failures -eq 0) {
    Write-Host "Contract cross-check: PASS"
    exit 0
}

Write-Host ("Contract cross-check: {0} problem group(s) found" -f $failures)
exit 1
