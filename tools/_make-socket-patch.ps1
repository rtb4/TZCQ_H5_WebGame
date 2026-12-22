Add-Type -AssemblyName System.Drawing

$size = 64
$bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'
$g.Clear([System.Drawing.Color]::Transparent)

$cx = 32.0; $cy = 32.0; $r = 28.0
$path = New-Object System.Drawing.Drawing2D.GraphicsPath
$path.AddEllipse(($cx-$r), ($cy-$r), ($r*2), ($r*2))

# 1) 径向渐变：中心深黑，外缘暗青灰，模拟凹槽
$pgb = New-Object System.Drawing.Drawing2D.PathGradientBrush($path)
$pgb.CenterPoint = New-Object System.Drawing.PointF(($cx-6), ($cy-8))
$pgb.CenterColor = [System.Drawing.Color]::FromArgb(255, 8, 10, 14)
$pgb.SurroundColors = @([System.Drawing.Color]::FromArgb(255, 58, 65, 80))
$g.FillPath($pgb, $path)

# 2) 左上高光弧，让凹槽有金属反光
$hl = New-Object System.Drawing.Drawing2D.GraphicsPath
$hl.AddEllipse(($cx-$r+2), ($cy-$r+2), ($r*2-4), ($r*2-4))
$lgb = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, ($cy-$r))), (New-Object System.Drawing.Point(0, ($cy+$r))),
    [System.Drawing.Color]::FromArgb(90, 150, 162, 186),
    [System.Drawing.Color]::FromArgb(0, 0, 0, 0))
$g.FillPath($lgb, $hl)

# 3) 底部加深，压出阴影
$sh = New-Object System.Drawing.Drawing2D.GraphicsPath
$sh.AddEllipse(($cx-$r+4), ($cy-$r+4), ($r*2-8), ($r*2-8))
$sgb = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
    (New-Object System.Drawing.Point(0, ($cy+2))), (New-Object System.Drawing.Point(0, ($cy+$r))),
    [System.Drawing.Color]::FromArgb(0, 0, 0, 0),
    [System.Drawing.Color]::FromArgb(110, 0, 0, 0))
$g.FillPath($sgb, $sh)

# 4) 外圈 2px 羽化（把 alpha 边缘做软，避免硬边）
$alphaBmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$ag = [System.Drawing.Graphics]::FromImage($alphaBmp)
$ag.SmoothingMode = 'AntiAlias'
$ag.Clear([System.Drawing.Color]::Transparent)
$maskPath = New-Object System.Drawing.Drawing2D.GraphicsPath
$maskPath.AddEllipse(($cx-$r), ($cy-$r), ($r*2), ($r*2))
$maskBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
$ag.FillPath($maskBrush, $maskPath)
$ag.Dispose()
for ($y=0; $y -lt $size; $y++) {
  for ($x=0; $x -lt $size; $x++) {
    $a = $alphaBmp.GetPixel($x, $y).A
    if ($a -eq 0) { $bmp.SetPixel($x, $y, [System.Drawing.Color]::FromArgb(0,0,0,0)); continue }
    $d = [Math]::Sqrt([Math]::Pow($x-$cx,2) + [Math]::Pow($y-$cy,2))
    $f = 1.0
    if ($d -gt ($r-3)) { $f = [Math]::Max(0.0, (($r - $d) / 3.0)) }
    $c = $bmp.GetPixel($x, $y)
    $bmp.SetPixel($x, $y, [System.Drawing.Color]::FromArgb([int]($c.A * $f), $c.R, $c.G, $c.B))
  }
}
$alphaBmp.Dispose(); $g.Dispose()
$out = 'J:\TZCQ_H5_WebGame\output\socket-fill.png'
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "saved $out"
