param(
    [string]$In = 'J:\TZCQ_H5_WebGame\backup\_unpack\_state',
    [string]$Out = 'J:\TZCQ_H5_WebGame\backup\_state-cleared.json'
)
$t = [System.IO.File]::ReadAllText($In, [System.Text.Encoding]::UTF8)
$key = '"OfflineHangup":'
$i = $t.IndexOf($key)
if ($i -lt 0) { throw '找不到 OfflineHangup 节点' }
$start = $t.IndexOf('{', $i + $key.Length)
$depth = 0
$inStr = $false
$esc = $false
$end = -1
for ($k = $start; $k -lt $t.Length; $k++) {
    $c = $t[$k]
    if ($inStr) {
        if ($esc) { $esc = $false }
        elseif ($c -eq '\') { $esc = $true }
        elseif ($c -eq '"') { $inStr = $false }
        continue
    }
    if ($c -eq '"') { $inStr = $true; continue }
    if ($c -eq '{') { $depth++; continue }
    if ($c -eq '}') { $depth--; if ($depth -eq 0) { $end = $k; break } }
}
if ($end -lt 0) { throw 'OfflineHangup 节点未闭合' }
$node = '{"Items":[],"Currencies":[],"AccumulatedSeconds":0,"StartedAtUnixSeconds":0,"BatchId":"","Paused":false,"PauseReason":"","RecycledCount":0,"SmeltedCount":0}'
$oldLen = $end - $start + 1
$new = $t.Substring(0, $start) + $node + $t.Substring($end + 1)
[System.IO.File]::WriteAllText($Out, $new, [System.Text.UTF8Encoding]::new($false))
"原节点 $oldLen 字符 -> 新节点 $($node.Length) 字符；总长 $($t.Length) -> $($new.Length)"
