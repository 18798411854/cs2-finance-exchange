param(
    [string]$SteamPath = "E:\steam\steam.exe"
)

$ErrorActionPreference = "Stop"

if (!(Test-Path -LiteralPath $SteamPath)) {
    throw "Steam executable was not found: $SteamPath"
}

Start-Process -FilePath $SteamPath -ArgumentList @("-applaunch", "949230")
Write-Output "Cities: Skylines II launcher requested."
