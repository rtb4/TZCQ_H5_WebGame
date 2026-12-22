Add-Type -AssemblyName System.Drawing
function Crop2x($src, $x, $y, $w, $h, $out, $scale) {
  $b=[System.Drawing.Bitmap]::FromFile($src)
  $rect=New-Object System.Drawing.Rectangle($x,$y,$w,$h)
  $c=$b.Clone($rect,$b.PixelFormat)
  $big=New-Object System.Drawing.Bitmap(($w*$scale),($h*$scale))
  $g=[System.Drawing.Graphics]::FromImage($big)
  $g.InterpolationMode='HighQualityBicubic'
  $g.DrawImage($c,0,0,$big.Width,$big.Height)
  $big.Save($out,[System.Drawing.Imaging.ImageFormat]::Png)
  $g.Dispose();$big.Dispose();$c.Dispose();$b.Dispose()
}
Crop2x 'J:\TZCQ_H5_WebGame\output\_sh-socketG.png' 100 540 190 134 'J:\TZCQ_H5_WebGame\output\_G-2x.png' 2
Crop2x 'J:\TZCQ_H5_WebGame\output\_sh-cur.png' 100 540 190 134 'J:\TZCQ_H5_WebGame\output\_orig-2x.png' 2
Write-Output 'ok'
