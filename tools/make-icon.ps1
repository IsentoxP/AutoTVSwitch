# Generates src\AutoTVSwitch\Assets\app.ico (calm smoked Liquid Glass squircle, multi-size PNG frames).
param([string]$Out = "$PSScriptRoot\..\src\AutoTVSwitch\Assets\app.ico")
Add-Type -AssemblyName System.Drawing

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [Math]::Max(0.5, $s * 0.03)
    $size = $s - 2 * $pad
    $rad = $size * 0.24
    $bg = New-RoundRect $pad $pad $size $size $rad

    # Smoked obsidian-silver Liquid Glass base
    $baseBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $s, $s), ([System.Drawing.Color]::FromArgb(255, 48, 52, 60)), ([System.Drawing.Color]::FromArgb(255, 18, 20, 25))
    $g.FillPath($baseBrush, $bg)

    # Top frosted glass dome highlight
    $g.SetClip($bg)
    $domeH = $size * 0.46
    $domeRect = New-Object System.Drawing.RectangleF $pad, $pad, $size, $domeH
    $domeBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, $pad), (New-Object System.Drawing.PointF 0, ($pad + $domeH)), ([System.Drawing.Color]::FromArgb(88, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(0, 255, 255, 255))
    $g.FillRectangle($domeBrush, $domeRect)
    $g.ResetClip()

    # Specular crystal rim border
    $rimW = [Math]::Max(1.0, $s * 0.035)
    $rimBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $s, $s), ([System.Drawing.Color]::FromArgb(165, 255, 255, 255)), ([System.Drawing.Color]::FromArgb(55, 255, 255, 255))
    $rimPen = New-Object System.Drawing.Pen $rimBrush, $rimW
    $g.DrawPath($rimPen, $bg)

    # Minimalist crisp white display frame + stand
    $pw = [Math]::Max(1.5, $s * 0.072)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(248, 250, 252)), $pw
    $pen.LineJoin = 'Round'
    $pen.StartCap = 'Round'
    $pen.EndCap = 'Round'

    $tv = New-RoundRect ($s * 0.21) ($s * 0.25) ($s * 0.58) ($s * 0.39) ($s * 0.065)
    $g.DrawPath($pen, $tv)
    $g.DrawLine($pen, $s * 0.36, $s * 0.76, $s * 0.64, $s * 0.76)
    $g.DrawLine($pen, $s * 0.5, $s * 0.64, $s * 0.5, $s * 0.76)

    $rimPen.Dispose(); $rimBrush.Dispose(); $domeBrush.Dispose(); $baseBrush.Dispose(); $pen.Dispose()
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$frames = @(); foreach ($s in $sizes) { $frames += , (New-Frame $s) }
New-Item -ItemType Directory -Force (Split-Path $Out) | Out-Null
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $frames[$i]
    $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$d.Length); $bw.Write([uint32]$offset)
    $offset += $d.Length
}
foreach ($d in $frames) { $bw.Write($d) }
$bw.Close()
Write-Output "Generated icon: $Out"
