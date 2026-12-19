# Canlı Duvar uygulama ikonunu (app.ico) üretir. PNG gömülü çok boyutlu ICO.
param([string]$Out = "$PSScriptRoot\..\src\CanliDuvar\app.ico")
Add-Type -AssemblyName System.Drawing

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $r = [single]($s * 0.22)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $w = [single]($s - 1)
    $path.AddArc(0, 0, $r * 2, $r * 2, 180, 90)
    $path.AddArc($w - $r * 2, 0, $r * 2, $r * 2, 270, 90)
    $path.AddArc($w - $r * 2, $w - $r * 2, $r * 2, $r * 2, 0, 90)
    $path.AddArc(0, $w - $r * 2, $r * 2, $r * 2, 90, 90)
    $path.CloseFigure()
    $rect = New-Object System.Drawing.RectangleF 0, 0, $s, $s
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 124, 58, 237)), ([System.Drawing.Color]::FromArgb(255, 6, 182, 212)), 45.0
    $g.FillPath($brush, $path)
    # iki dalga
    foreach ($k in 0..1) {
        $pts = New-Object 'System.Collections.Generic.List[System.Drawing.PointF]'
        $y0 = $s * (0.45 + 0.2 * $k)
        for ($i = 0; $i -le 40; $i++) {
            $x = $s * 0.16 + ($s * 0.68) * $i / 40
            $y = $y0 + [Math]::Sin($i / 40 * [Math]::PI * 2 + $k) * $s * 0.08
            $pts.Add((New-Object System.Drawing.PointF ([single]$x), ([single]$y)))
        }
        $alpha = 255 - 90 * $k
        $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb($alpha, 255, 255, 255)), ([single][Math]::Max(1.5, $s * 0.075))
        $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
        $g.DrawCurve($pen, $pts.ToArray())
    }
    # küçük güneş
    $sun = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(240, 255, 214, 102))
    $g.FillEllipse($sun, [single]($s * 0.58), [single]($s * 0.14), [single]($s * 0.2), [single]($s * 0.2))
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 48, 64, 256
$pngs = @(); foreach ($s in $sizes) { $pngs += , (New-IconPng $s) }
$fs = [System.IO.File]::Create((Resolve-Path -LiteralPath (Split-Path $Out)).Path + "\" + (Split-Path $Out -Leaf))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $pngs[$i]
    $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s }))); $bw.Write([byte]($(if ($s -ge 256) { 0 } else { $s })))
    $bw.Write([byte]0); $bw.Write([byte]0); $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$offset); $offset += $d.Length
}
foreach ($d in $pngs) { $bw.Write($d) }
$bw.Close()
Write-Host "Ikon yazildi: $Out"
