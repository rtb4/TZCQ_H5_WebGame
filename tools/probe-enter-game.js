// 复用正在运行的无头 Edge：点「进入游戏」→ 等主界面 → 复查 Grp9 图标 id 并截图。
const fs = require('fs');

const CDP = 'http://127.0.0.1:9333';
const outPng = process.argv[2] || 'mainui.png';
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function main() {
  const list = await (await fetch(CDP + '/json/list')).json();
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

  const size = await evaluate('JSON.stringify({w:innerWidth,h:innerHeight})');
  console.log('VIEW', size);

  // 点右下角「进入游戏」
  const x = Number(process.env.CLICK_X || 660);
  const y = Number(process.env.CLICK_Y || 405);
  for (const type of ['mousePressed', 'mouseReleased']) {
    await send('Input.dispatchMouseEvent', { type, x, y, button: 'left', clickCount: 1, buttons: type === 'mousePressed' ? 1 : 0 });
    await sleep(120);
  }
  await sleep(20000);

  const state = await evaluate(`(function(){
    function findGrp9(node, d){ if(!node||d>14) return null; var g=null; try{g=node.Grp9;}catch(e){} if(g&&g.$children) return g; var k=node.$children||[]; for(var i=0;i<k.length;i++){var h=findGrp9(k[i],d+1); if(h) return h;} return null; }
    var stage = window.egret && egret.MainContext && egret.MainContext.instance && egret.MainContext.instance.stage;
    var grp = stage ? findGrp9(stage,0) : null;
    var ids = grp ? grp.$children.map(function(c){return c && c.id;}) : null;
    var view = window.getView && window.getView('PCMainUiWin');
    return JSON.stringify({mainUi:!!view, grp9:!!grp, ids:ids});
  })()`);
  console.log('STATE', state);

  const shot = await send('Page.captureScreenshot', { format: 'png' });
  fs.writeFileSync(outPng, Buffer.from(shot.data, 'base64'));
  console.log('SHOT', outPng);
  ws.close();
}

main().catch(e => { console.error('FAIL', e.message); process.exit(1); });
