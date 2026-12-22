# 确保 9333 调试端口的 Edge 在线；掉线则拉起并等 12 秒。
$edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$ok = $false
try {
    $list = Invoke-RestMethod -Uri 'http://127.0.0.1:9333/json/list' -TimeoutSec 3
    if ($list) { $ok = $true }
} catch { $ok = $false }
if (-not $ok) {
    Start-Process -FilePath $edge -ArgumentList @(
        '--remote-debugging-port=9333',
        '--user-data-dir=J:\TZCQ_H5_WebGame\browser-profile',
        '--no-first-run',
        '--no-default-browser-check',
        '--window-size=1280,800',
        '--mute-audio',
        'http://127.0.0.1:18082/'
    ) | Out-Null
    Start-Sleep -Seconds 12
    'edge started'
} else {
    'edge alive'
}
