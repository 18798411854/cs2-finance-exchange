param(
    [int]$SteamAppId = 949230,
    [string]$SteamExe = "E:\steam\steam.exe",
    [int]$SaveQuietSeconds = 30,
    [int]$GracefulTimeoutSeconds = 40
)

# Restarts Cities: Skylines II safely.
#
# Why this exists: force-killing the game while it is writing an autosave leaves
# a truncated .cok file, and every later launch reports a corrupted data package
# ("Rethrow as CorruptedCokException" in FileSystem.log). That happened once and
# cost real debugging time, so the safe order is encoded here:
#
#   1. wait if a save was written very recently
#   2. ask the window to close (CloseMainWindow) and give it time to flush
#   3. only force-kill when the graceful path times out
#
# Keep this file ASCII-only (PowerShell 5.1 reads .ps1 via the system code page).

$ErrorActionPreference = "Stop"

$userData = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
$savesRoot = Join-Path $userData "Saves"

function Get-NewestSave {
    if (!(Test-Path -LiteralPath $savesRoot)) { return $null }
    return Get-ChildItem -LiteralPath $savesRoot -Recurse -File -Filter *.cok -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1
}

Write-Host "=== Step 1: check for recent save activity ==="
$newest = Get-NewestSave
if ($null -ne $newest) {
    $age = ((Get-Date) - $newest.LastWriteTime).TotalSeconds
    Write-Host ("  newest save: {0} ({1:N0} s ago)" -f $newest.Name, $age)
    if ($age -lt $SaveQuietSeconds) {
        $wait = [int]($SaveQuietSeconds - $age) + 1
        Write-Host ("  a save just happened; waiting {0} s to let it finish" -f $wait)
        Start-Sleep -Seconds $wait
    }
}
else {
    Write-Host "  no save files found"
}

Write-Host "=== Step 2: graceful shutdown ==="
$forced = $false
$process = Get-Process Cities2 -ErrorAction SilentlyContinue
if ($null -eq $process) {
    Write-Host "  game is not running"
}
else {
    [void]$process.CloseMainWindow()
    $deadline = (Get-Date).AddSeconds($GracefulTimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (!(Get-Process Cities2 -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Seconds 2
    }

    if (Get-Process Cities2 -ErrorAction SilentlyContinue) {
        Write-Host "  graceful shutdown timed out; forcing termination"
        $forced = $true
        Get-Process Cities2 | ForEach-Object { Stop-Process -Id $_.Id -Force }
        Start-Sleep -Seconds 5
    }
    else {
        Write-Host "  closed gracefully"
    }
}

# A truncated .cok left behind by an interrupted save makes every later launch
# report a corrupted data package, and the game scans more than the Saves folder,
# so the file has to be moved out of the whole user-data tree by hand. Detect the
# signature (a save far smaller than its siblings) right after a forced kill.
if ($forced) {
    Write-Host "=== Step 2b: check saves for truncation (forced kill happened) ==="
    $saves = @(Get-ChildItem -LiteralPath $savesRoot -Recurse -File -Filter *.cok -ErrorAction SilentlyContinue |
        Sort-Object Length)
    if ($saves.Count -ge 3) {
        $median = $saves[[int]($saves.Count / 2)].Length
        $suspects = @($saves | Where-Object { $_.Length -lt ($median * 0.6) })
        if ($suspects.Count -eq 0) {
            Write-Host ("  no truncated save detected (median {0:N1} MB)" -f ($median / 1MB))
        }
        else {
            foreach ($s in $suspects) {
                Write-Host ("  SUSPICIOUS: {0} ({1:N1} MB vs median {2:N1} MB) - consider moving it out of the user-data tree" -f `
                    $s.Name, ($s.Length / 1MB), ($median / 1MB))
            }
        }
    }
    else {
        Write-Host "  not enough saves to compare"
    }
}

Write-Host "=== Step 3: launch via Steam ==="
# ELECTRON_RUN_AS_NODE is inherited from Electron hosts and makes the Paradox
# Launcher run as plain Node and exit silently; strip it first.
Remove-Item Env:\ELECTRON_RUN_AS_NODE -ErrorAction SilentlyContinue

if (!(Test-Path -LiteralPath $SteamExe)) {
    throw "Steam executable was not found: $SteamExe"
}

Start-Sleep -Seconds 8
Start-Process -FilePath $SteamExe -ArgumentList @("-applaunch", $SteamAppId)

$launcherDeadline = (Get-Date).AddSeconds(120)
$launcher = $null
while ((Get-Date) -lt $launcherDeadline) {
    $candidate = Get-Process 'Paradox Launcher' -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowTitle -ne '' } |
        Select-Object -First 1
    if ($null -ne $candidate) { $launcher = $candidate; break }
    Start-Sleep -Seconds 4
}

if ($null -eq $launcher) {
    Write-Host "  launcher window not detected; the game may start on its own"
    exit 0
}

Write-Host "  launcher detected; pressing Enter then Space to continue into the game"
Start-Sleep -Seconds 14
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName Microsoft.VisualBasic
try { [Microsoft.VisualBasic.Interaction]::AppActivate($launcher.Id) | Out-Null } catch { }
Start-Sleep -Milliseconds 1200
[System.Windows.Forms.SendKeys]::SendWait("{ENTER}")
Start-Sleep -Seconds 6
[System.Windows.Forms.SendKeys]::SendWait(" ")

$gameDeadline = (Get-Date).AddSeconds(240)
while ((Get-Date) -lt $gameDeadline) {
    if (Get-Process Cities2 -ErrorAction SilentlyContinue) { break }
    Start-Sleep -Seconds 5
}

$running = [bool](Get-Process Cities2 -ErrorAction SilentlyContinue)
Write-Host ("=== Done: Cities2 running = {0} at {1} ===" -f $running, (Get-Date).ToString("HH:mm:ss"))
