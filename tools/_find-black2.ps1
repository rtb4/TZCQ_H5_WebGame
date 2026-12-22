Add-Type -AssemblyName System.Drawing
$bmp = [System.Drawing.Bitmap]::FromFile('J:\TZCQ_H5_WebGame\output\_sh-cur.png')
function IsBlack($x, $y) { $c = $bmp.GetPixel($x, $y); return ($c.R -lt 14 -and $c.G -lt 14 -and $c.B -lt 14) }
foreach ($y in 620, 635, 650, 665) {
  $xs = @()
  for ($x = 90; $x -lt 260; $x++) { if (IsBlack $x $y) { $xs += $x } }
  if ($xs.Count -gt 0) { Write-Output "y=$y black x: $($xs[0])..$($xs[-1]) n=$($xs.Count)" } else { Write-Output "y=$y none" }
}
foreach ($x in 120, 140, 160, 180) {
  $ys = @()
  for ($y = 560; $y -lt 674; $y++) { if (IsBlack $x $y) { $ys += $y } }
  if ($ys.Count -gt 0) { Write-Output "x=$x black y: $($ys[0])..$($ys[-1]) n=$($ys.Count)" } else { Write-Output "x=$x none" }
}
$bmp.Dispose()
