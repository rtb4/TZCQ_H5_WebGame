// 无头 Edge + CDP 探针：登录探针账号、进入 /game、读取主界面配置与图标状态并截图。
// 只用于本地自测，不参与线上逻辑。
const fs = require('fs');

const CDP = 'http://127.0.0.1:9333';
const GAME = 'http://127.0.0.1:18082';
const loginPayload = process.env.PROBE_LOGIN || '';
const outPng = process.argv[2] || 'probe.png';

function sleep(ms) { return new Promise(r => setTimeout(r, ms)); }

async function main() {
  let list = [];
  for (let i = 0; i < 30; i++) {
    try {
      list = await (await fetch(CDP + '/json/list')).json();
      if (list.length) break;
    } catch (e) { /* 等浏览器起来 */ }
    await sleep(500);
  }
  const page = list.find(t => t.type === 'page');
  if (!page) throw new Error('没有可用页面目标');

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

  function send(method, params) {
    const mid = ++id;
    return new Promise((resolve, reject) => {
      pending.set(mid, { resolve, reject });
      ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
    });
  }

  async function evaluate(expr) {
    const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
    if (r.exceptionDetails) return { error: r.exceptionDetails.text };
    return r.result.value;
  }

  await send('Page.enable');
  await send('Runtime.enable');

  await send('Page.navigate', { url: GAME + '/' });
  await sleep(4000);
  await evaluate(`sessionStorage.setItem('webgame.login', JSON.stringify(${loginPayload})); 'ok'`);
  await send('Page.navigate', { url: GAME + '/game' });
  await sleep(45000);

  const snapshot = `(function(){var c=window.iConf&&window.iConf.MainIconConf;var r=c&&c[12];return JSON.stringify({hasConf:!!c,keys:c?Object.keys(c).length:0,row:r?{pc_pos:r.pc_pos,pc_sort:r.pc_sort,pos:r.pos,hidden:r.hidden,sysId:r.sysId}:null,frozenConf:!!(c&&Object.isFrozen(c)),frozenRow:!!(r&&Object.isFrozen(r)),hasEgret:!!window.egret,hasRuleCls:!!window.IconBaseRule,hasView:!!(window.getView&&window.getView('PCMainUiWin'))});})()`;
  const state = await evaluate(snapshot);
  console.log('STATE', state);

  const shot = await send('Page.captureScreenshot', { format: 'png' });
  fs.writeFileSync(outPng, Buffer.from(shot.data, 'base64'));
  console.log('SHOT', outPng);
  ws.close();
}

main().catch(e => { console.error('FAIL', e.message); process.exit(1); });
