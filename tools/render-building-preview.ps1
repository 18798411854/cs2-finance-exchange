param(
    [string]$ModelPath = (Join-Path $PSScriptRoot "..\asset-project\Assets\FinanceExchange\TradingCenter.obj"),
    [string]$OutputPath = (Join-Path $PSScriptRoot "..\asset-project\Assets\FinanceExchange\TradingCenter.preview.png")
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$modelFile = [System.IO.Path]::GetFullPath($ModelPath)
$outputFile = [System.IO.Path]::GetFullPath($OutputPath)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($outputFile)) | Out-Null

$vertices = New-Object System.Collections.Generic.List[object]
$faces = New-Object System.Collections.Generic.List[object]
$currentMaterial = "Facade"

foreach ($line in [System.IO.File]::ReadLines($modelFile)) {
    if ($line -match '^v\s+([-0-9.]+)\s+([-0-9.]+)\s+([-0-9.]+)') {
        $vertices.Add([pscustomobject]@{
            X = [double]$Matches[1]
            Y = [double]$Matches[2]
            Z = [double]$Matches[3]
        })
        continue
    }

    if ($line -match '^usemtl\s+(.+)$') {
        $currentMaterial = $Matches[1].Trim()
        continue
    }

    if ($line -match '^f\s+(.+)$') {
        $parts = $Matches[1].Trim().Split([char[]]" ", [System.StringSplitOptions]::RemoveEmptyEntries)
        $indices = New-Object System.Collections.Generic.List[int]
        foreach ($part in $parts) {
            $indexText = $part.Split('/')[0]
            $indices.Add([int]$indexText - 1)
        }

        if ($indices.Count -ge 3) {
            $faces.Add([pscustomobject]@{
                Indices = $indices.ToArray()
                Material = $currentMaterial
            })
        }
    }
}

$baseColors = @{
    "Facade" = @(107, 122, 131)
    "Glass" = @(27, 102, 115)
    "Stone" = @(176, 154, 116)
    "Metal" = @(89, 102, 109)
    "Gold" = @(210, 155, 42)
    "Dark" = @(17, 23, 26)
}

function Get-ProjectedPoint {
    param([object]$Point)

    $scale = 8.4
    $centerX = 384
    $centerY = 384
    $x = $centerX + ($Point.X - $Point.Z) * $scale
    $y = $centerY + (($Point.X + $Point.Z) * 0.48 - $Point.Y * 0.94) * $scale
    return [System.Drawing.PointF]::new([single]$x, [single]$y)
}

function Get-FaceDepth {
    param([object]$Face)

    $sum = 0.0
    foreach ($index in $Face.Indices) {
        $vertex = $vertices[$index]
        $sum += $vertex.X + $vertex.Z + $vertex.Y * 0.12
    }

    return $sum / $Face.Indices.Count
}

function Get-FaceBrightness {
    param([object]$Face)

    $indexA = [int]$Face.Indices[0]
    $indexB = [int]$Face.Indices[1]
    $indexC = [int]$Face.Indices[2]
    $a = $vertices[$indexA]
    $b = $vertices[$indexB]
    $c = $vertices[$indexC]
    $ab = @(
        ([double]$b.X - [double]$a.X),
        ([double]$b.Y - [double]$a.Y),
        ([double]$b.Z - [double]$a.Z)
    )
    $ac = @(
        ([double]$c.X - [double]$a.X),
        ([double]$c.Y - [double]$a.Y),
        ([double]$c.Z - [double]$a.Z)
    )
    $normalX = ([double]$ab[1] * [double]$ac[2]) - ([double]$ab[2] * [double]$ac[1])
    $normalY = ([double]$ab[2] * [double]$ac[0]) - ([double]$ab[0] * [double]$ac[2])
    $normalZ = ([double]$ab[0] * [double]$ac[1]) - ([double]$ab[1] * [double]$ac[0])
    $normal = @($normalX, $normalY, $normalZ)
    $length = [Math]::Sqrt($normal[0] * $normal[0] + $normal[1] * $normal[1] + $normal[2] * $normal[2])
    if ($length -lt 0.0001) {
        return 0.7
    }

    $light = @(-0.36, 0.84, -0.40)
    $dot = [Math]::Abs(($normal[0] * $light[0] + $normal[1] * $light[1] + $normal[2] * $light[2]) / $length)
    return 0.52 + $dot * 0.48
}

$bitmap = New-Object System.Drawing.Bitmap 768, 560
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([System.Drawing.Color]::FromArgb(14, 19, 22))

$gridPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(34, 68, 78, 84), 1)
for ($grid = -20; $grid -le 20; $grid += 5) {
    $a = [pscustomobject]@{ X = [double]$grid; Y = 0.0; Z = -20.0 }
    $b = [pscustomobject]@{ X = [double]$grid; Y = 0.0; Z = 20.0 }
    $graphics.DrawLine($gridPen, (Get-ProjectedPoint $a), (Get-ProjectedPoint $b))

    $c = [pscustomobject]@{ X = -20.0; Y = 0.0; Z = [double]$grid }
    $d = [pscustomobject]@{ X = 20.0; Y = 0.0; Z = [double]$grid }
    $graphics.DrawLine($gridPen, (Get-ProjectedPoint $c), (Get-ProjectedPoint $d))
}

$orderedFaces = $faces | Sort-Object { Get-FaceDepth $_ } -Descending
$outlinePen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(80, 210, 226, 232), 0.8)

foreach ($face in $orderedFaces) {
    $points = New-Object System.Collections.Generic.List[System.Drawing.PointF]
    foreach ($index in $face.Indices) {
        $points.Add((Get-ProjectedPoint $vertices[$index]))
    }

    $base = $baseColors[$face.Material]
    if ($null -eq $base) {
        $base = @(130, 140, 145)
    }

    $brightness = Get-FaceBrightness $face
    $color = [System.Drawing.Color]::FromArgb(
        255,
        [Math]::Min(255, [int]($base[0] * $brightness)),
        [Math]::Min(255, [int]($base[1] * $brightness)),
        [Math]::Min(255, [int]($base[2] * $brightness)))
    $brush = New-Object System.Drawing.SolidBrush($color)
    $graphics.FillPolygon($brush, $points.ToArray())
    $graphics.DrawPolygon($outlinePen, $points.ToArray())
    $brush.Dispose()
}

$titleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(238, 238, 238))
$subtitleBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(160, 176, 184))
$titleFont = New-Object System.Drawing.Font("Segoe UI", 22, [System.Drawing.FontStyle]::Bold)
$subtitleFont = New-Object System.Drawing.Font("Segoe UI", 11, [System.Drawing.FontStyle]::Regular)
$graphics.DrawString("FINANCE EXCHANGE", $titleFont, $titleBrush, 28, 24)
$graphics.DrawString("Original low-poly trading center source asset", $subtitleFont, $subtitleBrush, 31, 58)

$accentPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(240, 180, 76), 3)
$graphics.DrawLine($accentPen, 31, 80, 260, 80)

$bitmap.Save($outputFile, [System.Drawing.Imaging.ImageFormat]::Png)

$accentPen.Dispose()
$titleFont.Dispose()
$subtitleFont.Dispose()
$titleBrush.Dispose()
$subtitleBrush.Dispose()
$outlinePen.Dispose()
$gridPen.Dispose()
$graphics.Dispose()
$bitmap.Dispose()

Write-Output ("Rendered preview to {0}" -f $outputFile)
