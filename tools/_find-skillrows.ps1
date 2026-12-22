$f = 'J:\TZCQ_H5_WebGame\analysis\baidu-121549018\decoded-config\tables\SkillLevelConfig.json'
$t = [IO.File]::ReadAllText($f, [Text.Encoding]::UTF8)
$j = $t | ConvertFrom-Json
$names = $j.PSObject.Properties.Name
"rows=$($names.Count)"
$hit = @()
foreach ($n in $names) {
  $row = $j.$n
  $s = $row | ConvertTo-Json -Depth 4 -Compress
  if ($s -match '炎魔重压|浴火重生|咒术血吼|困魔咒') {
    $hit += "=== key=$n"
    $hit += $s
  }
}
$hit -join "`n"
