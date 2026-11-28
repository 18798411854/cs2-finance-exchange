param(
    [string]$ProjectRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
)

# Cross-checks this mod's frozen contracts against the actual code on both sides.
# This is the guard against the main risk of parallel development: a silent name
# mismatch between the C# snapshot writer and the TypeScript contract, or between
# the C# RawTriggerBinding names and the JS trigger() calls. Such a mismatch does
# NOT throw at runtime - the UI just silently stops updating.
#
# Keep this file ASCII-only (Windows PowerShell 5.1 reads .ps1 using the system
# code page unless a UTF-8 BOM is present).

$ErrorActionPreference = "Stop"

$writer = Join-Path $ProjectRoot "src\UI\DisasterSnapshotWriter.cs"
$uiSystem = Join-Path $ProjectRoot "src\UI\DisasterUISystem.cs"
$bindings = Join-Path $ProjectRoot "ui\src\naturaldisaster\bindings.ts"
$types = Join-Path $ProjectRoot "ui\src\naturaldisaster\types.ts"
$format = Join-Path $ProjectRoot "ui\src\naturaldisaster\format.ts"
$planner = Join-Path $ProjectRoot "src\Domain\MarketShockPlanner.cs"
$catalog = Join-Path $ProjectRoot "src\Domain\DisasterCatalog.cs"
$testsCmd = Join-Path $ProjectRoot "tests\run-domain-tests.cmd"
$domainDir = Join-Path $ProjectRoot "src\Domain"

function Read-Text([string]$path) {
    if (!(Test-Path -LiteralPath $path)) { return "" }
    return [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
}

$writerText = Read-Text $writer
$uiText = Read-Text $uiSystem
$bindingsText = Read-Text $bindings
$typesText = Read-Text $types
$formatText = Read-Text $format
$plannerText = Read-Text $planner
$catalogText = Read-Text $catalog
$testsText = Read-Text $testsCmd

Write-Host "=== NaturalDisaster contract cross-check ==="
Write-Host ("  writer      : {0}" -f $(if ($writerText) { "found" } else { "MISSING" }))
Write-Host ("  ui system   : {0}" -f $(if ($uiText) { "found" } else { "MISSING" }))
Write-Host ("  bindings.ts : {0}" -f $(if ($bindingsText) { "found" } else { "MISSING" }))
Write-Host ("  types.ts    : {0}" -f $(if ($typesText) { "found" } else { "MISSING" }))
Write-Host ""

$failures = 0

# ---------------------------------------------------------------------------
# Section 1: snapshot fields (writer vs types.ts)
# ---------------------------------------------------------------------------
$snapshotFields = @(
    "revision", "statusMessage", "cityName",
    "enabled", "mapAllowsDisasters", "overridingMapSetting", "effectiveAllowed",
    "blockedReasonZh", "blockedReasonEn",
    "mode", "modeLabelZh", "triggersToday", "manualToday", "randomToday", "triggersTotal",
    "cooldownDaysRemaining", "activeGameDisasters", "gameActivityText",
    "destroyedTotal", "marketShocksTotal", "appliedTotal",
    "bridgeReady", "bridgeCustomApiReady", "bridgeCatalogFromBridge", "bridgeCatalogRevision",
    "bridgeSectorReady", "bridgeAssetTargetId", "bridgeAssetSymbol",
    "prefabScanText", "prefabScannedTotal", "prefabMatchedTotal",
    "settings", "kinds", "records"
)

$kindFields = @(
    "id", "nameZh", "nameEn", "simulated", "family", "familyLabelZh", "familyLabelEn",
    "summaryZh", "summaryEn", "available", "prefabName",
    "unavailableReasonZh", "unavailableReasonEn", "industriesText", "preferredSector",
    "radiusCells", "targets", "lastTriggeredDay", "notesWaterNotSimulated", "severityHintZh"
)

$recordFields = @(
    "seq", "kindId", "nameZh", "nameEn", "simulated", "severity",
    "severityLabelZh", "severityLabelEn", "summaryZh", "modeLabelZh", "manual", "dayIndex",
    "timeText", "originText", "radiusCells",
    "targetsRequested", "targetsSelected", "destroyedObserved", "ignitedObserved",
    "gameSideApplied", "gameSideNoteZh", "gameSideNoteEn", "prefabName",
    "industriesText", "marketChannel", "marketChannelLabelZh", "marketPlanCount",
    "marketMagnitude", "marketTarget", "marketEventsText", "assetsText",
    "bridgeConnected", "marketNoteZh"
)

$settingsFields = @(
    "enabled", "mode", "chancePercentPerDay", "defaultSeverity",
    "dailyLimit", "manualDailyLimit", "randomDailyLimit", "randomMinIntervalDays",
    "manualCooldownFrames", "defaultRadiusScale",
    "allowDestruction", "allowRealWeather", "pushMarketShock", "overrideMapSetting"
)

function Check-Fields([string]$label, [string[]]$fields) {
    $missingWriter = @()
    $missingTypes = @()
    foreach ($field in $fields) {
        $inWriter = $writerText -match ('"' + [regex]::Escape($field) + '"')
        $inTypes = $typesText -match ("\b" + [regex]::Escape($field) + "\s*\??\s*:")
        if (-not $inWriter) { $missingWriter += $field }
        if (-not $inTypes) { $missingTypes += $field }
    }

    Write-Host ("--- {0} ({1} fields) ---" -f $label, $fields.Count)
    Write-Host ("  missing in writer    : {0}" -f $(if ($missingWriter.Count) { $missingWriter -join ", " } else { "none" }))
    Write-Host ("  missing in types.ts  : {0}" -f $(if ($missingTypes.Count) { $missingTypes -join ", " } else { "none" }))
    if ($missingWriter.Count -or $missingTypes.Count) { $script:failures += 1 }
}

Check-Fields "section 1: snapshot" $snapshotFields
Check-Fields "section 2: kind view" $kindFields
Check-Fields "section 3: record view" $recordFields
Check-Fields "section 4: settings view" $settingsFields

# ---------------------------------------------------------------------------
# Section 5: triggers (C# RawTriggerBinding names vs JS trigger calls)
# ---------------------------------------------------------------------------
$triggers = @(
    "triggerDisaster",
    "setEnabled", "setRandomEnabled", "setChance", "setSeverity",
    "setDailyLimit", "setManualDailyLimit", "setRandomDailyLimit",
    "setMinInterval", "setCooldownSeconds",
    "setAllowDestruction", "setAllowRealWeather", "setPushMarketShock", "setOverrideMapSetting",
    "clearRecords", "resetSettings", "rescanPrefabs"
)

Write-Host ("--- section 5: triggers ({0}) ---" -f $triggers.Count)
foreach ($name in $triggers) {
    $inCs = $uiText -match ('"' + [regex]::Escape($name) + '"')
    $inTs = $bindingsText -match ('"' + [regex]::Escape($name) + '"')
    $mark = if ($inCs -and $inTs) { "OK" } else { "MISMATCH" }
    if ($mark -ne "OK") { $script:failures += 1 }
    Write-Host ("  {0,-24} cs={1,-5} ts={2,-5} {3}" -f $name, $inCs, $inTs, $mark)
}

# ---------------------------------------------------------------------------
# Section 6: binding group name must match on both sides
# ---------------------------------------------------------------------------
$csGroup = [regex]::Match($uiText, 'kGroup\s*=\s*"([^"]*)"')
$tsGroup = [regex]::Match($bindingsText, 'GROUP\s*=\s*"([^"]*)"')
$csName = if ($csGroup.Success) { $csGroup.Groups[1].Value } else { "" }
$tsName = if ($tsGroup.Success) { $tsGroup.Groups[1].Value } else { "" }

Write-Host "--- section 6: binding group ---"
if ($csName -eq "" -or $tsName -eq "") {
    $failures += 1
    Write-Host ("  group name  cs='{0}' ts='{1}' MISMATCH (constant missing)" -f $csName, $tsName)
}
elseif ($csName -ne $tsName) {
    $failures += 1
    Write-Host ("  group name  cs='{0}' ts='{1}' MISMATCH" -f $csName, $tsName)
}
elseif ($csName -ne "NaturalDisaster") {
    $failures += 1
    Write-Host ("  group name  '{0}' MISMATCH (expected NaturalDisaster)" -f $csName)
}
else {
    Write-Host ("  group name  '{0}' OK (cs == ts)" -f $csName)
}

# ---------------------------------------------------------------------------
# Section 7: currency symbol (single source, must be the dollar sign)
# ---------------------------------------------------------------------------
$symbolMatch = [regex]::Match($formatText, 'CURRENCY_SYMBOL\s*=\s*"([^"]*)"')
$symbol = if ($symbolMatch.Success) { $symbolMatch.Groups[1].Value } else { "" }

Write-Host "--- section 7: currency symbol ---"
if ($symbol -eq "") {
    $failures += 1
    Write-Host "  currency symbol            MISSING (format.ts must define CURRENCY_SYMBOL)"
}
elseif ($symbol -ne '$') {
    $failures += 1
    Write-Host ("  currency symbol            '{0}' MISMATCH (expected dollar sign)" -f $symbol)
}
else {
    Write-Host ("  currency symbol            '{0}' OK" -f $symbol)
}

# ---------------------------------------------------------------------------
# Section 8: every src\Domain\*.cs must be listed in tests\run-domain-tests.cmd
#
# This is the failure mode that silently makes the domain tests compile against a
# stale subset of the files: a new rule file is added but never listed, so the
# assertions keep passing while the new code is not compiled at all.
# ---------------------------------------------------------------------------
Write-Host "--- section 8: domain test file list ---"
$domainFiles = @()
if (Test-Path -LiteralPath $domainDir) {
    $domainFiles = Get-ChildItem -LiteralPath $domainDir -File -Filter *.cs |
        Sort-Object Name |
        ForEach-Object { $_.Name }
}

$missingInCmd = @()
foreach ($file in $domainFiles) {
    if (!($testsText -match [regex]::Escape($file))) {
        $missingInCmd += $file
    }
}

Write-Host ("  domain files              : {0}" -f $domainFiles.Count)
Write-Host ("  missing in run-domain-tests: {0}" -f $(if ($missingInCmd.Count) { $missingInCmd -join ", " } else { "none" }))
if ($missingInCmd.Count -gt 0) { $failures += 1 }

# ---------------------------------------------------------------------------
# Section 9: market sector values must be one of the four the main mod accepts
# ---------------------------------------------------------------------------
Write-Host "--- section 9: market sector values ---"
$legalSectors = @("Industry", "Commerce", "Services", "Finance")
$declaredSectors = [regex]::Matches($catalogText, '"([A-Za-z]+)",\s*[0-9]+d,') |
    ForEach-Object { $_.Groups[1].Value } |
    Sort-Object -Unique

$badSectors = @()
foreach ($sector in $declaredSectors) {
    if ($legalSectors -notcontains $sector) { $badSectors += $sector }
}

# The planner must also expose the same four names.
$plannerOk = $true
foreach ($sector in $legalSectors) {
    if (!($plannerText -match ('"' + $sector + '"'))) { $plannerOk = $false }
}

Write-Host ("  catalog sectors           : {0}" -f $(if ($declaredSectors.Count) { $declaredSectors -join ", " } else { "none" }))
Write-Host ("  illegal sectors           : {0}" -f $(if ($badSectors.Count) { $badSectors -join ", " } else { "none" }))
Write-Host ("  planner declares 4 legal  : {0}" -f $plannerOk)
if ($badSectors.Count -gt 0 -or !$plannerOk) { $failures += 1 }

# ---------------------------------------------------------------------------
# Section 10: panel scroll wiring
#
# The player reported "panel content is cut off". The fix is structural, and it
# is easy to regress by accident (e.g. deleting the key={tab} remount, or going
# back to overflow-y:auto which cohtml ignores). These are cheap static guards;
# the real pixel-level proof lives in tools\panel-measure.
# ---------------------------------------------------------------------------
Write-Host "--- section 10: panel scroll wiring ---"

$panelText = Read-Text (Join-Path $ProjectRoot "ui\src\naturaldisaster\DisasterPanel.tsx")
$scrollText = Read-Text (Join-Path $ProjectRoot "ui\src\naturaldisaster\OffsetScroll.tsx")
$cssText = Read-Text (Join-Path $ProjectRoot "ui\src\naturaldisaster\styles.css")

$scrollChecks = @(
    @("OffsetScroll component exists", ($scrollText -match "export const OffsetScroll")),
    @("scroll geometry is a pure function", ($scrollText -match "buildScrollGeometry")),
    @("offset applied through transform", ($scrollText -match "translateY")),
    @("thumb drag path present", ($scrollText -match "pickByPointer")),
    @("window mousemove follow present", ($scrollText -match 'addEventListener\("mousemove"')),
    @("arrow page buttons present", ($scrollText -match "scrollByPointer|-page")),
    @("scrollbar is a sibling of the viewport", ($scrollText -match 'data-nd="scrollbar"')),
    @("panel wraps content in OffsetScroll", ($panelText -match "<OffsetScroll")),
    @("tab remount via key", ($panelText -match "key=\{tab\}")),
    @("panel height is measured, not hardcoded", ($panelText -match "setPanelHeight")),
    @("content budget is measured", ($panelText -match "setContentMax")),
    @("css hides panel overflow", ($cssText -match "(?s)\.panel\s*\{[^}]*overflow:\s*hidden")),
    @("css defines offset viewport", ($cssText -match "\.offsetViewport\s*\{"))
)

foreach ($check in $scrollChecks) {
    $ok = [bool]$check[1]
    if (!$ok) { $failures += 1 }
    Write-Host ("  {0,-42} {1}" -f $check[0], $(if ($ok) { "OK" } else { "MISSING" }))
}

Write-Host ""
if ($failures -eq 0) {
    Write-Host "Contract cross-check: PASS"
    exit 0
}

Write-Host ("Contract cross-check: {0} problem group(s) found" -f $failures)
exit 1
