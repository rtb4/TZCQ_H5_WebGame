// 抓 WebSocket 收发帧：按顺序点击几个坐标，把点击前后 1.5 秒内的帧打成十六进制。
// 用法：node _ws-sniff.js "<x,y;x,y;...>"
const CDP = 'http://127.0.0.1:9333';
const sleep = ms => new Promise(r => setTimeout(r, ms));

(async () => {
  const steps = (process.argv[2] || '').split(';').filter(Boolean).map(s => s.split(',').map(Number));
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /^https?:\/\/127\.0\.0\.1:18082/.test(t.url));
  if (!page) throw new Error('没有游戏页面目标');
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const frames = [];
  ws.addEventListener('message', ev => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id)(m.result); pending.delete(m.id); return; }
    if (m.method === 'Network.webSocketFrameSent' || m.method === 'Network.webSocketFrameReceived') {
      const dir = m.method.endsWith('Sent') ? '>>' : '<<';
      const buf = Buffer.from(m.params.response.payloadData || '', 'base64');
      frames.push({ dir, hex: buf.toString('hex'), len: buf.length });
    }
  });
  await new Promise(r => ws.addEventListener('open', r));
  const send = (method, params) => new Promise(resolve => { const mid = ++id; pending.set(mid, resolve); ws.send(JSON.stringify({ id: mid, method, params: params || {} })); });
  await send('Network.enable');
  await sleep(500);

  let mark = 0;
  for (const [x, y] of steps) {
    mark = frames.length;
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', clickCount: 1, buttons: 1 });
    await sleep(120);
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y, button: 'left', clickCount: 1, buttons: 0 });
    await sleep(1500);
    console.log(`--- click ${x},${y} -> ${frames.length - mark} frame(s)`);
    for (const f of frames.slice(mark)) console.log(`${f.dir} ${f.len}B ${f.hex.slice(0, 300)}`);
  }
  ws.close();
})().catch(e => { console.error('FAIL', e.message); process.exit(1); });
