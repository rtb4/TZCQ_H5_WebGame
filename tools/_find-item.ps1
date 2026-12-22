$t = 'J:\TZCQ_H5_WebGame\analysis\baidu-121549018\decoded-config\tables\ItemConfig.json'
$raw = [IO.File]::ReadAllText($t, [Text.Encoding]::UTF8)
"file chars=$($raw.Length)"
$p = $raw.IndexOf('火龙铭纹')
"first at $p"
while ($p -ge 0) {
  $s = [Math]::Max(0, $p - 700)
  $seg = $raw.Substring($s, [Math]::Min(1400, $raw.Length - $s))
  "=== hit at $p"
  $seg
  $p = $raw.IndexOf('火龙铭纹', $p + 1)
  if ($p -gt 0 -and $p -lt 200000000) { } else { break }
  break
}
