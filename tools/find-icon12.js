// 找到 id=12 的图标节点，打印其父容器、坐标、尺寸与贴图来源。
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
    var hits = [];
    (function walk(n, d, parent){
      if (!n || d > 16) return;
      var iid = null; try { iid = n.id; } catch(e){}
      if (iid === 12) {
        var p=null; try { p=n.localToGlobal(0,0); } catch(e){}
        hits.push({x:p&&Math.round(p.x), y:p&&Math.round(p.y), w:n.width, h:n.height,
          visible:n.visible, parent: parent && (parent.constructor && parent.constructor.name),
          parentName: parent && parent.name, parentId: parent && parent.id,
          text: (function(){ try { return n.text===undefined?null:String(n.text); } catch(e){ return null; } })()});
      }
      var kids = n.$children || [];
      for (var i=0;i<kids.length;i++) walk(kids[i], d+1, n);
    })(stage, 0, null);
    return JSON.stringify(hits);
  })()`;
  const r = await send('Runtime.evaluate', { expression: expr, returnByValue: true, awaitPromise: true });
  console.log(r.exceptionDetails ? 'ERR ' + JSON.stringify(r.exceptionDetails) : r.result.value);
  ws.close();
})();
