Add-Type -AssemblyName System.Drawing
$path = 'J:\TZCQ_H5_WebGame\output\_sh-cur.png'
$bmp = [System.Drawing.Bitmap]::FromFile($path)
$minX = 99999; $maxX = -1; $minY = 99999; $maxY = -1; $count = 0
for ($y = 540; $y -lt 674; $y++) {
  for ($x = 80; $x -lt 260; $x++) {
    $c = $bmp.GetPixel($x, $y)
    if ($c.R -lt 12 -and $c.G -lt 12 -and $c.B -lt 12) {
      $count++
      if ($x -lt $minX) { $minX = $x }
      if ($x -gt $maxX) { $maxX = $x }
      if ($y -lt $minY) { $minY = $y }
      if ($y -gt $maxY) { $maxY = $y }
    }
  }
}
$bmp.Dispose()
Write-Output "black px=$count bbox=($minX,$minY)-($maxX,$maxY) size=$($maxX-$minX+1)x$($maxY-$minY+1)"
