Add-Type -AssemblyName System.IO.Compression
$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
$id = 1045
$payload = ((& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --batch --raw --skip-column-names -e "SELECT Payload FROM publicstatesnapshot WHERE Id=$id;") -join '').Trim()
$bytes = [Convert]::FromBase64String($payload)
$ms = New-Object System.IO.MemoryStream(,$bytes)
$gz = New-Object System.IO.Compression.GZipStream($ms, [System.IO.Compression.CompressionMode]::Decompress)
$out = New-Object System.IO.MemoryStream
$gz.CopyTo($out)
$raw = $out.ToArray()
"raw bytes=$($raw.Length)"
$hex = ($raw[0..79] | ForEach-Object { $_.ToString('x2') }) -join ' '
$hex
# printable preview
-join ($raw[0..119] | ForEach-Object { if ($_ -ge 32 -and $_ -lt 127) { [char]$_ } else { '.' } })
