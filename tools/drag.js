// 拖动滚动：按下-移动-松开，用于 egret 列表翻页。
const CDP = 'http://127.0.0.1:9333';
const x = Number(process.argv[2]); const y1 = Number(process.argv[3]); const y2 = Number(process.argv[4]);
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
  await send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y: y1, button: 'left', clickCount: 1 });
  const steps = 12;
  for (let i = 1; i <= steps; i++) {
    const y = y1 + (y2 - y1) * i / steps;
    await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y, button: 'left', buttons: 1 });
    await new Promise(r => setTimeout(r, 40));
  }
  await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y: y2, button: 'left', clickCount: 1 });
  console.log('DRAGGED', x, y1, '->', y2);
  ws.close();
})();
