// 在指定坐标滚动鼠标滚轮，用于翻动活动大厅右侧分类列表。
const CDP = 'http://127.0.0.1:9333';
const x = Number(process.argv[2] || 1180);
const y = Number(process.argv[3] || 500);
const dy = Number(process.argv[4] || -400);
const times = Number(process.argv[5] || 3);
(async () => {
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /18082/.test(t.url));
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise(r => ws.addEventListener('open', r));
  let id = 0;
  const send = (m, p) => new Promise(r => {
    const i = ++id;
    const h = e => { const d = JSON.parse(e.data); if (d.id === i) { ws.removeEventListener('message', h); r(d.result); } };
    ws.addEventListener('message', h);
    ws.send(JSON.stringify({ id: i, method: m, params: p || {} }));
  });
  await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y });
  for (let i = 0; i < times; i++) {
    await send('Input.dispatchMouseEvent', { type: 'mouseWheel', x, y, deltaX: 0, deltaY: dy });
    await new Promise(r => setTimeout(r, 300));
  }
  console.log('WHEELED', x, y, dy, times);
  ws.close();
})();
