// 找出主界面上显示「榜 / 排行榜」的节点，打印其 id、层级、位置与配置来源。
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
    var found = [];
    function textOf(n){ try { if (n.text !== undefined && n.text !== null) return String(n.text); } catch(e){} return null; }
    (function walk(n, d, path){
      if (!n || d > 16) return;
      var t = textOf(n);
      if (t && /榜/.test(t)) {
        var g = null; try { g = n.localToGlobal(0,0); } catch(e){}
        found.push({text:t, id:n.id, name:n.name, depth:d, path:path, x:g&&Math.round(g.x), y:g&&Math.round(g.y), w:n.width, h:n.height});
      }
      var kids = n.$children || [];
      for (var i=0;i<kids.length;i++) walk(kids[i], d+1, path + '/' + (kids[i] && (kids[i].id!==undefined?kids[i].id:kids[i].name)));
    })(stage, 0, '');
    var conf = window.iConf && window.iConf.MainIconConf;
    var rows = [];
    if (conf) for (var k in conf) { var r = conf[k]; if (r && (r.sysId === 3 || /rank/i.test(String(r.pc_icon||'')) || /rank/i.test(String(r.icon||'')))) rows.push({key:k, sysId:r.sysId, icon:r.icon, pc_icon:r.pc_icon, hidden:r.hidden, pos:r.pos, pc_pos:r.pc_pos, name:r.name}); }
    return JSON.stringify({found: found.slice(0,20), confRows: rows});
  })()`;
  const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
  console.log(r.exceptionDetails ? 'ERR ' + JSON.stringify(r.exceptionDetails) : r.result.value);
  ws.close();
})();
