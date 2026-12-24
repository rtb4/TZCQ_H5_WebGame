param([switch]$DryRun)
$ErrorActionPreference = 'Stop'
$root = 'D:\Tianzun'
$statePath = Join-Path $root 'analysis\9377\repair-state.json'
$lockPath = Join-Path $root 'analysis\9377\watchdog.lock'
$logPath = Join-Path $root 'analysis\9377\watchdog.log'
$outLog = Join-Path $root 'analysis\9377\watchdog-last-run.log'
$statusPath = Join-Path $root 'analysis\9377\AUTO-REPAIR-STATUS.txt'
$promptPath = Join-Path $root 'tools\auto-repair-prompt.txt'
$showScript = Join-Path $root 'tools\show-auto-repair-status.ps1'
$deployPath = Join-Path $root 'DEPLOY-LOCAL.md'
$targetsPath = Join-Path $root 'REPAIR-TARGETS.md'
$cli = 'C:\Users\Administrator\AppData\Local\Programs\ai.opencode.desktop\resources\opencode-cli.exe'
$model = 'opencode-go/deepseek-v4.1-flash'
$taskName = 'TianzunAutoRepairWatchdog'
$timeoutMinutes = 90
$stateGraceMinutes = 5

function Write-Log([string]$msg) {
    $line = '[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + '] ' + $msg
    Add-Content -Path $logPath -Value $line -Encoding UTF8
}

function Write-Status([string]$state, [string]$detail) {
    try {
        $lines = @(
            '自动修复后台工作状态（每次 watchdog 触发、心跳、完成时自动刷新）',
            ('更新时间: ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss')),
            ('状态: ' + $state),
            ('详情: ' + $detail),
            ('一键查看: powershell -NoProfile -ExecutionPolicy Bypass -File "' + $showScript + '"'),
            ('开始/结束日志: ' + $logPath),
            ('最近一轮完整输出: ' + $outLog),
            ('轮次证据与下一轮目标: ' + $statePath),
            ('任务看板: ' + $targetsPath)
        )
        Set-Content -Path $statusPath -Value ($lines -join "`r`n") -Encoding UTF8
    } catch {}
}

function Ensure-LocalServerUp {
    try {
        $running = Get-Process WebGame.Server -ErrorAction SilentlyContinue
        if ($running) { return ('already-running PID=' + (($running | ForEach-Object { $_.Id }) -join ',')) }
        $code = ''
        try { $code = (curl.exe -sS -m 3 -o NUL -w '%{http_code}' 'http://127.0.0.1:18080/' 2>$null) } catch {}
        if ($code -eq '200') { return 'http-200-no-process' }
        $dir = Join-Path $root 'src\WebGame.Server\bin\Release\net10.0-windows'
        $cmd = 'cmd.exe /c "set WEBGAME_AUTOSTART=1&& cd /d ' + $dir + '&& start "" WebGame.Server.exe"'
        $r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = $cmd }
        for ($i = 0; $i -lt 20; $i++) {
            Start-Sleep -Seconds 1
            try { $code = (curl.exe -sS -m 2 -o NUL -w '%{http_code}' 'http://127.0.0.1:18080/' 2>$null) } catch { $code = '' }
            if ($code -eq '200') { break }
        }
        return ('restarted wmi=' + $r.ReturnValue + ' http=' + $code)
    } catch { return ('recover-error ' + $_.Exception.Message) }
}

$acquired = $false
try {
    if (-not (Test-Path $statePath)) { Write-Log 'ERROR state file missing'; exit 1 }
    $state = Get-Content -Raw -Encoding UTF8 $statePath | ConvertFrom-Json
    $targets = @($state.nextRoundTargets)
    $status = [string]$state.currentWork.status
    $isDone = ($status -eq 'all-complete') -or ($targets.Count -eq 0 -and $state.currentWork.completedAll -eq $true)
    if ($isDone) {
        Write-Log 'all targets complete; disabling watchdog task'
        schtasks /Change /TN $taskName /DISABLE | Out-Null
        Write-Status '全部完成' '看板目标已全部完成，watchdog 已自动禁用计划任务。'
        exit 0
    }

    if (Test-Path $lockPath) {
        $alive = $false
        $ageMin = 99999.0
        $lockPid = 0
        $lockRound = ''
        $lockStartedAt = ''
        try {
            $lock = Get-Content -Raw -Encoding UTF8 $lockPath | ConvertFrom-Json
            $lockPid = [int]$lock.pid
            $lockRound = if ($lock.round) { [string]$lock.round } else { [string]$state.currentWork.round }
            $lockStartedAt = [string]$lock.startedAt
            $ageMin = ((Get-Date) - [datetime]::Parse($lock.startedAt)).TotalMinutes
            $lp = Get-Process -Id $lockPid -ErrorAction SilentlyContinue
            $alive = $null -ne $lp
        } catch { Write-Log 'remove unreadable lock' }
        if ($alive -and $ageMin -lt 90) {
            $lockAgeText = [math]::Round($ageMin, 1)
            Write-Log ('skip: active lock pid=' + $lockPid + ' round=' + $lockRound + ' ageMin=' + $lockAgeText)
            Write-Status '执行中（本次计划触发已自动跳过，防止并发）' ('第 ' + $lockRound + ' 轮独立 CLI 会话正在后台执行：watchdog PID=' + $lockPid + '，开始于 ' + $lockStartedAt + '，已运行 ' + $lockAgeText + ' 分钟（单轮上限 ' + $timeoutMinutes + ' 分钟）。上一轮 round ' + $state.lastRound.round + ' 状态=' + $state.lastRound.status + '。当前轮结束后会自动更新 repair-state.json，下一个 1 分钟计划周期将自动启动下一轮。')
            exit 0
        }
        Write-Log ('remove stale lock pid=' + $lockPid + ' ageMin=' + [math]::Round($ageMin, 1) + ' alive=' + $alive)
        Remove-Item $lockPath -Force -ErrorAction SilentlyContinue
    }

    $prompt = Get-Content -Raw -Encoding UTF8 $promptPath
    if (-not $prompt -or $prompt.Trim().Length -lt 20) {
        Write-Log 'ERROR prompt empty'
        Write-Status '错误' '提示词文件为空，本轮未启动。'
        exit 1
    }
    # Collapse prompt to one line so Windows command-line quoting stays reliable in hidden scheduled-task sessions.
    $prompt = (($prompt -split "`r?`n") | ForEach-Object { $_.Trim() } | Where-Object { $_ }) -join ' '
    $round = [string]$state.currentWork.round
    Write-Log ('trigger check: round=' + $round + ' status=' + $status + ' targets=' + $targets.Count + ' cliExists=' + (Test-Path $cli) + ' dryRun=' + $DryRun)
    if (-not (Test-Path $cli)) {
        Write-Log ('ERROR cli missing: ' + $cli)
        Write-Status '错误' ('找不到 opencode-cli.exe：' + $cli)
        exit 1
    }
    if ($DryRun) {
        Write-Log 'DryRun ok: would start a new standalone CLI session via run --standalone'
        exit 0
    }

    $lockObj = @{ pid = $PID; startedAt = (Get-Date).ToString('o'); round = $round; standalone = $true } | ConvertTo-Json -Compress
    Set-Content -Path $lockPath -Value $lockObj -Encoding ASCII
    $acquired = $true
    Write-Log ('starting new standalone CLI session for round ' + $round)
    Set-Location $root
    $title = 'Auto-Repair-Round-' + $round + '-' + (Get-Date -Format 'HHmm')
    $stateBefore = (Get-Item $statePath).LastWriteTimeUtc
    # --standalone makes this CLI own its private server process. Using .NET Process + async readers avoids PowerShell pipeline/exit-code loss.
    $argLine = 'run --standalone --auto --format default --model "' + $model + '" --title "' + $title + '" "' + $prompt + '"'
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $cli
    $psi.Arguments = $argLine
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $started = $proc.Start()
    if (-not $started) { throw 'CLI process failed to start' }
    Write-Status '执行中' ('第 ' + $round + ' 轮独立 CLI 会话正在后台执行：watchdog PID=' + $PID + '，CLI PID=' + $proc.Id + '，开始于 ' + (Get-Date -Format 'HH:mm:ss') + '。上一轮 round ' + $state.lastRound.round + ' 状态=' + $state.lastRound.status + '；本轮执行期间每约 30 秒自动刷新心跳。')
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $deadline = (Get-Date).AddMinutes($timeoutMinutes)
    $graceDeadline = $null
    $timedOut = $false
    $graceTerminated = $false
    while (-not $proc.WaitForExit(30000)) {
        if ((Get-Date) -ge $deadline) { $timedOut = $true; break }
        $completed = $false
        try {
            $sNow = Get-Content -Raw -Encoding UTF8 $statePath | ConvertFrom-Json
            if ([string]$sNow.lastRound.round -eq $round -and [string]$sNow.lastRound.status -eq 'completed') { $completed = $true }
        } catch {}
        if ($completed) {
            if ($null -eq $graceDeadline) {
                $graceDeadline = (Get-Date).AddMinutes($stateGraceMinutes)
                Write-Log ('round ' + $round + ' state already completed; waiting up to ' + $stateGraceMinutes + ' min for lingering background jobs to exit (grace until ' + $graceDeadline.ToString('HH:mm:ss') + ')')
            } elseif ((Get-Date) -ge $graceDeadline) {
                $graceTerminated = $true
                break
            }
        } else {
            $graceDeadline = $null
        }
        $recentDoc = '无'
        try {
            $rd = Get-ChildItem $statePath, $deployPath, $targetsPath -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            if ($rd) { $recentDoc = $rd.LastWriteTime.ToString('HH:mm:ss') + ' ' + $rd.Name }
        } catch {}
        $elapsedMin = [math]::Round($sw.Elapsed.TotalMinutes, 1)
        $graceText = if ($graceDeadline) { ' 已检测到本轮成果写入 repair-state.json（status=completed），正在等待残留后台作业退出，宽限至 ' + $graceDeadline.ToString('HH:mm:ss') + '。' } else { '' }
        Write-Status '执行中（心跳，每约30秒刷新）' ('第 ' + $round + ' 轮独立 CLI 会话仍在后台执行：已运行 ' + $elapsedMin + ' / ' + $timeoutMinutes + ' 分钟；watchdog PID=' + $PID + '，CLI PID=' + $proc.Id + '；最近文档更新 ' + $recentDoc + '。' + $graceText)
    }
    if ($timedOut -or $graceTerminated) {
        try { & taskkill.exe /PID $proc.Id /T /F 2>$null | Out-Null } catch {}
        try { if (-not $proc.HasExited) { $proc.Kill() } } catch {}
        try { $proc.WaitForExit(5000) | Out-Null } catch {}
    }
    $exitCode = if ($timedOut) { -1 } elseif ($graceTerminated) { 0 } else { [int]$proc.ExitCode }
    $sw.Stop()
    $elapsedSec = [math]::Round($sw.Elapsed.TotalSeconds, 1)
    $decoded = ''
    try { if ($outTask) { $decoded += $outTask.GetAwaiter().GetResult() } } catch {}
    try { if ($errTask) { $decoded += "`n--- stderr ---`n" + $errTask.GetAwaiter().GetResult() } } catch {}
    Add-Content -Path $outLog -Value ('==== ' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' round ' + $round + ' exit=' + $exitCode + ' timedOut=' + $timedOut + ' graceTerminated=' + $graceTerminated + ' elapsedSec=' + $elapsedSec + ' ====') -Encoding UTF8
    Add-Content -Path $outLog -Value $decoded -Encoding UTF8
    $stateAfter = (Get-Item $statePath).LastWriteTimeUtc
    $stateUpdated = $stateAfter -gt $stateBefore
    if ($timedOut) {
        Write-Log ('CLI session TIMED OUT after ' + $elapsedSec + 's for round ' + $round + ' (process tree killed)')
        $serverState = Ensure-LocalServerUp
        Write-Status '超时结束（异常；已尝试恢复本地服务）' ('round ' + $round + ' 超过 ' + $timeoutMinutes + ' 分钟被终止：耗时=' + $elapsedSec + ' 秒，stateUpdated=' + $stateUpdated + '，本地服务恢复检查=' + $serverState + '。请查看 watchdog-last-run.log；下一个 1 分钟周期会自动重试下一轮。')
    } elseif ($graceTerminated) {
        Write-Log ('CLI session finished (state already completed) for round ' + $round + ' elapsedSec=' + $elapsedSec + ' graceTerminated=True stateUpdated=' + $stateUpdated)
        Write-Status '已完成（状态已推进；残留后台作业已被宽限终止）' ('round ' + $round + ' 的 repair-state.json 已写入 completed，但 CLI 仍在等待后台作业退出；watchdog 在 ' + $stateGraceMinutes + ' 分钟宽限后终止残留进程树。总耗时=' + $elapsedSec + ' 秒，stateUpdated=' + $stateUpdated + '。完整输出见 watchdog-last-run.log；下一个 1 分钟周期将自动启动下一轮。')
    } elseif ($exitCode -eq 0) {
        Write-Log ('CLI session finished OK for round ' + $round + ' elapsedSec=' + $elapsedSec + ' stateUpdated=' + $stateUpdated)
        if (-not $stateUpdated) { Write-Log ('WARN CLI finished OK but repair-state.json was not updated for round ' + $round) }
        if ($stateUpdated) {
            Write-Status '已完成（退出码 0，状态文件已推进）' ('round ' + $round + ' 已完成：耗时=' + $elapsedSec + ' 秒，stateUpdated=True。完整输出见 watchdog-last-run.log；下一个 1 分钟计划周期将自动启动下一轮（看板未全部完成时）。')
        } else {
            Write-Status '已完成但 repair-state.json 未更新（需检查）' ('round ' + $round + ' 退出码 0，耗时=' + $elapsedSec + ' 秒，但状态文件未推进；请查看 watchdog-last-run.log。')
        }
    } else {
        Write-Log ('CLI session finished non-zero exit=' + $exitCode + ' for round ' + $round + ' stateUpdated=' + $stateUpdated)
        Write-Status '异常结束（非零退出码）' ('round ' + $round + ' exit=' + $exitCode + '，耗时=' + $elapsedSec + ' 秒，stateUpdated=' + $stateUpdated + '。请查看 watchdog-last-run.log；下一个计划周期会视锁状态继续尝试。')
    }
}
catch {
    Write-Log ('ERROR ' + $_.Exception.Message)
    Write-Status '异常' ('watchdog 执行错误：' + $_.Exception.Message)
}
finally {
    if ($acquired -and (Test-Path $lockPath)) {
        Remove-Item $lockPath -Force -ErrorAction SilentlyContinue
    }
}
