param(
    [int]$Cells = 8,
    [string]$OutDir = "",
    [double]$Segments = 48,
    [switch]$Quiet
)

# Programmatic mesh generator: a "trading centre" body that reads as a round mass
# with a dome on a square plinth and front steps (the Shanghai Stock Exchange
# silhouette). Pure .NET arithmetic, no network, no Unity, no textures.
#
# Why this exists: appearance cannot be changed at runtime (CS2 loads meshes from
# asset bundles built by Unity), so the mesh has to be produced offline and later
# imported into Unity 2022.3.62f2 and packed with ModPostProcessor.
# See docs/UNITY-STEPS.md for the pipeline.
#
# Units are metres, Y is up, the origin is at the BOTTOM CENTRE of the footprint,
# the front faces +Z. One city cell is treated as 8 m.
#
# Keep this file ASCII-only.

$ErrorActionPreference = "Stop"

if ($Cells -lt 6 -or $Cells -gt 8) {
    Write-Host "Cells must be 6..8 (6x6 .. 8x8 lot). Got $Cells."
    exit 1
}

if ([string]::IsNullOrEmpty($OutDir)) {
    $OutDir = Join-Path (Split-Path -Parent $PSScriptRoot) "dist\mesh"
}

$cellMetres = 8.0
$lot = $Cells * $cellMetres          # e.g. 8 cells -> 64 m
$half = $lot / 2.0

# Proportions: plinth 60% of the lot, cylinder 80% of the plinth, dome a hemisphere.
$plinthHeight = 3.0
$plinthHalf = $half * 0.94
$bodyRadius = $half * 0.62
$bodyHeight = 34.0
$domeRadius = $bodyRadius
$domeRings = 12

$segments = [int]$Segments
if ($segments -lt 24) { $segments = 24 }
if ($segments -gt 64) { $segments = 64 }

$culture = [System.Globalization.CultureInfo]::InvariantCulture
function F([double]$v) { return $v.ToString("0.###", $culture) }

$script:v = New-Object System.Collections.Generic.List[string]
$script:f = New-Object System.Collections.Generic.List[string]
$script:vertCount = 0
$script:triCount = 0

function Add-Vertex([double]$x, [double]$y, [double]$z) {
    $script:v.Add(("v {0} {1} {2}" -f (F $x), (F $y), (F $z)))
    $script:vertCount++
    return $script:vertCount
}

# Quad given as 4 vertex indices, wound counter-clockwise seen from outside.
function Add-Quad([int]$a, [int]$b, [int]$c, [int]$d) {
    $script:f.Add(("f {0} {1} {2} {3}" -f $a, $b, $c, $d))
    $script:triCount += 2
}

function Add-Tri([int]$a, [int]$b, [int]$c) {
    $script:f.Add(("f {0} {1} {2}" -f $a, $b, $c))
    $script:triCount += 1
}

# Axis-aligned box: 8 vertices, 6 faces (12 triangles).
function Add-Box([double]$cx, [double]$cy, [double]$cz,
                 [double]$hx, [double]$hy, [double]$hz) {
    $x0 = $cx - $hx; $x1 = $cx + $hx
    $y0 = $cy - $hy; $y1 = $cy + $hy
    $z0 = $cz - $hz; $z1 = $cz + $hz

    $i0 = Add-Vertex $x0 $y0 $z1
    $i1 = Add-Vertex $x1 $y0 $z1
    $i2 = Add-Vertex $x1 $y0 $z0
    $i3 = Add-Vertex $x0 $y0 $z0
    $i4 = Add-Vertex $x0 $y1 $z1
    $i5 = Add-Vertex $x1 $y1 $z1
    $i6 = Add-Vertex $x1 $y1 $z0
    $i7 = Add-Vertex $x0 $y1 $z0

    Add-Quad $i4 $i5 $i6 $i7   # top
    Add-Quad $i3 $i2 $i1 $i0   # bottom
    Add-Quad $i0 $i1 $i5 $i4   # front (+Z)
    Add-Quad $i2 $i3 $i7 $i6   # back (-Z)
    Add-Quad $i1 $i2 $i6 $i5   # right (+X)
    Add-Quad $i3 $i0 $i4 $i7   # left (-X)
}

# ---------------------------------------------------------------------------
# 1) Square plinth
# ---------------------------------------------------------------------------
$script:f.Add("g Plinth")
Add-Box 0.0 ($plinthHeight / 2.0) 0.0 $plinthHalf ($plinthHeight / 2.0) $plinthHalf

# ---------------------------------------------------------------------------
# 2) Front steps (+Z side), three tiers going down to street level
# ---------------------------------------------------------------------------
$script:f.Add("g Steps")
$stepCount = 3
$stepDepth = 1.2
$stepWidth = $plinthHalf * 1.15
for ($s = 0; $s -lt $stepCount; $s++) {
    $stepHeight = $plinthHeight / $stepCount
    $cy = $stepHeight * ($s + 0.5)
    $cz = $plinthHalf + $stepDepth * ($stepCount - $s - 0.5)
    Add-Box 0.0 $cy $cz ($stepWidth / 2.0) ($stepHeight / 2.0) ($stepDepth / 2.0)
}

# ---------------------------------------------------------------------------
# 3) Cylindrical body (slightly tapered, with a flat cap ring)
# ---------------------------------------------------------------------------
$script:f.Add("g Body")
$bodyBaseY = $plinthHeight
$bodyTopY = $plinthHeight + $bodyHeight
$topRadius = $bodyRadius * 0.92

$bottomRing = New-Object System.Collections.Generic.List[int]
$topRing = New-Object System.Collections.Generic.List[int]

for ($i = 0; $i -lt $segments; $i++) {
    $theta = 2.0 * [math]::PI * $i / $segments
    $sin = [math]::Sin($theta)
    $cos = [math]::Cos($theta)
    $bottomRing.Add((Add-Vertex ($bodyRadius * $cos) $bodyBaseY ($bodyRadius * $sin)))
}

for ($i = 0; $i -lt $segments; $i++) {
    $theta = 2.0 * [math]::PI * $i / $segments
    $sin = [math]::Sin($theta)
    $cos = [math]::Cos($theta)
    $topRing.Add((Add-Vertex ($topRadius * $cos) $bodyTopY ($topRadius * $sin)))
}

for ($i = 0; $i -lt $segments; $i++) {
    $n = ($i + 1) % $segments
    Add-Quad $bottomRing[$i] $bottomRing[$n] $topRing[$n] $topRing[$i]
}

# Cap: a fan from a centre vertex (keeps the tri count low).
$capCentre = Add-Vertex 0.0 $bodyTopY 0.0
for ($i = 0; $i -lt $segments; $i++) {
    $n = ($i + 1) % $segments
    Add-Tri $capCentre $topRing[$n] $topRing[$i]
}

# ---------------------------------------------------------------------------
# 4) Hemispherical dome on top of the body
# ---------------------------------------------------------------------------
$script:f.Add("g Dome")
$ringIndices = New-Object System.Collections.Generic.List[int]
$ringIndices.Add(0)  # placeholder so ring 0 is the cap ring on the body

$domePrev = $topRing
for ($r = 1; $r -le $domeRings; $r++) {
    $phi = ([math]::PI / 2.0) * ($r / $domeRings)
    $y = $bodyTopY + $domeRadius * [math]::Sin($phi)
    $radius = $domeRadius * [math]::Cos($phi)

    if ($r -eq $domeRings) {
        # Apex: collapse to a single point.
        $apex = Add-Vertex 0.0 ($bodyTopY + $domeRadius) 0.0
        for ($i = 0; $i -lt $segments; $i++) {
            $n = ($i + 1) % $segments
            Add-Tri $domePrev[$i] $domePrev[$n] $apex
        }
        break
    }

    $ring = New-Object System.Collections.Generic.List[int]
    for ($i = 0; $i -lt $segments; $i++) {
        $theta = 2.0 * [math]::PI * $i / $segments
        $sin = [math]::Sin($theta)
        $cos = [math]::Cos($theta)
        $ring.Add((Add-Vertex ($radius * $cos) $y ($radius * $sin)))
    }

    for ($i = 0; $i -lt $segments; $i++) {
        $n = ($i + 1) % $segments
        Add-Quad $domePrev[$i] $domePrev[$n] $ring[$n] $ring[$i]
    }

    $domePrev = $ring
}

# ---------------------------------------------------------------------------
# 5) Write .obj (+ minimal .mtl so Unity gets three material slots)
# ---------------------------------------------------------------------------
if (!(Test-Path -LiteralPath $OutDir)) {
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
}

$objPath = Join-Path $OutDir "ExchangeTradingCenter.obj"
$mtlPath = Join-Path $OutDir "ExchangeTradingCenter.mtl"

$header = @(
    "# ExchangeTradingCenter.obj - generated by tools\gen-exchange-obj.ps1",
    ("# lot {0}x{0} cells = {1}x{1} m, plinth {2} m, body {3} m, dome +{4} m, apex {5} m" -f `
        $Cells, $lot, $plinthHeight, $bodyHeight, $domeRadius, ($bodyTopY + $domeRadius)),
    ("# segments {0}, dome rings {1}, vertices {2}, triangles {3}" -f $segments, $domeRings, $script:vertCount, $script:triCount),
    "# Units: metres. Y up. Origin: bottom centre. Front: +Z.",
    ("mtllib {0}" -f (Split-Path -Leaf $mtlPath)),
    ""
)

$bytes = New-Object System.Collections.Generic.List[string]
[string[]]$headerLines = $header
$bytes.AddRange($headerLines)
$bytes.AddRange($script:v)
$bytes.Add("")
foreach ($line in $script:f) {
    if ($line.StartsWith("g ")) {
        if ($line.Contains("Plinth") -or $line.Contains("Steps")) { $bytes.Add("usemtl Base") }
        elseif ($line.Contains("Body")) { $bytes.Add("usemtl Body") }
        elseif ($line.Contains("Dome")) { $bytes.Add("usemtl Dome") }
    }
    $bytes.Add($line)
}

[System.IO.File]::WriteAllLines($objPath, $bytes, (New-Object System.Text.UTF8Encoding($false)))

$mtl = @(
    "# ExchangeTradingCenter.mtl - placeholder materials, replace with PBR textures in Unity",
    "newmtl Base",
    "Kd 0.62 0.62 0.64",
    "Ks 0.05 0.05 0.05",
    "Ns 10.0",
    "d 1.0",
    "",
    "newmtl Body",
    "Kd 0.20 0.32 0.46",
    "Ks 0.35 0.35 0.40",
    "Ns 90.0",
    "d 1.0",
    "",
    "newmtl Dome",
    "Kd 0.72 0.70 0.52",
    "Ks 0.55 0.55 0.55",
    "Ns 120.0",
    "d 1.0",
    ""
)
[System.IO.File]::WriteAllLines($mtlPath, $mtl, (New-Object System.Text.UTF8Encoding($false)))

if (!$Quiet) {
    Write-Host "wrote $objPath"
    Write-Host "wrote $mtlPath"
    Write-Host ("lot {0}x{0} cells = {1} x {1} m | body {2} m | apex {3} m" -f $Cells, $lot, $bodyHeight, ($bodyTopY + $domeRadius))
    Write-Host ("vertices {0}, triangles {1} (limit 20000)" -f $script:vertCount, $script:triCount)
}

if ($script:triCount -gt 20000) {
    Write-Host "FAILED: triangle budget exceeded (20000)"
    exit 1
}

exit 0
