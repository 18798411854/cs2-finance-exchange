param(
    [Parameter(Mandatory = $true)]
    [string]$AssemblyPath,

    [Parameter(Mandatory = $false)]
    [string]$Pattern = ".",

    [Parameter(Mandatory = $false)]
    [string]$MemberPattern = ""
)

$ErrorActionPreference = "Stop"
$resolvedPath = (Resolve-Path -LiteralPath $AssemblyPath).Path
$assembly = [System.Reflection.Assembly]::LoadFrom($resolvedPath)

Write-Output ("ASSEMBLY: {0}" -f $assembly.FullName)
Write-Output ("LOCATION: {0}" -f $assembly.Location)

try {
    $types = @($assembly.GetTypes())
}
catch [System.Reflection.ReflectionTypeLoadException] {
    $types = @($_.Exception.Types | Where-Object { $null -ne $_ })
    Write-Output "LOAD WARNINGS:"
    $_.Exception.LoaderExceptions |
        Where-Object { $null -ne $_ } |
        Select-Object -ExpandProperty Message -Unique |
        ForEach-Object { Write-Output ("  {0}" -f $_) }
}
catch {
    $types = @()
    Write-Output ("LOAD ERROR: {0}" -f $_.Exception)
}

if ($types.Count -eq 0) {
    try {
        $types = @($assembly.GetExportedTypes())
        Write-Output ("EXPORTED TYPE FALLBACK: {0}" -f $types.Count)
    }
    catch {
        Write-Output ("EXPORTED TYPE ERROR: {0}" -f $_.Exception)
    }
}

Write-Output ("TOTAL TYPES: {0}" -f $types.Count)

$matchedTypes = $types |
    Where-Object { $_.FullName -match $Pattern } |
    Sort-Object FullName

Write-Output ("MATCHED TYPES: {0}" -f @($matchedTypes).Count)

foreach ($type in $matchedTypes) {
    Write-Output ("")
    Write-Output ("TYPE: {0}" -f $type.FullName)
    Write-Output ("  BASE: {0}" -f $type.BaseType)

    if ([string]::IsNullOrWhiteSpace($MemberPattern)) {
        continue
    }

    $members = @()
    $members += $type.GetConstructors()
    $members += $type.GetMethods(
        [System.Reflection.BindingFlags]::Public -bor
        [System.Reflection.BindingFlags]::NonPublic -bor
        [System.Reflection.BindingFlags]::Instance -bor
        [System.Reflection.BindingFlags]::Static -bor
        [System.Reflection.BindingFlags]::DeclaredOnly)
    $members += $type.GetProperties(
        [System.Reflection.BindingFlags]::Public -bor
        [System.Reflection.BindingFlags]::NonPublic -bor
        [System.Reflection.BindingFlags]::Instance -bor
        [System.Reflection.BindingFlags]::Static -bor
        [System.Reflection.BindingFlags]::DeclaredOnly)
    $members += $type.GetFields(
        [System.Reflection.BindingFlags]::Public -bor
        [System.Reflection.BindingFlags]::NonPublic -bor
        [System.Reflection.BindingFlags]::Instance -bor
        [System.Reflection.BindingFlags]::Static -bor
        [System.Reflection.BindingFlags]::DeclaredOnly)

    $filteredMembers = $members |
        Where-Object { $_.ToString() -match $MemberPattern } |
        Sort-Object { $_.ToString() }

    foreach ($member in $filteredMembers) {
        Write-Output ("  {0}" -f $member)
    }
}
