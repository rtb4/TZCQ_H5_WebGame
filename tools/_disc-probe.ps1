Add-Type -AssemblyName System.Drawing
$p='J:\TZCQ_H5_WebGame\captures\objects\9b\9b0b808f6449287d4d28ef89eb990d13d835c370fce7957a74eb1ec9afaede75.png'
$b=[System.Drawing.Bitmap]::FromFile($p)
# find pure black opaque pixels inside sprite rect
$minX=99999;$maxX=-1;$minY=99999;$maxY=-1;$n=0
for($y=257;$y -lt 481;$y++){
  for($x=912;$x -lt 1180;$x++){
    $c=$b.GetPixel($x,$y)
    if($c.A -gt 200 -and $c.R -lt 8 -and $c.G -lt 8 -and $c.B -lt 8){
      $n++
      if($x -lt $minX){$minX=$x}; if($x -gt $maxX){$maxX=$x}
      if($y -lt $minY){$minY=$y}; if($y -gt $maxY){$maxY=$y}
    }
  }
}
Write-Output "black n=$n bbox=($minX,$minY)-($maxX,$maxY) size=$($maxX-$minX+1)x$($maxY-$minY+1)"
# 4x zoom of disc area with margin
$rect=New-Object System.Drawing.Rectangle(($minX-30),($minY-30),($maxX-$minX+61),($maxY-$minY+61))
$c=$b.Clone($rect,$b.PixelFormat)
$big=New-Object System.Drawing.Bitmap(($c.Width*4),($c.Height*4))
$g=[System.Drawing.Graphics]::FromImage($big); $g.InterpolationMode='NearestNeighbor'
$g.DrawImage($c,0,0,$big.Width,$big.Height)
$big.Save('J:\TZCQ_H5_WebGame\output\_disc-zoom.png',[System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose();$big.Dispose();$c.Dispose();$b.Dispose()
Write-Output 'saved'
