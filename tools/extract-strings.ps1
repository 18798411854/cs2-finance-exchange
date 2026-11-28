param(
    [Parameter(Mandatory = $true)]
    [string]$Path,
    [string]$Filter = ""
)

$ErrorActionPreference = "Stop"
$bytes = [System.IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $Path).Path)

$ascii = [System.Text.Encoding]::ASCII.GetString($bytes)
$unicode = [System.Text.Encoding]::Unicode.GetString($bytes)

$results = New-Object System.Collections.Generic.HashSet[string]

foreach ($text in @($ascii, $unicode)) {
    foreach ($match in [regex]::Matches($text, '[\x20-\x7E]{5,}')) {
        $value = $match.Value
        if ([string]::IsNullOrWhiteSpace($Filter) -or $value -match $Filter) {
            [void]$results.Add($value)
        }
    }
}

$results | Sort-Object | Select-Object -First 300
