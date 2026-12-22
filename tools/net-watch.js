// 打开 Network 抓包，重载后统计失败/挂起的请求。
const CDP = 'http://127.0.0.1:9333';
(async () => {
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /18082/.test(t.url));
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise(r => ws.addEventListener('open', r));
  let id = 0;
  const pending = new Map();
  const reqs = new Map();
  ws.addEventListener('message', e => {
    const d = JSON.parse(e.data);
    if (d.id && pending.has(d.id)) { pending.get(d.id)(d.result); pending.delete(d.id); return; }
    if (d.method === 'Network.requestWillBeSent') reqs.set(d.params.requestId, { url: d.params.request.url, status: null, done: false, type: d.params.type });
    if (d.method === 'Network.responseReceived') { const r = reqs.get(d.params.requestId); if (r) { r.status = d.params.response.status; r.mime = d.params.response.mimeType; } }
    if (d.method === 'Network.loadingFinished') { const r = reqs.get(d.params.requestId); if (r) r.done = true; }
    if (d.method === 'Network.loadingFailed') { const r = reqs.get(d.params.requestId); if (r) { r.done = true; r.err = d.params.errorText; } }
  });
  const send = (m, p) => new Promise(r => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method: m, params: p || {} })); });
  await send('Network.enable');
  await send('Page.reload');
  await new Promise(r => setTimeout(r, 40000));
  const bad = [...reqs.values()].filter(r => r.status >= 400 || r.err || !r.done);
  console.log('TOTAL', reqs.size, 'BAD', bad.length);
  for (const r of bad.slice(0, 40)) console.log(r.err || '', r.status, r.url.slice(-100));
  ws.close();
})();
