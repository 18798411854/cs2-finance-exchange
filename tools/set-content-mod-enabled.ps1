param(
    [Parameter(Mandatory = $true)]
    [string]$Fragment,
    [Parameter(Mandatory = $true)]
    [int]$Enabled,
    [string]$UserDataPath = ""
)

$ErrorActionPreference = "Stop"
$enabledFlag = $Enabled -ne 0

if ([string]::IsNullOrWhiteSpace($UserDataPath)) {
    $UserDataPath = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II"
}

$contentLoadPath = Join-Path $UserDataPath "content_load.json"
$backupPath = Join-Path $UserDataPath ("content_load.backup-{0}.json" -f (Get-Date -Format "yyyyMMdd-HHmmss"))
Copy-Item -LiteralPath $contentLoadPath -Destination $backupPath -Force

$config = [System.IO.File]::ReadAllText($contentLoadPath) | ConvertFrom-Json
$matching = @($config.enabledMods | Where-Object { $_.path -match [regex]::Escape($Fragment) })
if ($matching.Count -eq 0 -and $enabledFlag) {
    throw "No content-load entry matched '$Fragment'."
}

if ($enabledFlag) {
    $entries = @($config.enabledMods)
    foreach ($entry in $matching) {
        if (@($entries | Where-Object { $_.path -eq $entry.path }).Count -eq 0) {
            $entries += $entry
        }
    }
    $config.enabledMods = $entries
}
else {
    $config.enabledMods = @($config.enabledMods | Where-Object { $_.path -notmatch [regex]::Escape($Fragment) })
}

[System.IO.File]::WriteAllText(
    $contentLoadPath,
    ($config | ConvertTo-Json -Depth 8 -Compress),
    (New-Object System.Text.UTF8Encoding($false)))

Write-Output ("Set content-load entries matching '{0}' enabled={1}" -f $Fragment, $enabledFlag)
Write-Output ("Backup: {0}" -f $backupPath)
