$f = 'J:\TZCQ_H5_WebGame\captures\objects\0b\0b653e67c17486904090acae2983bc4471b0bdebe683030d77509e4e394e0f4a.js'
$t = [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8)
$i = $t.IndexOf('ActivityType33CC')
$seg = $t.Substring($i, 6000)
[IO.File]::WriteAllText('J:\TZCQ_H5_WebGame\output\_a33cc.txt', $seg, [Text.Encoding]::UTF8)
$seg
