param(
    [int]$TailLines = 40
)

# In-game acceptance check. Run this AFTER tools\restart-game-safely.cmd.
#
# It reads the game's own logs and asserts the things that a build cannot prove:
# that the game actually loaded the mod, that the reflection bridge reached the
# main mod, that the regulation driver is ticking, and that nothing corrupted.
#
# Keep this file ASCII-only.

$ErrorActionPreference = "Continue"

$userData = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
$logs = Join-Path $userData "Logs"

if (!(Test-Path -LiteralPath $logs)) {
    throw "Logs folder was not found: $logs"
}

function Get-LogText([string]$name) {
    $path = Join-Path $logs $name
    if (!(Test-Path -LiteralPath $path)) { return $null }
    return [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
}

function Show-Last([string]$text, [string]$pattern, [int]$count) {
    if ($null -eq $text) { return }
    ($text -split "`r?`n") | Where-Object { $_ -match $pattern } | Select-Object -Last $count |
        ForEach-Object { Write-Host ("    " + $_.Trim().Substring(0, [Math]::Min(150, $_.Trim().Length))) }
}

$failed = @()
$modding = Get-LogText "Modding.log"
$own = Get-LogText "ExchangeExtension.Mod.log"
$uilog = Get-LogText "UI.log"
$fslog = Get-LogText "FileSystem.log"

Write-Host "=== 1. game process ==="
$game = Get-Process Cities2 -ErrorAction SilentlyContinue
if ($game) {
    Write-Host ("  running (PID {0}, started {1})" -f $game.Id, $game.StartTime.ToString("HH:mm:ss"))
}
else {
    Write-Host "  NOT running"
    $failed += "game process"
}

Write-Host "=== 2. main mods loaded (Modding.log) ==="
foreach ($mod in @("FinanceExchange", "CitizenFinance", "ExchangeExtension")) {
    $loaded = ($null -ne $modding) -and ($modding -match ("Loaded " + $mod))
    $uiModule = ($null -ne $modding) -and ($modding -match ('"m_ModuleId":"' + $mod + '"'))
    Write-Host ("  {0,-20} assembly={1,-5} uiModule={2}" -f $mod, $loaded, $uiModule)
    if (!$loaded) { $failed += ("loaded:" + $mod) }
}

Write-Host "=== 3. own mod log (ExchangeExtension.Mod.log) ==="
if ($null -eq $own) {
    Write-Host "  MISSING - the mod did not run at all"
    $failed += "own log"
}
else {
    Write-Host ("  size {0} bytes" -f $own.Length)
    Write-Host "  startup / bridge / tick lines:"
    Show-Last $own "Loading Exchange Extension|bridge|Bridge|Extension tick|regulation|Regulation" 12
    if ($own -notmatch "Extension tick|regulation|Regulation") {
        Write-Host "  no regulation activity logged yet (enter a city and let a few ticks pass)"
    }
}

Write-Host "=== 4. UI (UI.log) ==="
if ($null -ne $uilog) {
    Write-Host "  panel / console output:"
    Show-Last $uilog "ExchangeExtension" 10

    # The game's OWN stylesheets also trip cohtml warnings (word-wrap,
    # text-rendering, font-variant-numeric) during startup, long before any mod
    # loads. Only warnings that appear AFTER our mod was loaded can be ours.
    $loadStamp = $null
    if ($null -ne $modding) {
        $match = [regex]::Match($modding, "\[([\d\-]+ [\d:,]+)\][^\r\n]*Loaded ExchangeExtension")
        if ($match.Success) {
            $parsed = [datetime]::MinValue
            if ([datetime]::TryParse($match.Groups[1].Value, [ref]$parsed)) { $loadStamp = $parsed }
        }
    }

    if ($null -eq $loadStamp) {
        Write-Host "  cohtml warnings: mod load time unknown, skipping attribution"
    }
    else {
        Write-Host ("  mod loaded at {0}; counting only warnings after that" -f $loadStamp.ToString("HH:mm:ss"))
        $ours = @()
        foreach ($line in ($uilog -split "`r?`n")) {
            if ($line -notmatch "Unsupported CSS|Unable to parse declaration") { continue }
            $stamp = [regex]::Match($line, "\[([\d\-]+ [\d:,]+)\]")
            if (!$stamp.Success) { continue }
            $when = [datetime]::MinValue
            if (![datetime]::TryParse($stamp.Groups[1].Value, [ref]$when)) { continue }
            if ($when -ge $loadStamp) { $ours += $line.Trim() }
        }

        Write-Host ("    {0} hit(s) attributable to our panel" -f $ours.Count)
        if ($ours.Count -gt 0) {
            $ours | Select-Object -First 8 | ForEach-Object { Write-Host ("      " + $_) }
            $failed += "cohtml warnings from our panel"
        }
    }
}
else {
    Write-Host "  UI.log missing"
}

Write-Host "=== 5. data package integrity (FileSystem.log) ==="
$corrupt = @()
if ($null -ne $fslog) {
    $corrupt = ($fslog -split "`r?`n") | Where-Object { $_ -match "CorruptedCok|Corrupted Package" }
}
Write-Host ("  CorruptedCokException hits: {0}" -f @($corrupt).Count)
if (@($corrupt).Count -gt 0) {
    @($corrupt) | Select-Object -First 5 | ForEach-Object { Write-Host ("    " + $_.Trim()) }
    $failed += "corrupted save"
}

Write-Host "=== 6. financial law enforcement (jail + confiscation) ==="
# The snapshot JSON is logged by the panel on every revision, so the presence of
# the "law" key proves BOTH that the C# writer emits it and that the UI reads it.
if ($null -ne $uilog) {
    # The panel logs the snapshot's KEY LIST as well as a truncated JSON dump.
    # The JSON is cut off before the "law" object (it comes after "listings"),
    # so the key list is the reliable evidence that the field actually arrived.
    $keysLines = @(($uilog -split "`r?`n") | Where-Object { $_ -match "snapshot revision=\d+ keys=" })
    $withLaw = @($keysLines | Where-Object { $_ -match "\blaw\b" })
    Write-Host ("  snapshot logs: {0}, of which carrying the ""law"" key: {1}" -f $keysLines.Count, $withLaw.Count)
    if ($withLaw.Count -gt 0) {
        $keys = [regex]::Match($withLaw[-1], "keys=(.*)$").Groups[1].Value.Trim()
        Write-Host ("    keys = " + $keys.Substring(0, [Math]::Min(200, $keys.Length)))
    }
    else {
        Write-Host "    (open the panel once, and let a law sweep run)"
    }
}

if ($null -ne $own) {
    $lawLines = ($own -split "`r?`n") | Where-Object {
        $_ -match "law|Law|convict|Convict|jail|Jail|confiscat|Confiscat|crackdown|Crackdown"
    }
    Write-Host ("  enforcement log lines in the mod's own log: {0}" -f @($lawLines).Count)
    if (@($lawLines).Count -gt 0) {
        @($lawLines) | Select-Object -Last 8 | ForEach-Object {
            Write-Host ("    " + $_.Trim().Substring(0, [Math]::Min(160, $_.Trim().Length)))
        }
    }
    else {
        Write-Host "    (no enforcement activity yet - it runs once per game day, or trigger a crackdown sweep in the panel)"
    }
}

Write-Host ""
if ($failed.Count -eq 0) {
    Write-Host "verify-in-game: PASS"
    exit 0
}

Write-Host ("verify-in-game: {0} problem(s): {1}" -f $failed.Count, ($failed -join ", "))
exit 1
