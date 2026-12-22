// 打印页面全部网络请求（URL、状态、MIME、耗时），可选重载。
const CDP = 'http://127.0.0.1:9333';
const reload = process.argv.includes('--reload');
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
    if (d.method === 'Network.requestWillBeSent') reqs.set(d.params.requestId, { url: d.params.request.url, status: 0, done: false });
    if (d.method === 'Network.responseReceived') { const r = reqs.get(d.params.requestId); if (r) { r.status = d.params.response.status; r.mime = d.params.response.mimeType; } }
    if (d.method === 'Network.loadingFinished') { const r = reqs.get(d.params.requestId); if (r) { r.done = true; r.size = d.params.encodedDataLength; } }
    if (d.method === 'Network.loadingFailed') { const r = reqs.get(d.params.requestId); if (r) { r.done = true; r.err = d.params.errorText; } }
  });
  const send = (m, p) => new Promise(r => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method: m, params: p || {} })); });
  await send('Network.enable');
  await send('Page.reload');
  await new Promise(r => setTimeout(r, 45000));
  for (const r of [...reqs.values()]) console.log(r.err || r.status, r.size || '', r.url.replace('http://127.0.0.1:18082', '').slice(0, 110));
  ws.close();
})();
