$node = 'C:\Users\dongl\AppData\Local\Doubao\User Data\sandbox_runtime\bases\443d029cf52a32ab98529bf54f395ce1\node\node.exe'
Set-Location 'J:\TZCQ_H5_WebGame\tools'
$edge = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
if ((Get-NetTCPConnection -LocalPort 9333 -State Listen -ErrorAction SilentlyContinue | Measure-Object).Count -eq 0) {
  Start-Process $edge -ArgumentList @('--remote-debugging-port=9333','--user-data-dir=J:\TZCQ_H5_WebGame\browser-profile','--no-first-run','--no-default-browser-check','--window-size=1280,800','--mute-audio','http://127.0.0.1:18082/')
  Start-Sleep -Seconds 9
}
& $node cdp.js eval 'location.replace("http://127.0.0.1:18082/"); "nav"'
& $node cdp.js sleep 5000
& $node cdp.js eval 'try{sessionStorage.clear()}catch(e){}; "cleared"'
& $node cdp.js eval 'var inp=document.querySelectorAll("input");inp[0].value="probe8888";inp[1].value="abc12345";inp[0].dispatchEvent(new Event("input",{bubbles:true}));inp[1].dispatchEvent(new Event("input",{bubbles:true}));document.querySelector("button").click();"login"'
& $node cdp.js sleep 9000
& $node cdp.js click 1040 605
& $node cdp.js sleep 15000
& $node cdp.js shot 'J:\TZCQ_H5_WebGame\output\_sh-cur.png'
