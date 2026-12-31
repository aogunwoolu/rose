# Draws Rose's icons: a bottle, with its label cut out.
# Run: pwsh tools/make-icons.ps1
# Everything is drawn on a 16-unit grid and rounded to whole pixels, so the tray sizes stay crisp.

Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\Rose\Assets'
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
    # A Bordeaux bottle on a grid of 100, of which the middle 84 are used.
    $g.ScaleTransform([float]($n / 84.0), [float]($n / 84.0)); $g.TranslateTransform(-8, -8)
    $brush = New-Object System.Drawing.SolidBrush $Color
    $small = $n -le 24
    $w = if ($small) { 3.0 } else { 0 }   # a little stouter in the tray, or it's only a few pixels wide
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $l = 36.5 - $w; $r = 63.5 + $w; $nl = 46.3 - $w * 0.5; $nr = 53.7 + $w * 0.5
    $p.AddLine([float]($nl - 0.8), 13, [float]($nr + 0.8), 13); $p.AddLine([float]($nr + 0.8), 16.5, [float]$nr, 16.5); $p.AddLine([float]$nr, 16.5, [float]$nr, 36)
    $p.AddBezier([float]$nr, 36, [float]$nr, 42.5, [float]$r, 44, [float]$r, 54); $p.AddLine([float]$r, 54, [float]$r, 84.5)
    $p.AddArc([float]($r - 6), 81.5, 6, 6, 0, 90); $p.AddArc([float]$l, 81.5, 6, 6, 90, 90)
    $p.AddLine([float]$l, 84.5, [float]$l, 54); $p.AddBezier([float]$l, 54, [float]$l, 44, [float]$nl, 42.5, [float]$nl, 36); $p.AddLine([float]$nl, 36, [float]$nl, 16.5); $p.AddLine([float]$nl, 16.5, [float]($nl - 0.8), 16.5); $p.CloseFigure()
    $g.FillPath($brush, $p)
    $g.CompositingMode = 'SourceCopy'
    $clear = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0, 0, 0, 0))
    # The label, inside the glass, with a line or two on it when there's room.
    if ($small) { $g.FillRectangle($clear, 41.5, 58, 17, 17) }
    else {
        $g.FillRectangle($clear, 40.5, 57.5, 19, 18); $g.FillRectangle($clear, 45.8, 24.5, 8.4, 1.6)
        if ($n -ge 40) { $g.FillRectangle($brush, 45, 64.5, 10, 1.5); $g.FillRectangle($brush, 47.5, 68.5, 5, 1.3) }
    }
    $g.Dispose()
    return $bmp
}
# The tile: a bottle too big for it, leaning out of the corner.
function New-AppBitmap([int]$Size) {
    $bmp = New-Object System.Drawing.Bitmap $Size, $Size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $s = [double]$Size; $inset = [Math]::Max(0.5, $s * 0.03)
    $tile = New-RoundRect $inset $inset ($s - 2 * $inset) ($s - 2 * $inset) ($s * 0.115)
    $dark = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 14, 14, 14))
    $light = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 245, 245, 245))
    $g.FillPath($dark, $tile)
    $state = $g.Save()
    # One pixel in from the edge, so the rounded corners stay smooth.
    $g.SetClip((New-Object System.Drawing.RectangleF ([float]$inset), ([float]$inset), ([float]($s - 2 * $inset)), ([float]($s - 2 * $inset))))
    $g.SetClip($tile, 'Intersect') # and never past the rounded corners
    $u = $s / 100
    $g.TranslateTransform([float](38 * $u), [float](60 * $u)); $g.RotateTransform(28); $g.ScaleTransform([float](1.6 * $u), [float](1.6 * $u)); $g.TranslateTransform(-50, -48)
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddLine(45.5, 13, 54.5, 13); $p.AddLine(54.5, 16.5, 53.7, 16.5); $p.AddLine(53.7, 16.5, 53.7, 36)
    $p.AddBezier(53.7, 36, 53.7, 42.5, 63.5, 44, 63.5, 54); $p.AddLine(63.5, 54, 63.5, 95); $p.AddLine(63.5, 95, 36.5, 95); $p.AddLine(36.5, 95, 36.5, 54)
    $p.AddBezier(36.5, 54, 36.5, 44, 46.3, 42.5, 46.3, 36); $p.AddLine(46.3, 36, 46.3, 16.5); $p.AddLine(46.3, 16.5, 45.5, 16.5); $p.CloseFigure()
    $g.FillPath($light, $p)
    $g.FillRectangle($dark, 45.8, 24.5, 8.4, 1.6)
    $g.FillRectangle($dark, 40.5, 57.5, 19, 18)
    if ($Size -ge 32) { $g.FillRectangle($light, 44, 63.5, 12, 1.4) }
    if ($Size -ge 48) { $g.FillRectangle($light, 46.5, 67.3, 7, 1.2) }
    $g.Restore($state)
    $g.DrawPath((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 58, 58, 58)), ([float][Math]::Max(1, $s / 128))), $tile)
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
Write-Ico (Join-Path $out 'rose.ico') (16, 24, 32, 48, 64, 128, 256 | ForEach-Object { New-AppBitmap $_ })
(New-AppBitmap 256).Save((Join-Path $PSScriptRoot '..\docs\icon.png'))
# Logos for the Microsoft Store package (packaging/store/make-msix.ps1 puts them in the package).
$storeAssets = Join-Path $PSScriptRoot '..\packaging\store\Assets'
New-Item -ItemType Directory -Force $storeAssets | Out-Null
$logos = [ordered]@{ 'StoreLogo.png' = 50; 'StoreLogo.scale-200.png' = 100; 'Square150x150Logo.png' = 150; 'Square150x150Logo.scale-200.png' = 300; 'Square44x44Logo.png' = 44; 'Square44x44Logo.scale-200.png' = 88 }
foreach ($t in 16, 24, 32, 48, 256) { $logos["Square44x44Logo.targetsize-$t.png"] = $t; $logos["Square44x44Logo.targetsize-${t}_altform-unplated.png"] = $t }
foreach ($l in $logos.GetEnumerator()) { (New-AppBitmap $l.Value).Save((Join-Path $storeAssets $l.Key)) }
