$mysql = 'J:\TZCQ_H5_WebGame\.mysql\mysql-8.0.29-winx64\bin\mysql.exe'
$headSnap = ((& $mysql --host=127.0.0.1 --port=3306 --user=root --password=123456 --database=tzcq_local --batch --raw --skip-column-names -e "SELECT SnapshotId FROM publicstatecommitinfo WHERE StateKind='FirstAchievementPublicInfo';") -join '').Trim()
"head snapshot=$headSnap"
$p = 'J:\TZCQ_H5_WebGame\tools\_manual-fapublic.ps1'
$t = [IO.File]::ReadAllText($p)
$t = [regex]::Replace($t, '\$id = \d+', ('$id = ' + $headSnap))
[IO.File]::WriteAllText($p, $t, [Text.Encoding]::UTF8)
& powershell -NoProfile -ExecutionPolicy Bypass -File $p 2>&1 | Select-Object -First 12
