# Draws Pickle's icons: a gherkin, with its bumps cut out.
# Run: pwsh tools/make-icons.ps1
# Everything is drawn on a 16-unit grid and rounded to whole pixels, so the tray sizes stay crisp.

Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\Pickle\Assets'
New-Item -ItemType Directory -Force $out, (Join-Path $PSScriptRoot '..\docs') | Out-Null

function New-RoundRect([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]([Math]::Min($r * 2, [Math]::Min($w, $h)))
    $p.AddArc([float]$x, [float]$y, $d, $d, 180, 90)
    $p.AddArc([float]($x + $w - $d), [float]$y, $d, $d, 270, 90)
    $p.AddArc([float]($x + $w - $d), [float]($y + $h - $d), $d, $d, 0, 90)
    $p.AddArc([float]$x, [float]($y + $h - $d), $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

# A transparent square holding only the glyph.
function New-Glyph([int]$n, [System.Drawing.Color]$Color) {
    $bmp = New-Object System.Drawing.Bitmap $n, $n
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $u = $n / 16.0
    $g.TranslateTransform([float]($n / 2), [float]($n / 2)); $g.RotateTransform(-45); $g.ScaleTransform([float]$u, [float]$u)
    # A little fatter in the middle and slightly bent, so it isn't a capsule.
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddBezier(-7.6, 0.9, -7.8, -3.4, -3.6, -3.7, 0, -3.5); $p.AddBezier(0, -3.5, 4.2, -3.3, 7.9, -3.0, 7.7, 0.8)
    $p.AddBezier(7.7, 0.8, 7.5, 4.0, 3.4, 4.1, 0, 4.0); $p.AddBezier(0, 4.0, -3.8, 3.9, -7.4, 4.1, -7.6, 0.9); $p.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush $Color), $p)
    $g.CompositingMode = 'SourceCopy'
    $clear = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0, 0, 0, 0))
    $d = if ($n -le 20) { 1.6 } else { 1.35 }
    $spots = if ($n -le 20) { @(-3.4, -0.2), @(0.4, 1.2), @(3.8, -0.4) } else { @(-4.6, 0.6), @(-2.4, -1.4), @(-0.6, 1.7), @(1.6, -0.9), @(3.4, 1.5), @(5.2, -0.7) }
    foreach ($s in $spots) { $g.FillEllipse($clear, [float]($s[0] - $d / 2), [float]($s[1] - $d / 2), [float]$d, [float]$d) }
    $g.Dispose()
    return $bmp
}
function New-AppBitmap([int]$Size) {
    $bmp = New-Object System.Drawing.Bitmap $Size, $Size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $s = [double]$Size; $inset = [Math]::Max(0.5, $s * 0.03)
    $tile = New-RoundRect $inset $inset ($s - 2 * $inset) ($s - 2 * $inset) ($s * 0.115)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 14, 14, 14))), $tile)
    $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 58, 58, 58)), ([float][Math]::Max(1, $s / 128))), $tile)
    $n = [int][Math]::Round($s * 0.68); $o = [int][Math]::Floor(($Size - $n) / 2)
    $g.DrawImageUnscaled((New-Glyph $n ([System.Drawing.Color]::FromArgb(255, 245, 245, 245))), $o, $o)
    $g.Dispose()
    return $bmp
}

function Write-Ico([string]$Path, [System.Drawing.Bitmap[]]$Images) {
    $pngs = foreach ($img in $Images) { $ms = New-Object System.IO.MemoryStream; $img.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); , $ms.ToArray() }
    $w = New-Object System.IO.BinaryWriter ([System.IO.File]::Create($Path))
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$Images.Count)
    $offset = 6 + 16 * $Images.Count
    for ($i = 0; $i -lt $Images.Count; $i++) {
        $dim = $Images[$i].Width; $b = if ($dim -ge 256) { 0 } else { $dim }
        $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $w.Write([byte[]]$p) }
    $w.Close()
}

foreach ($v in @(@{ Name = 'white'; C = 255 }, @{ Name = 'black'; C = 18 })) {
    foreach ($state in 'on', 'off') {
        $alpha = if ($state -eq 'on') { 255 } else { 115 }
        $colour = [System.Drawing.Color]::FromArgb($alpha, $v.C, $v.C, $v.C)
        Write-Ico (Join-Path $out "tray-$($v.Name)-$state.ico") (16, 20, 24, 32, 40, 48 | ForEach-Object { New-Glyph $_ $colour })
    }
}
Write-Ico (Join-Path $out 'pickle.ico') (16, 24, 32, 48, 64, 128, 256 | ForEach-Object { New-AppBitmap $_ })
(New-AppBitmap 256).Save((Join-Path $PSScriptRoot '..\docs\icon.png'))
