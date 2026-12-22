$f = 'J:\TZCQ_H5_WebGame\captures\objects\0b\0b653e67c17486904090acae2983bc4471b0bdebe683030d77509e4e394e0f4a.js'
$t = [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8)
$m = [regex]::Matches($t, 'ActivityType33CC\.[A-Za-z_]+')
$m | ForEach-Object { $_.Value } | Group-Object | Sort-Object Count -Descending | ForEach-Object { "$($_.Name) x$($_.Count)" }
"=== cc class body"
$p = $t.IndexOf('.ActivityType33CC=')
"p=$p"
if ($p -gt 0) { $t.Substring($p, 3000) }
