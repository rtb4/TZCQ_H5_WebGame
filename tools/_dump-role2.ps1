$mysql='J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
& $mysql '--host=127.0.0.1' '--port=3306' '--user=root' '--password=123456' '--database=tzcq_local' '--batch' '--raw' '--skip-column-names' '--execute=SELECT StateJson FROM roleinfo WHERE Id=2;' 2>$null | Set-Content -LiteralPath 'J:\TZCQ_H5_WebGame\output\_role2.b64.txt' -Encoding utf8
$raw = Get-Content -LiteralPath 'J:\TZCQ_H5_WebGame\output\_role2.b64.txt' -Raw
$i = $raw.IndexOf('GZ1:')
Write-Output "idx=$i len=$($raw.Length)"
if ($i -lt 0) { exit 1 }
$b64 = $raw.Substring($i+4).Trim()
$bytes = [Convert]::FromBase64String($b64)
$ms = New-Object IO.MemoryStream(,$bytes)
$gz = New-Object IO.Compression.GZipStream($ms,[IO.Compression.CompressionMode]::Decompress)
$sr = New-Object IO.StreamReader($gz,[Text.Encoding]::UTF8)
$json = $sr.ReadToEnd()
$sr.Close()
Write-Output "jsonLen=$($json.Length)"
[IO.File]::WriteAllText('J:\TZCQ_H5_WebGame\output\_role2.json',$json,[Text.Encoding]::UTF8)
$obj = $json | ConvertFrom-Json
Write-Output ("topKeys: " + (($obj.PSObject.Properties.Name) -join ','))
Write-Output ("itemsCount=" + $obj.Items.Count)
if ($obj.Items.Count -gt 0) { Write-Output ($obj.Items[0] | ConvertTo-Json -Compress -Depth 4) }
