param(
    [string]$UserDataPath = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$settingsPath = Join-Path $UserDataPath "Settings.coc"
if (!(Test-Path -LiteralPath $settingsPath)) {
    throw "Settings.coc was not found: $settingsPath"
}

$backupPath = Join-Path $UserDataPath ("Settings.backup-{0}.coc" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
Copy-Item -LiteralPath $settingsPath -Destination $backupPath -Force

$text = [System.IO.File]::ReadAllText($settingsPath)
$text = $text -replace '"mipbias"\s*:\s*1', '"mipbias": 0'
$text = $text -replace '"terrainMipBias"\s*:\s*1', '"terrainMipBias": 0'
$text = $text -replace '"filterMode"\s*:\s*"Trilinear"', '"filterMode": "Bilinear"'

[System.IO.File]::WriteAllText(
    $settingsPath,
    $text,
    (New-Object System.Text.UTF8Encoding($false)))

Write-Output "Applied conservative texture settings."
Write-Output ("Backup: {0}" -f $backupPath)
