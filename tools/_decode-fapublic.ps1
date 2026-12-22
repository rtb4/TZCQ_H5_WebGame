Add-Type -AssemblyName System.IO.Compression
$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
$id = 1045
$payload = ((& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --batch --raw --skip-column-names -e "SELECT Payload FROM publicstatesnapshot WHERE Id=$id;") -join '').Trim()
"payload length=$($payload.Length)"

$bytes = [Convert]::FromBase64String($payload)
$ms = New-Object System.IO.MemoryStream(,$bytes)
$gz = New-Object System.IO.Compression.GZipStream($ms, [System.IO.Compression.CompressionMode]::Decompress)
$br = New-Object System.IO.BinaryReader($gz, [Text.Encoding]::UTF8, $true)

$tag = $br.ReadByte(); "root tag=$tag"
$t = $br.ReadByte(); if ($t -ne 1) { "CommitKey tag=$t" }; $ck = $br.ReadString(); "commitKey=$ck"
$t = $br.ReadByte(); $pcnt = $br.ReadInt32(); "pending tag=$t count=$pcnt"
$pend = New-Object System.Collections.Generic.List[string]
for ($i = 0; $i -lt $pcnt; $i++) {
  $null = $br.ReadByte()
  $null = $br.ReadByte(); $pendingActor = $br.ReadInt64()
  $null = $br.ReadByte(); $ccnt = $br.ReadInt32()
  for ($j = 0; $j -lt $ccnt; $j++) {
    $null = $br.ReadByte(); $null = $br.ReadInt32()
    $null = $br.ReadByte(); $null = $br.ReadInt64()
    $null = $br.ReadByte(); $null = $br.ReadBoolean()
    $null = $br.ReadByte(); $null = $br.ReadString()
    $null = $br.ReadByte(); $null = $br.ReadInt32()
    $null = $br.ReadByte(); $null = $br.ReadInt32()
    $null = $br.ReadByte(); $null = $br.ReadInt32()
  }
  $null = $br.ReadByte(); $key = $br.ReadString()
  $pend.Add("$pendingActor|$key|changes=$ccnt")
}
$null = $br.ReadByte(); $sid = $br.ReadInt32(); "serverId=$sid"
$null = $br.ReadByte(); $wcnt = $br.ReadInt32(); "winners count=$wcnt"
$list = New-Object System.Collections.Generic.List[object]
for ($i = 0; $i -lt $wcnt; $i++) {
  $null = $br.ReadByte(); $aid = $br.ReadInt32()
  $null = $br.ReadByte(); $actor = $br.ReadInt64()
  $null = $br.ReadByte(); $claimed = $br.ReadBoolean()
  $null = $br.ReadByte(); $name = $br.ReadString()
  $null = $br.ReadByte(); $oid = $br.ReadInt32()
  $null = $br.ReadByte(); $sys = $br.ReadInt32()
  $null = $br.ReadByte(); $ty = $br.ReadInt32()
  $list.Add([pscustomobject]@{ act = $aid; obj = $oid; actor = $actor; claimed = $claimed; name = $name; sys = $sys; type = $ty })
}
"decoded winners=$($list.Count)"
$list | Group-Object act | ForEach-Object { "  act$($_.Name) total=$($_.Count) claimed=$(($_.Group | Where-Object claimed).Count) actors=$((($_.Group | Select-Object -ExpandProperty actor -Unique)) -join ',')" }
"-- pending --"
if ($pend.Count -eq 0) { "(none)" } else { $pend -join "`n" }
$list | Export-Csv -NoTypeInformation -Encoding UTF8 'J:\TZCQ_H5_WebGame\output\_faw-public.csv'
"exported"
