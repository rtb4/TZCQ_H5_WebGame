param([int]$RoleId = 1)
$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
$psi = New-Object Diagnostics.ProcessStartInfo
$psi.FileName = $mysql
$psi.Arguments = "--host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --batch --raw --skip-column-names -e `"SELECT StateJson FROM roleinfo WHERE Id=$RoleId;`""
$psi.RedirectStandardOutput = $true
$psi.UseShellExecute = $false
$p = [Diagnostics.Process]::Start($psi)
$raw = $p.StandardOutput.ReadToEnd()
$p.WaitForExit()
Write-Output ("len={0} head={1}" -f $raw.Length, $raw.Substring(0, 4))
$bytes = [Convert]::FromBase64String($raw.Trim().Substring(4))
$ms = New-Object IO.MemoryStream(, $bytes)
$gz = New-Object IO.Compression.GzipStream($ms, [IO.Compression.CompressionMode]::Decompress)
$sr = New-Object IO.StreamReader($gz, [Text.Encoding]::UTF8)
$json = $sr.ReadToEnd()
$sr.Close()
Write-Output ("json len={0}" -f $json.Length)
$json | Out-File -LiteralPath 'J:\TZCQ_H5_WebGame\output\_state_role.json' -Encoding utf8
$i = $json.IndexOf('"FirstAchievements"')
if ($i -lt 0) { Write-Output '无 FirstAchievements' } else { Write-Output $json.Substring($i, [Math]::Min(700, $json.Length - $i)) }
