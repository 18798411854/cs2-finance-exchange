param(
    [switch]$SkipUnity,
    [switch]$SkipPostProcess,
    [switch]$Diagnose
)

# One-shot pipeline: .obj -> Unity prefab -> CS2 asset pack (ModPostProcessor).
#
#   tools\build-unity-asset.cmd                 full run
#   tools\build-unity-asset.cmd -Diagnose       only print the environment checks
#
# HARD-WON FACTS baked in here (each one cost a real failed run):
#
#  1. **The project path must be ASCII.** Unity batch mode exits 0 but silently
#     produces nothing when -projectPath contains non-ASCII characters. We therefore
#     mirror the project to a fixed ASCII path (%TEMP%\exchange-unity-mirror), run
#     Unity there, then copy the produced prefab back into the repo.
#
#  2. **ModPostProcessor needs the .NET 6 runtime** (it is a net6.0 app). Only a
#     newer runtime is installed on this machine, so it aborts with
#     "You must install or update .NET to run this application."
#     Setting DOTNET_ROLL_FORWARD=Major lets the newer runtime host it.
#
#  3. **ModPostProcessor resolves its paths from CSII_* user environment variables**
#     (Mod.props reads the same names). None of them exist on this machine, so
#     PathSet::.ctor throws "Modding toolchain is incomplete". We set them for the
#     child process only -- no permanent machine changes.
#
#  4. Our csproj is a hand-rolled SDK project and does NOT import Mod.props/Mod.targets,
#     which is why "-p:UnityModProjectPath=..." produced no post-processing: the
#     targets that call ModPostProcessor are never part of that build. We call the
#     executable ourselves, mirroring Mod.targets line 96.
#
# Exit codes: 0 ok, 2 no Unity, 3 no licence, 4 no mod dll, 5 no ModPostProcessor,
#             6 Unity failed, 7 prefab not produced, 8 post processor failed,
#             9 diagnostics only, 10 missing HKLM Unity registry key.
#
# Keep this file ASCII-only.

$ErrorActionPreference = "Continue"

$sub = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$repoUnity = Join-Path $sub "unity"
$mirror = Join-Path $env:TEMP "exchange-unity-mirror"
$modDll = Join-Path $sub "dist\ExchangeBuilding\ExchangeBuilding.dll"

$game = "D:\SteamLibrary\steamapps\common\Cities Skylines II"
$toolchain = Join-Path $game "Cities2_Data\Content\Game\.ModdingToolchain"
$managed = Join-Path $game "Cities2_Data\Managed"
$postProcessor = Join-Path $toolchain "ModPostProcessor\ModPostProcessor.exe"
$defaultUnity = "C:\Program Files\Unity\Hub\Editor\2022.3.62f2\Editor\Unity.exe"
$unityExe = $defaultUnity
if (![string]::IsNullOrEmpty($env:UNITY_EXE)) { $unityExe = $env:UNITY_EXE }
$userData = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"

Write-Host "=== exchange building asset pipeline ==="
Write-Host ("repo project : " + $repoUnity)
Write-Host ("ascii mirror : " + $mirror)
Write-Host ("unity        : " + $unityExe)
Write-Host ("mod dll      : " + $modDll)
Write-Host ("toolchain    : " + $toolchain)

# ------------------------------------------------------------------ diagnostics
function Show-Check([string]$label, [string]$path) {
    $exists = Test-Path -LiteralPath $path
    $mark = "MISSING"
    if ($exists) { $mark = "ok" }
    Write-Host ("  [{0,-7}] {1} : {2}" -f $mark, $label, $path)
    return $exists
}

function Run-Diagnostics([string]$projectPath) {
    Write-Host ""
    Write-Host "=== diagnostics ==="
    $all = $true
    $all = (Show-Check "unity exe" $unityExe) -and $all
    $all = (Show-Check "licence" "C:\ProgramData\Unity\Unity_lic.ulf") -and $all
    $all = (Show-Check "mod dll" $modDll) -and $all
    $all = (Show-Check "postprocessor" $postProcessor) -and $all
    $all = (Show-Check "project" $projectPath) -and $all
    $all = (Show-Check "project manifest" (Join-Path $projectPath "Packages\manifest.json")) -and $all
    $all = (Show-Check "fi.colossal.core" (Join-Path $projectPath "Packages\fi.colossal.core")) -and $all

    # Package directories that ModPostProcessor.PathSet resolves.
    $packageCache = Join-Path $projectPath "Library\PackageCache"
    foreach ($prefix in @("com.unity.entities@", "com.unity.collections@", "com.unity.burst@", "com.unity.nuget.mono-cecil@")) {
        $dir = $null
        if (Test-Path -LiteralPath $packageCache) {
            $dir = Get-ChildItem -LiteralPath $packageCache -Directory -ErrorAction SilentlyContinue |
                Where-Object { $_.Name.StartsWith($prefix) } | Select-Object -First 1 -ExpandProperty FullName
        }

        if ($null -eq $dir) {
            Write-Host ("  [MISSING] package " + $prefix + "* : open the project once in the Unity GUI so package resolution runs")
            $all = $false
        }
        else {
            Write-Host ("  [ok     ] package " + $prefix + "* : " + $dir)
        }
    }

    $registryProblem = Get-UnityRegistryProblem
    if ([string]::IsNullOrEmpty($registryProblem)) {
        Write-Host "  [ok     ] HKLM Unity registry key"
    }
    else {
        Write-Host ("  [MISSING] HKLM Unity registry key : " + $registryProblem)
        $all = $false
    }

    Write-Host ""
    Write-Host "=== .NET runtimes (ModPostProcessor is a net6.0 app) ==="
    $runtimes = & dotnet --list-runtimes 2>&1
    $has6 = $false
    foreach ($line in $runtimes) {
        if ($line -match "Microsoft\.NETCore\.App 6\.") { $has6 = $true }
        if ($line -match "Microsoft\.NETCore\.App") { Write-Host ("  " + $line) }
    }
    if (!$has6) {
        Write-Host "  [MISSING] .NET 6 runtime -- the script sets DOTNET_ROLL_FORWARD=Major to run it on a newer runtime"
    }

    Write-Host ""
    Write-Host "=== CSII_* environment (needed by ModPostProcessor.PathSet) ==="
    $existing = @(Get-ChildItem env: | Where-Object { $_.Name -like "CSII_*" })
    foreach ($entry in $existing) { Write-Host ("  " + $entry.Name + " = " + $entry.Value) }
    if ($existing.Count -eq 0) {
        Write-Host "  (process scope is empty; the script also writes the User-level values, which PathSet actually reads)"
    }

    Write-Host ""
    if ($all) { Write-Host "diagnostics: prerequisites look complete" }
    else { Write-Host "diagnostics: something above is MISSING" }
    return $all
}

# ---------------------------------------------------------------- mirror project
function Sync-Mirror() {
    Write-Host ""
    Write-Host "=== mirror the project to an ASCII path ==="
    Write-Host "(Unity batch mode silently produces nothing when the path has non-ASCII characters)"

    if (Test-Path -LiteralPath $mirror) {
        # Keep Library/ so package resolution survives: only refresh our own sources.
        Remove-Item -LiteralPath (Join-Path $mirror "Assets") -Recurse -Force -ErrorAction SilentlyContinue
    }
    else {
        New-Item -ItemType Directory -Path $mirror -Force | Out-Null
    }

    foreach ($part in @("Assets", "Packages", "ProjectSettings")) {
        $source = Join-Path $repoUnity $part
        if (Test-Path -LiteralPath $source) {
            Copy-Item -LiteralPath $source -Destination $mirror -Recurse -Force
        }
    }

    Write-Host ("mirrored Assets/Packages/ProjectSettings into " + $mirror)
}

# ------------------------------------------------------------------ registry check
# ModPostProcessor.PathSet does, verbatim:
#     Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Unity Technologies\Installer\Unity " + version,
#                       "Location x64", <fallback>).ToString()
# When the HKLM key is MISSING, .NET returns null (the fallback is ignored), so
# .ToString() throws NullReferenceException and the tool reports only
# "Error while initializing paths". The HKCU fallback is never reached because the
# HKLM line throws first. Verified with tools\diag\PathSetDiag.
function Get-UnityRegistryProblem() {
    $version = [Environment]::GetEnvironmentVariable("CSII_UNITYVERSION", "User")
    if ([string]::IsNullOrEmpty($version)) {
        return "CSII_UNITYVERSION is not set (User scope); ModPostProcessor throws 'Modding toolchain is incomplete'"
    }

    $key = "HKEY_LOCAL_MACHINE\SOFTWARE\Unity Technologies\Installer\Unity " + $version
    $value = "C:\Program Files\Unity\Hub\Editor\" + $version
    $read = $null
    try {
        $read = [Microsoft.Win32.Registry]::GetValue($key, "Location x64", $value)
    }
    catch {
        return ("cannot read " + $key + ": " + $_.Exception.Message)
    }

    if ($null -eq $read -or [string]::IsNullOrEmpty($read.ToString())) {
        return ("HKLM key is missing: " + $key + " (Location x64). ModPostProcessor then hits a NullReferenceException")
    }

    return ""
}

# ------------------------------------------------------------------ 0) prechecks
if (!(Test-Path -LiteralPath $unityExe)) {
    Write-Host ""
    Write-Host "MISSING UNITY: $unityExe"
    Write-Host "Install Unity 2022.3.62f2 via Unity Hub, or set UNITY_EXE."
    exit 2
}

if (!(Test-Path -LiteralPath "C:\ProgramData\Unity\Unity_lic.ulf")) {
    Write-Host ""
    Write-Host "MISSING LICENCE: C:\ProgramData\Unity\Unity_lic.ulf"
    Write-Host "Open Unity Hub, sign in, claim the free Personal licence, then re-run."
    exit 3
}

$registryProblem = Get-UnityRegistryProblem
if (![string]::IsNullOrEmpty($registryProblem)) {
    Write-Host ""
    Write-Host "MISSING UNITY REGISTRY KEY -- ModPostProcessor cannot initialise its paths."
    Write-Host ("  reason: " + $registryProblem)
    Write-Host ""
    Write-Host "Fix it once, in an ADMIN terminal (HKLM needs elevation):"
    $version = [Environment]::GetEnvironmentVariable("CSII_UNITYVERSION", "User")
    if ([string]::IsNullOrEmpty($version)) { $version = "2022.3.62f2" }
    Write-Host ('  reg add "HKLM\SOFTWARE\Unity Technologies\Installer\Unity ' + $version + '" /v "Location x64" /t REG_SZ /d "C:\Program Files\Unity\Hub\Editor\' + $version + '" /f')
    Write-Host ""
    Write-Host "Writing only HKCU is NOT enough: PathSet reads HKLM first and NREs before its HKCU fallback."
    exit 10
}

if (!(Test-Path -LiteralPath $modDll)) {
    Write-Host ""
    Write-Host "MISSING MOD DLL: $modDll"
    Write-Host "Run build-csharp.cmd first."
    exit 4
}

if (!(Test-Path -LiteralPath $postProcessor)) {
    Write-Host ""
    Write-Host "MISSING MODPOSTPROCESSOR: $postProcessor"
    exit 5
}

Sync-Mirror

if ($Diagnose) {
    Run-Diagnostics $mirror | Out-Null
    exit 9
}

# The mesh is regenerated so the prefab always matches the generator.
$generator = Join-Path $PSScriptRoot "gen-exchange-obj.ps1"
if (Test-Path -LiteralPath $generator) {
    Write-Host ""
    Write-Host "=== regenerate mesh (cells=8) ==="
    & powershell -NoProfile -ExecutionPolicy Bypass -File $generator -Cells 8 -Quiet
    $meshDir = Join-Path $mirror "Assets\Mesh"
    if (!(Test-Path -LiteralPath $meshDir)) { New-Item -ItemType Directory -Path $meshDir -Force | Out-Null }
    $meshOut = Join-Path $sub "dist\mesh"
    Copy-Item (Join-Path $meshOut "ExchangeTradingCenter.obj") $meshDir -Force
    Copy-Item (Join-Path $meshOut "ExchangeTradingCenter.mtl") $meshDir -Force
    Write-Host ("staged mesh in " + $meshDir)
}

$meshPath = Join-Path $mirror "Assets\Mesh\ExchangeTradingCenter.obj"
if (!(Test-Path -LiteralPath $meshPath)) {
    Write-Host ""
    Write-Host "MISSING MESH: $meshPath"
    exit 7
}

# ------------------------------------------------------------------ 1) Unity pass
$prefabPath = Join-Path $mirror "Assets\Prefabs\ExchangeTradingCenter.prefab"
if (!$SkipUnity) {
    $unityLog = Join-Path $sub "dist\unity-build.log"
    $unityArgs = @(
        "-batchmode", "-quit", "-nographics",
        "-projectPath", $mirror,
        "-executeMethod", "BuildExchangePrefab.Build",
        "-logFile", "-"
    )

    Write-Host ""
    Write-Host "=== 1/2 Unity: import mesh and save prefab ==="
    Write-Host ("command: `"" + $unityExe + "`" " + ($unityArgs -join " "))

    $output = & $unityExe @unityArgs 2>&1
    $unityExit = $LASTEXITCODE
    $output | Tee-Object -FilePath $unityLog | Select-Object -Last 40 | ForEach-Object { Write-Host ("  " + $_) }
    Write-Host ("unity exit code: " + $unityExit)

    if ($unityExit -ne 0) {
        Write-Host "UNITY FAILED. Log: $unityLog"
        exit 6
    }

    if (!(Test-Path -LiteralPath $prefabPath)) {
        Write-Host ""
        Write-Host ("PREFAB NOT PRODUCED: " + $prefabPath)
        Write-Host ("Look for a '[EXCHANGE] FAIL' line in " + $unityLog)
        exit 7
    }

    # Copy the prefab (and its .meta) back into the repo so it stays versionable.
    $repoPrefabDir = Join-Path $repoUnity "Assets\Prefabs"
    if (!(Test-Path -LiteralPath $repoPrefabDir)) { New-Item -ItemType Directory -Path $repoPrefabDir -Force | Out-Null }
    Copy-Item -LiteralPath $prefabPath -Destination $repoPrefabDir -Force
    $meta = $prefabPath + ".meta"
    if (Test-Path -LiteralPath $meta) { Copy-Item -LiteralPath $meta -Destination $repoPrefabDir -Force }

    $item = Get-Item -LiteralPath $prefabPath
    Write-Host ("prefab ok: " + $item.FullName + " (" + $item.Length + " bytes)")
    Write-Host ("copied back to: " + $repoPrefabDir)
}
else {
    Write-Host ""
    Write-Host "=== 1/2 Unity pass skipped (-SkipUnity) ==="
}

# --------------------------------------------------------- 2) ModPostProcessor pass
if (!$SkipPostProcess) {
    Write-Host ""
    Write-Host "=== 2/2 ModPostProcessor: pack the prefab into the mod ==="

    # PathSet calls GetEnvironmentVariable(name, EnvironmentVariableTarget.User), i.e. it
    # reads the REGISTRY, not the process environment. Setting $env:... alone changes
    # nothing (verified: the error stayed "toolchain is incomplete" until the User-level
    # values were written). We therefore write the same values the in-game toolchain
    # wizard would write, then mirror them into this process as well.
    $csii = [ordered]@{
        CSII_TOOLPATH           = $toolchain
        CSII_UNITYVERSION       = "2022.3.62f2"
        CSII_UNITYMODPROJECTPATH = $mirror
        CSII_MANAGEDPATH        = $managed
        CSII_USERDATAPATH       = $userData
        CSII_LOCALMODSPATH      = (Join-Path $userData "Mods")
        CSII_MODPOSTPROCESSORPATH = $postProcessor
        CSII_MODPUBLISHERPATH   = (Join-Path $toolchain "ModPublisher\ModPublisher.exe")
        CSII_ASSEMBLYSEARCHPATH = $managed
        CSII_ENTITIESVERSION    = "1.3.10"
    }

    foreach ($key in $csii.Keys) {
        $value = $csii[$key]
        try {
            [Environment]::SetEnvironmentVariable($key, $value, "User")
        }
        catch {
            Write-Host ("WARN could not persist " + $key + " (needs no admin normally): " + $_.Exception.Message)
        }

        Set-Item -Path ("Env:" + $key) -Value $value
        Write-Host ("  " + $key + " = " + $value)
    }

    # ModPostProcessor is a net6.0 app; only newer runtimes are installed here.
    $env:DOTNET_ROLL_FORWARD = "Major"

    # -r MUST list every dll in the game's Managed folder, not just the csproj references.
    # The ILPP runner loads its own AssemblyLoadContext and needs the game's
    # Colossal.Mono.Cecil.dll (Version=0.11.4.0); with only the 15 csproj references it
    # fails with "Failed to configure ILPP runner: ... Could not load file or assembly
    # 'Colossal.Mono.Cecil'". Passing the whole Managed folder fixes it (verified).
    $refs = @()
    if (Test-Path -LiteralPath $managed) {
        $refs = @(Get-ChildItem -LiteralPath $managed -Filter *.dll -File | Select-Object -ExpandProperty FullName)
    }

    Write-Host ("references: " + $refs.Count)
    $ppArgs = @("PostProcess", $modDll, "-u", $mirror)
    foreach ($reference in $refs) { $ppArgs += "-r"; $ppArgs += $reference }
    $ppArgs += @("-p", "Windows", "-p", "macOS", "-p", "Linux", "-d", "-v")

    Write-Host ("command: `"" + $postProcessor + "`" " + ($ppArgs -join " "))

    $ppLog = Join-Path $sub "dist\modpostprocessor.log"
    $ppOutput = & $postProcessor @ppArgs 2>&1
    $ppExit = $LASTEXITCODE
    $ppOutput | Tee-Object -FilePath $ppLog | Select-Object -Last 50 | ForEach-Object { Write-Host ("  " + $_) }
    Write-Host ("postprocessor exit code: " + $ppExit + " (log: " + $ppLog + ")")

    if ($ppExit -ne 0) {
        Write-Host ""
        Write-Host "MODPOSTPROCESSOR FAILED."
        if ($ppOutput -match "toolchain is incomplete") {
            Write-Host "PathSet could not resolve a toolchain path. Re-run with -Diagnose for the full list."
        }
        exit 8
    }
}
else {
    Write-Host ""
    Write-Host "=== 2/2 ModPostProcessor skipped (-SkipPostProcess) ==="
}

# ------------------------------------------------------------------------ summary
Write-Host ""
Write-Host "=== outputs ==="
$dist = Join-Path $sub "dist\ExchangeBuilding"
if (Test-Path -LiteralPath $dist) {
    Get-ChildItem -LiteralPath $dist -File | Sort-Object LastWriteTime -Descending |
        Select-Object -First 12 | ForEach-Object {
            Write-Host ("  " + $_.Name + "  " + $_.Length + " bytes  " + $_.LastWriteTime.ToString("HH:mm:ss"))
        }
}

Write-Host ""
Write-Host "NEXT: the mod still picks its template from in-game buildings."
Write-Host "Switching Ensure() to the custom prefab is a separate, deliberate step"
Write-Host "(see docs\UNITY-RUN.md section 5)."
exit 0
