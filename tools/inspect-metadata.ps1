param(
    [Parameter(Mandatory = $true)]
    [string]$AssemblyPath,

    [Parameter(Mandatory = $false)]
    [string]$Pattern = ".",

    [Parameter(Mandatory = $false)]
    [string]$MemberPattern = ".",

    [Parameter(Mandatory = $false)]
    [string]$CecilPath = ""
)

$ErrorActionPreference = "Stop"
$resolvedPath = (Resolve-Path -LiteralPath $AssemblyPath).Path
$managedDirectory = Split-Path -Parent $resolvedPath
$cecilPath = $CecilPath

if ([string]::IsNullOrWhiteSpace($cecilPath)) {
    $localCecil = Join-Path $managedDirectory "Colossal.Mono.Cecil.dll"
    if (Test-Path -LiteralPath $localCecil) {
        $cecilPath = $localCecil
    }
}

if ([string]::IsNullOrWhiteSpace($cecilPath) -and $env:CSII_MANAGEDPATH) {
    $environmentCecil = Join-Path $env:CSII_MANAGEDPATH "Colossal.Mono.Cecil.dll"
    if (Test-Path -LiteralPath $environmentCecil) {
        $cecilPath = $environmentCecil
    }
}

if ([string]::IsNullOrWhiteSpace($cecilPath)) {
    $candidates = @(
        "D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Managed\Colossal.Mono.Cecil.dll",
        "C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II\Cities2_Data\Managed\Colossal.Mono.Cecil.dll"
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            $cecilPath = $candidate
            break
        }
    }
}

if ([string]::IsNullOrWhiteSpace($cecilPath)) {
    throw "Colossal.Mono.Cecil.dll was not found. Pass -CecilPath explicitly."
}

[void][System.Reflection.Assembly]::LoadFrom($cecilPath)
$assembly = [Colossal.Mono.Cecil.AssemblyDefinition]::ReadAssembly($resolvedPath)

function Get-AllTypes {
    param([Colossal.Mono.Cecil.TypeDefinition]$Type)

    Write-Output $Type
    foreach ($nestedType in $Type.NestedTypes) {
        Get-AllTypes -Type $nestedType
    }
}

$allTypes = foreach ($type in $assembly.MainModule.Types) {
    Get-AllTypes -Type $type
}

$matchedTypes = $allTypes |
    Where-Object { $_.FullName -match $Pattern } |
    Sort-Object FullName

Write-Output ("ASSEMBLY: {0}" -f $assembly.FullName)
Write-Output "REFERENCES:"
$assembly.MainModule.AssemblyReferences |
    Sort-Object Name |
    ForEach-Object { Write-Output ("  {0} {1}" -f $_.Name, $_.Version) }
Write-Output ("TOTAL TYPES: {0}" -f @($allTypes).Count)
Write-Output ("MATCHED TYPES: {0}" -f @($matchedTypes).Count)

foreach ($type in $matchedTypes) {
    $baseName = if ($null -eq $type.BaseType) { "" } else { $type.BaseType.FullName }

    Write-Output ""
    Write-Output ("TYPE: {0}" -f $type.FullName)
    Write-Output ("  BASE: {0}" -f $baseName)

    $members = @()
    $members += $type.Methods | Where-Object { $_.FullName -match $MemberPattern }
    $members += $type.Properties | Where-Object { $_.FullName -match $MemberPattern }
    $members += $type.Fields | Where-Object { $_.FullName -match $MemberPattern }

    foreach ($member in ($members | Sort-Object FullName)) {
        Write-Output ("  {0}" -f $member.FullName)
    }
}

$assembly.Dispose()
