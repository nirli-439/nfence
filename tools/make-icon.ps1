# Generates src/nFence/Assets/nfence.ico (PNG-compressed frames, 16-256 px).
param([string]$Out = (Join-Path $PSScriptRoot '..\src\nFence\Assets\nfence.ico'))
Add-Type -AssemblyName System.Drawing

function New-Frame([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    # rounded tile with gradient
    $r = [Math]::Max(2, $s * 0.22)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $w = $s - 1
    $path.AddArc(0, 0, $r * 2, $r * 2, 180, 90)
    $path.AddArc($w - $r * 2, 0, $r * 2, $r * 2, 270, 90)
    $path.AddArc($w - $r * 2, $w - $r * 2, $r * 2, $r * 2, 0, 90)
    $path.AddArc(0, $w - $r * 2, $r * 2, $r * 2, 90, 90)
    $path.CloseFigure()
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $s, $s), ([System.Drawing.Color]::FromArgb(255, 20, 184, 166)), ([System.Drawing.Color]::FromArgb(255, 37, 99, 235))
    $g.FillPath($grad, $path)

    # three pickets + two rails
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(245, 255, 255, 255))
    $pw = $s * 0.16; $gap = $s * 0.08
    $x0 = ($s - (3 * $pw + 2 * $gap)) / 2
    $top = $s * 0.20; $bottom = $s * 0.80
    for ($i = 0; $i -lt 3; $i++) {
        $x = $x0 + $i * ($pw + $gap)
        $p = New-Object System.Drawing.Drawing2D.GraphicsPath
        $p.AddPolygon([System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF ($x + $pw / 2), $top),
            (New-Object System.Drawing.PointF ($x + $pw), ($top + $pw * 0.6)),
            (New-Object System.Drawing.PointF ($x + $pw), $bottom),
            (New-Object System.Drawing.PointF $x, $bottom),
            (New-Object System.Drawing.PointF $x, ($top + $pw * 0.6))))
        $g.FillPath($white, $p)
    }
    $railH = [Math]::Max(1, $s * 0.07)
    $g.FillRectangle($white, ($x0 - $s * 0.06), ($s * 0.42), (3 * $pw + 2 * $gap + $s * 0.12), $railH)
    $g.FillRectangle($white, ($x0 - $s * 0.06), ($s * 0.64), (3 * $pw + 2 * $gap + $s * 0.12), $railH)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

$sizes = 16, 24, 32, 48, 64, 256
$frames = foreach ($s in $sizes) { , (New-Frame $s) }
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $d = $frames[$i]
    $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$d.Length); $bw.Write([UInt32]$offset)
    $offset += $d.Length
}
foreach ($d in $frames) { $bw.Write([byte[]]$d) }
$bw.Close()
Write-Host "Wrote $Out"
