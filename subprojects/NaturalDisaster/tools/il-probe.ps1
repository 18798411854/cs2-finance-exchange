param(
    [ValidateSet("types", "type", "callers", "callees", "fields", "strings", "implements", "il")]
    [string]$Mode = "types",

    [string]$Pattern = ".",

    [string]$Pattern2 = ".",

    [string]$AssemblyPath = "",

    [string]$CecilPath = "",

    [int]$Limit = 300
)

# IL probe for Cities: Skylines II assemblies, built on the game's own
# Colossal.Mono.Cecil.
#
# HARD-WON RULE (from the project playbook): comparing Cecil enum values with -eq
# silently fails (PowerShell does not coerce the enum), so every enum comparison
# here goes through .ToString(). Also: never name a variable $host (automatic).
#
# Keep this file ASCII-only.

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($AssemblyPath)) {
    $managed = $env:CSII_MANAGEDPATH
    if ([string]::IsNullOrWhiteSpace($managed)) {
        $candidates = @(
            "D:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Managed",
            "C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II\Cities2_Data\Managed"
        )
        foreach ($candidate in $candidates) {
            if (Test-Path -LiteralPath (Join-Path $candidate "Game.dll")) { $managed = $candidate; break }
        }
    }
    if ([string]::IsNullOrWhiteSpace($managed)) { throw "Managed path not found; pass -AssemblyPath." }
    $AssemblyPath = Join-Path $managed "Game.dll"
}

$AssemblyPath = (Resolve-Path -LiteralPath $AssemblyPath).Path
$managedDir = Split-Path -Parent $AssemblyPath

if ([string]::IsNullOrWhiteSpace($CecilPath)) {
    $CecilPath = Join-Path $managedDir "Colossal.Mono.Cecil.dll"
}
if (!(Test-Path -LiteralPath $CecilPath)) { throw "Colossal.Mono.Cecil.dll not found: $CecilPath" }

[void][System.Reflection.Assembly]::LoadFrom($CecilPath)

function Get-AllTypes {
    param($Type)
    Write-Output $Type
    foreach ($nested in $Type.NestedTypes) { Get-AllTypes -Type $nested }
}

$assembly = [Colossal.Mono.Cecil.AssemblyDefinition]::ReadAssembly($AssemblyPath)
$allTypes = foreach ($t in $assembly.MainModule.Types) { Get-AllTypes -Type $t }

# Only types with a method body can contain instructions.
function Get-BodyMethods {
    foreach ($type in $allTypes) {
        foreach ($method in $type.Methods) {
            if ($method.HasBody) { Write-Output @{ Type = $type; Method = $method } }
        }
    }
}

function Test-OpIsCall {
    param($Instruction)
    $kind = $Instruction.OpCode.OperandType.ToString()
    return ($kind -eq "InlineMethod")
}

# Render an operand as text. Generic method instantiations matter a lot here:
# Cecil reports the *open* method name for `AddComponentData<T>()`, so the type
# argument (which component is being added) would otherwise be invisible.
function Format-Operand {
    param($Instruction)

    if ($null -eq $Instruction.Operand) { return "<null>" }

    $kind = $Instruction.OpCode.OperandType.ToString()

    if ($kind -eq "InlineMethod") {
        $runtimeType = $Instruction.Operand.GetType().Name
        $text = $Instruction.Operand.FullName
        if ($runtimeType -eq "GenericInstanceMethod") {
            $args = ($Instruction.Operand.GenericArguments | ForEach-Object { $_.FullName }) -join ", "
            $text = $text + "  <" + $args + ">"
        }
        elseif ($null -ne $Instruction.Operand.DeclaringType -and $Instruction.Operand.DeclaringType.HasGenericParameters) {
            $text = $text
        }
        return $text
    }

    if ($kind -eq "InlineType" -or $kind -eq "InlineField" -or $kind -eq "InlineString") {
        return [string]$Instruction.Operand
    }

    if ($kind -eq "ShortInlineI" -or $kind -eq "InlineI" -or $kind -eq "InlineI8" -or $kind -eq "ShortInlineR" -or $kind -eq "InlineR") {
        return [string]$Instruction.Operand
    }

    if ($kind -eq "InlineVar" -or $kind -eq "ShortInlineVar") {
        return $Instruction.Operand.ToString()
    }

    return ""
}

switch ($Mode) {
    "types" {
        $matched = $allTypes | Where-Object { $_.FullName -match $Pattern } | Sort-Object FullName
        Write-Output ("MATCHED TYPES: {0}" -f @($matched).Count)
        $matched | Select-Object -First $Limit | ForEach-Object { Write-Output $_.FullName }
    }

    "type" {
        $matched = $allTypes | Where-Object { $_.FullName -match $Pattern } | Sort-Object FullName
        Write-Output ("MATCHED TYPES: {0}" -f @($matched).Count)
        foreach ($type in ($matched | Select-Object -First $Limit)) {
            Write-Output ""
            $base = if ($null -eq $type.BaseType) { "" } else { $type.BaseType.FullName }
            Write-Output ("TYPE: {0}" -f $type.FullName)
            Write-Output ("  BASE: {0}" -f $base)
            if ($type.HasInterfaces) {
                foreach ($iface in $type.Interfaces) { Write-Output ("  IFACE: {0}" -f $iface.InterfaceType.FullName) }
            }
            Write-Output "  -- fields --"
            foreach ($field in ($type.Fields | Sort-Object Name)) {
                $access = if ($field.IsPublic) { "public" } elseif ($field.IsFamily) { "protected" } elseif ($field.IsAssembly) { "internal" } else { "private" }
                Write-Output ("    [{0}] {1} {2}" -f $access, $field.FieldType.FullName, $field.Name)
            }
            Write-Output "  -- methods --"
            foreach ($method in ($type.Methods | Sort-Object Name)) {
                if ($method.FullName -notmatch $Pattern2) { continue }
                $access = if ($method.IsPublic) { "public" } elseif ($method.IsFamily) { "protected" } elseif ($method.IsAssembly) { "internal" } else { "private" }
                $params = ($method.Parameters | ForEach-Object { $_.ParameterType.FullName + " " + $_.Name }) -join ", "
                Write-Output ("    [{0}] {1} {2}({3})" -f $access, $method.ReturnType.FullName, $method.Name, $params)
            }
        }
    }

    "fields" {
        # Find every read/write site of a field whose full name matches -Pattern.
        Write-Output ("SEARCHING FIELD ACCESS: {0}" -f $Pattern)
        $count = 0
        foreach ($entry in Get-BodyMethods) {
            $type = $entry.Type
            $method = $entry.Method
            foreach ($instruction in $method.Body.Instructions) {
                $kind = $instruction.OpCode.OperandType.ToString()
                if ($kind -ne "InlineField") { continue }
                if ($null -eq $instruction.Operand) { continue }
                $fieldName = $instruction.Operand.FullName
                if ($fieldName -notmatch $Pattern) { continue }
                $count += 1
                if ($count -le $Limit) {
                    Write-Output ("{0} | {1} | IL_{2:X4} | {3} | {4}" -f `
                        $instruction.OpCode.ToString(), $method.FullName, $instruction.Offset, $fieldName, $type.FullName)
                }
            }
        }
        Write-Output ("TOTAL FIELD ACCESS SITES: {0}" -f $count)
    }

    "callers" {
        # Find every call site of a method matching -Pattern (regex on the
        # operand's FullName *including* generic type arguments, e.g.
        # "AddComponentData  <Game.Events.Ignite>").
        Write-Output ("SEARCHING CALL SITES: {0}" -f $Pattern)
        $count = 0
        foreach ($entry in Get-BodyMethods) {
            $type = $entry.Type
            $method = $entry.Method
            foreach ($instruction in $method.Body.Instructions) {
                if (!(Test-OpIsCall $instruction)) { continue }
                if ($null -eq $instruction.Operand) { continue }
                $target = Format-Operand $instruction
                if ($target -notmatch $Pattern) { continue }
                $count += 1
                if ($count -le $Limit) {
                    Write-Output ("{0} | {1} | IL_{2:X4} | {3}" -f `
                        $instruction.OpCode.ToString(), $method.FullName, $instruction.Offset, $target)
                }
            }
        }
        Write-Output ("TOTAL CALL SITES: {0}" -f $count)
    }

    "il" {
        # Full instruction listing for methods whose full name matches -Pattern.
        $targets = foreach ($type in $allTypes) {
            foreach ($method in $type.Methods) {
                if ($method.FullName -match $Pattern) {
                    if ($method.HasBody) { Write-Output $method }
                }
            }
        }
        $targets = @($targets)
        Write-Output ("MATCHED METHODS: {0}" -f $targets.Count)
        foreach ($method in ($targets | Select-Object -First $Limit)) {
            Write-Output ""
            Write-Output ("METHOD: {0}" -f $method.FullName)
            foreach ($instruction in $method.Body.Instructions) {
                Write-Output ("  IL_{0:X4} {1} {2}" -f $instruction.Offset, $instruction.OpCode.ToString(), (Format-Operand $instruction))
            }
        }
    }

    "callees" {
        # List every member called from methods whose full name matches -Pattern.
        $targets = foreach ($type in $allTypes) {
            foreach ($method in $type.Methods) {
                if ($method.FullName -match $Pattern) { Write-Output $method }
            }
        }
        $targets = @($targets)
        Write-Output ("MATCHED METHODS: {0}" -f $targets.Count)
        foreach ($method in ($targets | Select-Object -First $Limit)) {
            Write-Output ""
            Write-Output ("METHOD: {0}" -f $method.FullName)
            if (!$method.HasBody) { Write-Output "  (no body)"; continue }
            foreach ($instruction in $method.Body.Instructions) {
                $kind = $instruction.OpCode.OperandType.ToString()
                if ($kind -eq "InlineMethod" -or $kind -eq "InlineField" -or $kind -eq "InlineType") {
                    Write-Output ("  IL_{0:X4} {1} {2}" -f $instruction.Offset, $instruction.OpCode.ToString(), (Format-Operand $instruction))
                }
            }
        }
    }

    "implements" {
        $matched = $allTypes | Where-Object {
            $_.FullName -match $Pattern -or ($_.HasInterfaces -and ($_.Interfaces | Where-Object { $_.InterfaceType.FullName -match $Pattern }))
        } | Sort-Object FullName
        Write-Output ("MATCHED TYPES: {0}" -f @($matched).Count)
        $matched | Select-Object -First $Limit | ForEach-Object { Write-Output $_.FullName }
    }

    "strings" {
        # Find user strings (ldstr) matching a regex - useful to locate
        # localization keys and log messages near a subsystem.
        $count = 0
        foreach ($entry in Get-BodyMethods) {
            foreach ($instruction in $entry.Method.Body.Instructions) {
                if ($instruction.OpCode.OperandType.ToString() -ne "InlineString") { continue }
                $value = [string]$instruction.Operand
                if ($value -notmatch $Pattern) { continue }
                $count += 1
                if ($count -le $Limit) {
                    Write-Output ("{0} | {1}" -f $entry.Method.FullName, $value)
                }
            }
        }
        Write-Output ("TOTAL STRING HITS: {0}" -f $count)
    }
}

$assembly.Dispose()
