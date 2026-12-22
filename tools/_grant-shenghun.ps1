$ErrorActionPreference = 'Stop'
$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
$src = 'J:\TZCQ_H5_WebGame\output\_role2.b64.backup.txt'
$raw = Get-Content -LiteralPath $src -Raw
$i = $raw.IndexOf('GZ1:')
$b64 = $raw.Substring($i + 4).Trim()
$bytes = [Convert]::FromBase64String($b64)
$ms = New-Object IO.MemoryStream(, $bytes)
$gz = New-Object IO.Compression.GZipStream($ms, [IO.Compression.CompressionMode]::Decompress)
$sr = New-Object IO.StreamReader($gz, [Text.Encoding]::UTF8)
$json = $sr.ReadToEnd()
$sr.Close()
[IO.File]::WriteAllText('J:\TZCQ_H5_WebGame\output\_role2.json', $json, [Text.Encoding]::UTF8)
Write-Output ("base json len=" + $json.Length)

# 只在顶层 Items 插入：锚定 "BagCapacity" 之后的第一个 "Items":[
$anchor = $json.IndexOf('"BagCapacity"')
$itemsAt = $json.IndexOf('"Items":[', $anchor)
if ($itemsAt -lt 0) { throw 'top-level Items not found' }
Write-Output ("itemsAt=$itemsAt offlineAt=" + $json.IndexOf('"OfflineHangup"'))

$uid = 8388627
$add = ''
foreach ($pair in @(@(208000, 500, 9), @(208001, 1, 10), @(300013, 100000, 11))) {
  $add += '{"Uid":' + $uid + ',"ItemId":' + $pair[0] + ',"Count":' + $pair[1] + ',"Index":' + $pair[2] + ',"BagType":1,"EquipSlot":-1,"Bind":false,"SuperiorEquipId":0,"CountryWarSeason":0,"WhiteStar":0,"GoldStar":0,"Attributes":{}},'
  $uid++
}
$insertAt = $itemsAt + '"Items":['.Length
$json = $json.Substring(0, $insertAt) + $add + $json.Substring($insertAt)
$json = $json.Replace('"NextItemUid":8388627', '"NextItemUid":' + $uid)
[IO.File]::WriteAllText('J:\TZCQ_H5_WebGame\output\_role2.patched.json', $json, [Text.Encoding]::UTF8)
Write-Output ("patched len=" + $json.Length + " offlineItemsEmpty=" + ($json.Contains('"OfflineHangup":{"Items":[]')))

$ms2 = New-Object IO.MemoryStream
$gz2 = New-Object IO.Compression.GZipStream($ms2, [IO.Compression.CompressionMode]::Compress)
$b = [Text.Encoding]::UTF8.GetBytes($json)
$gz2.Write($b, 0, $b.Length)
$gz2.Close()
$b64out = [Convert]::ToBase64String($ms2.ToArray())
$sql = "UPDATE roleinfo SET StateJson='GZ1:" + $b64out + "' WHERE Id=2;"
[IO.File]::WriteAllText('J:\TZCQ_H5_WebGame\output\_role2-update.sql', $sql, [Text.Encoding]::UTF8)
Get-Content -LiteralPath 'J:\TZCQ_H5_WebGame\output\_role2-update.sql' -Raw | & $mysql '--host=127.0.0.1' '--port=3306' '--user=root' '--password=123456' '--database=tzcq_local'
Write-Output "granted"
