# Draws the MultiRbx logo -> logo.png (256) and logo.ico. Run once; build.ps1 embeds the results.
Add-Type -AssemblyName System.Drawing
function Round($x,$y,$w,$h,$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath; $d = 2*$r
  $p.AddArc($x,$y,$d,$d,180,90); $p.AddArc($x+$w-$d,$y,$d,$d,270,90)
  $p.AddArc($x+$w-$d,$y+$h-$d,$d,$d,0,90); $p.AddArc($x,$y+$h-$d,$d,$d,90,90); $p.CloseFigure(); return $p
}
function Draw($size) {
  $bmp = New-Object System.Drawing.Bitmap 256,256
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.SmoothingMode = 'AntiAlias'; $g.Clear([System.Drawing.Color]::Transparent)
  $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0,0), (New-Object System.Drawing.Point 256,256), ([System.Drawing.Color]::FromArgb(79,140,255)), ([System.Drawing.Color]::FromArgb(130,90,255))
  $g.FillPath($bg, (Round 8 8 240 240 58))
  foreach ($c in @(@(58,62,70), @(78,84,140), @(98,106,255))) {
    $b = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($c[2],255,255,255))
    $g.FillPath($b, (Round $c[0] $c[1] 120 90 16))
  }
  $tri = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(79,110,255))
  $g.FillPolygon($tri, @((New-Object System.Drawing.Point 142,127), (New-Object System.Drawing.Point 142,175), (New-Object System.Drawing.Point 182,151)))
  $g.Dispose()
  if ($size -eq 256) { return $bmp }
  $o = New-Object System.Drawing.Bitmap $size,$size; $g2 = [System.Drawing.Graphics]::FromImage($o)
  $g2.InterpolationMode = 'HighQualityBicubic'; $g2.SmoothingMode = 'HighQuality'; $g2.PixelOffsetMode = 'HighQuality'
  $g2.DrawImage($bmp,0,0,$size,$size); $g2.Dispose(); return $o
}
$sizes = 16,32,48,64,128,256
$pngs = @()
foreach ($s in $sizes) { $b = Draw $s; $ms = New-Object System.IO.MemoryStream; $b.Save($ms,[System.Drawing.Imaging.ImageFormat]::Png); $pngs += ,$ms.ToArray()
  if ($s -eq 256) { $b.Save("$PSScriptRoot\logo.png",[System.Drawing.Imaging.ImageFormat]::Png) } }
$fs = [System.IO.File]::Create("$PSScriptRoot\logo.ico"); $w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$off = 6 + 16*$sizes.Count
for ($i=0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $dim = if ($s -eq 256) { 0 } else { $s }
  $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
  $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$off); $off += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close(); $fs.Close()
"done"
