$ErrorActionPreference = 'SilentlyContinue'
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch {}
$root = 'D:\Tianzun'
$lockPath = Join-Path $root 'analysis\9377\watchdog.lock'
$statusPath = Join-Path $root 'analysis\9377\AUTO-REPAIR-STATUS.txt'
$logPath = Join-Path $root 'analysis\9377\watchdog.log'
$statePath = Join-Path $root 'analysis\9377\repair-state.json'

Write-Host '===== 自动修复后台状态卡 ====='
if (Test-Path $statusPath) { Write-Host (Get-Content -Raw -Encoding UTF8 $statusPath).Trim() } else { Write-Host '（尚无状态卡；下一次 watchdog 触发后会自动生成）' }

Write-Host "`n===== 当前锁与后台进程 ====="
if (Test-Path $lockPath) {
    $lockText = (Get-Content -Raw -Encoding UTF8 $lockPath).Trim()
    Write-Host ('锁文件: ' + $lockText)
    try {
        $lock = $lockText | ConvertFrom-Json
        $wp = Get-Process -Id ([int]$lock.pid) -ErrorAction SilentlyContinue
        if ($wp) { Write-Host ('watchdog PowerShell 存活: PID=' + $wp.Id) } else { Write-Host 'watchdog PowerShell 未存活（陈旧锁，将在下次触发时清理）' }
    } catch {}
} else { Write-Host '当前没有锁（没有正在执行的 watchdog 轮次）' }
$cliProcs = Get-CimInstance Win32_Process -Filter "Name='opencode-cli.exe'" | Where-Object { $_.CommandLine -match 'run --standalone' }
if ($cliProcs) {
    foreach ($p in $cliProcs) { Write-Host ('独立 CLI 运行中: PID=' + $p.ProcessId + ' PPID=' + $p.ParentProcessId) }
} else { Write-Host '当前没有独立 CLI 会话进程' }

Write-Host "`n===== 计划任务 ====="
schtasks /Query /TN "TianzunAutoRepairWatchdog" /FO LIST /V 2>&1 | Select-String -Pattern '任务名|状态|下次运行时间|上次运行时间|上次结果|计划状态|任务正在运行|就绪' | Select-Object -First 10 | ForEach-Object { Write-Host $_.Line }

Write-Host "`n===== 轮次与证据文件 ====="
if (Test-Path $statePath) {
    $s = Get-Content -Raw -Encoding UTF8 $statePath | ConvertFrom-Json
    Write-Host ('currentRound=' + $s.currentRound + '  lastRound=' + $s.lastRound.round + '(' + $s.lastRound.status + ')  currentWork.round=' + $s.currentWork.round + '  currentWork.status=' + $s.currentWork.status)
    Write-Host ('上一轮摘要: ' + $s.lastRound.summary)
    Write-Host ('上一轮改动数: ' + @($s.lastRound.changes).Count + '  下一步优先: ' + $s.currentWork.nextPriority)
    Write-Host ('证据文件: ' + $s.lastRound.verification.evidenceFile)
}
Write-Host "`n===== watchdog.log 最近 8 行 ====="
Get-Content $logPath -Tail 8 -Encoding UTF8 | ForEach-Object { Write-Host $_ }

Write-Host "`n===== 本地服务端 ====="
$server = Get-Process WebGame.Server -ErrorAction SilentlyContinue
if ($server) { foreach ($sp in $server) { Write-Host ('WebGame.Server PID=' + $sp.Id + ' 启动时间=' + $sp.StartTime) } } else { Write-Host 'WebGame.Server 未运行' }
try {
    $code = (Invoke-WebRequest -Uri 'http://127.0.0.1:18080/' -UseBasicParsing -TimeoutSec 5).StatusCode
    Write-Host ('http://127.0.0.1:18080/ => HTTP ' + $code)
} catch { Write-Host ('HTTP 检查失败: ' + $_.Exception.Message) }
