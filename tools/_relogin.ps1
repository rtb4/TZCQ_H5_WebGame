$node = 'C:\Users\dongl\AppData\Local\Doubao\User Data\sandbox_runtime\bases\443d029cf52a32ab98529bf54f395ce1\node\node.exe'
Set-Location 'J:\TZCQ_H5_WebGame\tools'
& $node cdp.js eval 'sessionStorage.clear(); location.replace("/")'
& $node cdp.js sleep 4000
& $node cdp.js eval 'var a=document.querySelectorAll("input");a[0].value="probe8888";a[1].value="abc12345";a[0].dispatchEvent(new Event("input",{bubbles:true}));a[1].dispatchEvent(new Event("input",{bubbles:true}));document.querySelector("button").click();"ok"'
& $node cdp.js sleep 8000
& $node cdp.js eval 'location.href'
& $node cdp.js shot 'J:\TZCQ_H5_WebGame\output\_sh-relogin.png'
