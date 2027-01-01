'use strict';

// Labels are presentation-only. Keep unknown statuses and missing rounds distinct.
const phaseNames={
 Confirmation:'确认阶段',Deployment:'部署',Targeting:'选择目标',Retreat:'撤退',Resolution:'战斗结算',
 Battle:'交战中',Siege:'围城',AutoResolve:'自动结算',Conclusion:'战后结算',
 ContenderRound:'作战阶段',ContenderRoundAcknowledge:'战斗轮次确认',
 Initialized:'准备战斗',Start:'战斗开始',Unstack:'展开部队',UnstackAcknowledge:'确认展开',
 DeploymentAcknowledge:'部署确认',WaitingSandboxTurnBegin:'等待下一回合',WaitingStrike:'等待打击',
 InstantResolve:'即时结算',DefenderEmpty:'守方空缺',DefenderRetreat:'守方撤退',AttackerRetreat:'攻方撤退',
 Result:'战果结算',ResultAcknowledge:'战果确认',SiegeContinued:'继续围城',WaitTurn:'等待回合'
};
const runNames={
 Running:'运行中',Paused:'已暂停',PausedForPlayerInput:'等待玩家操作',PausedProviderOutage:'模型服务待恢复',
 Stopped:'已停止',Interrupted:'已中断',Failed:'运行失败',Completed:'已完成',
 EndedWithoutScoreboard:'已结束，排名未确认'
};
const orderLabels=[
 ['效果已核实','AppliedOrders'],['已核队列明细','VerifiedQueueMembers'],
 ['待核指令','PendingOrders'],['被拒指令','RejectedOrders']
];
const label=(table,s,unknown)=>typeof s==='string'&&Object.hasOwn(table,s)?table[s]:unknown;
const runLabel=s=>label(runNames,s,'状态待核');
function battleLabel(b){
 const state=label(phaseNames,b.state,'阶段待核');
 return state+(Number.isSafeInteger(b.round)&&b.round>=0?' · 轮次 '+b.round:
  b.state==='ContenderRound'||b.state==='ContenderRoundAcknowledge'?' · 轮次待核':'');
}
function recordingLabel(sample,now){
 const {at,tenths}=sample??{};
 if(!Number.isSafeInteger(at)||at<0||!Number.isSafeInteger(now)||now<at||now-at>=60000||
    !Number.isSafeInteger(tenths)||tenths<0)return null;
 const line='记录盘可用'+(tenths===0?'不足 0.1':' '+(tenths/10).toFixed(1))+' GiB';
 return {line,warning:tenths<250?line+'，低于 25 GiB，请及时腾出空间。':''};
}
function overviewLabels(b,source,summary,space=null){
 const live=source==='live',historical=!live&&source!=='last';
 const known=b.roster.every(e=>typeof e.alive==='boolean'),alive=b.roster.filter(e=>e.alive===true);
 const sources={archive:'录制快照',waiting:'正在连接',offline:'录制快照',last:'上次观测',live:'实况'};
 const alerts=[];
 if(historical)alerts.push(source==='offline'?'无法核对当前对局，显示录制快照。':'地图与帝国概览来自录制快照。');
 if(source==='last')alerts.push('当前仅保留上次概览，动态地图暂不可用。');
 if(!known)alerts.push('部分帝国的存活状态待核。');
 if(b.end){
  alerts.push(known&&alive.length===1?'对局已结束，最后存活的帝国为 E'+alive[0].seat+'。':'对局已结束，胜负待核。');
 }else if(summary?.ended)alerts.push('记录显示对局已结束，当前画面尚未显示最终结果。');
 else if(live&&known&&alive.length===1)alerts.push('仅剩一个帝国，等待引擎确认结算。');
 const halted=summary&&!b.end&&!summary.ended&&['Paused','PausedForPlayerInput','PausedProviderOutage',
  'Stopped','Interrupted','Failed'].includes(summary.runState);
 if(halted)alerts.push(live&&b.end===false&&summary.ended===false&&summary.runState==='Paused'&&
  Number.isSafeInteger(summary.spacePauseAfter)&&summary.spacePauseAfter===summary.last&&b.turn===summary.last+1?
  '第 '+summary.last+' 回合已完成，因记录盘空间不足已暂停后续回合。':'末段记录状态为“'+runLabel(summary.runState)+'”。');
 if(space?.warning)alerts.push(space.warning);
 return {
  notice:alerts.join(' '),connection:b.end&&live?'对局结束':label(sources,source,'观测待核'),
  phase:b.end?'已结束':historical?'录制画面':summary?.ended?'结算待核':live?'观测中':'待更新',
  alive:known?alive.length:'–',
  ready:!b.end&&source!=='last'&&known&&alive.length>0&&alive.every(e=>typeof e.ready==='boolean')?alive.filter(e=>e.ready).length:'–'
 };
}
const place=m=>m.settling===true?'前哨筹建中':m.capital?'首都':m.city?'城市':'前哨站';
const siteLabel=kind=>kind===2?'圣地':kind===1?'城区或奇观':'';
const isTap=(dx,dy)=>Math.abs(dx)<=5&&Math.abs(dy)<=5;
// Pan offsets use map units. The focus remains at the centre when the viewport changes.
function mapViewport(width,height,span,depth,zoom,pan){
 const k=Math.min(width/span,height/depth)*zoom;
 const cw=k*span,ch=k*depth;
 const limit=(value,bound)=>Math.max(-bound,Math.min(bound,value));
 const dx=limit(pan.x,Math.max(0,cw-width)/(2*k));
 const dy=limit(pan.y,Math.max(0,ch-height)/(2*k));
 return {x:(width-cw)/2+dx*k,y:(height-ch)/2+dy*k,k,cw,ch,dx,dy};
}
function anchoredPan(pan,k,ratio,x,y){
 const shift=(1/ratio-1)/k;
 return {x:pan.x+x*shift,y:pan.y+y*shift};
}
const groundTime=g=>'第 '+g.turn+' 回合地格快照 · 帧 '+g.frame+(Number.isSafeInteger(g.beforePlayerFrame)?
 ' · 早于玩家开局（'+(g.frame===g.beforePlayerFrame?'同帧':'帧 '+g.beforePlayerFrame)+'）':'');
// Count from request start through the initial basemap load. A missed peek never renews a poll.
function pageAt(d,start,now,{failed=false,peek=false}={}){
 const lost=failed&&!peek,elapsed=now-start,valid=Number.isSafeInteger;
 if(lost&&d)d={...d,summary:null,space:null};
 if(d?.source!=='live'||d.board.end)return d;
 const fresh=t=>valid(t)&&t>0&&valid(d.now)&&d.now>=t&&valid(elapsed)&&elapsed>=0&&d.now-t+elapsed<=25000;
 const live=!lost&&fresh(d.beat);
 if(live&&(d.details?fresh(d.received):!d.sharing&&d.ground?.status!=='ready'))return d;
 return {...d,source:live?'live':'last',details:null,sharing:null,ground:{status:'waiting'}};
}
// A recording shown during startup cannot consume the one cache-only live peek.
function firstMapPeek(current,visible,peek,schedule=setTimeout,clock=Date.now){
 let first=true;
 const waiting=(d,age)=>d?.board?.end===false&&Number.isSafeInteger(d.board.turn)&&d.board.turn>=0&&
   Number.isSafeInteger(d.board.frame)&&d.board.frame>=0&&d.details===null&&
   Number.isSafeInteger(d.beat)&&d.beat>0&&Number.isSafeInteger(d.now)&&d.now>=d.beat&&
   d.summary?.ended===false&&d.mapIssue===false&&Number.isSafeInteger(age)&&age>=0&&
   (d.source==='live'||(d.source==='last'&&d.now-d.beat+age>25000));
 return (age=0)=>{
  if(!first||!visible())return;
  const initial=current();
  if(!initial||initial.source==='waiting'||initial.source==='offline')return;
  first=false;
  if(!waiting(initial,age))return;
  const started=clock();
  schedule(()=>{
   if(!visible()){first=true;return}
   // A suspended tab can deliver timers long after the next regular poll was due.
   const elapsed=clock()-started;
   if(elapsed>=0&&elapsed<1500&&current()===initial&&waiting(initial,age+elapsed))void peek();
  },700);
 };
}
// A cache read can add a map for the same observation. An expired overview
// requires a newer read, even if the tab returned with a different clock.
function usefulPeek(previous,page){
 if(page?.source!=='live'||!Number.isSafeInteger(page.beat)||page.beat<=0||
    !Number.isSafeInteger(previous?.beat)||previous.beat<=0)return false;
 if(previous.source==='last')return page.beat>previous.beat;
 return previous.source==='live'&&(page.beat>previous.beat||page.beat===previous.beat&&!!page.details);
}
function tileNoteChanged(prev,next){
 return !prev||prev.details?.frame!==next.details?.frame||prev.details?.at!==next.details?.at||
  prev.details?.battlesKnown!==next.details?.battlesKnown||prev.board?.turn!==next.board?.turn||
  prev.board?.end!==next.board?.end||prev.ground?.revision!==next.ground?.revision||
  prev.ground?.status!==next.ground?.status||prev.source!==next.source||prev.received!==next.received;
}
// A roster click can select a seat before the first map arrives. Only another
// explicit click may then move the camera, even if the turn changes in between.
function seatFocus(data,world,s,selected,locatedTurn){
 const b=data?.board,d=data?.details;
 if(!b||!Number.isSafeInteger(s)||s<0||s>=4)return null;
 const usable=d&&d.turn===b.turn&&d.frame<=b.frame&&world?.cells;
 const pin=usable&&(d.settlements.find(p=>p.s===s&&p.capital)||
  d.pieces.find(p=>p.s===s)||d.settlements.find(p=>p.s===s));
 const t=Number.isSafeInteger(pin?.t)&&pin.t>=0&&pin.t<world.cells.length?pin.t:null;
 const located=s===selected&&locatedTurn===b.turn;
 const reset=s===selected&&(t===null||located);
 const hint=located?'':!usable?'地图待更新，稍后再点定位 · ':t===null?'暂无定位点 · ':'再点本席定位 · ';
 return {reset,t,hint};
}
// A city or battlefield keeps its centre. Reserve small diamonds on its rim for
// the same-tile armies, retaining one marker per observed seat and tile.
function stackBadges(markers,sites,boxes,w,h,selected){
 const main=new Map(),badges=new Map();
 for(const m of markers){
  const top=main.get(m.t);
  if(!top||m.kind==='place'||top.kind==='army'&&m.s===selected)main.set(m.t,m);
 }
 for(const site of sites)main.set(site.t,site);
 const stacked=markers.filter(m=>m.kind==='army'&&main.get(m.t)!==m);
 if(!stacked.length)return badges;
 const radius=m=>m.kind==='place'?m.city?8:6:m.kind==='army'?7:13;
 const centres=[...main.values()];
 for(const m of stacked.sort((a,b)=>Number(b.s===selected)-Number(a.s===selected)||a.s-b.s)){
  if(m.x<0||m.y<0||m.x>w||m.y>h)continue;
  const r=radius(main.get(m.t));
  for(const [u,v] of [[1,-1],[-1,1],[1,1],[-1,-1],[1,0],[-1,0],[0,1],[0,-1]]){
   const offset=u&&v?(r+3.5)*Math.SQRT1_2:r+5;
   const x=m.x+u*offset,y=m.y+v*offset;
   if(x<6||y<6||x>w-6||y>h-6||
      boxes.some(b=>x+6>b.x&&x-6<b.x+b.w&&y+6>b.y&&y-6<b.y+b.h)||
      centres.some(q=>q.t!==m.t&&(q.x-x)**2+(q.y-y)**2<(Math.max(radius(q),q.s===selected?14:0)+6)**2))continue;
   badges.set(m,{s:m.s,t:m.t,x,y});
   boxes.push({x:x-6,y:y-6,w:12,h:12});
   break;
  }
 }
 return badges;
}
function badgeTile(badges,x,y){
 for(const p of badges.values())if(Math.abs(p.x-x)+Math.abs(p.y-y)<=4.5)return p.t;
 return null;
}
function paintBadges(ctx,badges,col,selected){
 if(!badges.size)return;
 ctx.save();ctx.lineJoin='round';ctx.setLineDash([]);
 for(const {x,y,s} of badges.values()){
  ctx.beginPath();ctx.moveTo(x,y-4.5);ctx.lineTo(x+4.5,y);ctx.lineTo(x,y+4.5);ctx.lineTo(x-4.5,y);ctx.closePath();
  ctx.lineWidth=3;ctx.strokeStyle='#101920';ctx.stroke();ctx.fillStyle=col[s];ctx.fill();
  ctx.strokeStyle='#fff9df';ctx.lineWidth=s===selected?1.6:.7;ctx.stroke();
 }
 ctx.restore();
}
function tileRead(n,t){
 if(!Number.isSafeInteger(t)||t<1||!Number.isSafeInteger(n)||n<0||n>t)return '待核';
 const p=Math.round(n*10000/t);
 return n+'/'+t+' '+(p===10000&&n<t?'>99.99':p===0&&n>0?'<0.01':p/100)+'%';
}
const fmt=n=>n==null?'–':Number(n).toLocaleString('zh-CN',{maximumFractionDigits:1});
const frameKnown=b=>Number.isSafeInteger(b?.turn)&&b.turn>0&&Number.isSafeInteger(b.frame)&&b.frame>=0;
const sightCaption=({source,board:b},e)=>e.alive===false?'记录可见':
 source==='live'&&frameKnown(b)&&b.end===false&&e.alive===true?'当前可见':'当时可见';
function seatTiles(page,e){
 const total=page.board.tileTotal;
 function reading(label,value,description){
  const text=tileRead(value,total);
  return {label,text,description,fill:text==='待核'?null:value*100/total};
 }
 return [
  reading('已知地格',e.explored,'本席已知的地格包括目前被战雾覆盖的区域。'),
  reading(sightCaption(page,e),e.sight,e.alive===false?'概览保留的可见格数，无法确定淘汰瞬间的视野。':'本席在这次观测时可见的地格。')
 ];
}
function seatScope(page,e){
 if(e.alive!==false)return sharingText(page,e.seat);
 return '已淘汰 · '+seatTiles(page,e).map(r=>r.label+' '+r.text).join(' · ');
}
// Keep the opening scope, overview metrics and map diplomacy in separate clock domains.
function focusReadings({board:b,details:d,sharing:p},seat){
 const e=b?.roster?.[seat];
 if(!Number.isInteger(seat)||seat<0||seat>3||e?.seat!==seat||!frameKnown(b))return '概览帧待核 · 地图待核';
 const bound=frameKnown(d)&&d.turn===b.turn&&d.frame<=b.frame&&(!b.end||d.frame===b.frame);
 const lag=bound&&d.frame<b.frame;
 const title=lag||p?.kind==='opening'?'概览 F'+b.frame+' · ':'';
 const own=title+'领土 '+fmt(e.area)+' · 金钱 '+fmt(e.money)+' · 影响力 '+fmt(e.influence)+' · 科研 '+fmt(e.science);
 if(!bound)return own+' · 地图待核';
 const v=Array.isArray(d.empires)?d.empires[seat]:null,count=n=>Number.isSafeInteger(n)&&n>=0?fmt(n):'待核';
 return own+(lag?' · 地图 F'+d.frame:'')+' · 战争 '+count(v?.wars)+' · 同盟 '+count(v?.allies);
}
// A scope lists seat numbers for one channel. It says nothing about the
// origin of a particular cell or how a diplomatic relationship was formed.
function sharingText(page,seat){
 const {sharing:p,board:b,details:d,source}=page;
 const pending='共享情况待核';
 if(!p||!frameKnown(b)||!d||b.end||p.turn!==b.turn||d.turn!==b.turn||!Number.isSafeInteger(p.frame)||p.frame<0||
    !Number.isSafeInteger(d.frame)||p.frame>d.frame||d.frame>b.frame||!Array.isArray(p.rows)||p.rows.length!==4||
    !['archive','live'].includes(source)||!(p.kind==='opening'||p.kind==='live'&&source==='live'&&p.frame===b.frame))return pending;
 const label=p.kind==='opening'?'开局 T'+p.turn+' F'+p.frame+' · ':'';
 function names(list,s){
  if(!Array.isArray(list)||list.length>4||list.some((n,i)=>!Number.isInteger(n)||n<0||n>3||(i&&n<=list[i-1])))return '待核';
  if(!list.length)return '未列席位';
  if(!list.includes(s)||list.some(i=>b.roster?.[i]?.seat!==i||b.roster[i].alive!==true))return '待核';
  return list.length===1?'仅本席':list.map(n=>'E'+n).join('、');
 }
 const full=list=>Array.isArray(list)&&list.length===4&&list.every((n,i)=>n===i);
 if(p.all===true&&b.sameTileCounts===true&&p.frame===b.frame&&p.rows.every((r,i)=>
    r?.seat===i&&b.roster?.[i]?.alive===true&&full(r.maps)&&full(r.vision)))return label+'四席共享地图和视野';
 const row=p.rows[seat];
 if(!row||row.seat!==seat||b.roster?.[seat]?.alive!==true)return pending;
 const maps=names(row.maps,seat),vision=names(row.vision,seat);
 if(maps==='待核'&&vision==='待核')return pending;
 return label+(maps===vision?'地图与视野共享范围 '+maps:'地图共享范围 '+maps+' · 视野共享范围 '+vision);
}
if(typeof document==='undefined'){
 if(typeof module!=='undefined')module.exports={tileRead,seatTiles,seatScope,sharingText,focusReadings,sightCaption,tileNoteChanged,seatFocus,stackBadges,badgeTile,paintBadges,pageAt,firstMapPeek,usefulPeek,battleLabel,runLabel,overviewLabels,orderLabels,siteLabel,isTap,place,mapViewport,anchoredPan,groundTime,recordingLabel};
}else startAtlas();
function startAtlas(){
const $=s=>document.getElementById(s),txt=(s,x)=>$(s).textContent=x;
const node=(tag,name='',value='')=>{
 const el=document.createElement(tag);
 if(name)el.className=name;
 el.textContent=value;
 return el;
};
const col=['#6ff6de','#ff9576','#bcb2ff','#ffdc75'],fill=['#117663','#b44026','#6244bf','#a26906'];
const id=s=>s<0?'身份待核':'E'+s;
const short=n=>n>=1e8?(n/1e8).toFixed(2)+'亿':n>=1e4?(n/1e4).toFixed(2)+'万':fmt(n);
const clock=x=>new Date(x).toLocaleTimeString('zh-CN',{hourCycle:'h23'});
const revision=document.querySelector('meta[name="atlas-revision"]').content;
const asset=path=>path+'?v='+revision;
const era=['新石器时代','远古时代','古典时代','中世纪','近代早期','工业时代','当代'];
const names={
 Arctic:'极地',Temperate:'温带',Taiga:'针叶林带',Grassland:'草地',Tropical:'热带',Savanna:'稀树草原',
 Mediterranean:'地中海气候',Badlands:'恶地',Desert:'沙漠',Ocean:'深海',CoastalWater:'近海',
 Sterile:'荒地',StoneField:'石地',RockyField:'岩地',DryGrass:'干草地',WoodLand:'林地',
 Prairie:'草原',Mountain:'山地',Forest:'森林',Lake:'湖泊',MountainSnow:'雪山',CityTerrain:'城市地形'
};
const translated=(s,fallback)=>label(names,s,fallback);
const playable=x=>Number.isInteger(x)&&x>=0&&x<4;
const owner=s=>s==null?'归属待核':s===-1?'无主领土':playable(s)?id(s)+' 控制':'其他势力控制';
const coordinate=t=>t>=0?'('+t%world.w+', '+Math.floor(t/world.w)+')':'位置未知';
let data=null,world=null,mode='geo',selection=-1,tab='army',drag=null,scale=1,pan={x:0,y:0},geometry,activeMap=null,showNames=true,borders=false,pending=false;
const map=$('map'),ctx=map.getContext('2d'),h=Math.sqrt(.75),R=1/Math.sqrt(3);
const clamp=(x,a,b)=>Math.min(Math.max(x,a),b);
function xy(i){const r=Math.floor(i/world.w);return [i%world.w+((r&1)^world.stagger)*.5+.5,(world.h-1-r)*h+R]}
const point=t=>{const [x,y]=xy(t);return [geometry.x+x*geometry.k,geometry.y+y*geometry.k]};
const pathHex=(c,x,y,k)=>{for(let a=0;a<6;a++){const t=(a-.5)*Math.PI/3;const X=x+Math.cos(t)*R*k,Y=y+Math.sin(t)*R*k;a?c.lineTo(X,Y):c.moveTo(X,Y)}c.closePath()};
let zones=null,edges=null,locatedTurn=null,armyBadges=new Map();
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

// The turn snapshot supplements the fixed basemap. It never owns a border,
// a unit, a city label or the live map clock.
function visibleGround(){
 const g=data?.ground,d=data?.details,b=data?.board;
 return g?.status==='ready'&&world&&d&&b&&g.turn===b.turn&&
  g.turn===d.turn&&g.frame<=b.frame&&g.frame<=d.frame?g:null;
}
function groundLegend(){
 const g=visibleGround();
 const phase=data?.ground?.status;
 const pending=phase==='omitted'?'本回合未归档地格快照':
  phase==='loading'?'正在核对本回合地格':phase==='sync'?'地格快照与当前画面待同步':
  phase==='invalid'?'本回合地格未通过核对':phase==='unavailable'?'等待读取本回合地格':'本回合地格待核';
 const sites=g?.holy>0?' · 已核圣地 '+fmt(g.holy)+' 处':'';
 txt('groundStamp',g?groundTime(g)+' · 已核地形差异 '+fmt(g.changed)+' 格'+sites+
  (g.unknown?' · 地形待核 '+fmt(g.unknown)+' 格':'')+
  (g.partial?' · 城区记录不全':''):pending);
 $('groundStamp').classList.toggle('mapWarn',!g||g.partial||g.unknown>0||g.beforePlayerFrame!=null);
}
const groundIndex=new WeakMap();
function groundAt(t,name,water){
 const original=translated(name,water?'水域':'陆地'),g=visibleGround();
 if(!g)return '底图 '+original+' · 本回合地格待核';
 if(!groundIndex.has(g))groundIndex.set(g,new Map(g.rows.map(a=>[a[0],a])));
 const row=groundIndex.get(g).get(t),current=row?.[2],kind=row?.[1];
 const surface=current<0?'底图 '+original+' · 地形差异待核':current>0?
  '底图 '+original+' → '+translated(world.types[current],'其他地形'):original+'（地形与底图相同）';
 return groundTime(g)+' · '+surface+(siteLabel(kind)?' · '+siteLabel(kind):'');
}
function paintGround(w,H,k,boxes,markers){
 const g=visibleGround();if(!g)return;
 const cover=new Set([...markers,...data.details.battles].map(m=>m.t));
 ctx.save();ctx.lineJoin='round';
 for(const [t,kind,delta] of g.rows){
  const change=delta>0?world.types[delta]:null;
  const holy=kind===2;
  if(!holy&&!change&&k<18)continue;
  const [x,y]=point(t);
  if(x<-k||x>w+k||y<-k||y>H+k)continue;
  const r=Math.min(9,k*.36);
  if(change){
   // Inset the highlight so the shared-edge border remains readable.
   ctx.beginPath();pathHex(ctx,x,y,k*.80);
   ctx.fillStyle=change==='CityTerrain'?'#765640ae':'#34453e8a';ctx.fill();
   ctx.beginPath();ctx.arc(x,y,r,0,Math.PI*2);
   ctx.strokeStyle='#4c2a10';ctx.lineWidth=Math.min(2.9,k*.22);ctx.stroke();
   ctx.strokeStyle='#ffce7a';ctx.lineWidth=Math.min(1.6,k*.14);ctx.stroke();
  }
  if(!holy&&(kind!==1||k<18))continue;
  const dy=cover.has(t)&&k>=46?-k*.34:0;
  if(holy){
   const a=Math.min(k*.29,6.2);
   ctx.beginPath();
   for(let j=0;j<8;j++){
    const angle=Math.PI*j/4,radius=j%2?a*.36:a;
    const px=x+Math.cos(angle)*radius,py=y+dy+Math.sin(angle)*radius;
    if(j===0)ctx.moveTo(px,py);else ctx.lineTo(px,py);
   }
   ctx.closePath();ctx.strokeStyle='#223346';ctx.lineWidth=Math.min(2.6,k*.26);ctx.stroke();
   ctx.fillStyle='#fff6c9';ctx.fill();
   if(k>=7)boxes.push({x:x-a-1,y:y+dy-a-1,w:2*a+2,h:2*a+2});
  }else{
   const a=Math.min(3,k*.11);
   ctx.fillStyle='#182632';ctx.fillRect(x-a-1,y+dy-a-1,a*2+2,a*2+2);
   ctx.fillStyle='#bfdfed';ctx.fillRect(x-a,y+dy-a,a*2,a*2);
  }
 }
 ctx.restore();
}
// Keep the centre in map units when the battle strip or fullscreen resizes the canvas.
let drawQueued=false;
function requestDraw(){
 if(drawQueued)return;
 drawQueued=true;
 requestAnimationFrame(()=>{drawQueued=false;draw()});
}
function draw(){
 armyBadges.clear();
 if(!data?.board)return;
 const w=map.clientWidth,H=map.clientHeight;if(!w||!H)return;
 const ratio=Math.min(window.devicePixelRatio||1,2);
 const iw=Math.round(w*ratio),ih=Math.round(H*ratio);
 if(map.width!==iw||map.height!==ih){map.width=iw;map.height=ih}
 ctx.setTransform(ratio,0,0,ratio,0,0);ctx.fillStyle='#092341';ctx.fillRect(0,0,w,H);
 if(!world){geometry=null;return}
 ctx.imageSmoothingEnabled=true;ctx.imageSmoothingQuality='high';
 geometry=mapViewport(w,H,world.w+.5,(world.h-1)*h+2*R,scale,pan);
 const {x,y,k,cw,ch,dx,dy}=geometry;
 pan={x:dx,y:dy};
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
  const [px,py]=point(c.t);markers.push({x:px,y:py,s:c.s,city:c.city,settling:c.settling,capital:c.capital,kind:'place',pop:c.pop,t:c.t});
 }
 for(const a of d.pieces){
  const [px,py]=point(a.t);
  if(px<-35||py<-35||px>w+35||py>H+35)continue;
  const key=a.s+'-'+a.t;
  if(used[key]){used[key].count++;used[key].units=used[key].units==null||a.units==null?null:used[key].units+a.units;continue}
  const q={x:px,y:py,s:a.s,kind:'army',units:a.units,count:1,t:a.t};used[key]=q;markers.push(q);
 }
 paintGround(w,H,k,boxes,markers);
 const sites=d.battles.filter(b=>b.t>=0).map(b=>{const [x,y]=point(b.t);return {t:b.t,x,y}});
 armyBadges=stackBadges(markers,sites,boxes,w,H,selection);
 const blocked=(xx,yy,bw,bh)=>boxes.some(b=>xx<b.x+b.w+3&&xx+bw+3>b.x&&yy<b.y+b.h+3&&yy+bh+3>b.y);
 ctx.textBaseline='middle';ctx.textAlign='center';
 function tag(m){
  const {x,y,s,kind}=m,army=kind==='army';
  if(!showNames||x<0||y<0||x>w||y>H||selection>=0&&s!==selection&&scale>1.2)return;
  if(!army&&!m.city&&!m.settling&&scale<1.4)return;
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

 for(const m of [...markers].reverse()){
  if(armyBadges.has(m))continue;
  const {x,y,s,kind,city,settling}=m;
  if(x<0||y<0||x>w||y>H)continue;
  ctx.save();ctx.translate(x,y);ctx.shadowColor='#09161f';ctx.shadowBlur=3;ctx.lineJoin='round';
  if(s===selection){ctx.strokeStyle='#fff9df';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(0,0,13,0,Math.PI*2);ctx.stroke()}
  ctx.beginPath();const r=compact?4:5.7;
  if(kind==='place'&&settling){ctx.rect(-6,-6,12,12);ctx.fillStyle=fill[s]}
  else if(kind==='place'){ctx.arc(0,0,city?8:6,0,Math.PI*2);if(!city)ctx.setLineDash([3,2]);ctx.fillStyle=fill[s]}
  else{ctx.moveTo(0,-r-1);ctx.lineTo(r,0);ctx.lineTo(0,r+1);ctx.lineTo(-r,0);ctx.closePath();ctx.fillStyle=col[s]}
  ctx.lineWidth=4.5;ctx.strokeStyle='#101920';ctx.stroke();ctx.shadowBlur=0;ctx.fill();ctx.lineWidth=kind==='place'?2:1;ctx.strokeStyle=kind==='place'?col[s]:'#fcf1c6';ctx.stroke();
  if(city){ctx.fillStyle='#fff9d9';ctx.fillRect(-4,-2,2,5);ctx.fillRect(-1,-4,2,7);ctx.fillRect(2,-2,2,5)}
  ctx.restore();
 }
 for(const {x,y} of sites){ctx.save();ctx.translate(x,y);
   ctx.fillStyle='#9a3024';ctx.strokeStyle='#fff2cf';ctx.lineWidth=1.5;ctx.beginPath();ctx.arc(0,0,13,0,Math.PI*2);ctx.fill();ctx.stroke();ctx.fillStyle='#ffede1';ctx.font='bold 19px Segoe UI Symbol';ctx.fillText('⚔',0,0);ctx.restore()}
 paintBadges(ctx,armyBadges,col,selection);
}
function zoom(f,mx=0,my=0){
 txt('legendNote','');
 const old=scale;scale=clamp(scale*f,1,16);
 if(geometry?.k)pan=anchoredPan(pan,geometry.k,scale/old,mx,my);
 drag=null;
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
map.onpointerdown=e=>{
 if(drag||!geometry?.k)return;
 txt('legendNote','');map.setPointerCapture(e.pointerId);
 drag={id:e.pointerId,x:e.clientX,y:e.clientY,left:pan.x,top:pan.y,k:geometry.k,tap:true};
};
map.onpointerup=e=>{
 if(drag?.id!==e.pointerId)return;
 const tap=drag.tap&&isTap(e.clientX-drag.x,e.clientY-drag.y);
 drag=null;
 if(tap)inspectTile(e);
};
map.onpointercancel=map.onlostpointercapture=e=>{if(drag?.id===e.pointerId)drag=null};
map.onpointerleave=e=>{if(e.pointerType!=='touch')txt('legendNote','')};
map.onpointermove=e=>{
 if(!drag){if(e.pointerType!=='touch')inspectTile(e);return}
 if(drag.id!==e.pointerId)return;
 const dx=e.clientX-drag.x,dy=e.clientY-drag.y;
 if(drag.tap&&isTap(dx,dy))return;
 drag.tap=false;
 pan.x=drag.left+dx/drag.k;pan.y=drag.top+dy/drag.k;requestDraw();
};
function inspectTile(e){
 if(!data||!world||!geometry)return;
 const {x,y,k}=geometry;const c0=(e.offsetX-x)/k-.5,r0=world.h-1-((e.offsetY-y)/k-R)/h;
 let t=-1,best=Infinity;
 for(let r=Math.floor(r0);r<=Math.ceil(r0);r++){
   const c=Math.round(c0-((r&1)^world.stagger)*.5);if(c<0||r<0||r>=world.h||c>=world.w)continue;
   const d=(c0-c-((r&1)^world.stagger)*.5)**2+((r0-r)*h)**2;if(d<best){best=d;t=r*world.w+c}
 }
 const dx=Math.abs(c0-t%world.w-((Math.floor(t/world.w)&1)^world.stagger)*.5);
 const dy=Math.abs(r0-Math.floor(t/world.w))*h;
 const badge=badgeTile(armyBadges,e.offsetX,e.offsetY);
 if(badge!==null)t=badge;
 else if(t<0||dx>.5||dx+dy*Math.sqrt(3)>1){txt('legendNote','');return}
 const cell=world.cells[t],name=world.types[cell[1]],s=data.details?.owners?.[cell[0]],a=data.details?.pieces.filter(p=>p.t===t)||[];
 const title=cell[0]>=0?'领土 '+cell[0]:'',settle=data.details?.settlements.find(q=>q.t===t);
 txt('legendNote',[title,coordinate(t),groundAt(t,name,cell[3]),
  '底图 '+translated(world.biomes[cell[5]],'地貌待核')+' · 海拔 '+cell[2]+(cell[4]?' · 河流':''),
  owner(s),settle?place(settle):'',
  ...a.map(z=>id(z.s)+' · '+units(z.units)),
  ...(data.details?.battlesKnown?data.details.battles.filter(b=>b.t===t).map(b=>'战场 · '+battleLabel(b)):[])
 ].filter(Boolean).join('  ·  '));
}
new ResizeObserver(()=>{drag=null;txt('legendNote','');requestDraw()}).observe(map);
const units=n=>n==null?'单位数待核':fmt(n)+' 个单位';
const side=(s,wild,minor)=>wild===true?(playable(s)?'身份待核':'野生动物'):playable(s)?id(s):minor?'其他势力':'未知一方';
function battleStrip(d){
 const strip=$('fronts');
 const fights=d?.battlesKnown&&d.turn===data.board.turn&&!data.board.end?d.battles:[];
 const key=JSON.stringify([data.source,d?.turn,fights]);
 if(strip.dataset.key===key)return;
 strip.dataset.key=key;
 strip.hidden=!fights.length;
 strip.replaceChildren(...fights.map(b=>{
  const a=side(b.atk,b.wildA,b.minorA),z=side(b.def,b.wildD,b.minorD);
  const source=b.t>=0?'战场':b.da>=0?'守方主军':b.aa>=0?'攻方主军':'';
  const t=b.t>=0?b.t:b.da>=0?b.da:b.aa;
  const row=node(source?'button':'div','front');
  row.append(node('b','','⚔ '+a+' 进攻 '+z),node('span','',battleLabel(b)));
  if(b.t<0)row.append(node('small','','战场位置待核'));
  if(source){
   row.append(node('span','jump','定位'+source));
   row.onclick=()=>{
    if(strip.dataset.key!==key||!data.details||!world)return;
    txt('legendNote','');selection=-1;centerTile(t,4);render();draw();
   };
  }
  return row;
 }));
}
function centerTile(t,zoomLevel){
 if(!Number.isSafeInteger(t)||t<0||t>=world.cells.length)return;
 const [x,y]=xy(t);scale=zoomLevel;
 drag=null;
 pan={x:(world.w+.5)/2-x,y:((world.h-1)*h+2*R)/2-y};
}
function selectSeat(s){
 txt('legendNote','');
 const action=seatFocus(data,world,s,selection,locatedTurn);
 if(!action)return;
 if(action.reset){reset();return}
 selection=s;locatedTurn=action.t===null?null:data.board.turn;
 if(action.t!==null)centerTile(action.t,3);
 render();draw();
}
$('roster').onclick=e=>{const b=e.target.closest('button[data-seat]');if(b)selectSeat(+b.dataset.seat)};
function mapGauge({label,text,description,fill}){
 const [n,rate]=text.split(' ');
 const line=node('span','map-gauge'),bar=node('i');
 line.title=description;
 bar.setAttribute('aria-hidden','true');
 if(fill===null)bar.style.visibility='hidden';
 else bar.style.setProperty('--w',fill+'%');
 line.append(node('span','',label),bar,node('span','',n),node('strong','',rate||'—'));
 return line;
}
function row(e){
 const s=e.seat,a=data.details?.settlements.find(t=>t.s===s&&t.capital);
 const status=e.alive==null?'存活待核':!e.alive?'已淘汰':data.board.end?'存活':data.source==='last'?'上次观测':e.battle?'交战中':
  e.ready?'已就绪':e.ready===false?'尚未就绪':'就绪待核';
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
 const foot=node('span','rfoot map-metrics');
 foot.title=seatScope(data,e)+(e.alive===false?'':'。共享范围不能说明某一格的视野由谁提供。');
 foot.append(...seatTiles(data,e).map(mapGauge),
  node('span','','领土 '+fmt(e.area)+' · 科研 '+fmt(e.science)));
 r.append(head,stat,foot);return r;
}
document.querySelectorAll('[data-tab]').forEach(b=>b.onclick=()=>{
 tab=b.dataset.tab;
 document.querySelectorAll('[data-tab]').forEach(x=>x.setAttribute('aria-pressed',String(x===b)));
 $('events').scrollTop=0;
 if(data&&world)observations();
});
function observations(){
 const d=data.details,lines=[];
 const add=(seat,title,value,t,party=id(seat))=>{
  const item=node('div',tab==='battle'?'item skirmish':'item');
  item.style.setProperty('--c',col[seat]||'#e6c589');
  item.append(node('b','',party),node('label','',title),node('span','',coordinate(t)),node('mark','',value));
  lines.push(item);
 };
 if(d){
  if(tab==='army')for(const a of d.pieces)add(a.s,'部队',units(a.units),a.t);
  if(tab==='city')for(const c of d.settlements)add(c.s,place(c),c.settling?'':c.pop==null?'人口待核':'人口 '+fmt(c.pop),c.t);
  if(tab==='battle')for(const b of d.battles)
   add(b.atk,'进攻 '+side(b.def,b.wildD,b.minorD),
    battleLabel(b),b.t,side(b.atk,b.wildA,b.minorA));
 }
 const waiting=!d||tab==='battle'&&!d.battlesKnown||tab==='army'&&d.partialArmies||tab==='city'&&(d.unknown||d.partialCities);
 if(!lines.length)lines.push(node('div','empty',waiting?'读数不完整，等待更新。':'此观测中没有对应记录。'));
 else if(waiting)lines.unshift(node('div','partial','读数不完整，仅列出已观测到的记录。'));
 $('events').replaceChildren(...lines);
 txt('stamp',d?'地图帧 '+d.frame:'等待地图');
}
function accounting(summary,space){
 const a=summary?.totals;
 txt('calls',fmt(a?.TotalLlmCalls));
 const total=a?.TotalPromptTokens!=null&&a.TotalCompletionTokens!=null?a.TotalPromptTokens+a.TotalCompletionTokens:null;
 txt('cost',Number.isSafeInteger(total)?short(total):'–');
 $('cost').title=Number.isSafeInteger(total)?fmt(total):'统计待核';
 txt('segments',summary?summary.segments+' 段':'暂不可用');
 txt('record',summary?'记录至第 '+summary.last+' 回合 · 末段记录 '+runLabel(summary.runState):'记录待核');
 const items=[
  ['输入词元',a?.TotalPromptTokens],['输出词元',a?.TotalCompletionTokens],
  ['缓存词元',a?.TotalCachedTokens],['推理词元',a?.TotalReasoningTokens],
  ...orderLabels.map(([name,key])=>[name,a?.[key]])
 ];
 $('account').replaceChildren(...items.map(([name,value])=>{
  const box=node('div'),amount=node('b','',short(value));
  amount.title=fmt(value);
  box.append(node('small','',name),amount);return box;
 }));
 txt('healthline','工具调用 '+fmt(a?.TotalToolCalls)+' 次 · 缓存和推理词元不重复累加 · '+(space?.line??'记录盘可用空间待核'));
}
function render(){
 if(!data||!world)return;
 const {board:b,details:d,source,summary}=data;
 const space=recordingLabel(data.space,Date.now());
 const display=overviewLabels(b,source,summary,space);
 $('notice').hidden=!display.notice;txt('notice',display.notice);
 txt('live',display.connection);
 $('live').className=source==='last'||source==='offline'?'bad':'';
 txt('turn',b.turn);txt('phase',display.phase);
 txt('clock',b.at!=null?clock(b.at):'–');
 txt('size',world.w+' × '+world.h);
 txt('alive',display.alive);txt('ready',display.ready);
 txt('battle',d?.battlesKnown?d.battles.length:'–');
 txt('ctrl','概览帧 '+(frameKnown(b)?b.frame:'待核'));
 const src=['第 '+world.baseTurn+' 回合地形底图'];
 if(d){
  src.push('地图观测 第 '+d.turn+' 回合 · 帧 '+d.frame);
  if(d.unknown)src.push('归属待核 '+d.unknown);
  if(d.partialArmies)src.push('部队读数不完整');
  if(d.partialCities)src.push('聚落读数不完整');
  if(!d.battlesKnown)src.push('战斗数待核');
  if(data.mapIssue)src.push('等待刷新');
 }else src.push(data.mapIssue?'动态地图待核':'动态地图待更新');
 txt('pose',src.join(' · '));
 groundLegend();battleStrip(d);
 $('pose').classList.toggle('mapWarn',!d||!!d.unknown||d.partialArmies||d.partialCities||!d.battlesKnown||data.mapIssue===true);
 const coverage=data.sharing?.all?sharingText(data,0):b.sameTileCounts&&b.roster.every(e=>e.alive===true)?'四席已知与可见格数相同':'';
 txt('time','概览时间（本地） '+(b.at==null?'待核':new Date(b.at).toLocaleString('zh-CN',{hourCycle:'h23'}))+(coverage?' · '+coverage:''));
 const prior=document.activeElement?.dataset?.seat;
 $('roster').replaceChildren(...b.roster.map(row));
 if(prior!=null)$('roster').children[+prior]?.focus({preventScroll:true});
 const e=b.roster[selection];
 const hint=seatFocus(data,world,selection,selection,locatedTurn)?.hint||'';
 txt('focus',e?hint+id(selection)+' · '+seatScope(data,e)+' · '+focusReadings(data,selection):
  '点击帝国定位，轻点地格或悬停查看详情。滚轮缩放，拖动平移，双击复位。按 F 键切换全屏。');
 observations();accounting(summary,space);
}
let requestedAt=0,reloading=false;
const visible=()=>document.visibilityState==='visible'&&!document.prerendering;
const checkOpening=firstMapPeek(()=>data,visible,()=>poll(true));
async function poll(peek=false){
 if(pending||reloading)return;
 const start=Date.now();pending=true;
 try{
  const res=await fetch('/state',{cache:'no-store',signal:AbortSignal.timeout(peek?1200:7000),headers:peek?{'X-Atlas-Peek':'1'}:undefined});
  if(!res.ok)throw Error('state');
  const next=await res.json();
  if(!revision||!next.revision)throw Error('revision');
  if(peek&&(!visible()||next.revision!==revision))return;
  if(next.revision!==revision){reloading=true;txt('live','更新观战页');window.location.reload();return}
  if(!world){
   const m=await fetch(asset('/map'),{cache:'no-store',signal:AbortSignal.timeout(10000)});
   if(!m.ok)throw Error('map');
   world=await m.json();
   $('canvasBox').style.aspectRatio=String((world.w+.5)/((world.h-1)*h+2*R));
  }
  const page=pageAt(next,start,Date.now());
  if(peek&&!usefulPeek(data,page))return;
  if(tileNoteChanged(data,page))txt('legendNote','');
  data=page;requestedAt=start;render();draw();checkOpening(Date.now()-requestedAt);
 }catch{
  if(data&&world){
   const fallback=pageAt(data,requestedAt,Date.now(),{failed:true,peek});
   if(fallback!==data){data=fallback;txt('legendNote','');render();draw()}
   if(peek)return;
  }else{
   txt('phase','待重连');txt('legendNote','地图暂不可用，正在重试。');
   $('notice').hidden=false;txt('notice','暂时无法读取观战数据，正在重新连接。');
  }
  txt('live','重新连接');$('live').className='bad';
 }finally{pending=false}
}
function expire(){
 const now=Date.now(),page=pageAt(data,requestedAt,now);
 if(page!==data){data=page;txt('legendNote','');render();draw()}
 if(data?.space&&!recordingLabel(data.space,now)){data.space=null;render()}
}
function terrain(url){
 const img=new Image();
 img.onload=()=>{if(!activeMap||img.width>activeMap.width){activeMap=img;draw()}};
 img.src=asset(url);
}
terrain('/preview.png');terrain('/relief.png');
function onVisible(){
 if(!visible())return;
 expire();
 checkOpening(Date.now()-requestedAt);
}
document.addEventListener('visibilitychange',onVisible);
document.addEventListener('prerenderingchange',onVisible);
window.addEventListener('pageshow',onVisible);
poll();setInterval(poll,3000);setInterval(expire,1000);
}
