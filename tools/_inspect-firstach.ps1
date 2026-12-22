$path = 'J:\TZCQ_H5_WebGame\output\_state_role.json'
$json = Get-Content -LiteralPath $path -Raw
$state = $json | ConvertFrom-Json
$fa = $state.FirstAchievements
"version=$($state.Version)"
"LastPublicOperation=" + $fa.LastPublicOperation
foreach ($name in 'Achieved', 'Winners', 'Claimed') {
    $list = $fa.$name
    "== $name total $($list.Count)"
    $list | Group-Object { ($_ -split ':')[0] } | Sort-Object Name | ForEach-Object { "   id$($_.Name) : $($_.Count)" }
}
"== Winners all"
$fa.Winners -join ', '
"== Claimed 75 count"
($fa.Claimed | Where-Object { $_ -like '75:*' }).Count
"== Claimed 74 count"
($fa.Claimed | Where-Object { $_ -like '74:*' }).Count
