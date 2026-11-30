# Dibuja src\icono.ico (un brote que sale de una caja). Solo hace falta si se quiere cambiar el icono.
Add-Type -AssemblyName System.Drawing
function C($h) { [Drawing.ColorTranslator]::FromHtml($h) }
function B($h) { [Drawing.SolidBrush]::new((C $h)) }
function Poly($g, $brush, [float[]]$p) {
    $pts = for ($i = 0; $i -lt $p.Count; $i += 2) { [Drawing.PointF]::new($p[$i], $p[$i + 1]) }
    $g.FillPolygon($brush, [Drawing.PointF[]]$pts)
}
function Leaf($g, $brush, $x0, $y0, $x1, $y1, $bulge) {
    # hoja: dos curvas entre la base y la punta
    $dx = $x1 - $x0; $dy = $y1 - $y0; $nx = -$dy * $bulge; $ny = $dx * $bulge
    $p = [Drawing.Drawing2D.GraphicsPath]::new()
    $p.AddBezier($x0, $y0, $x0 + $dx * .15 + $nx, $y0 + $dy * .15 + $ny, $x0 + $dx * .75 + $nx, $y0 + $dy * .75 + $ny, $x1, $y1)
    $p.AddBezier($x1, $y1, $x0 + $dx * .85 - $nx * .6, $y0 + $dy * .85 - $ny * .6, $x0 + $dx * .25 - $nx * .6, $y0 + $dy * .25 - $ny * .6, $x0, $y0)
    $g.FillPath($brush, $p)
}
function Draw([int]$size) {
    $s = 4 * $size   # se dibuja grande y se reduce
    $big = [Drawing.Bitmap]::new($s, $s); $g = [Drawing.Graphics]::FromImage($big)
    $g.SmoothingMode = 'AntiAlias'; $g.ScaleTransform($s / 256, $s / 256)
    # fondo
    $r = 56; $bg = [Drawing.Drawing2D.GraphicsPath]::new()
    $bg.AddArc(6, 6, $r * 2, $r * 2, 180, 90); $bg.AddArc(250 - $r * 2, 6, $r * 2, $r * 2, 270, 90); $bg.AddArc(250 - $r * 2, 250 - $r * 2, $r * 2, $r * 2, 0, 90); $bg.AddArc(6, 250 - $r * 2, $r * 2, $r * 2, 90, 90); $bg.CloseFigure()
    $g.FillPath([Drawing.Drawing2D.LinearGradientBrush]::new([Drawing.Point]::new(0, 0), [Drawing.Point]::new(0, 256), (C '#3F7D5E'), (C '#234735')), $bg)
    # brote
    $stem = [Drawing.Pen]::new((C '#A9D36B'), 13); $stem.StartCap = 'Round'; $stem.EndCap = 'Round'
    $g.DrawBezier($stem, 128, 150, 126, 120, 130, 110, 128, 88)
    Leaf $g (B '#A9D36B') 128 98 62 48 0.42
    Leaf $g (B '#C6E88A') 128 90 198 36 -0.42
    # caja
    Poly $g (B '#8A4A12') @(46, 138, 210, 138, 198, 222, 58, 222)
    Poly $g (B '#D9812B') @(50, 146, 206, 146, 195, 218, 61, 218)
    if ($size -ge 32) {
        Poly $g (B '#B9661A') @(52, 168, 204, 168, 203, 175, 53, 175)
        Poly $g (B '#B9661A') @(56, 194, 200, 194, 199, 201, 57, 201)
    }
    Poly $g (B '#F6E7C8') @(112, 146, 144, 146, 143, 218, 113, 218)
    Poly $g (B '#EBA24C') @(38, 130, 218, 130, 214, 150, 42, 150)
    $g.Dispose()
    $out = [Drawing.Bitmap]::new($size, $size); $g = [Drawing.Graphics]::FromImage($out)
    $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'; $g.DrawImage($big, 0, 0, $size, $size); $g.Dispose(); $big.Dispose()
    $out
}
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$png = foreach ($n in $sizes) { $b = Draw $n; $m = [IO.MemoryStream]::new(); $b.Save($m, [Drawing.Imaging.ImageFormat]::Png); if ($args[0] -and $n -in 16, 32, 256) { $b.Save("$($args[0])\icono$n.png") }; , $m.ToArray() }
$w = [IO.BinaryWriter]::new([IO.File]::Create("$PSScriptRoot\src\icono.ico"))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$off = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i] % 256
    $w.Write([byte]$n); $w.Write([byte]$n); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$png[$i].Length); $w.Write([uint32]$off)
    $off += $png[$i].Length
}
foreach ($p in $png) { $w.Write([byte[]]$p) }
$w.Dispose()
