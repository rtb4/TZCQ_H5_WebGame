// 打印主界面底排 Grp9 里每个按钮的 id、全局坐标、尺寸和贴图来源。
const CDP = 'http://127.0.0.1:9333';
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
  const expr = `(function(){
    var stage = window.egret && window.egret.MainContext && window.egret.MainContext.instance && window.egret.MainContext.instance.stage;
    if (!stage) return 'no stage';
    var groups = [];
    (function walk(n, d){
      if (!n || d > 14) return;
      var g = null; try { g = n.Grp9; } catch(e){}
      if (g && g.$children && g.$children.length) groups.push(g);
      var kids = n.$children || [];
      for (var i=0;i<kids.length;i++) walk(kids[i], d+1);
    })(stage, 0);
    function info(c){
      var p=null; try { p=c.localToGlobal(0,0); } catch(e){}
      var src=null; try { src=c.source; } catch(e){}
      return {id:c.id, cls:c.constructor && c.constructor.name, x:p&&Math.round(p.x), y:p&&Math.round(p.y), w:c.width, h:c.height, src:src};
    }
    return JSON.stringify(groups.map(function(g){
      var p=null; try { p=g.localToGlobal(0,0); } catch(e){}
      return {at:[p&&Math.round(p.x),p&&Math.round(p.y)], n:g.$children.length, kids:g.$children.map(info)};
    }));
  })()`;
  const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
  console.log(r.exceptionDetails ? 'ERR ' + JSON.stringify(r.exceptionDetails) : r.result.value);
  ws.close();
})();
