// 安装未处理 Promise 拒绝的堆栈捕获，然后重载页面，最后打印堆栈。
const CDP = 'http://127.0.0.1:9333';
(async () => {
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /18082/.test(t.url));
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise(r => ws.addEventListener('open', r));
  let id = 0;
  const pending = new Map();
  ws.addEventListener('message', e => {
    const d = JSON.parse(e.data);
    if (d.id && pending.has(d.id)) { pending.get(d.id)(d.result); pending.delete(d.id); }
  });
  const send = (m, p) => new Promise(r => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method: m, params: p || {} })); });
  const hook = `
    window.__rejStack = [];
    window.addEventListener('unhandledrejection', function (e) {
      try {
        var r = e.reason;
        window.__rejStack.push({ at: Date.now(), msg: r && r.message, stack: r && r.stack });
      } catch (err) {}
    }, true);
  `;
  await send('Page.enable');
  await send('Page.addScriptToEvaluateOnNewDocument', { source: hook });
  await send('Page.reload');
  await new Promise(r => setTimeout(r, 28000));
  const r = await send('Runtime.evaluate', { expression: 'JSON.stringify(window.__rejStack||[])', returnByValue: true });
  console.log(r.result.value);
  ws.close();
})();
