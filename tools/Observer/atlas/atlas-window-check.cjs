'use strict';

// All recorder bytes, file revisions and time advances below are synthetic.
const assert=require('node:assert/strict');
const {test}=require('node:test');
const {createHash}=require('node:crypto');
const {gzipSync}=require('node:zlib');
const {readPublication,layerCache,publicationClock,turnStamp}=require('./survey.cjs');
const {publishedLayer}=require('./observer-window.cjs');
const {project,groundView,source,warmHome,battleView,recordingSpace}=require('./observer.cjs');
const {groundTime,firstMapPeek,tileNoteChanged,seatFocus,stackBadges,badgeTile,paintBadges,recordingLabel,overviewLabels}=require('./arena.js');
const clone=x=>JSON.parse(JSON.stringify(x));
const bytes=x=>Buffer.from(JSON.stringify(x));
const sha=b=>createHash('sha256').update(b).digest('hex').toUpperCase();
const point=(SandboxFrame,tick)=>({SandboxFrame,CapturedAtUtc:'2024-02-28T15:30:40.000000'+tick+'Z'});
const versions={Window:'w',Player:'p',Grid:'g',Summary:'s'};

test('One recording volume sample serves all tabs and warns only below 25 GiB',()=>{
 const jobs=[],disk=recordingSpace('latest',(...args)=>jobs.push(args)),limit=25n*1073741824n;
 const full={bsize:1n,blocks:limit*2n,bfree:limit,bavail:limit};
 assert.equal(disk(0),null);assert.equal(disk(1),null);assert.equal(jobs.length,1);
 assert.deepEqual(jobs[0].slice(0,2),['latest',{bigint:true}]);
 jobs[0][2](null,full);
 assert.deepEqual(disk(29999),{at:0,tenths:250});
 assert.equal(recordingLabel(disk(29999),29999).warning,'');
 disk(30000);disk(30001);assert.equal(jobs.length,2);
 jobs[1][2](null,{...full,bavail:limit-1n});
 const low=disk(30002);
 assert.deepEqual(low,{at:30000,tenths:249});
 assert.match(recordingLabel(low,30002).warning,/24\.9 GiB.*低于 25 GiB/);
 assert.equal(recordingLabel(low,90000),null);assert.equal(recordingLabel(low,29999),null);
 const old=overviewLabels({roster:[]},'archive',null),label=recordingLabel(low,30002);
 assert.equal(overviewLabels({roster:[]},'archive',null,label).notice,old.notice+' '+label.warning);
 disk(60000);jobs[2][2](Error('synthetic failure'));
 assert.equal(disk(60001),null);assert.equal(jobs.length,3);
 disk(90000);jobs[3][2](null,{...full,bavail:0n});
 assert.match(recordingLabel(disk(90001),90001).line,/不足 0\.1 GiB/);
 disk(120000);assert.equal(disk(150000),null);assert.equal(jobs.length,5);
});
test('Missing readings, invalid units and read errors do not invent free space',()=>{
 for(const value of [null,{}, {blocks:4n,bavail:5n,bsize:1n},{blocks:4n,bavail:0n,bsize:0n}]){
  assert.equal(recordingSpace('test',(_,opts,done)=>done(null,value))(0),null);
 }
 assert.equal(recordingSpace('test',()=>{throw Error('synthetic failure')})(0),null);
 const large=recordingSpace('test',(_,opts,done)=>done(null,{bsize:4096n,blocks:9999999n,bavail:6553600n}));
 assert.deepEqual(large(1),{at:1,tenths:250});
 assert.equal(recordingLabel(null,1),null);assert.equal(recordingLabel({at:1,tenths:-1},1),null);
});
module.exports=({construction})=>{
 function fixture(){
  const {m,world,base,g}=construction();
  const v=g.Overview;
  Object.assign(v,point(9,3),{PluginVersion:'synthetic',IsInGame:true});
  // Keep a surviving seat even in the elimination cases.
  v.MajorEmpires[2].IsAlive=g.MajorEmpireViews[2].Meta.IsAlive=true;
  for(const seat of g.MajorEmpireViews){
   Object.assign(seat.Meta,point(9,3),{BridgeVersion:v.PluginVersion});
   seat.Map={HexTilesIncluded:false,ExploredHexTiles:[]};
  }
  g.AllCuriosities=[];
  for(const t of g.AllGodHexTiles)t.VisibilityState='GodOmniscient';
  const compact=clone(g);
  compact.HexTilesIncluded=false;
  compact.AllGodHexTiles=[];
  Object.assign(compact.Overview,point(8,2));
  for(const p of compact.MajorEmpireViews)Object.assign(p.Meta,point(8,2));
  const player=Object.assign(clone(v),point(10,4));
  return {m,world,base,Basis:point(7,1),Player:player,Summary:compact,Grid:g};
 }
 // Drive the real projection and freshness rules with a synthetic clock and a local transport.
 function viewer(bridge=1){
  const {m,world,Grid}=fixture();
  const s={now:100000,view:clone(Grid.Overview),map:Grid,summary:{ended:false},requests:[]};
  const data={current:m,world,recorded:project(m,world,Grid),counters:()=>s.summary,layerAt:()=>null};
  const request=async(port,route)=>{
   assert.equal(port,bridge);
   const kind=route.includes('/game/overview?')?'view':'map';
   s.requests.push(kind);
   if(s.fail===kind)throw Error('synthetic failure');
   return clone(s[kind]);
  };
  return Object.assign(s,source(data,bridge,request,()=>s.now));
 }
 require('./atlas-pause-check.cjs')(fixture,pack);
 require('./atlas-age-check.cjs')(viewer);
 test('Home preheating is asynchronous, document-only and shared with in-flight state reads',async()=>{
  const s=viewer(),jobs=[];
  const home=(url,headers)=>warmHome(url,headers,s.warm,job=>jobs.push(job));
  home('/state',{});home('/?v=old',{});home('/arena.js',{});
  home('/',{purpose:'prefetch'});home('/',{'sec-purpose':'prefetch;prerender'});
  home('/',{'sec-fetch-dest':'image'});home('/',{'x-moz':'prefetch'});
  assert.equal(jobs.length,0);
  home('/',{'sec-fetch-dest':'document'});home('/',{});
  assert.equal(jobs.length,2);
  assert.deepEqual(s.requests,[]);
  const first=jobs[0]();
  assert.equal(jobs[1](),first);
  assert.equal(s.getState().source,'waiting');
  assert.deepEqual(s.requests,['view']);
  await first;
  assert.equal(s.getState().details.frame,s.view.SandboxFrame);
  s.now+=3000;await s.warm();
  assert.deepEqual(s.requests,['view','map']);
  const archive=viewer(0);
  await archive.warm();
  assert.equal(archive.getState().source,'archive');
  assert.deepEqual(archive.requests,[]);
 });
 test('An idle spectator withholds an expired map until the shared refresh completes',async()=>{
  const s=viewer();
  await s.warm();
  s.now+=25000;
  assert.ok(s.getState(true).details);
  s.now++;
  const old=s.getState(true);
  assert.equal(old.source,'last');
  assert.equal(old.details,null);
  assert.deepEqual(s.requests,['view','map']);
  const update=s.warm();
  assert.equal(s.getState().details,null);
  assert.equal(s.warm(),update);
  await update;
  const current=s.getState(true);
  assert.equal(current.source,'live');
  assert.equal(current.details.frame,s.view.SandboxFrame);
  assert.equal(current.received,s.now);
  s.now+=3000;
  assert.ok(s.getState(true).details);
  assert.deepEqual(s.requests,['view','map','view','map']);
 });
 test('Failed or foreign preheating cannot renew an expired map or bypass the cooldown',async()=>{
  for(const error of ['view','map','foreign']){
   const s=viewer();
   await s.warm();s.now+=26000;
   s.fail=error;
   if(error==='foreign')s.map.Overview.LoadId='other';
   await s.warm();
   const count=s.requests.length,page=s.getState(true);
   assert.equal(page.details,null);
   assert.equal(page.received,100000);
   if(error==='view')assert.equal(page.source,'last');
   else assert.equal(page.mapIssue,true);
   s.now+=2799;
   assert.equal(s.getState().details,null);
   assert.equal(s.requests.length,count);
  }
 });
 test('A terminal map keeps the verified capture and a recorded end suppresses preheating',async()=>{
  const s=viewer();
  s.view.EndGameStatus=s.map.Overview.EndGameStatus='EndGame';
  await s.warm();
  const final=s.getState(true);
  assert.ok(final.board.end&&final.details);
  s.now+=90000;await s.warm();
  const again=s.getState(true);
  assert.equal(again.board.at,final.board.at);
  assert.equal(again.received,final.received);
  assert.deepEqual(again.details,final.details);
  assert.deepEqual(s.requests,['view','map']);
  const pending=viewer();pending.summary.ended=true;
  await pending.warm();assert.deepEqual(pending.requests,[]);
 });
 test('The browser peeks once only for a visible initial empty live map',()=>{
  function attempt(change={},later=()=>{},visible=true){
   const d={page:{source:'live',summary:{ended:false},board:{turn:2,frame:8,end:false},
    details:null,now:50000,beat:49000,mapIssue:false,...change},visible,time:0};
   let count=0;const jobs=[];
   const check=firstMapPeek(()=>d.page,()=>d.visible,()=>count++,(fn,ms)=>{
    assert.equal(ms,700);jobs.push(fn);
   },()=>d.time);
   check();check();d.time=700;later(d);
   for(const job of jobs)job();
   check();
   assert.ok(jobs.length<=1);
   return count;
  }
  assert.equal(attempt(),1);
  assert.equal(attempt({source:'last',beat:10000}),1);
  for(const change of [{source:'archive'},{source:'waiting'},{source:'offline'},{source:'last'},
   {summary:{ended:true}},{board:null},{board:{end:true,turn:2,frame:8}},{details:{}},{mapIssue:true},
   {details:undefined},{summary:null},{beat:0}])assert.equal(attempt(change),0);
  assert.equal(attempt({},()=>{},false),0);
  assert.equal(attempt({},d=>d.visible=false),0);
  assert.equal(attempt({},d=>d.time=1500),0);
  assert.equal(attempt({},d=>d.page={...d.page}),0);
  assert.equal(attempt({},d=>d.page.board.end=true),0);
  assert.equal(attempt({},d=>d.page.details={}),0);
 });
 test('A withdrawn same-frame battle invalidates the tile note even when the map is retained',()=>{
  const s={board:{turn:2,frame:8,end:false,roster:[{seat:1,battle:true}]},received:20,source:'live',
   details:{turn:2,frame:8,at:15,battlesKnown:true,battles:[{t:2,atk:1,def:3}]}};
  const board={...s.board,roster:[{seat:1,battle:false}]};
  const next={...s,board,details:battleView(board,s.details)};
  assert.equal(next.details.battlesKnown,false);assert.equal(next.details.at,s.details.at);
  assert.equal(tileNoteChanged(s,clone(s)),false);
  assert.ok(tileNoteChanged(s,next));assert.ok(tileNoteChanged(next,s));
  assert.ok(tileNoteChanged(s,{...s,details:null}));
  assert.ok(tileNoteChanged(s,{...s,board:{...board,end:true}}));
 });
 test('A cold roster selection can locate on the next click without queuing a camera move',()=>{
  const world={cells:[0,1,2,3]},view={board:{turn:2,frame:8},details:null};
  const first=seatFocus(view,world,1,-1,null);
  assert.equal(first.reset,false);assert.equal(first.t,null);
  assert.match(first.hint,/地图待更新/);
  const d=view.details={turn:2,frame:8,settlements:[{s:0,t:2},{s:1,t:0,capital:true,city:true}],
   pieces:[{s:0,t:3},{s:1,t:1}]};
  const original=JSON.stringify(view),second=seatFocus(view,world,1,1,null);
  assert.deepEqual([second.reset,second.t],[false,0]);assert.match(second.hint,/再点本席定位/);
  assert.equal(JSON.stringify(view),original);
  assert.ok(seatFocus(view,world,1,1,2).reset);
  assert.equal(seatFocus({...view,details:null},world,1,1,2).hint,'');
  assert.equal(seatFocus({...view,details:null},world,1,1,null).reset,true);
  assert.equal(seatFocus(view,world,0,1,2).t,3);
  assert.equal(seatFocus(view,world,3,1,2).t,null);
  assert.equal(seatFocus(view,world,4,1,2),null);
  assert.equal(seatFocus(view,null,1,1,null).t,null);
  view.board.turn++;
  assert.equal(seatFocus(view,world,1,1,2).t,null);
  d.turn++;d.frame++;
  assert.equal(seatFocus(view,world,1,1,2).t,null);
  view.board.frame++;d.settlements=[];
  const later=seatFocus(view,world,1,1,2);
  assert.equal(later.t,1);assert.equal(later.reset,false);assert.match(later.hint,/再点本席定位/);
 });
 test('Army badges retain their own seat and tile through a city and battle stack',()=>{
  const place={kind:'place',t:0,s:0,x:60,y:60,city:true};
  const a={kind:'army',t:0,s:1,x:60,y:60,units:null},b={...a,s:2,units:0};
  const markers=[a,b,place],sites=[{t:0,x:60,y:60}],original=JSON.stringify([markers,sites]);
  for(const list of [[],sites]){
   const boxes=[],pins=stackBadges(markers,list,boxes,120,120,2);
   assert.deepEqual([...pins.keys()],[b,a]);assert.equal(boxes.length,2);
   assert.equal(badgeTile(pins,60,60),null);
   for(const [unit,pin] of pins){
    assert.equal(pin.s,unit.s);
    assert.equal(badgeTile(pins,pin.x,pin.y),0);
    assert.equal(badgeTile(pins,pin.x+3,pin.y+3),null);
    assert.ok(Math.hypot(pin.x-60,pin.y-60)>(list.length?13:8));
   }
   const fills=[];
   const ctx={save(){},restore(){},setLineDash(){},beginPath(){},moveTo(){},lineTo(){},
    closePath(){},stroke(){},fill(){fills.push(this.fillStyle)}};
   paintBadges(ctx,pins,['city','first','second'],2);
   assert.deepEqual(fills,['second','first']);
  }
  assert.equal(JSON.stringify([markers,sites]),original);
 });
 test('Army badges leave other seats, controls and the viewport edge unobstructed',()=>{
  const a={kind:'army',s:0,t:2,x:60,y:60},b={...a,s:3};
  const city={...a,kind:'place',city:true},near={...city,t:3,x:68,y:52};
  const plan=(items,boxes=[])=>stackBadges(items,[],boxes,120,120,3);
  assert.equal(plan([a]).size,0);
  assert.equal(plan([a,near]).size,0);
  assert.deepEqual([...plan([a,b]).keys()],[a]);
  assert.equal(plan([city,a],[{x:35,y:35,w:50,h:50}]).size,0);
  const shifted=plan([city,a,near]).get(a);
  assert.ok(Math.hypot(shifted.x-near.x,shifted.y-near.y)>=14);
  const edge={...a,x:1,y:1},pin=plan([edge,{...city,x:1,y:1}]).get(edge);
  assert.ok(pin.x>=6&&pin.y>=6);
 });
 function pack(f){
  const w={Schema:1,Mode:'BeforePlayerOpening',Turn:2,Basis:f.Basis};
  const files={},reads=[];
  for(const name of ['Summary','Grid','Player']){
   const value=f[name];
   if(value===null){w[name]=null;continue}
   const raw=bytes(value);
   files[name]=name==='Player'?raw:gzipSync(raw);
   const {SandboxFrame,CapturedAtUtc}=name==='Player'?value:value.Overview;
   w[name]={SandboxFrame,CapturedAtUtc,Sha256:sha(raw)};
  }
  const read=name=>{
   reads.push(name);
   return name==='Window'?files.Window??bytes(w):files[name];
  };
  const decode=(changes={},base=f.base)=>readPublication(f.m,2,
   JSON.stringify({...versions,...changes}),read,base);
  return {w,files,reads,decode,read};
 }
 test('A verified earlier grid keeps its own clock, even one tick before the opening in the same frame',()=>{
  for(const frame of [9,10]){
   const f=fixture();
   f.Player.SandboxFrame=frame;
   f.Player.MajorEmpires.reverse();
   f.Summary.MajorEmpireViews.reverse();
   delete f.Summary.MajorEmpireViews[0].Meta.BridgeVersion;
   f.Grid.MajorEmpireViews[1].Meta.BridgeVersion='';
   const x=pack(f),layer=x.decode();
   assert.deepEqual(x.reads,['Window','Player','Summary','Grid']);
   assert.equal(layer.frame,9);
   assert.equal(layer.beforePlayerFrame,frame);
   assert.equal(layer.holy,1);
   const startup=x.decode({},null);
   assert.equal(startup.earlier,frame);
   assert.equal(startup.g.Overview.SandboxFrame,9);
   const board=project(f.m,f.world,f.Grid).board;
   const ready=groundView({layer},board,board);
   assert.equal(ready.status,'ready');
   assert.equal(ready.frame,9);
   assert.equal(ready.beforePlayerFrame,frame);
   assert.match(groundTime(ready),frame===9?/早于玩家开局（同帧）/:/早于玩家开局（帧 10）/);
   assert.doesNotMatch(JSON.stringify(ready),/synthetic|2024-|Sha256|WorldSeed|GameId|LoadId|utc/);
   const past=project(f.m,f.world,f.Summary).board;
   assert.deepEqual(groundView({layer},past,past),{status:'sync'});
  }
  const f=fixture();
  Object.assign(f.Player,point(9,3));
  f.Player.CapturedAtUtc=f.Player.CapturedAtUtc.replace('Z','+00:00');
  const x=pack(f),same=x.decode();
  assert.equal(same.frame,9);
  assert(!Object.hasOwn(same,'beforePlayerFrame'));
  assert.doesNotMatch(groundTime(same),/早于/);
 });

 test('A pending, incomplete, malformed or missing window cannot authorize a pre-opening grid',()=>{
  for(const change of [
   w=>{w.Schema=2},w=>{w.Turn=3},w=>{w.Mode='Pending'},w=>{w.extra=false},
   w=>{delete w.Summary},w=>{delete w.Grid},w=>{w.Player=null},w=>{w.Basis=null},
   w=>{w.Basis.Sha256=w.Player.Sha256},w=>{w.Grid.SandboxFrame='9'},w=>{w.Grid.extra=''},
   w=>{w.Player.Sha256=w.Player.Sha256.toLowerCase()},w=>{delete w.Summary.Sha256},
   w=>{w.Basis.SandboxFrame=-1},w=>{w.Basis.CapturedAtUtc='2024-02-28T16:30:40+01:00'},
   w=>{w.Basis.CapturedAtUtc='2024-02-30T00:00:00Z'},
   w=>{w.Summary.CapturedAtUtc=point(8,3).CapturedAtUtc},w=>{w.Grid.SandboxFrame=10},
   w=>{w.Player.CapturedAtUtc=point(10,5).CapturedAtUtc}
  ]){
   const x=pack(fixture());change(x.w);
   assert.equal(x.decode(),null);
   assert.throws(()=>x.decode({},null));
  }
  const x=pack(fixture());
  assert.equal(x.decode({Window:null}),null);
  const text=JSON.stringify(x.w);
  for(const invalid of ['{}','null','{','{"Schema":1,"Mode":"Pending","Turn":2}',
    '{"Grid":null,'+text.slice(1),text.replace('"Sha256":','"Sha256":null,"Sha256":')]){
   x.files.Window=Buffer.from(invalid);
   assert.equal(x.decode(),null);
  }
  const same=fixture();
  Object.assign(same.Player,point(9,3));
  const y=pack(same);
  assert.equal(y.decode({Window:null}).frame,9);
  y.files.Window=bytes({Schema:1,Mode:'Pending',Turn:2});
  assert.equal(y.decode(),null);
  assert.deepEqual(y.reads,['Grid','Player','Window']);
 });

 test('Only exact header and expanded sample bytes count, including whitespace and optional files',()=>{
  for(const key of ['Player','Summary','Grid']){
   const f=fixture(),x=pack(f);
   const altered=Buffer.concat([bytes(f[key]),Buffer.from('\n')]);
   x.files[key]=key==='Player'?altered:gzipSync(altered);
   assert.equal(x.decode(),null);
   if(key!=='Grid')assert(!x.reads.includes('Grid'));
   x.w[key].Sha256=sha(altered);
   assert.equal(x.decode().frame,9);
   if(key!=='Player'){
    x.w[key].Sha256=sha(x.files[key]);
    assert.equal(x.decode(),null);
   }
   const missing=pack(f);
   assert.equal(missing.decode({[key]:null}),null);
   assert.deepEqual(missing.reads,['Window']);
  }
  const x=pack(fixture());
  x.files.Player=Buffer.concat([Buffer.from([239,187,191]),x.files.Player]);
  x.w.Player.Sha256=sha(x.files.Player);
  assert.equal(x.decode(),null);
  const pending=pack(fixture());
  assert.throws(()=>readPublication(fixture().m,2,JSON.stringify(versions),
   name=>{if(name==='Summary')throw Error('temporary');return pending.read(name)},fixture().base),/temporary/);
 });

 test('A deliberate omission cannot reuse a stale grid or summary, even with a readable old file',()=>{
  for(const summary of [false,true]){
   const f=fixture(),x=pack(f);
   x.w.Grid=null;
   if(!summary)x.w.Summary=null;
   assert.deepEqual(x.decode(),{omitted:true});
   assert.deepEqual(x.reads,summary?['Window','Player','Summary']:['Window','Player']);
   assert.equal(x.decode({},null).g,null);
   if(summary){
    x.files.Summary=gzipSync('{}');
    assert.equal(x.decode(),null);
   }
  }
  const x=pack(fixture());
  x.w.Summary=null;
  x.files.Summary=gzipSync('bad');
  assert.equal(x.decode({Summary:null}).frame,9);
  assert.deepEqual(x.reads,['Window','Player','Grid']);
 });

 test('A bound payload cannot excuse unordered clocks, a different world or inconsistent life',()=>{
  for(const key of ['Player','Summary','Grid']){
   for(const change of [
    v=>{v.Turn=3},v=>{v.GameId='another'},v=>{v.LoadId='another'},v=>{v.WorldSeed=1},
    v=>{v.WorldWrap=true},v=>{v.WorldHeight++},v=>{v.WorldWidth++},v=>{v.PluginVersion='other'},
    v=>{v.IsInGame=false},v=>{v.MajorEmpires.pop()},v=>{v.MajorEmpires[0].EmpireIndex=1},
    v=>{delete v.MajorEmpires[0].IsAlive},v=>{v.MajorEmpires[0].IsAlive=1}
   ]){
    const f=fixture();
    change(key==='Player'?f.Player:f[key].Overview);
    assert.equal(pack(f).decode(),null);
   }
  }
  for(const change of [
   f=>{f.Basis=point(9,1)},f=>{f.Basis=point(7,2)},f=>{f.Basis=point(8,3)},
   f=>{Object.assign(f.Player,point(10,3))},f=>{Object.assign(f.Player,point(8,4))},
   f=>{Object.assign(f.Player,point(9,2))},f=>{f.Player.MajorEmpires[1].IsAlive=true},
   f=>{Object.assign(f.Player,point(9,3));f.Player.MajorEmpires[0].IsAlive=false},
   f=>{f.Summary.Overview.MajorEmpires[0].IsAlive=false;f.Summary.MajorEmpireViews[0].Meta.IsAlive=false;
    f.Player.MajorEmpires[0].IsAlive=false}
  ]){
   const f=fixture();change(f);assert.equal(pack(f).decode(),null);
  }
  const f=fixture();
  f.Summary.Overview.MajorEmpires[1].IsAlive=true;
  f.Summary.MajorEmpireViews[1].Meta.IsAlive=true;
  f.Player.MajorEmpires[0].IsAlive=false;
  assert.equal(pack(f).decode().frame,9);
  Object.assign(f.Player,point(9,4));
  assert.equal(pack(f).decode().beforePlayerFrame,9);
 });

 test('All four seat projections, compact form and full observer geometry are checked independently',()=>{
  for(const key of ['Summary','Grid'])for(const change of [
   p=>{p.MajorEmpireViews.pop()},p=>{p.MajorEmpireViews[3]=p.MajorEmpireViews[1]},
   p=>{delete p.MajorEmpireViews[3].Meta.IsAlive},p=>{p.MajorEmpireViews[3].Meta.IsAlive=true},
   p=>{p.MajorEmpireViews[3].Meta.WorldSeed=0},p=>{p.MajorEmpireViews[0].Meta.GameId='another'},
   p=>{p.MajorEmpireViews[0].Meta.LoadId='another'},p=>{p.MajorEmpireViews[1].Meta.BridgeVersion='other'},
   p=>{delete p.MajorEmpireViews[0].Meta.CapturedAtUtc},p=>{p.MajorEmpireViews[0].Meta.SandboxFrame++},
   p=>{p.MajorEmpireViews[0].Meta.CapturedAtUtc=point(9,1).CapturedAtUtc}
  ]){
   const f=fixture();change(f[key]);assert.equal(pack(f).decode(),null);
  }
  for(const change of [
   f=>{f.Summary.HexTilesIncluded=true},f=>{f.Summary.AllGodHexTiles=[{}]},
   f=>{f.Summary.MajorEmpireViews[1].Map.ExploredHexTiles=[{}]},
   f=>{f.Summary.MajorEmpireViews[2].Map.HexTilesIncluded=true},
   f=>{f.Grid.AllGodHexTiles[1].VisibilityState='LiveVisible'},
   f=>{f.Grid.AllGodHexTiles[1].TerritoryIndex=1},f=>{f.Grid.AllGodHexTiles[1].Column=0},
   f=>{f.Grid.AllGodHexTiles[1].TileIndex=0},f=>{f.Grid.AllCuriosities=null},
   f=>{f.Grid.DiagnosticsWarnings=['GodView.AllTerritories: incomplete']}
  ]){
   const f=fixture();change(f);assert.equal(pack(f).decode(),null);
  }
 });

 test('Revisions on any input invalidate cached work and marker removal cannot select legacy mode',async()=>{
  const names={Window:'observer_window.json',Grid:'god_view_full_hexes.json.gz',
   Summary:'god_view_summary.json.gz',Player:'overview_start.json'};
  const stat=async path=>{
   const key=Object.keys(names).find(k=>path.endsWith(names[k]));
   if(!key)throw Error('unknown file');
   if(revisions[key]===null)throw Object.assign(Error('missing'),{code:'ENOENT'});
   return revisions[key];
  };
  const revisions={...versions};
  const start=await turnStamp(2,stat);
  const clock=publicationClock(stat,2,start);
  for(const key of Object.keys(names)){
   revisions[key]+='x';
   assert.notEqual(await clock(2),start);
   revisions[key]=versions[key];
  }
  const f=fixture(),x=pack(f);
  let time=0,count=0;
  const cache=layerCache(clock,async (turn,stamp)=>{
   count++;
   const layer=readPublication(f.m,turn,stamp,x.read,f.base);
   if(count===1)revisions.Window='changed';
   return layer;
  },()=>time);
  async function poll(at){
   time=at;
   const state=cache.poll(2,time);
   await cache.settled();
   return state;
  }
  assert.equal((await poll(0)).status,'waiting');
  const ready=await poll(3500);
  assert.equal(ready.status,'ready');
  assert.equal(publishedLayer(ready,()=>ready.stamp),ready);
  assert.deepEqual(publishedLayer(ready,()=>start),{status:'sync'});
  assert.deepEqual(publishedLayer(ready,()=>{throw Error('unreadable')}),{status:'unavailable'});
  assert.equal((await poll(15500)).status,'ready');
  assert.equal(count,2);
  revisions.Summary='new';x.files.Summary=gzipSync('{}');
  const stale=await poll(27500);
  assert.equal(stale.status,'invalid');
  assert.equal(stale.layer,null);
  revisions.Window='omitted';x.w.Grid=null;x.w.Summary=null;
  assert.equal((await poll(39500)).status,'omitted');
  assert.equal(count,4);
  revisions.Window=null;
  await assert.rejects(clock(2),/missing observer window/);
  const legacy=await turnStamp(2,stat);
  assert.equal(JSON.parse(legacy).Window,null);
  await assert.rejects(turnStamp(2,async()=>{throw Error('denied')}),/denied/);
 });
};
