// 打开排行榜 -> 点「攻击」页签，抓 console/异常/WS 帧。
// 用法：node _rk2.js <outPrefix>
const fs = require('fs');
const CDP = 'http://127.0.0.1:9333';
const sleep = ms => new Promise(r => setTimeout(r, ms));

(async () => {
  const out = process.argv[2] || 'J:/TZCQ_H5_WebGame/output/_rk2';
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /127\.0\.0\.1:18082/.test(t.url));
  if (!page) throw new Error('没有游戏页面目标');
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  const logs = [];
  const frames = [];
  ws.addEventListener('message', ev => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id)(m.result); pending.delete(m.id); return; }
    if (m.method === 'Runtime.consoleAPICalled') {
      logs.push('CONSOLE ' + m.params.type + ' ' + m.params.args.map(a => a.value !== undefined ? a.value : (a.description || a.type)).join(' ').slice(0, 400));
    }
    if (m.method === 'Runtime.exceptionThrown') {
      const d = m.params.exceptionDetails;
      logs.push('EXC ' + (d.text || '') + ' | ' + ((d.exception && (d.exception.description || d.exception.value)) || '').slice(0, 600));
    }
    if (m.method === 'Network.webSocketFrameSent') {
      const b = Buffer.from(m.params.response.payloadData || '', 'base64');
      frames.push('>> ' + b.length + 'B ' + b.toString('hex').slice(0, 240));
    }
    if (m.method === 'Network.webSocketFrameReceived') {
      const b = Buffer.from(m.params.response.payloadData || '', 'base64');
      frames.push('<< ' + b.length + 'B ' + b.toString('hex').slice(0, 240));
    }
  });
  await new Promise(r => ws.addEventListener('open', r));
  const send = (method, params) => new Promise(resolve => { const mid = ++id; pending.set(mid, resolve); ws.send(JSON.stringify({ id: mid, method, params: params || {} })); });
  const evalJs = async expr => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    return r.exceptionDetails ? 'ERR ' + JSON.stringify(r.exceptionDetails.exception && r.exceptionDetails.exception.description || r.exceptionDetails.text) : r.result.value;
  };
  const click = async (x, y) => {
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', clickCount: 1, buttons: 1 });
    await sleep(120);
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x, y, button: 'left', clickCount: 1, buttons: 0 });
  };
  const shot = async name => {
    const s = await send('Page.captureScreenshot', { format: 'png' });
    fs.writeFileSync(name, Buffer.from(s.data, 'base64'));
  };

  await send('Page.enable');
  await send('Runtime.enable');
  await send('Network.enable');
  await sleep(300);

  // 关掉可能存在的弹窗
  await click(1070, 283);
  await sleep(600);
  await click(862, 282);
  await sleep(600);

  const pos = await evalJs(`(function(){
    var stage = egret.MainContext.instance.stage;
    var found = null;
    (function walk(n, d){
      if (!n || d > 20 || found) return;
      if (n.id === 12 && n.width <= 70 && n.height <= 70) { found = n; return; }
      var c = n.$children || [];
      for (var i = 0; i < c.length && !found; i++) walk(c[i], d + 1);
    })(stage, 0);
    if (!found) return 'none';
    var p = found.localToGlobal(found.width / 2, found.height / 2);
    return JSON.stringify({ x: Math.round(p.x), y: Math.round(p.y) });
  })()`);
  console.log('rank button', pos);
  const p = JSON.parse(pos);
  await click(p.x, p.y);
  await sleep(1800);
  await shot(out + '-1-open.png');

  // 面板打开后，把右侧页签的实际坐标读出来
  const tabs = await evalJs(`(function(){
    var stage = egret.MainContext.instance.stage;
    var hits = [];
    (function walk(n, d){
      if (!n || d > 24) return;
      var label = null;
      try { label = n.text; } catch (e) { label = null; }
      if (typeof label === 'string' && ['等级','攻击','魔法','道术','火龙之心'].indexOf(label) >= 0) {
        var g = n.localToGlobal(0, 0);
        hits.push({ t: label, x: Math.round(g.x + n.width / 2), y: Math.round(g.y + n.height / 2) });
      }
      var c = n.$children || [];
      for (var i = 0; i < c.length; i++) walk(c[i], d + 1);
    })(stage, 0);
    return JSON.stringify(hits);
  })()`);
  console.log('tabs', tabs);

  const list2 = JSON.parse(tabs || '[]');
  for (const t of list2) {
    logs.length = 0; frames.length = 0;
    await click(t.x, t.y);
    await sleep(2200);
    await shot(`${out}-2-${t.t}.png`);
    console.log(`=== tab ${t.t} (${t.x},${t.y})`);
    for (const f of frames.slice(0, 6)) console.log('  ' + f);
    for (const l of logs.slice(0, 8)) console.log('  ' + l);
  }
  ws.close();
})().catch(e => { console.error('FAIL', e.message); process.exit(1); });
