# Renders Properties\Thumbnail.png (the mod icon) with WPF. No external tools needed.
#   pwsh -NoProfile -STA -File Properties\make-thumbnail.ps1
param(
    [string]$Out = (Join-Path $PSScriptRoot 'Thumbnail.png'),
    [int]$Size = 1024
)

Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$ErrorActionPreference = 'Stop'

$S = 1024.0   # design space; the output is scaled to $Size

# ---------- helpers ----------
function New-Color([string]$hex) { [System.Windows.Media.ColorConverter]::ConvertFromString($hex) }

function New-Solid([string]$hex) {
    $b = [System.Windows.Media.SolidColorBrush]::new((New-Color $hex)); $b.Freeze(); $b
}

function New-Linear([object[]]$stops, [double]$x1, [double]$y1, [double]$x2, [double]$y2) {
    $g = [System.Windows.Media.LinearGradientBrush]::new()
    $g.StartPoint = [System.Windows.Point]::new($x1, $y1)
    $g.EndPoint = [System.Windows.Point]::new($x2, $y2)
    foreach ($s in $stops) { $g.GradientStops.Add([System.Windows.Media.GradientStop]::new((New-Color $s[0]), [double]$s[1])) }
    $g.Freeze(); $g
}

function New-Radial([object[]]$stops) {
    $g = [System.Windows.Media.RadialGradientBrush]::new()
    foreach ($s in $stops) { $g.GradientStops.Add([System.Windows.Media.GradientStop]::new((New-Color $s[0]), [double]$s[1])) }
    $g.Freeze(); $g
}

function New-Glow([string]$hex, [double]$radius, [double]$opacity = 1.0) {
    $e = [System.Windows.Media.Effects.DropShadowEffect]::new()
    $e.Color = New-Color $hex; $e.BlurRadius = $radius; $e.ShadowDepth = 0; $e.Opacity = $opacity
    $e
}

function Add-Rect($canvas, [double]$x, [double]$y, [double]$w, [double]$h, $fill, [double]$opacity = 1.0) {
    $r = [System.Windows.Shapes.Rectangle]::new()
    $r.Width = $w; $r.Height = $h; $r.Fill = $fill; $r.Opacity = $opacity
    [System.Windows.Controls.Canvas]::SetLeft($r, $x); [System.Windows.Controls.Canvas]::SetTop($r, $y)
    [void]$canvas.Children.Add($r)
}

function Add-Ellipse($canvas, [double]$cx, [double]$cy, [double]$rx, [double]$ry, $fill, [double]$opacity = 1.0, $effect = $null) {
    $e = [System.Windows.Shapes.Ellipse]::new()
    $e.Width = 2 * $rx; $e.Height = 2 * $ry; $e.Fill = $fill; $e.Opacity = $opacity
    if ($effect) { $e.Effect = $effect }
    [System.Windows.Controls.Canvas]::SetLeft($e, $cx - $rx); [System.Windows.Controls.Canvas]::SetTop($e, $cy - $ry)
    [void]$canvas.Children.Add($e)
}

function Add-Path($canvas, [string]$data, $stroke, [double]$thickness, $fill = $null, $effect = $null, [double[]]$dash = $null, [double]$opacity = 1.0) {
    $p = [System.Windows.Shapes.Path]::new()
    $p.Data = [System.Windows.Media.Geometry]::Parse($data)
    $p.Stroke = $stroke; $p.StrokeThickness = $thickness; $p.Fill = $fill; $p.Opacity = $opacity
    $p.StrokeLineJoin = 'Round'; $p.StrokeStartLineCap = 'Round'; $p.StrokeEndLineCap = 'Round'
    if ($dash) { $p.StrokeDashArray = [System.Windows.Media.DoubleCollection]::new($dash); $p.StrokeDashCap = 'Round' }
    if ($effect) { $p.Effect = $effect }
    [void]$canvas.Children.Add($p)
}

# Geometry strings must use '.' decimals whatever the Windows locale is.
function N([double]$v) { [Math]::Round($v, 1).ToString([Globalization.CultureInfo]::InvariantCulture) }

# ---------- transmission tower ----------
# Returns the lattice geometry and the points where cables attach.
function Get-Pylon([double]$cx, [double]$baseY, [double]$h) {
    # half width of the tower body at height fraction t (0 = ground, 1 = tip)
    $half = {
        param($t)
        if ($t -le 0.55) { return (0.17 + (0.055 - 0.17) * ($t / 0.55)) * $h }
        if ($t -le 0.95) { return (0.055 + (0.028 - 0.055) * (($t - 0.55) / 0.40)) * $h }
        return (0.028 * (1 - ($t - 0.95) / 0.05)) * $h
    }
    $y = { param($t) $baseY - $t * $h }

    $legs = ''; $braces = ''
    $levels = 0.0, 0.16, 0.30, 0.43, 0.55, 0.66, 0.76, 0.86, 0.95, 1.0
    foreach ($side in -1, 1) {
        $pts = foreach ($t in $levels) { "$(N ($cx + $side * (& $half $t))),$(N (& $y $t))" }
        $legs += 'M ' + ($pts -join ' L ') + ' '
    }
    for ($i = 0; $i -lt $levels.Count - 2; $i++) {
        $t0 = $levels[$i]; $t1 = $levels[$i + 1]
        $w0 = & $half $t0; $w1 = & $half $t1; $y0 = & $y $t0; $y1 = & $y $t1
        if ($i -gt 0) { $braces += "M $(N ($cx - $w0)),$(N $y0) L $(N ($cx + $w0)),$(N $y0) " }
        $braces += "M $(N ($cx - $w0)),$(N $y0) L $(N ($cx + $w1)),$(N $y1) M $(N ($cx + $w0)),$(N $y0) L $(N ($cx - $w1)),$(N $y1) "
    }

    $arms = ''; $attach = @()
    foreach ($arm in @(@(0.60, 0.33), @(0.75, 0.26), @(0.89, 0.19))) {
        $t = $arm[0]; $len = $arm[1] * $h; $ay = & $y $t; $w = & $half $t
        $upY = & $y ($t + 0.055); $upW = & $half ($t + 0.055)
        foreach ($side in -1, 1) {
            $tipX = $cx + $side * $len
            $arms += "M $(N ($cx + $side * $w)),$(N $ay) L $(N $tipX),$(N $ay) L $(N ($cx + $side * $upW)),$(N $upY) "
            $insY = $ay + 0.04 * $h
            $arms += "M $(N $tipX),$(N $ay) L $(N $tipX),$(N $insY) "
            $attach += , @($tipX, $insY, $side)
        }
        $arms += "M $(N ($cx - $w)),$(N $ay) L $(N ($cx + $w)),$(N $ay) "
    }
    [pscustomobject]@{ Legs = $legs; Braces = $braces; Arms = $arms; Attach = $attach }
}

# ---------- scene ----------
$canvas = [System.Windows.Controls.Canvas]::new()
$canvas.Width = $S; $canvas.Height = $S; $canvas.ClipToBounds = $true

# dusk sky
Add-Rect $canvas 0 0 $S $S (New-Linear @(@('#FF0A1033', 0.0), @('#FF1D2E78', 0.24), @('#FF5443A6', 0.42), @('#FFC8578F', 0.57), @('#FFFF8A4C', 0.70), @('#FFFFD27A', 0.82)) 0.5 0 0.5 1)

# sun glow on the horizon, behind the tower
Add-Ellipse $canvas 512 800 560 420 (New-Radial @(@('#F0FFF1B8', 0.0), @('#A0FFB45A', 0.35), @('#00FF7A3C', 1.0)))

# stars
$rng = [System.Random]::new(11)
for ($i = 0; $i -lt 70; $i++) {
    $r = 1.0 + $rng.NextDouble() * 1.8
    Add-Ellipse $canvas ($rng.NextDouble() * $S) ($rng.NextDouble() * 420) $r $r (New-Solid '#FFFFFFFF') (0.25 + $rng.NextDouble() * 0.6)
}

# skyline, two depth layers
$horizon = 830.0
$x = -20.0
while ($x -lt $S) {
    $w = 46 + $rng.Next(0, 60); $bh = 90 + $rng.Next(0, 230)
    Add-Rect $canvas $x ($horizon - $bh) $w $bh (New-Solid '#FF54378C') 0.85
    $x += $w + $rng.Next(-6, 14)
}
$x = -30.0
while ($x -lt $S) {
    $w = 58 + $rng.Next(0, 70); $bh = 60 + $rng.Next(0, 190)
    # keep the middle lower so the tower stands clear
    if ($x -gt 330 -and $x -lt 640) { $bh = [Math]::Min($bh, 110) }
    Add-Rect $canvas $x ($horizon - $bh) $w $bh (New-Solid '#FF120F3A')
    for ($wy = $horizon - $bh + 14; $wy -lt $horizon - 14; $wy += 22) {
        for ($wx = $x + 10; $wx -lt $x + $w - 12; $wx += 18) {
            if ($rng.NextDouble() -lt 0.42) { Add-Rect $canvas $wx $wy 8 11 (New-Solid '#FFFFD98A') (0.55 + $rng.NextDouble() * 0.4) }
        }
    }
    $x += $w + $rng.Next(2, 18)
}

# ground
Add-Rect $canvas 0 $horizon $S ($S - $horizon) (New-Linear @(@('#FF0E0B2E', 0.0), @('#FF05040F', 1.0)) 0.5 0 0.5 1)
Add-Rect $canvas 0 ($horizon - 2) $S 4 (New-Solid '#FFFFC98A') 0.35
# light spilling onto the ground from the symbol above
Add-Ellipse $canvas 512 884 520 92 (New-Radial @(@('#B035E0FF', 0.0), @('#5028C8F0', 0.45), @('#0035E0FF', 1.0)))

# distant towers for depth
foreach ($d in @(@(118, 842, 250), @(906, 842, 250))) {
    $far = Get-Pylon $d[0] $d[1] $d[2]
    Add-Path $canvas ($far.Legs + $far.Arms) (New-Solid '#FF0B0A2C') 4.5
    Add-Path $canvas $far.Braces (New-Solid '#FF0B0A2C') 2.0
}

# main tower
$tower = Get-Pylon 512 930 720

# cables: sag away from the tower toward the neighbouring (off-canvas / distant) towers
$cableGlow = New-Glow '#FF35E0FF' 26 1.0
foreach ($a in $tower.Attach) {
    $px = $a[0]; $py = $a[1]; $side = $a[2]
    $ex = if ($side -lt 0) { -60.0 } else { $S + 60.0 }
    $sag = 150.0
    $data = "M $(N $px),$(N $py) Q $(N (($px + $ex) / 2)),$(N ($py + $sag * 1.25)) $(N $ex),$(N ($py + $sag * 0.55))"
    Add-Path $canvas $data (New-Solid '#FF2FD8FF') 9 $null $cableGlow $null 0.55
    Add-Path $canvas $data (New-Solid '#FFE9FBFF') 3.5
}

# tower silhouette with a thin rim light so it separates from the dark sky
Add-Path $canvas ($tower.Legs + $tower.Arms) (New-Solid '#FF7FB7FF') 15 $null $null $null 0.35
Add-Path $canvas ($tower.Legs + $tower.Arms) (New-Solid '#FF080A24') 11
Add-Path $canvas $tower.Braces (New-Solid '#FF080A24') 5

# glowing insulators
foreach ($a in $tower.Attach) {
    Add-Ellipse $canvas $a[0] $a[1] 9 9 (New-Solid '#FFFFF6C8') 1.0 (New-Glow '#FFFFE27A' 30 1.0)
}

# infinity symbol: the "unlimited" in the name
$cx = 512.0; $cy = 668.0; $a = 318.0; $b = 158.0
$inf = "M $(N $cx),$(N $cy) " +
       "C $(N ($cx + 0.30 * $a)),$(N ($cy - 1.30 * $b)) $(N ($cx + $a)),$(N ($cy - 1.30 * $b)) $(N ($cx + $a)),$(N $cy) " +
       "C $(N ($cx + $a)),$(N ($cy + 1.30 * $b)) $(N ($cx + 0.30 * $a)),$(N ($cy + 1.30 * $b)) $(N $cx),$(N $cy) " +
       "C $(N ($cx - 0.30 * $a)),$(N ($cy - 1.30 * $b)) $(N ($cx - $a)),$(N ($cy - 1.30 * $b)) $(N ($cx - $a)),$(N $cy) " +
       "C $(N ($cx - $a)),$(N ($cy + 1.30 * $b)) $(N ($cx - 0.30 * $a)),$(N ($cy + 1.30 * $b)) $(N $cx),$(N $cy) Z"
Add-Path $canvas $inf (New-Solid '#FF04122E') 86 $null (New-Glow '#FF19D3FF' 90 1.0) $null 0.95
Add-Path $canvas $inf (New-Linear @(@('#FF1E9BFF', 0.0), @('#FF21E0E6', 0.5), @('#FF4CF58A', 1.0)) 0 0.5 1 0.5) 62
Add-Path $canvas $inf (New-Linear @(@('#90FFFFFF', 0.0), @('#00FFFFFF', 0.55)) 0.5 0 0.5 1) 62
Add-Path $canvas $inf (New-Solid '#FFFFFFFF') 6 $null $null @(2.6, 2.6) 0.95

# lightning bolt at the crossing
$bolt = "M 548,548 L 452,690 L 506,690 L 470,800 L 580,646 L 522,646 Z"
Add-Path $canvas $bolt (New-Solid '#FF7A4A00') 10 (New-Linear @(@('#FFFFFBD6', 0.0), @('#FFFFD43B', 0.55), @('#FFFF9F1A', 1.0)) 0.5 0 0.5 1) (New-Glow '#FFFFD43B' 60 1.0)

# vignette
Add-Rect $canvas 0 0 $S $S (New-Radial @(@('#00000000', 0.60), @('#70000010', 1.0)))

# ---------- render ----------
$canvas.Measure([System.Windows.Size]::new($S, $S))
$canvas.Arrange([System.Windows.Rect]::new(0, 0, $S, $S))
$canvas.UpdateLayout()

$dpi = 96.0 * $Size / $S
$bmp = [System.Windows.Media.Imaging.RenderTargetBitmap]::new($Size, $Size, $dpi, $dpi, [System.Windows.Media.PixelFormats]::Pbgra32)
$bmp.Render($canvas)
$enc = [System.Windows.Media.Imaging.PngBitmapEncoder]::new()
$enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
$fs = [IO.File]::Create($Out)
try { $enc.Save($fs) } finally { $fs.Dispose() }
"Wrote $Out ($Size x $Size)"
