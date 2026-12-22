Add-Type -AssemblyName System.Drawing
$p='J:\TZCQ_H5_WebGame\captures\objects\9b\9b0b808f6449287d4d28ef89eb990d13d835c370fce7957a74eb1ec9afaede75.png'
$b=[System.Drawing.Bitmap]::FromFile($p)
$rows=@()
for($y=257;$y -lt 481;$y++){
  $run=0;$best=0;$bx=0;$by=0
  for($x=912;$x -lt 1180;$x++){
    $c=$b.GetPixel($x,$y)
    $isblack = ($c.A -gt 200 -and $c.R -lt 10 -and $c.G -lt 10 -and $c.B -lt 10)
    if($isblack){ $run++; if($run -gt $best){ $best=$run; $bx=$x-$run+1 } } else { $run=0 }
  }
  if($best -ge 20){ $rows += "y=$y run=$best startX=$bx endX=$($bx+$best-1)" }
}
Write-Output "rows with wide black runs: $($rows.Count)"
$rows | Select-Object -First 5
$rows | Select-Object -Last 5
$b.Dispose()
