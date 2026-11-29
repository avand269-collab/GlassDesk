# Erzeugt das GlassDesk-Programmsymbol (blaue macOS-Kachel mit Glastropfen) als .ico mit mehreren Größen.
param([string]$Out = "$PSScriptRoot\..\src\GlassDesk.App\glassdesk.ico")
Add-Type -AssemblyName System.Drawing

function New-Squircle([float]$x, [float]$y, [float]$s) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $n = 5.0; $pts = @()
    for ($i = 0; $i -lt 180; $i++) {
        $t = $i * 2 * [Math]::PI / 180
        $c = [Math]::Cos($t); $sn = [Math]::Sin($t)
        $px = $x + $s / 2 + $s / 2 * [Math]::Sign($c) * [Math]::Pow([Math]::Abs($c), 2 / $n)
        $py = $y + $s / 2 + $s / 2 * [Math]::Sign($sn) * [Math]::Pow([Math]::Abs($sn), 2 / $n)
        $pts += New-Object System.Drawing.PointF([float]$px, [float]$py)
    }
    $p.AddPolygon($pts); return $p
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$images = @()
foreach ($size in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $m = $size * 0.06; $body = $size - 2 * $m
    $shape = New-Squircle $m $m $body
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.RectangleF($m, $m, $body, $body)), [System.Drawing.Color]::FromArgb(255, 110, 211, 255), [System.Drawing.Color]::FromArgb(255, 22, 99, 230), 90)
    $g.FillPath($grad, $shape)
    # Glanz oben
    $sheen = New-Object System.Drawing.Drawing2D.LinearGradientBrush((New-Object System.Drawing.RectangleF($m, $m, $body, $body * 0.55)), [System.Drawing.Color]::FromArgb(90, 255, 255, 255), [System.Drawing.Color]::FromArgb(0, 255, 255, 255), 90)
    $g.SetClip($shape); $g.FillRectangle($sheen, $m, $m, $body, $body * 0.55); $g.ResetClip()
    # Glastropfen
    $d = $body * 0.44; $cx = $size / 2 - $d / 2; $cy = $size / 2 - $d / 2 + $body * 0.02
    $g.FillEllipse((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(245, 255, 255, 255))), $cx, $cy, $d, $d)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(70, 30, 90, 200))), $cx + $d * 0.36, $cy + $d * 0.14, $d * 0.42, $d * 0.42)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $images += , @($size, $ms.ToArray())
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create((Resolve-Path -LiteralPath (Split-Path $Out) | Join-Path -ChildPath (Split-Path $Out -Leaf)))
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($img in $images) {
    $s = $img[0]; $data = $img[1]
    $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $w.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $w.Write([byte]0); $w.Write([byte]0); $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$data.Length); $w.Write([uint32]$offset); $offset += $data.Length
}
foreach ($img in $images) { $w.Write($img[1]) }
$w.Close()
"Symbol erstellt: $Out"
