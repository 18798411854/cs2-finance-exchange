# Scale font-size / line-height / padding / gap / height by a fixed factor in a CSS file.
# Only touches the listed properties and only rewrites <num>px values; structure untouched.
param(
    [Parameter(Mandatory = $true)][string]$Path,
    [Parameter(Mandatory = $true)][double]$Factor,
    [Parameter(Mandatory = $true)][string]$OutDir
)

$props = 'font-size|line-height|padding|padding-top|padding-bottom|padding-left|padding-right|gap|row-gap|column-gap|height|min-height|max-height'
$propRegex = '^(\s*)(' + $props + ')(\s*:\s*)([^;]+)(;.*)$'

$lines = [System.IO.File]::ReadAllLines($Path)
$before = @{}
$after = @{}

for ($i = 0; $i -lt $lines.Count; $i++) {
    $line = $lines[$i]
    $m = [regex]::Match($line, $propRegex)
    if (-not $m.Success) { continue }

    $indent = $m.Groups[1].Value
    $prop = $m.Groups[2].Value
    $colon = $m.Groups[3].Value
    $value = $m.Groups[4].Value
    $tail = $m.Groups[5].Value

    if ($value -notmatch '\d+(\.\d+)?px') { continue }

    $key = $prop + '=' + $value.Trim()
    if (-not $before.ContainsKey($key)) { $before[$key] = 0 }
    $before[$key] = $before[$key] + 1

    $newValue = [regex]::Replace($value, '(\d+(?:\.\d+)?)px', {
        param($mm)
        $v = [double]$mm.Groups[1].Value
        $scaled = [math]::Round($v * $Factor, 0)
        if ($scaled -lt 1) { $scaled = 1 }
        return ([string]$scaled) + 'px'
    })

    $key2 = $prop + '=' + $newValue.Trim()
    if (-not $after.ContainsKey($key2)) { $after[$key2] = 0 }
    $after[$key2] = $after[$key2] + 1

    $lines[$i] = $indent + $prop + $colon + $newValue + $tail
}

[System.IO.File]::WriteAllLines($Path, $lines, (New-Object System.Text.UTF8Encoding($false)))

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$before.GetEnumerator() | Sort-Object Name | ForEach-Object { "{0}`t{1}" -f $_.Key, $_.Value } |
    Set-Content (Join-Path $OutDir 'before.txt') -Encoding UTF8
$after.GetEnumerator() | Sort-Object Name | ForEach-Object { "{0}`t{1}" -f $_.Key, $_.Value } |
    Set-Content (Join-Path $OutDir 'after.txt') -Encoding UTF8

Write-Host ("scaled {0} declarations (factor {1})" -f $after.Count, $Factor)
