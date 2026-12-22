// 一条龙：登录 -> 进游戏 -> 打开排行榜 -> 逐个页签点击，同时记录 WebSocket 收发帧。
// 用法：node _rank-probe.js <account> <password> <outPrefix>
const fs = require('fs');
const CDP = 'http://127.0.0.1:9333';
const sleep = ms => new Promise(r => setTimeout(r, ms));

(async () => {
  const account = process.argv[2] || 'probe8888';
  const password = process.argv[3] || 'abc12345';
  const out = process.argv[4] || 'J:/TZCQ_H5_WebGame/output/_rp';

  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /127\.0\.0\.1:18082/.test(t.url));
  if (!page) throw new Error('没有游戏页面目标');
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  let frames = [];
  ws.addEventListener('message', ev => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) { pending.get(m.id)(m.result); pending.delete(m.id); return; }
    if (m.method === 'Network.webSocketFrameSent' || m.method === 'Network.webSocketFrameReceived') {
      const buf = Buffer.from(m.params.response.payloadData || '', 'base64');
      frames.push({ dir: m.method.endsWith('Sent') ? '>>' : '<<', hex: buf.toString('hex'), len: buf.length });
    }
  });
  await new Promise(r => ws.addEventListener('open', r));
  const send = (method, params) => new Promise(resolve => { const mid = ++id; pending.set(mid, resolve); ws.send(JSON.stringify({ id: mid, method, params: params || {} })); });
  const evalJs = async expr => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    return r.exceptionDetails ? 'ERR ' + JSON.stringify(r.exceptionDetails.text) : r.result.value;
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

  console.log('nav', await evalJs('location.replace("http://127.0.0.1:18082/"); "go"'));
  await sleep(5000);
  await evalJs('try{sessionStorage.clear()}catch(e){}; "cleared"');
  console.log('login', await evalJs(
    'var inp=document.querySelectorAll("input");' +
    'inp[0].value="' + account + '";inp[1].value="' + password + '";' +
    'inp[0].dispatchEvent(new Event("input",{bubbles:true}));inp[1].dispatchEvent(new Event("input",{bubbles:true}));' +
    'document.querySelector("button").click();"clicked"'));
  await sleep(9000);
  await click(1040, 605);
  await sleep(26000);
  await shot(out + '-0-hud.png');

  frames = [];
  await click(165, 616);
  await sleep(2000);
  await shot(out + '-1-rank-level.png');
  console.log('--- open rank', frames.length, 'frames');
  for (const f of frames.slice(-8)) console.log(f.dir, f.len + 'B', f.hex.slice(0, 200));

  const tabs = [[1128, 252, 'atk'], [1128, 315, 'magic'], [1128, 378, 'daoshu'], [1128, 441, 'boundary'], [1128, 190, 'level']];
  for (const [x, y, tag] of tabs) {
    frames = [];
    await click(x, y);
    await sleep(2200);
    await shot(`${out}-2-${tag}.png`);
    console.log(`--- tab ${tag}`, frames.length, 'frames');
    for (const f of frames) console.log(f.dir, f.len + 'B', f.hex.slice(0, 240));
  }
  ws.close();
})().catch(e => { console.error('FAIL', e.message); process.exit(1); });
