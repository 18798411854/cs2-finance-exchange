param(
    [Parameter(Mandatory = $true)]
    [string]$Query
)

$ErrorActionPreference = "Stop"
$encoded = [uri]::EscapeDataString($Query)
$uri = "https://cn.bing.com/search?q=$encoded&count=20"

$response = Invoke-WebRequest -UseBasicParsing -Uri $uri -TimeoutSec 30 -Headers @{
    "User-Agent" = "Mozilla/5.0"
}

$html = $response.Content
$matches = [regex]::Matches(
    $html,
    '<li class="b_algo".*?<h2[^>]*>.*?<a[^>]+href="([^"]+)"[^>]*>(.*?)</a>.*?(?:<p[^>]*>(.*?)</p>)?.*?</li>',
    [System.Text.RegularExpressions.RegexOptions]::Singleline)

$count = [Math]::Min(8, $matches.Count)
for ($i = 0; $i -lt $count; $i++) {
    $title = ($matches[$i].Groups[2].Value -replace '<[^>]+>', ' ' -replace '\s+', ' ').Trim()
    $snippet = ($matches[$i].Groups[3].Value -replace '<[^>]+>', ' ' -replace '\s+', ' ').Trim()
    Write-Output ("{0}. {1}" -f ($i + 1), $title)
    Write-Output ("   {0}" -f $snippet)
    Write-Output ("   {0}" -f $matches[$i].Groups[1].Value)
    Write-Output ""
}
