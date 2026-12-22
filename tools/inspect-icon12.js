// 深挖 id=12 节点的结构：自身子节点、父容器子节点概况、贴图来源。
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
    var stage = egret.MainContext.instance.stage;
    var target = null, parent = null;
    (function walk(n, d, p){
      if (!n || d > 16) return;
      var iid = null; try { iid = n.id; } catch(e){}
      if (iid === 12 && !target) { target = n; parent = p; return; }
      var kids = n.$children || [];
      for (var i=0;i<kids.length;i++) walk(kids[i], d+1, n);
    })(stage, 0, null);
    if (!target) return 'none';
    function desc(n){
      var s = null; try { s = n.source; } catch(e){}
      return {id:n.id, cls:n.constructor && n.constructor.name, x:Math.round(n.x), y:Math.round(n.y), w:n.width, h:n.height, visible:n.visible, src:(s||'').toString().slice(-40)};
    }
    var kids = (target.$children||[]).map(desc);
    var sibs = parent && parent.$children ? parent.$children.map(desc).slice(0,30) : [];
    return JSON.stringify({self:desc(target), kids:kids, parentInfo:parent?{cls:parent.constructor&&parent.constructor.name, n:(parent.$children||[]).length}:null, sibs:sibs});
  })()`;
  const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true });
  console.log(r.exceptionDetails ? 'ERR ' + JSON.stringify(r.exceptionDetails) : r.result.value);
  ws.close();
})();
