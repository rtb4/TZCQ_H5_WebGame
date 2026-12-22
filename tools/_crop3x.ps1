Add-Type -AssemblyName System.Drawing
$src = [System.Drawing.Bitmap]::FromFile($args[0])
$rect = New-Object System.Drawing.Rectangle([int]$args[1], [int]$args[2], [int]$args[3], [int]$args[4])
$crop = $src.Clone($rect, $src.PixelFormat)
$big = New-Object System.Drawing.Bitmap(($crop.Width * 3), ($crop.Height * 3))
$g = [System.Drawing.Graphics]::FromImage($big)
$g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
$g.DrawImage($crop, 0, 0, $big.Width, $big.Height)
$big.Save($args[5], [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $big.Dispose(); $crop.Dispose(); $src.Dispose()
Write-Output 'ok'
