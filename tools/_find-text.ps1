$f = 'J:\TZCQ_H5_WebGame\captures\objects\0b\0b653e67c17486904090acae2983bc4471b0bdebe683030d77509e4e394e0f4a.js'
$t = [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8)
$needle = '无法领取'
$idx = 0
$n = 0
$sb = New-Object System.Text.StringBuilder
while ($true) {
  $p = $t.IndexOf($needle, $idx)
  if ($p -lt 0) { break }
  $n++
  $start = [Math]::Max(0, $p - 400)
  $sb.AppendLine("=== hit $n at $p") | Out-Null
  $sb.AppendLine($t.Substring($start, [Math]::Min(700, $t.Length - $start))) | Out-Null
  $idx = $p + 1
  if ($n -ge 6) { break }
}
"hits=$n"
$sb.ToString()
