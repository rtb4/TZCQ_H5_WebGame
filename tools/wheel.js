(async function(){
  const ws=new WebSocket((await (await fetch('http://127.0.0.1:9333/json/list')).json()).find(t=>t.type==='page'&&/18082/.test(t.url)).webSocketDebuggerUrl);
  await new Promise(r=>ws.addEventListener('open',r));
  let id=0; const send=(m,p)=>new Promise(r=>{const i=++id; ws.addEventListener('message',function h(e){const d=JSON.parse(e.data); if(d.id===i){ws.removeEventListener('message',h); r(d.result);}}); ws.send(JSON.stringify({id:i,method:m,params:p||{}}));});
  for(let k=0;k<6;k++){ await send('Input.dispatchMouseEvent',{type:'mouseWheel',x:1180,y:400,deltaX:0,deltaY:400}); await new Promise(r=>setTimeout(r,250)); }
  ws.close(); console.log('wheeled');
})()
