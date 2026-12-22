// 复用正在运行的 Edge：在页面里执行任意表达式或截图。用法：
//   node cdp.js eval "<表达式>"
//   node cdp.js shot <out.png>
//   node cdp.js click <x> <y>
const fs = require('fs');

const CDP = 'http://127.0.0.1:9333';
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function connect() {
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /^https?:\/\/127\.0\.0\.1:18082/.test(t.url));
  if (!page) throw new Error('没有游戏页面目标');
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  let id = 0;
  const pending = new Map();
  ws.addEventListener('message', ev => {
    const msg = JSON.parse(ev.data);
    if (msg.id && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      msg.error ? reject(new Error(JSON.stringify(msg.error))) : resolve(msg.result);
    }
  });
  await new Promise((res, rej) => { ws.addEventListener('open', res); ws.addEventListener('error', rej); });
  const send = (method, params) => new Promise((resolve, reject) => {
    const mid = ++id;
    pending.set(mid, { resolve, reject });
    ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
  });
  await send('Page.enable');
  await send('Runtime.enable');
  return { ws, send };
}

async function main() {
  const [cmd, a, b] = process.argv.slice(2);
  const { ws, send } = await connect();
  const evaluate = async expr => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    return r.exceptionDetails ? { error: r.exceptionDetails.text, detail: r.exceptionDetails.exception && r.exceptionDetails.exception.description } : r.result.value;
  };
  if (cmd === 'eval') {
    const out = await evaluate(a);
    console.log(typeof out === 'string' ? out : JSON.stringify(out));
  } else if (cmd === 'shot') {
    const shot = await send('Page.captureScreenshot', { format: 'png' });
    fs.writeFileSync(a || 'shot.png', Buffer.from(shot.data, 'base64'));
    console.log('SHOT', a);
  } else if (cmd === 'click') {
    const x = Number(a), y = Number(b);
    for (const type of ['mousePressed', 'mouseReleased']) {
      await send('Input.dispatchMouseEvent', { type, x, y, button: 'left', clickCount: 1, buttons: type === 'mousePressed' ? 1 : 0 });
      await sleep(120);
    }
    console.log('CLICK', x, y);
  } else if (cmd === 'sleep') {
    await sleep(Number(a) || 1000);
    console.log('SLEPT', a);
  } else {
    throw new Error('未知命令 ' + cmd);
  }
  ws.close();
}

main().catch(e => { console.error('FAIL', e.message); process.exit(1); });
