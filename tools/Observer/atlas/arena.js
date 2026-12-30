'use strict';
const $=s=>document.getElementById(s),txt=(s,x)=>$(s).textContent=x;
const node=(tag,name='',value='')=>{
 const el=document.createElement(tag);
 if(name)el.className=name;
 el.textContent=value;
 return el;
};
const col=['#6ff6de','#ff9576','#bcb2ff','#ffdc75'],fill=['#117663','#b44026','#6244bf','#a26906'];
const id=s=>s<0?'身份待核':'E'+s;
const fmt=n=>n==null?'–':Number(n).toLocaleString('zh-CN',{maximumFractionDigits:1});
const short=n=>n>=1e8?(n/1e8).toFixed(2)+'亿':n>=1e4?(n/1e4).toFixed(2)+'万':fmt(n);
const clock=x=>new Date(x).toLocaleTimeString('zh-CN',{hourCycle:'h23'});
const revision=document.querySelector('meta[name="atlas-revision"]').content;
const asset=path=>path+'?v='+revision;
const era=['新石器时代','远古时代','古典时代','中世纪','近代早期','工业时代','当代'];
const names={
 Arctic:'极地',Temperate:'温带',Taiga:'针叶林带',Grassland:'草地',Tropical:'热带',Savanna:'稀树草原',
 Mediterranean:'地中海气候',Badlands:'恶地',Desert:'沙漠',Ocean:'深海',CoastalWater:'近海',
 Sterile:'荒地',StoneField:'石地',RockyField:'岩地',DryGrass:'干草地',WoodLand:'林地',
 Prairie:'草原',Mountain:'山地',Forest:'森林',Lake:'湖泊',MountainSnow:'雪山'
};
const translated=(s,fallback)=>Object.hasOwn(names,s)?names[s]:fallback;
const playable=x=>Number.isInteger(x)&&x>=0&&x<4;
const owner=s=>s==null?'归属待核':s===-1?'无主领土':playable(s)?id(s)+' 控制':'其他势力控制';
const coordinate=t=>t>=0?'('+t%world.w+', '+Math.floor(t/world.w)+')':'位置未知';
const place=m=>m.capital?'首都':m.city?'城市':'前哨站';
let data=null,world=null,mode='geo',selection=-1,tab='army',drag=null,scale=1,pan={x:0,y:0},geometry,activeMap=null,showNames=true,borders=false,pending=false;
const map=$('map'),ctx=map.getContext('2d'),h=Math.sqrt(.75),R=1/Math.sqrt(3);
const clamp=(x,a,b)=>Math.min(Math.max(x,a),b);
function xy(i){const r=Math.floor(i/world.w);return [i%world.w+((r&1)^world.stagger)*.5+.5,(world.h-1-r)*h+R]}
const point=t=>{const [x,y]=xy(t);return [geometry.x+x*geometry.k,geometry.y+y*geometry.k]};
const pathHex=(c,x,y,k)=>{for(let a=0;a<6;a++){const t=(a-.5)*Math.PI/3;const X=x+Math.cos(t)*R*k,Y=y+Math.sin(t)*R*k;a?c.lineTo(X,Y):c.moveTo(X,Y)}c.closePath()};
let zones=null,edges=null;
function buildZones(){
 const z={},lines=new Map(),seen=new Set();
 world.cells.forEach(([a,_,__,water,___,b,adj],i)=>{
   const [x,y]=xy(i);
   if(!z[a])z[a]={ground:new Path2D(),size:0};
   z[a].size++;pathHex(z[a].ground,x,y,1.008);
   for(const j of adj){
    const other=world.cells[j][0];if(other===a)continue;
    const key=Math.min(i,j)*world.cells.length+Math.max(i,j);
    if(seen.has(key))continue;
    seen.add(key);
    const [u,v]=xy(j),dy=v-y;
    let dx=u-x,shift=0;
    // Wrap only an actual neighbor edge from the survey. Draw both exposed ends.
    if(Math.abs(dx)>1.3){if(!world.wrap)continue;shift=Math.sign(dx)*world.w;dx-=shift}
    if(Math.abs(Math.hypot(dx,dy)-1)>.01)continue;
    const pair=Math.min(a,other)+','+Math.max(a,other);
    if(!lines.has(pair))lines.set(pair,{a,b:other,line:new Path2D()});
    const line=lines.get(pair).line,n=y+dy/2;
    function edge(m){line.moveTo(m-dy*R/2,n+dx*R/2);line.lineTo(m+dy*R/2,n-dx*R/2)}
    edge(x+dx/2);if(shift)edge(x+dx/2+shift);
   }
 });
 zones=z;edges=[...lines.values()];
}
function paintZones(d,geo){
 const k=geo.k;ctx.save();ctx.translate(geo.x,geo.y);ctx.scale(k,k);ctx.lineJoin='round';
 if(mode==='political'){ctx.fillStyle='#06182866';ctx.fillRect(0,0,world.w+.5,(world.h-1)*h+2*R)}
 for(const [n,p] of Object.entries(zones)){
  const owner=d.owners[n];
  if(playable(owner)){
    ctx.fillStyle=fill[owner]+(mode==='political'?'b8':owner===selection?'76':'46');ctx.fill(p.ground);
  }
 }
 // Re-evaluate ownership at every draw without caching any seat's current borders.
 for(const {a,b,line} of edges){
  const left=d.owners[a],right=d.owners[b];
  if(left==null||right==null)continue;
  if(left===right||(!playable(left)&&!playable(right))){
   if(!borders||world.regions[a]?.[1]&&world.regions[b]?.[1])continue;
   ctx.lineWidth=.75/k;ctx.strokeStyle=mode==='political'?'#f5e3b787':'#18233177';ctx.stroke(line);
   continue;
  }
  ctx.lineWidth=3.3/k;ctx.strokeStyle='#08151cb0';ctx.stroke(line);ctx.lineWidth=1.7/k;
  ctx.strokeStyle=playable(left)&&playable(right)?'#fff1c7':col[playable(left)?left:right];ctx.stroke(line);
 }
 ctx.restore();
}
let gridPaths=null;
function paintGrid(x,y,k){
 ctx.save();ctx.translate(x,y);ctx.scale(k,k);
 // Keep the surveyed coastline visible while the relief image is loading.
 if(!gridPaths){
  gridPaths=new Map();
  world.cells.forEach((cell,i)=>{
   const [u,v]=xy(i),color=cell[3]?'#184c70':cell[4]?'#62988b':'#789264';
   if(!gridPaths.has(color))gridPaths.set(color,new Path2D());
   pathHex(gridPaths.get(color),u,v,1.008);
  });
 }
 for(const [color,path] of gridPaths){ctx.fillStyle=color;ctx.fill(path)}
 ctx.restore();
}
function draw(){
 if(!data?.board)return;
 const w=map.clientWidth,H=map.clientHeight;if(!w||!H)return;
 const ratio=Math.min(window.devicePixelRatio||1,2);
 const iw=Math.round(w*ratio),ih=Math.round(H*ratio);
 if(map.width!==iw||map.height!==ih){map.width=iw;map.height=ih}
 ctx.setTransform(ratio,0,0,ratio,0,0);ctx.fillStyle='#092341';ctx.fillRect(0,0,w,H);
 if(!world){geometry=null;return}
 ctx.imageSmoothingEnabled=true;ctx.imageSmoothingQuality='high';
 const k=Math.min(w/(world.w+.5),H/((world.h-1)*h+2*R))*scale;
 const cw=k*(world.w+.5),ch=k*((world.h-1)*h+2*R);
 pan.x=clamp(pan.x,-Math.max(0,cw-w)/2,Math.max(0,cw-w)/2);pan.y=clamp(pan.y,-Math.max(0,ch-H)/2,Math.max(0,ch-H)/2);
 geometry={x:(w-cw)/2+pan.x,y:(H-ch)/2+pan.y,k};
 const {x,y}=geometry;
 if(!activeMap)paintGrid(x,y,k);else ctx.drawImage(activeMap,x,y,cw,ch);
 const d=data.details;if(!d)return;
 if(!zones)buildZones();paintZones(d,geometry);
 const compact=w<590;
 if(k>15&&borders&&showNames){ctx.save();ctx.font='600 12px Microsoft YaHei UI, sans-serif';ctx.textAlign='center';ctx.textBaseline='middle';
 for(const [i,[center,wet]] of Object.entries(world.regions)){
   if(wet||!Number.isInteger(center)||center<0||center>=world.cells.length||d.owners[i]!==-1||zones[i]?.size<22)continue;
   const caption='领土 '+i;const [a,b]=point(center);if(a<42||b<12||a>w-45||b>H-15)continue;
   ctx.lineWidth=3;ctx.strokeStyle='#f9f6d391';ctx.fillStyle='#1c281c';ctx.strokeText(caption,a,b);ctx.fillText(caption,a,b);
 }ctx.restore()}
 const boxes=[{x:12,y:6,w:48,h:78},{x:w-55,y:H-126,w:55,h:126}],markers=[],used={};
 for(const c of d.settlements){
  const [px,py]=point(c.t);markers.push({x:px,y:py,s:c.s,city:c.city,capital:c.capital,kind:'place',pop:c.pop,t:c.t});
 }
 for(const a of d.pieces){
  const [px,py]=point(a.t);
  if(px<-35||py<-35||px>w+35||py>H+35)continue;
  const key=a.s+'-'+a.t;
  if(used[key]){used[key].count++;used[key].units=used[key].units==null||a.units==null?null:used[key].units+a.units;continue}
  const q={x:px,y:py,s:a.s,kind:'army',units:a.units,count:1,t:a.t};used[key]=q;markers.push(q);
 }
 const blocked=(xx,yy,bw,bh)=>boxes.some(b=>xx<b.x+b.w+3&&xx+bw+3>b.x&&yy<b.y+b.h+3&&yy+bh+3>b.y);
 ctx.textBaseline='middle';ctx.textAlign='center';
 function tag(m){
  const {x,y,s,kind}=m,army=kind==='army';
  if(!showNames||x<0||y<0||x>w||y>H||selection>=0&&s!==selection&&scale>1.2)return;
  if(!army&&!m.city&&scale<1.4)return;
  const str=army?id(s)+'  ·  '+fmt(m.units):(m.capital?'★  ':'')+id(s)+' '+place(m);
  ctx.font=army?'bold '+(compact?11:12)+'px Consolas':'600 '+(compact?11:13)+'px Microsoft YaHei UI, sans-serif';
  const bw=Math.ceil(ctx.measureText(str).width)+(compact?12:16),bh=compact?18:23;
  const options=army?[[0,-23],[35,-26],[-35,-26],[45,0],[-45,0],[0,25],[47,25],[-47,25],[-12,-47],[20,46]]:[[0,25],[30,24],[-30,24],[0,-25],[20,49],[-18,-48]];
  for(const [dx,dy] of options){
   const left=Math.round(x+dx-bw/2),top=Math.round(y+dy-bh/2);
   if(left<2||top<1||left+bw>w-2||top+bh>H-2||blocked(left,top,bw,bh)||markers.some(q=>q.x>left-5&&q.x<left+bw+5&&q.y>top-5&&q.y<top+bh+5))continue;
   if(boxes.some(b=>[.15,.3,.45,.6,.75,.9].some(f=>{const u=x+f*dx,v=y+f*dy;return u>b.x-1&&u<b.x+b.w+1&&v>b.y-1&&v<b.y+b.h+1})))continue;
   boxes.push({x:left,y:top,w:bw,h:bh});
   ctx.beginPath();ctx.moveTo(x,y);ctx.lineTo(left+bw*.5,top+bh*.5);ctx.lineWidth=2.8;ctx.strokeStyle='#071421c9';ctx.stroke();
   ctx.lineWidth=1.25;ctx.strokeStyle=col[s];ctx.stroke();
   ctx.beginPath();ctx.roundRect(left+.5,top+.5,bw,bh,army?5:3);
   ctx.fillStyle=army?'#0c1a24f5':'#07111bec';ctx.shadowColor='#0009';ctx.shadowBlur=5;ctx.fill();ctx.shadowBlur=0;ctx.strokeStyle=col[s];ctx.lineWidth=1;ctx.stroke();
   ctx.fillStyle=army?col[s]:'#fff5da';ctx.fillText(str,left+bw*.5+.6,top+bh*.5+.8);break;
  }
 }
 markers.sort((a,b)=>Number(b.s===selection)-Number(a.s===selection)||Number(!!b.city)-Number(!!a.city)||Number(a.kind==='place')-Number(b.kind==='place'));
 for(const m of markers)tag(m);

 for(const {x,y,s,kind,city} of [...markers].reverse()){
  if(x<0||y<0||x>w||y>H)continue;
  ctx.save();ctx.translate(x,y);ctx.shadowColor='#09161f';ctx.shadowBlur=3;ctx.lineJoin='round';
  if(s===selection){ctx.strokeStyle='#fff9df';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(0,0,13,0,Math.PI*2);ctx.stroke()}
  ctx.beginPath();const r=compact?4:5.7;
  if(kind==='place'){ctx.arc(0,0,city?8:6,0,Math.PI*2);if(!city)ctx.setLineDash([3,2]);ctx.fillStyle=fill[s]}
  else{ctx.moveTo(0,-r-1);ctx.lineTo(r,0);ctx.lineTo(0,r+1);ctx.lineTo(-r,0);ctx.closePath();ctx.fillStyle=col[s]}
  ctx.lineWidth=4.5;ctx.strokeStyle='#101920';ctx.stroke();ctx.shadowBlur=0;ctx.fill();ctx.lineWidth=kind==='place'?2:1;ctx.strokeStyle=kind==='place'?col[s]:'#fcf1c6';ctx.stroke();
  if(city){ctx.fillStyle='#fff9d9';ctx.fillRect(-4,-2,2,5);ctx.fillRect(-1,-4,2,7);ctx.fillRect(2,-2,2,5)}
  ctx.restore();
 }
 for(const a of d.battles){if(a.t<0)continue;const [x,y]=point(a.t);ctx.save();ctx.translate(x,y);
   ctx.fillStyle='#9a3024';ctx.strokeStyle='#fff2cf';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(0,0,13,0,Math.PI*2);ctx.fill();ctx.stroke();ctx.fillStyle='#ffede1';ctx.font='bold 19px Segoe UI Symbol';ctx.fillText('⚔',0,0);ctx.restore()}
}
function zoom(f,mx=0,my=0){
 txt('legendNote','');
 const old=scale;scale=clamp(scale*f,1,16);pan.x=mx+(pan.x-mx)*scale/old;pan.y=my+(pan.y-my)*scale/old;
 if(scale===1)pan={x:0,y:0};draw();
}
function reset(){txt('legendNote','');scale=1;pan={x:0,y:0};selection=-1;draw();if(data)render()}
$('plus').onclick=()=>zoom(1.5);$('minus').onclick=()=>zoom(1/1.5);$('reset').onclick=reset;map.ondblclick=reset;
for(const b of ['geo','political'])$(b).onclick=()=>{mode=b;for(const a of ['geo','political'])$(a).setAttribute('aria-pressed',String(a===b));draw()};
$('labels').onclick=()=>{$('labels').setAttribute('aria-pressed',String(showNames=!showNames));draw()};
$('borders').onclick=()=>{$('borders').setAttribute('aria-pressed',String(borders=!borders));draw()};
async function fullscreen(){try{if(document.fullscreenElement)await document.exitFullscreen();else await $('atlas').requestFullscreen()}catch{txt('legendNote','当前窗口不支持全屏。')}}
$('expand').onclick=fullscreen;
document.addEventListener('keydown',e=>{if(e.ctrlKey||e.metaKey||e.altKey||e.repeat)return;if(e.key.toLowerCase()==='f')fullscreen();if(e.key==='+'||e.key==='=')zoom(1.5);if(e.key==='-')zoom(1/1.5);if(e.key==='0')reset()});
map.addEventListener('wheel',e=>{e.preventDefault();zoom(e.deltaY>0?.8:1.25,e.offsetX-map.clientWidth/2,e.offsetY-map.clientHeight/2)},{passive:false});
map.onpointerdown=e=>{txt('legendNote','');map.setPointerCapture(e.pointerId);drag=[e.clientX-pan.x,e.clientY-pan.y]};
map.onpointerup=map.onpointercancel=()=>drag=null;
map.onpointerleave=()=>txt('legendNote','');

map.onpointermove=e=>{
 if(drag){pan.x=e.clientX-drag[0];pan.y=e.clientY-drag[1];draw();return}
 if(!world||!geometry)return;
 const {x,y,k}=geometry;const c0=(e.offsetX-x)/k-.5,r0=world.h-1-((e.offsetY-y)/k-R)/h;
 let t=-1,best=Infinity;
 for(let r=Math.floor(r0);r<=Math.ceil(r0);r++){
   const c=Math.round(c0-((r&1)^world.stagger)*.5);if(c<0||r<0||r>=world.h||c>=world.w)continue;
   const d=(c0-c-((r&1)^world.stagger)*.5)**2+((r0-r)*h)**2;if(d<best){best=d;t=r*world.w+c}
 }
 if(t<0||best>.35){txt('legendNote','');return}
 const cell=world.cells[t],name=world.types[cell[1]],s=data.details?.owners?.[cell[0]],a=data.details?.pieces.filter(p=>p.t===t)||[];
 const title=cell[0]>=0?'领土 '+cell[0]:'',settle=data.details?.settlements.find(q=>q.t===t);
 txt('legendNote',[title,coordinate(t),translated(world.biomes[cell[5]],'地貌待核'),
  translated(name,cell[3]?'水域':'陆地'),'海拔 '+cell[2],cell[4]?'河流':'',owner(s),settle?place(settle):'',
  ...a.map(z=>id(z.s)+' · '+fmt(z.units)+' 个单位')].filter(Boolean).join('  ·  '));
};
new ResizeObserver(draw).observe(map);
function selectSeat(s){
 txt('legendNote','');
 if(selection===s){reset();return}
 selection=s;const a=data.details?.settlements.find(a=>a.s===s&&a.capital)||data.details?.pieces.find(a=>a.s===s)||data.details?.settlements.find(a=>a.s===s);
 if(a&&world){const [x,y]=xy(a.t);scale=3;const k=Math.min(map.clientWidth/(world.w+.5),map.clientHeight/((world.h-1)*h+2*R))*scale;
 pan={x:((world.w+.5)/2-x)*k,y:(((world.h-1)*h+2*R)/2-y)*k}}
 render();draw();
}
$('roster').onclick=e=>{const b=e.target.closest('button[data-seat]');if(b)selectSeat(+b.dataset.seat)};

function row(e){
 const s=e.seat,a=data.details?.settlements.find(t=>t.s===s&&t.capital);
 const status=e.alive==null?'存活待核':!e.alive?'已淘汰':data.board.end?'存活':e.battle?'交战中':
  e.ready?'已就绪':e.ready===false?'尚未就绪':'就绪待核';
 const total=world.w*world.h;
 const ratio=e.explored==null||e.explored>total?null:e.explored*100/total;
 const r=node('button','row'+(e.alive===false?' dead':''));
 r.dataset.seat=s;r.style.setProperty('--c',col[s]);r.setAttribute('aria-pressed',String(selection===s));
 const head=node('span','rhead'),title=node('span','rname');
 title.append(node('strong','',era[e.era]||'时代待核'),node('small','',a?'首都 '+coordinate(a.t):'帝国 '+s));
 head.append(node('span','sigil',id(s)),title,node('em','',status));
 const stat=node('span','stat');
 for(const [title,value] of [['名望',e.fame],['城市',e.cities],['军队',e.armies],['战力',e.strength]]){
  const cell=node('span');
  cell.append(node('small','',title),node('b','',fmt(value)));
  stat.append(cell);
 }
 const foot=node('span','rfoot'),bar=node('i');
 bar.style.setProperty('--w',(ratio??0)+'%');
 foot.append(node('span','',ratio==null?'探索待核':ratio.toFixed(1)+'% 已探索'),bar,
  node('span','','领土 '+fmt(e.area)+' · 科研 '+fmt(e.science)));
 r.append(head,stat,foot);
 return r;
}
document.querySelectorAll('[data-tab]').forEach(b=>b.onclick=()=>{
 tab=b.dataset.tab;
 document.querySelectorAll('[data-tab]').forEach(x=>x.setAttribute('aria-pressed',String(x===b)));
 $('events').scrollTop=0;
 if(data&&world)observations();
});
function observations(){
 const d=data.details,lines=[];
 const add=(seat,title,value,t)=>{
  const item=node('div','item');
  item.style.setProperty('--c',col[seat]||'#e6c589');
  item.append(node('b','',id(seat)),node('label','',title),node('span','',coordinate(t)),node('mark','',value));
  lines.push(item);
 };
 if(d){
  if(tab==='army')for(const a of d.pieces)add(a.s,'部队',fmt(a.units)+' 个单位',a.t);
  if(tab==='city')for(const c of d.settlements)add(c.s,place(c),c.pop==null?'人口待核':'人口 '+fmt(c.pop),c.t);
  if(tab==='battle')for(const b of d.battles)add(b.atk,'交战 · 对方 '+id(b.def),b.round==null?'轮次待核':'轮次 '+b.round,b.t);
 }
 const waiting=!d||tab==='battle'&&!d.battlesKnown||tab==='army'&&d.partialArmies||tab==='city'&&(d.unknown||d.partialCities);
 if(!lines.length)lines.push(node('div','empty',waiting?'读数不完整，等待更新。':'此观测中没有对应记录。'));
 $('events').replaceChildren(...lines);
 txt('stamp',d?'地图帧 '+d.frame:'等待地图');
}
function accounting(summary){
 const a=summary?.totals;
 txt('calls',fmt(a?.TotalLlmCalls));
 const total=a?.TotalPromptTokens!=null&&a.TotalCompletionTokens!=null?a.TotalPromptTokens+a.TotalCompletionTokens:null;
 txt('cost',Number.isSafeInteger(total)?short(total):'–');
 $('cost').title=Number.isSafeInteger(total)?fmt(total):'统计待核';
 txt('segments',summary?summary.segments+' 段':'暂不可用');
 txt('record',summary?'清单记录至第 '+summary.last+' 回合':'清单待核');
 const items=[
  ['输入词元',a?.TotalPromptTokens],['输出词元',a?.TotalCompletionTokens],
  ['缓存词元',a?.TotalCachedTokens],['推理词元',a?.TotalReasoningTokens],
  ['已应用',a?.AppliedOrders],['已核队列成员',a?.VerifiedQueueMembers],
  ['待核订单',a?.PendingOrders],['已拒绝',a?.RejectedOrders]
 ];
 $('account').replaceChildren(...items.map(([name,value])=>{
  const box=node('div'),amount=node('b','',short(value));
  amount.title=fmt(value);
  box.append(node('small','',name),amount);return box;
 }));
 txt('healthline','工具调用 '+fmt(a?.TotalToolCalls)+' · 缓存和推理词元不重复累加');
}
function render(){
 if(!data||!world)return;
 const {board:b,details:d,source,summary}=data;
 const live=source==='live',historical=!live&&source!=='last';
 const known=b.roster.every(e=>typeof e.alive==='boolean'),alive=b.roster.filter(e=>e.alive===true);
 const status={archive:'录制快照',waiting:'正在连接',offline:'录制快照',last:'上次观测',live:'实况'};
 const alerts=[];
 if(historical)alerts.push(source==='offline'?'无法核对当前对局，显示录制快照。':'地图与帝国概览来自录制快照。');
 if(source==='last')alerts.push('实况待核，保留上次概览，暂不显示动态地图。');
 if(!known)alerts.push('部分存活状态未知。');
 else if(b.end)alerts.push(alive.length===1?'对局结束，最后存活的帝国为 '+id(alive[0].seat)+'。':'对局已结束，胜负未核实。');
 else if(summary?.ended)alerts.push('清单已记录结束，当前画面并非结算页。');
 else if(alive.length===1&&live)alerts.push('仅剩一个帝国，等待引擎确认结算。');
 $('notice').hidden=!alerts.length;txt('notice',alerts.join(' '));
 txt('live',b.end&&live?'对局结束':status[source]||'观测待核');
 $('live').className=source==='last'||source==='offline'?'bad':'';
 txt('turn',b.turn);txt('phase',b.end?'已结束':historical?'录制时':live?'观测中':'待更新');
 txt('clock',b.at!=null?clock(b.at):'–');
 txt('size',world.w+' × '+world.h);
 txt('alive',known?alive.length:'–');
 txt('ready',!b.end&&known&&alive.every(e=>typeof e.ready==='boolean')?alive.filter(e=>e.ready).length:'–');
 txt('battle',d?.battlesKnown?d.battles.length:'–');
 txt('ctrl','概览帧 '+b.frame);
 const src=['第 '+world.baseTurn+' 回合地形底图'];
 if(d){
  src.push('地图观测 第 '+d.turn+' 回合 · 帧 '+d.frame);
  if(d.unknown)src.push('归属待核 '+d.unknown);
  if(d.partialArmies)src.push('部队读数不完整');
  if(d.partialCities)src.push('聚落读数不完整');
  if(!d.battlesKnown)src.push('战斗数待核');
  if(data.mapIssue)src.push('等待刷新');
 }else src.push('动态地图待更新');
 txt('pose',src.join(' · '));
 $('pose').classList.toggle('mapWarn',!d||!!d.unknown||d.partialArmies||d.partialCities||!d.battlesKnown||data.mapIssue===true);
 txt('time','概览时间（本地） '+(b.at==null?'待核':new Date(b.at).toLocaleString('zh-CN',{hourCycle:'h23'})));
 const prior=document.activeElement?.dataset?.seat;
 $('roster').replaceChildren(...b.roster.map(row));
 if(prior!=null)$('roster').children[+prior]?.focus({preventScroll:true});
 const e=b.roster[selection],v=d?.empires?.[selection];
 txt('focus',e?id(selection)+' · 领土 '+fmt(e.area)+' · 金钱 '+fmt(e.money)+' · 影响力 '+fmt(e.influence)+
  ' · 科研 '+fmt(e.science)+' · 战争 '+fmt(v?.wars)+' · 同盟 '+fmt(v?.allies):
  '点击帝国定位，滚轮缩放，拖动平移，双击复位。按 F 键切换全屏。');
 observations();accounting(summary);
}
let receivedAt=0,reloading=false;
async function poll(){
 if(pending||reloading)return;
 pending=true;
 try{
  const res=await fetch('/state',{cache:'no-store',signal:AbortSignal.timeout(7000)});
  if(!res.ok)throw Error('state');
  const next=await res.json();
  if(!revision||!next.revision)throw Error('revision');
  if(next.revision!==revision){
   reloading=true;txt('live','更新观战页');window.location.reload();return;
  }
  if(!world){
   const m=await fetch(asset('/map'),{cache:'no-store',signal:AbortSignal.timeout(10000)});
   if(!m.ok)throw Error('map');
   world=await m.json();
   $('canvasBox').style.aspectRatio=String((world.w+.5)/((world.h-1)*h+2*R));
  }
  if(!data||data.details?.frame!==next.details?.frame||data.details?.at!==next.details?.at||
     data.source!==next.source||data.received!==next.received)txt('legendNote','');
  data=next;receivedAt=Date.now();
  render();draw();
 }catch{
  if(data&&world){
   data.summary=null;
   if(data.source==='live'&&!data.board.end){data.source='last';data.details=null}
   txt('legendNote','');render();draw();
  }
  txt('live','重新连接');$('live').className='bad';
 }finally{pending=false}
}
function expire(){
 if(data?.source!=='live'||data.board.end)return;
 const now=data.now+Date.now()-receivedAt;
 if(now-data.beat>25000){data.source='last';data.details=null}
 else if(data.details&&now-data.received>25000)data.details=null;
 else return;
 txt('legendNote','');render();draw();
}
function terrain(url){
 const img=new Image();
 img.onload=()=>{if(!activeMap||img.width>activeMap.width){activeMap=img;draw()}};
 img.src=asset(url);
}
terrain('/preview.png');terrain('/relief.png');
poll();setInterval(poll,3000);setInterval(expire,1000);
