Add-Type -AssemblyName System.Drawing
$src = [System.Drawing.Bitmap]::FromFile('J:\TZCQ_H5_WebGame\output\_sh-cur.png')
$rect = New-Object System.Drawing.Rectangle(90, 550, 180, 124)
$crop = $src.Clone($rect, $src.PixelFormat)
$big = New-Object System.Drawing.Bitmap(($crop.Width * 4), ($crop.Height * 4))
$g = [System.Drawing.Graphics]::FromImage($big)
$g.InterpolationMode = 'NearestNeighbor'
$g.PixelOffsetMode = 'Half'
$g.DrawImage($crop, 0, 0, $big.Width, $big.Height)
$big.Save('J:\TZCQ_H5_WebGame\output\_sh-crop-zoom.png', [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $big.Dispose(); $crop.Dispose(); $src.Dispose()
Write-Output 'saved'
