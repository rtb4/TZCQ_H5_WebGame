param([switch]$SkipGrant)
$ErrorActionPreference = 'Stop'
$c = Get-NetTCPConnection -LocalPort 18082 -State Listen -ErrorAction SilentlyContinue
if ($c) {
  Write-Output ("stop pid " + ($c.OwningProcess -join ','))
  $c.OwningProcess | Sort-Object -Unique | ForEach-Object { Stop-Process -Id $_ -Force -ErrorAction SilentlyContinue }
  Start-Sleep -Seconds 4
}
if (-not $SkipGrant) {
  & 'J:\TZCQ_H5_WebGame\tools\_grant-shenghun.ps1'
}
$bin = 'J:\TZCQ_H5_WebGame\src\WebGame.Server\bin\Release\net10.0-windows'
$p = Start-Process 'C:\Users\dongl\.dotnet\dotnet.exe' -ArgumentList 'WebGame.Server.dll' -WorkingDirectory $bin -PassThru
Write-Output ("start pid=" + $p.Id)
Start-Sleep -Seconds 7
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$btn = $null
for ($i = 0; $i -lt 40; $i++) {
  $p.Refresh()
  if ($p.MainWindowHandle -ne 0) {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'button_StartService')
    $btn = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($btn) { break }
  }
  Start-Sleep -Seconds 1
}
if ($btn) { $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Write-Output 'clicked' } else { Write-Output 'button not found' }
Start-Sleep -Seconds 20
Write-Output ("listening=" + (Get-NetTCPConnection -LocalPort 18082 -State Listen -ErrorAction SilentlyContinue | Measure-Object).Count)
