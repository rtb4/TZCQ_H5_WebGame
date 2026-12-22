param([switch]$Restore)
$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
$c = Get-NetTCPConnection -LocalPort 18082 -State Listen -ErrorAction SilentlyContinue
if ($c) { $c.OwningProcess | Sort-Object -Unique | ForEach-Object { Stop-Process -Id $_ -Force -ErrorAction SilentlyContinue }; Start-Sleep -Seconds 3 }
$src = if ($Restore) { 'J:\TZCQ_H5_WebGame\output\_role2.b64.backup.txt' } else { 'J:\TZCQ_H5_WebGame\output\_role2.b64.txt' }
$raw = Get-Content -LiteralPath $src -Raw
$i = $raw.IndexOf('GZ1:')
$b64 = $raw.Substring($i + 4).Trim()
$sql = "UPDATE roleinfo SET StateJson='GZ1:" + $b64 + "' WHERE Id=2;"
[IO.File]::WriteAllText('J:\TZCQ_H5_WebGame\output\_role2-restore.sql', $sql, [Text.Encoding]::UTF8)
Get-Content -LiteralPath 'J:\TZCQ_H5_WebGame\output\_role2-restore.sql' -Raw | & $mysql '--host=127.0.0.1' '--port=3306' '--user=root' '--password=123456' '--database=tzcq_local'
Write-Output ("restored to " + $src)
