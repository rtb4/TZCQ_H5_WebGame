Add-Type -AssemblyName System.IO.Compression
$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
$id = 1047
$payload = ((& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --batch --raw --skip-column-names -e "SELECT Payload FROM publicstatesnapshot WHERE Id=$id;") -join '').Trim()
$bytes = [Convert]::FromBase64String($payload)
$ms = New-Object System.IO.MemoryStream(,$bytes)
$gz = New-Object System.IO.Compression.GZipStream($ms, [System.IO.Compression.CompressionMode]::Decompress)
$out = New-Object System.IO.MemoryStream
$gz.CopyTo($out)
$raw = $out.ToArray()
$script:pos = 0

function Tag {
  $b = $raw[$script:pos]; $script:pos++
  if ($b -ne 6 -and $b -ne 5 -and $b -ne 1 -and $b -ne 2 -and $b -ne 3 -and $b -ne 4 -and $b -ne 0) { throw "bad tag $b at $($script:pos-1)" }
  return $b
}
function I32 { $v = [BitConverter]::ToInt32($raw, $script:pos); $script:pos += 4; return $v }
function I64 { $v = [BitConverter]::ToInt64($raw, $script:pos); $script:pos += 8; return $v }
function BoolV { $v = $raw[$script:pos]; $script:pos += 1; return ($v -ne 0) }
function StrV {
  $len = 0; $shift = 0
  while ($true) {
    $b = $raw[$script:pos]; $script:pos++
    $len = $len -bor (($b -band 0x7f) -shl $shift)
    if (($b -band 0x80) -eq 0) { break }
    $shift += 7
  }
  $s = [Text.Encoding]::UTF8.GetString($raw, $script:pos, $len)
  $script:pos += $len
  return $s
}

$null = Tag                       # root obj
$null = Tag; $ck = StrV           # CommitKey
$null = Tag; $pc = I32            # Pending count
"commitKey=$ck pending=$pc"
$pend = New-Object System.Collections.Generic.List[string]
for ($i = 0; $i -lt $pc; $i++) {
  $null = Tag
  $null = Tag; $pa = I64
  $null = Tag; $cc = I32
  for ($j = 0; $j -lt $cc; $j++) {
    $null = Tag
    $null = Tag; $null = I32
    $null = Tag; $null = I64
    $null = Tag; $null = BoolV
    $null = Tag; $null = StrV
    $null = Tag; $null = I32
    $null = Tag; $null = I32
    $null = Tag; $null = I32
  }
  $null = Tag; $k = StrV
  $pend.Add("$pa|$k|changes=$cc")
}
$null = Tag; $sid = I32
"serverId=$sid"
$null = Tag; $wc = I32
"winners=$wc"
$list = New-Object System.Collections.Generic.List[object]
for ($i = 0; $i -lt $wc; $i++) {
  $null = Tag
  $null = Tag; $aid = I32
  $null = Tag; $actor = I64
  $null = Tag; $claimed = BoolV
  $null = Tag; $nm = StrV
  $null = Tag; $oid = I32
  $null = Tag; $sys = I32
  $null = Tag; $ty = I32
  $list.Add([pscustomobject]@{ act = $aid; obj = $oid; actor = $actor; claimed = $claimed; name = $nm; sys = $sys; type = $ty })
}
"consumed $($script:pos) of $($raw.Length)"
$list | Group-Object act | ForEach-Object { "  act$($_.Name) total=$($_.Count) claimed=$(($_.Group | Where-Object claimed).Count) actors=$((($_.Group | Select-Object -ExpandProperty actor -Unique)) -join ',')" }
"--- 75 claimed=false first 5"
($list | Where-Object { $_.act -eq 75 -and -not $_.claimed } | Select-Object -First 5 | ForEach-Object { "75:$($_.obj) actor=$($_.actor) name=$($_.name)" }) -join "`n"
$list | Export-Csv -NoTypeInformation -Encoding UTF8 'J:\TZCQ_H5_WebGame\output\_faw-public.csv'
"exported"
