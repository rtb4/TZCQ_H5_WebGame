// 连上页面，打开 Runtime/Log，抓控制台异常与堆栈（可选先 reload）。
const CDP = 'http://127.0.0.1:9333';
const reload = process.argv.includes('--reload');
const waitMs = Number(process.argv.find(a => /^--wait=/.test(a))?.split('=')[1] || 25000);
(async () => {
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /18082/.test(t.url));
  if (!page) { console.log('NO PAGE'); return; }
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise(r => ws.addEventListener('open', r));
  let id = 0;
  const send = (m, p) => ws.send(JSON.stringify({ id: ++id, method: m, params: p || {} }));
  ws.addEventListener('message', e => {
    const d = JSON.parse(e.data);
    if (d.method === 'Runtime.exceptionThrown') {
      const ex = d.params.exceptionDetails;
      console.log('EXC', (ex.exception && (ex.exception.description || ex.exception.value)) || ex.text);
      if (ex.stackTrace) console.log('  at', ex.stackTrace.callFrames.slice(0, 6).map(f => `${f.functionName || '?'}@${f.url.split('/').pop()}:${f.lineNumber + 1}:${f.columnNumber}`).join(' | '));
    }
    if (d.method === 'Runtime.consoleAPICalled') {
      const args = d.params.args.map(a => a.value !== undefined ? String(a.value).slice(0, 300) : (a.description || a.type)).join(' ');
      if (/error|warn/i.test(d.params.type)) console.log('CONSOLE', d.params.type, args);
    }
    if (d.method === 'Log.entryAdded' && d.params.entry.level === 'error') {
      console.log('LOG', d.params.entry.text.slice(0, 300));
    }
  });
  send('Runtime.enable'); send('Log.enable'); send('Page.enable');
  if (reload) send('Page.reload');
  await new Promise(r => setTimeout(r, waitMs));
  console.log('DONE');
  ws.close();
})();
