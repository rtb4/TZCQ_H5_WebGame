// 用探针账号登录本地服并进入游戏，供活动页签实测。账号不存在时服务端会自动注册。
const fs = require('fs');

const CDP = 'http://127.0.0.1:9333';
const GAME = 'http://127.0.0.1:18082';
const account = process.env.PROBE_ACCOUNT || 'probe8888';
const password = process.env.PROBE_PASSWORD || 'abc12345';
const outPng = process.argv[2] || 'login.png';

const sleep = ms => new Promise(r => setTimeout(r, ms));

async function main() {
  const list = await (await fetch(CDP + '/json/list')).json();
  const page = list.find(t => t.type === 'page' && /127\.0\.0\.1:18082/.test(t.url));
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
  const evaluate = async expr => {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    return r.exceptionDetails ? { error: r.exceptionDetails.text } : r.result.value;
  };
  await send('Page.enable');
  await send('Runtime.enable');

  await send('Page.navigate', { url: GAME + '/' });
  await sleep(2500);
  const filled = await evaluate(`(function(){
    var a=document.getElementById('account'), p=document.getElementById('password');
    if(!a||!p) return 'no form';
    a.value=${JSON.stringify(account)}; p.value=${JSON.stringify(password)};
    document.getElementById('login-form').dispatchEvent(new Event('submit',{cancelable:true,bubbles:true}));
    return 'submitted';
  })()`);
  console.log('LOGIN', filled);
  await sleep(8000);
  console.log('URL', await evaluate('location.href'));

  // 等主界面
  for (let i = 0; i < 40; i++) {
    const ready = await evaluate(`!!(window.getView && window.getView('PCMainUiWin'))`);
    if (ready === true) break;
    await sleep(1500);
  }
  console.log('MAINUI', await evaluate(`!!(window.getView && window.getView('PCMainUiWin'))`));
  const shot = await send('Page.captureScreenshot', { format: 'png' });
  fs.writeFileSync(outPng, Buffer.from(shot.data, 'base64'));
  console.log('SHOT', outPng);
  ws.close();
}

main().catch(e => { console.error('FAIL', e.message); process.exit(1); });
