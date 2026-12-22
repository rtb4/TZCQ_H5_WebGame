Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$p = Get-Process dotnet -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq 'WebGame GameServer 1.0' } | Select-Object -First 1
if (-not $p) { Write-Output 'no process'; exit 1 }
Write-Output ("pid=" + $p.Id)
$p.Refresh()
$root = [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'button_StartService')
$btn = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
if ($btn) {
  Write-Output ("btn=" + $btn.Current.Name + " enabled=" + $btn.Current.IsEnabled)
  $btn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
  Write-Output 'clicked'
} else { Write-Output 'button not found' }
for ($i = 0; $i -lt 12; $i++) {
  Start-Sleep -Seconds 3
  $n = (Get-NetTCPConnection -LocalPort 18082 -State Listen -ErrorAction SilentlyContinue | Measure-Object).Count
  Write-Output ("t=" + (($i+1)*3) + "s listening=" + $n)
  if ($n -gt 0) { break }
}
