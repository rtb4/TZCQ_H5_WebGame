$obj = Get-Content -LiteralPath 'J:\TZCQ_H5_WebGame\output\_role2.json' -Raw | ConvertFrom-Json
Write-Output ("NextItemUid=" + $obj.NextItemUid)
Write-Output ("Currencies: " + ($obj.Currencies | ConvertTo-Json -Compress -Depth 3))
Write-Output ("BagCapacity: " + ($obj.BagCapacity | ConvertTo-Json -Compress -Depth 3))
Write-Output "--- items ---"
$obj.Items | ForEach-Object { "{0} id={1} n={2} bag={3} slot={4} idx={5}" -f $_.Uid,$_.ItemId,$_.Count,$_.BagType,$_.EquipSlot,$_.Index }
Write-Output ("Counters sample: " + (($obj.Counters.PSObject.Properties.Name | Select-Object -First 5) -join ','))
