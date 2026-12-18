# Draws the app icon (the G808 front on a red tile) and writes assets\harrow-studio.png and .ico.
# Each size is drawn on its own: small ones drop the fine details so they stay readable.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$pngPath = Join-Path $root 'assets\harrow-studio.png'
$icoPath = Join-Path $root 'assets\harrow-studio.ico'
Add-Type -AssemblyName System.Drawing

function New-Point($x, $y) { New-Object System.Drawing.PointF($x, $y) }
function New-Color($hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }
function New-Gradient($top, $bottom, $from, $to) {
    New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Point 0 $from), (New-Point 0 $to), (New-Color $top), (New-Color $bottom))
}

# Right half of the outline, top center to bottom center; the left half is its mirror image.
$half = @(
    @(128, 78), @(140, 78), @(152, 78), @(164, 78),
    @(172, 70), @(196, 70), @(208, 84),
    @(224, 104), @(238, 150), @(236, 180),
    @(235, 200), @(212, 206), @(200, 190),
    @(190, 176), @(184, 162), @(168, 162),
    @(154, 162), @(142, 162), @(128, 162))

function New-Controller {
    $points = @($half | ForEach-Object { New-Point $_[0] $_[1] })
    for ($i = $half.Count - 2; $i -ge 0; $i--) { $points += New-Point (256 - $half[$i][0]) $half[$i][1] }
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddBeziers([System.Drawing.PointF[]]$points)
    $path.CloseFigure()
    $path
}

function New-IconBitmap([int]$size) {
    $scale = 4
    $big = New-Object System.Drawing.Bitmap(($size * $scale), ($size * $scale))
    $g = [System.Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($size * $scale / 256, $size * $scale / 256)

    # Tile
    $edge = if ($size -le 32) { 0 } else { 8 }
    $far = 256 - $edge; $d = 116
    $tile = New-Object System.Drawing.Drawing2D.GraphicsPath
    $tile.AddArc($edge, $edge, $d, $d, 180, 90)
    $tile.AddArc(($far - $d), $edge, $d, $d, 270, 90)
    $tile.AddArc(($far - $d), ($far - $d), $d, $d, 0, 90)
    $tile.AddArc($edge, ($far - $d), $d, $d, 90, 90)
    $tile.CloseFigure()
    $g.FillPath((New-Gradient '#FF5A64' '#B3142F' 0 256), $tile)

    # Controller: centered, and larger on small sizes
    $zoom = if ($size -le 32) { 1.12 } else { 0.94 }
    $g.TranslateTransform(128, 128); $g.ScaleTransform($zoom, $zoom); $g.TranslateTransform(-128, -134)
    $body = New-Controller
    if ($size -ge 48) {
        $state = $g.Save()
        $g.TranslateTransform(0, 9)
        $g.FillPath((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(70, 70, 0, 16))), $body)
        $g.Restore($state)
    }
    $g.FillPath((New-Gradient '#FFFFFF' '#F3DDE0' 70 205), $body)

    $ink = New-Object System.Drawing.SolidBrush((New-Color '#2A1118'))
    $red = New-Object System.Drawing.SolidBrush((New-Color '#E0334A'))
    function Dot($brush, $x, $y, $r) { $g.FillEllipse($brush, ($x - $r), ($y - $r), (2 * $r), (2 * $r)) }
    if ($size -lt 48) {
        Dot $ink 80 118 17
        Dot $red 176 118 17
    }
    else {
        # Same layout as the G808: stick, d-pad, stick, buttons
        $cap = New-Object System.Drawing.SolidBrush((New-Color '#5B3A42'))
        Dot $ink 74 108 17; Dot $cap 74 108 9
        Dot $ink 151 137 15; Dot $cap 151 137 8
        Dot $ink 182 92 7.5; Dot $ink 182 124 7.5; Dot $ink 166 108 7.5; Dot $red 198 108 7.5
        $pen = New-Object System.Drawing.Pen((New-Color '#2A1118'), 10)
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawLine($pen, 95, 137, 115, 137); $g.DrawLine($pen, 105, 127, 105, 147)
    }
    $g.Dispose()

    $bitmap = New-Object System.Drawing.Bitmap($size, $size)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.DrawImage($big, 0, 0, $size, $size)
    $g.Dispose(); $big.Dispose()
    $bitmap
}

# Classic 32-bit icon image: not every program reads PNG in the small sizes.
function ConvertTo-Dib($bitmap) {
    $n = $bitmap.Width
    $memory = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($memory)
    $w.Write([Int32]40); $w.Write([Int32]$n); $w.Write([Int32](2 * $n)); $w.Write([Int16]1); $w.Write([Int16]32)
    $w.Write((New-Object byte[] 24))
    for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write([Int32]$bitmap.GetPixel($x, $y).ToArgb()) } }
    $w.Write((New-Object byte[] ([int][Math]::Ceiling($n / 32) * 4 * $n))) # Empty mask: alpha decides
    $w.Flush()
    , $memory.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) {
    $bitmap = New-IconBitmap $size
    if ($size -eq 256) {
        $bitmap.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $bytes = [System.IO.File]::ReadAllBytes($pngPath)
    }
    else { $bytes = ConvertTo-Dib $bitmap }
    $bitmap.Dispose()
    , $bytes
}

$writer = New-Object System.IO.BinaryWriter([System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create))
$writer.Write([UInt16]0); $writer.Write([UInt16]1); $writer.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $side = [Byte]($sizes[$i] % 256) # 256 is stored as 0
    $writer.Write($side); $writer.Write($side); $writer.Write([UInt16]0)
    $writer.Write([UInt16]1); $writer.Write([UInt16]32)
    $writer.Write([UInt32]$images[$i].Length); $writer.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
$writer.Dispose()
