'use strict';

// Use the existing in-memory bridge and independent server and browser clocks.
const assert=require('node:assert/strict');
const {test}=require('node:test');
const {firstMapPeek,usefulPeek,pageAt,sharingText,seatTiles,seatScope,focusReadings,sightCaption,tileNoteChanged}=require('./arena.js');
const {admit,atlas}=require('./survey.cjs');
const {project}=require('./observer.cjs');

function page(){
 const seats=[0,1,2,3];
 const board={turn:3,frame:27,end:false,tileTotal:12,sameTileCounts:true,
  roster:seats.map(seat=>({seat,alive:true,explored:7,sight:0}))};
 return {source:'live',now:124000,beat:112000,received:100000,board,mapIssue:false,
  details:{turn:3,frame:27},summary:{ended:false},space:{at:123000,tenths:420},
  ground:{status:'ready',turn:3,frame:21,revision:2},
  sharing:{kind:'live',turn:3,frame:27,all:true,rows:seats.map(seat=>({seat,maps:seats,vision:seats}))}};
}
function withdrawn(d,source){
 assert.equal(d.source,source);
 assert.equal(d.details,null);
 assert.equal(d.sharing,null);
 assert.deepEqual(d.ground,{status:'waiting'});
 for(let s=0;s<4;s++)assert.equal(sharingText(d,s),'共享情况待核');
}
function scheduler(initial,peek,visible=()=>true){
 const state={current:initial,time:0,jobs:[]};
 state.check=firstMapPeek(()=>state.current,visible,peek,(run,ms)=>{
  assert.equal(ms,700);
  state.jobs.push(run);
 },()=>state.time);
 return state;
}

module.exports=viewer=>{
 async function armyPage(alive,duplicate=false,reverse=false){
  const s=viewer(),g=s.map,p=g.MajorEmpireViews[1];
  for(const v of [s.view,g.Overview])Object.assign(v.MajorEmpires[1],{IsAlive:alive,ArmyCount:1});
  p.Meta.IsAlive=alive;
  const id=duplicate?71:72;
  p.Military.OwnArmies=[{ArmyGuid:id,OwnerEmpireIndex:1,TileIndex:1,Column:1,Row:0,UnitsTotalCount:3}];
  if(reverse)g.MajorEmpireViews.reverse();
  g.AllActiveBattles=[{IsFinished:false,AttackerEmpireIndex:1,DefenderEmpireIndex:0,
   AttackerMainArmyGuid:id,DefenderMainArmyGuid:71,BattleTileIndex:2}];
  await s.warm();
  return s.getState(true);
 }
 test('Only a living owner can keep these army markers and battle jump targets',async()=>{
  const live=(await armyPage(true)).details;
  assert.deepEqual(live.pieces,[{s:0,t:0,units:2},{s:1,t:1,units:3}]);
  assert.deepEqual([live.battles[0].aa,live.battles[0].da],[1,0]);
  assert.equal(live.partialArmies,false);
  const page=await armyPage(false),d=page.details;
  assert.equal(page.board.roster[1].armies,1);
  assert.equal(d.partialArmies,true);
  assert.deepEqual(d.pieces,[{s:0,t:0,units:2}]);
  assert.deepEqual([d.battles[0].aa,d.battles[0].da,d.battles[0].t],[-1,0,2]);
 });
 test('A duplicate from a dead owner invalidates both marker claims in either input order',async()=>{
  for(const reverse of [false,true]){
   const d=(await armyPage(false,true,reverse)).details;
   assert.equal(d.partialArmies,true);
   assert.deepEqual(d.pieces,[]);
   assert.deepEqual([d.battles[0].aa,d.battles[0].da],[-1,-1]);
  }
 });
 function counts(v,sight=2){
  for(const e of v.MajorEmpires)Object.assign(e,{ExploredTileCount:6,VisibleTileCount:sight});
 }
 function pair(){
  const s=viewer();
  counts(s.view);counts(s.map.Overview);
  s.view.MajorEmpires.reverse();
  return s;
 }
 // Move only the injected server clock as the in-memory response is read.
 function delay(s,key,ms){
  const value=s[key];
  Object.defineProperty(s,key,{get(){s.now+=ms;return value}});
 }
 function retime(g,frame,tick){
  for(const row of [g.Overview,...g.MajorEmpireViews.map(p=>p.Meta)]){
   row.SandboxFrame=frame;
   row.CapturedAtUtc='2024-02-28T15:30:40.000000'+tick+'Z';
  }
 }
 test('The overview and the live map each spend their own request time',async()=>{
  for(const newer of [false,true]){
   const s=pair(),start=s.now;
   if(newer)retime(s.map,10,4);
   delay(s,'view',5500);delay(s,'map',17000);
   await s.warm();
   const d=s.getState(true);
   assert.deepEqual([d.now,d.beat,d.received],[start+22500,newer?start+5500:start,start+5500]);
   assert.equal(d.details.frame,newer?10:9);
   s.now=d.beat+25000;
   assert.ok(s.getState(true).details);
   s.now++;
   withdrawn(s.getState(true),'last');
   assert.deepEqual(s.requests,['view','map']);
  }
 });
 test('Late completion and a backwards clock cannot publish an expired response',async()=>{
  for(const [key,ms] of [['view',6500],['map',18000],['view',-1],['map',-1]]){
   const s=pair();
   delay(s,key,ms);
   await s.warm();
   const d=s.getState(true);
   if(key==='view'){
    assert.equal(d.source,'offline');
    assert.deepEqual(s.requests,['view']);
   }else{
    withdrawn(d,ms<0?'last':'live');
    assert.equal(d.mapIssue,true);
    assert.equal(d.received,0);
    assert.deepEqual(s.requests,['view','map']);
   }
  }
 });
 test('A lagging frame can carry a genuinely new tick, but never renew the same tick',async()=>{
  const s=pair();
  Object.assign(s.view,{SandboxFrame:11,CapturedAtUtc:'2024-02-28T15:30:40.0000006Z'});
  await s.warm();
  const first=s.getState(true);
  s.now+=26000;retime(s.map,9,4);
  await s.warm();
  const newer=s.getState(true);
  assert.equal(newer.details.frame,first.details.frame);
  assert.equal(newer.details.at,first.details.at);
  assert.equal(newer.received,s.now);
  s.now+=26000;await s.warm();
  const repeated=s.getState(true);
  withdrawn(repeated,'live');
  assert.equal(repeated.received,newer.received);
 });
 test('An invalid calendar timestamp cannot acquire a normalized display time',async()=>{
  const s=pair();
  s.view.CapturedAtUtc='2024-02-31T12:00:00Z';
  await s.warm();
  const d=s.getState(true);
  assert.equal(d.board.at,null);
  assert.equal(d.board.roster[0].sight,2);
  assert.equal(d.sharing,null);
 });
 test('A contradictory tile count at the exact tick keeps the overview and withholds the map',async()=>{
  for(const bad of [{ExploredTileCount:5},{VisibleTileCount:0}]){
   const s=pair();
   Object.assign(s.map.Overview.MajorEmpires[2],bad);
   s.view.CapturedAtUtc=s.view.CapturedAtUtc.replace('Z','+00:00');
   await s.warm();
   const d=s.getState(true);
   withdrawn(d,'live');
   assert.equal(d.mapIssue,true);
   assert.deepEqual([d.board.roster[2].explored,d.board.roster[2].sight,d.received],[6,2,0]);
   assert.deepEqual(s.requests,['view','map']);
  }
 });
 test('A cached conflict or a conflicting new pair hides even a young map until a valid refresh',async()=>{
  for(const advance of [3001,12001]){
   const s=pair();
   await s.warm();
   const prior=s.getState(true);
   assert.ok(prior.details);
   s.now+=advance;
   counts(s.view,3);
   if(advance>12000){
    // The old layer is still within its lease, but the new map contradicts the new overview.
    for(const r of [s.view,s.map.Overview,...s.map.MajorEmpireViews.map(p=>p.Meta)]){
     r.SandboxFrame++;
     r.CapturedAtUtc='2024-02-28T15:30:41.0000003Z';
    }
   }
   s.getState();
   await new Promise(setImmediate);
   const conflict=s.getState(true);
   withdrawn(conflict,'live');
   assert.equal(conflict.mapIssue,true);
   assert.equal(conflict.received,prior.received);
   assert.equal(conflict.board.roster[0].sight,3);
   assert.equal(s.requests.length,advance>12000?4:3);
   counts(s.map.Overview,3);
   s.now+=12001;
   s.getState();
   await new Promise(setImmediate);
   const recovered=s.getState(true);
   assert.equal(recovered.mapIssue,false);
   assert.equal(recovered.details.frame,recovered.board.frame);
   assert.equal(recovered.received,s.now);
  }
 });
 test('Missing evidence and distinct ticks within a millisecond do not establish a conflict',async()=>{
  for(const key of ['no-view-time','no-map-time','no-times','no-count','later-map','later-view']){
   const s=pair(),m=s.map.Overview;
   counts(m,3);
   if(key==='no-view-time'||key==='no-times')delete s.view.CapturedAtUtc;
   if(key==='no-map-time'||key==='no-times')delete m.CapturedAtUtc;
   if(key==='no-count')for(const e of m.MajorEmpires)delete e.VisibleTileCount;
   if(key==='later-map')s.view.CapturedAtUtc='2024-02-28T15:30:40.0000002Z';
   if(key==='later-view')s.view.CapturedAtUtc='2024-02-28T15:30:40.0000004Z';
   await s.warm();
   const d=s.getState(true);
   assert.equal(d.mapIssue,false);
   assert.ok(d.details);
   assert.equal(d.board.roster[0].sight,key==='later-map'?3:2);
  }
 });
 test('An older or unclocked map cannot clear a previously observed count conflict',async()=>{
  for(const bad of ['earlier-frame','earlier-tick','unclocked','missing-count']){
   const s=pair();
   counts(s.map.Overview,3);
   await s.warm();
   withdrawn(s.getState(true),'live');
   counts(s.map.Overview);
   if(bad==='earlier-frame')retime(s.map,8,2);
   if(bad==='earlier-tick')retime(s.map,9,2);
   if(bad==='unclocked')delete s.map.Overview.CapturedAtUtc;
   if(bad==='missing-count')delete s.map.Overview.MajorEmpires[0].VisibleTileCount;
   s.now+=12001;s.getState();await new Promise(setImmediate);
   const again=s.getState(true);
   withdrawn(again,'live');
   assert.equal(again.mapIssue,true);
   assert.equal(again.board.roster[0].sight,2);
   counts(s.map.Overview);retime(s.map,9,4);
   s.now+=12001;s.getState();await new Promise(setImmediate);
   const good=s.getState(true);
   assert.equal(good.mapIssue,false);
   assert.equal(good.details.frame,9);
   assert.equal(good.received,s.now);
   assert.deepEqual(s.requests,['view','map','view','map','view','map']);
  }
 });
 test('A new load owns its sight counts even on the same turn and frame as the previous hold',()=>{
  const old=pair().map,v=old.Overview;
  const prior={game:v.GameId,load:v.LoadId,w:v.WorldWidth,h:v.WorldHeight,wrap:v.WorldWrap,seed:v.WorldSeed,
   start:1,last:v.Turn-1,ended:false};
  const next={...prior,load:'continued',start:v.Turn,last:v.Turn},world=atlas(prior,old);
  admit(prior,next,new Set([prior.load]));
  assert.throws(()=>project(next,world,old),/overview/);
  for(const sight of [0,3]){
   const newer=pair().map;
   for(const row of [newer.Overview,...newer.MajorEmpireViews.map(p=>p.Meta)])row.LoadId=next.load;
   counts(newer.Overview,sight);
   const b=project(next,world,newer).board;
   assert(b.roster.every(e=>e.explored===6&&e.sight===sight));
   assert(project(prior,world,old).board.roster.every(e=>e.explored===6&&e.sight===2));
  }
 });
 test('A slow first basemap counts against both deadlines before the first draw',()=>{
  const d=page(),start=5000;
  d.beat=d.received;
  // The server sample was already 24 seconds old when /state was produced.
  assert.equal(pageAt(d,start,start+1000),d);
  withdrawn(pageAt(d,start,start+1001),'last');
  withdrawn(pageAt(d,start,start+31000),'last');
  withdrawn(pageAt(d,start,start-1),'last');
  assert.equal(d.source,'live');
  assert.equal(d.ground.status,'ready');
 });
 test('An expired grid withdraws both scopes even when the overview stays fresh',()=>{
  for(const kind of ['opening','live']){
   const d=page(),start=8000;
   d.sharing.kind=kind;
   const original=JSON.stringify(d);
   assert.match(sharingText(d,2),/四席共享地图和视野/);
   assert.equal(pageAt(d,start,start+1000),d);
   const partial=pageAt(d,start,start+1001);
   withdrawn(partial,'live');
   assert.equal(partial.board,d.board);
   assert.equal(partial.board.roster[2].sight,0);
   assert.equal(partial.board.roster[2].explored,7);
   assert(tileNoteChanged(d,partial));
   assert.equal(pageAt(partial,start,start+13000),partial);
   withdrawn(pageAt(partial,start,start+13001),'last');
   assert.equal(JSON.stringify(d),original);
   assert.equal(sharingText({...d,details:null},2),'共享情况待核');
  }
 });
 test('Live sharing requires the displayed map while older opening scopes retain their clock',()=>{
  const d=page();
  for(const details of [null,{turn:2,frame:27},{turn:3,frame:26},{turn:3,frame:28},{turn:3}]){
   assert.equal(sharingText({...d,details},0),'共享情况待核');
  }
  const earlier={...d,details:{turn:3,frame:26},sharing:{...d.sharing,kind:'opening',frame:21,all:false}};
  assert.match(sharingText(earlier,0),/^开局 T3 F21 · 地图与视野共享范围/);
  assert.equal(sharingText({...earlier,details:{turn:3,frame:20}},0),'共享情况待核');
 });
 test('A stale membership cannot name an eliminated seat or silently shrink to self',()=>{
  for(const alive of [false,null]){
   const d=page();
   d.board.roster[2].alive=alive;
   d.sharing.all=false;
   const first=d.sharing.rows[0];
   assert.equal(sharingText(d,0),'共享情况待核');
   assert.equal(sharingText(d,2),'共享情况待核');
   first.maps=[0,1];
   assert.equal(sharingText(d,0),'地图共享范围 E0、E1 · 视野共享范围 待核');
   first.vision=[1];
   assert.equal(sharingText(d,0),'地图共享范围 E0、E1 · 视野共享范围 待核');
   first.vision=[];
   assert.equal(sharingText(d,0),'地图共享范围 E0、E1 · 视野共享范围 未列席位');
   assert.equal(d.board.roster[2].sight,0);
   assert.equal(sightCaption(d,d.board.roster[2]),alive===false?'记录可见':'当时可见');
  }
 });
 test('An opening scope cannot date the selected overview or its older map counts',()=>{
  const d=page(),e=d.board.roster[2];
  Object.assign(e,{area:5,money:8,influence:7,science:3});
  d.details.empires=[{wars:2,allies:0},null,{wars:0,allies:1}];
  assert.equal(focusReadings(d,2),'领土 5 · 金钱 8 · 影响力 7 · 科研 3 · 战争 0 · 同盟 1');
  d.details.frame=26;
  d.sharing={...d.sharing,kind:'opening',frame:21,all:false};
  assert.match(sharingText(d,2),/^开局 T3 F21 · /);
  assert.equal(focusReadings(d,2),'概览 F27 · 领土 5 · 金钱 8 · 影响力 7 · 科研 3 · 地图 F26 · 战争 0 · 同盟 1');
  assert.equal(sightCaption(d,e),'当前可见');
  d.details.frame=27;
  assert.match(focusReadings(d,2),/^概览 F27 · 领土 .* · 科研 3 · 战争 0/);
  for(const source of ['last','archive','waiting','offline'])
   assert.equal(sightCaption({...d,source},e),'当时可见');
  assert.equal(sightCaption(d,{...e,alive:false}),'记录可见');
  assert.equal(sightCaption(d,{...e,alive:null}),'当时可见');
 });
 test('A known map can be complete while live sight differs and no sharing proof exists',()=>{
  const d=page();
  d.sharing=null;
  for(const e of d.board.roster)e.explored=d.board.tileTotal;
  for(const e of d.board.roster)assert.equal(seatScope(d,e),'共享情况待核');
  d.board.sameTileCounts=false;
  d.board.roster[0].sight=6;
  d.board.roster[1].sight=d.board.roster[3].sight=3;
  d.board.roster[2].alive=false;
  for(const e of d.board.roster){
   const [known,sight]=seatTiles(d,e);
   assert.equal(known.label,'已知地格');
   assert.equal(known.text,'12/12 100%');
   assert.match(known.description,/战雾/);
   assert.equal(sight.label,e.alive?'当前可见':'记录可见');
   assert.equal(sight.fill,[50,25,0,25][e.seat]);
   if(e.alive)assert.equal(seatScope(d,e),'共享情况待核');
  }
  const dead=d.board.roster[2];
  assert.equal(seatScope(d,dead),'已淘汰 · 已知地格 12/12 100% · 记录可见 0/12 0%');
  for(const source of ['archive','last','waiting','offline']){
   assert.equal(seatTiles({...d,source},dead)[1].label,'记录可见');
   assert.equal(seatTiles({...d,source},d.board.roster[0])[1].label,'当时可见');
  }
 });
 test('A missing reading suppresses its bar without replacing an observed zero',()=>{
  const d=page(),e=d.board.roster[1];
  for(const sight of [null,undefined,-1,1.25,13,'0']){
   const [known,unknown]=seatTiles(d,{...e,sight});
   assert.equal(unknown.text,'待核');
   assert.equal(unknown.fill,null);
   assert.equal(known.text,'7/12 58.33%');
  }
  const [missing,zero]=seatTiles(d,{...e,explored:null});
  assert.equal(missing.fill,null);
  assert.equal(zero.text,'0/12 0%');
  assert.equal(zero.fill,0);
 });
 test('Missing, future or unrelated frames cannot supply diplomatic counts',()=>{
  const d=page(),e=d.board.roster[0];
  d.details.empires=[{wars:0,allies:1}];
  for(const change of [null,{turn:2},{frame:28},{frame:null},{frame:-1},{frame:'27'}]){
   const details=change&&{...d.details,...change};
   assert.match(focusReadings({...d,details},0),/科研 – · 地图待核$/);
  }
  assert.match(focusReadings(d,3),/战争 待核 · 同盟 待核$/);
  d.sharing.kind='opening';delete d.board.frame;
  assert.equal(focusReadings(d,0),'概览帧待核 · 地图待核');
  assert.equal(sharingText(d,0),'共享情况待核');
  assert.equal(sightCaption(d,e),'当时可见');
 });
 test('Waiting for a first live overview does not spend or loop the cache-only peek',async()=>{
  const s=viewer(),waiting=s.getState(true);
  assert.equal(waiting.source,'waiting');
  assert.ok(waiting.details);
  let reads=0,answer;
  const p=scheduler(waiting,()=>{reads++;answer=s.getState(true)});
  for(let i=0;i<5;i++){p.current=s.getState(true);p.check()}
  assert.equal(p.jobs.length,0);
  assert.deepEqual(s.requests,[]);
  await s.warm();
  const live=s.getState(true);
  p.current={...live,details:null};
  p.check();p.check();
  assert.equal(p.jobs.length,1);
  p.time=700;p.jobs[0]();
  assert.equal(reads,1);
  assert.equal(answer.details.frame,live.board.frame);
  p.current={...live,details:null};p.check();
  assert.equal(p.jobs.length,1);
  assert.deepEqual(s.requests,['view','map']);
 });
 test('An idle tab can peek once after 30 seconds without starting another capture',async()=>{
  const s=viewer();
  await s.warm();
  s.now+=31000;
  const stale=s.getState(true);
  assert.equal(stale.source,'last');
  assert.equal(stale.details,null);
  let seen;
  const p=scheduler(stale,()=>{seen=s.getState(true)});
  p.check();
  assert.equal(p.jobs.length,1);
  await s.warm();
  p.time=700;p.jobs[0]();
  assert.equal(seen.source,'live');
  assert.ok(seen.details);
  p.current=stale;p.check();
  assert.equal(p.jobs.length,1);
  assert.deepEqual(s.requests,['view','map','view','map']);
 });
 test('A hidden first observation ages locally and spends one cache read when visible',async()=>{
  const s=viewer();
  await s.warm();
  const initial=s.getState(true);
  let visible=false,reads=0;
  const p=scheduler(initial,()=>{reads++;s.getState(true)},()=>visible);
  p.check();p.check();
  assert.equal(p.jobs.length,0);
  p.current=pageAt(initial,0,31000);
  assert.equal(p.current.source,'last');
  visible=true;
  p.check(31000);p.check(31000);
  assert.equal(p.jobs.length,1);
  p.time=700;p.jobs[0]();
  visible=false;p.check();visible=true;p.check(32000);
  assert.equal(reads,1);
  assert.equal(p.jobs.length,1);
  assert.deepEqual(s.requests,['view','map']);
  assert.equal(p.current.source,'last');
 });
 test('Hiding before the callback defers the single peek without changing the ordinary poll',()=>{
  const d={...page(),details:null,sharing:null,ground:{status:'waiting'}};
  let visible=true,reads=0;
  const p=scheduler(d,()=>reads++,()=>visible);
  p.check();visible=false;p.time=700;p.jobs.shift()();
  assert.equal(reads,0);
  visible=true;p.check();p.check();
  assert.equal(p.jobs.length,1);
  p.time=1400;p.jobs.shift()();
  assert.equal(reads,1);p.check();assert.equal(p.jobs.length,0);
 });
 test('A repeated read may fill the map but cannot restore the same expired overview',()=>{
  const live=page(),missing={...live,details:null,sharing:null,ground:{status:'waiting'}};
  const last=pageAt(live,0,13001);
  assert.equal(usefulPeek(missing,live),true);
  assert.equal(usefulPeek(missing,missing),false);
  assert.equal(usefulPeek(last,live),false);
  assert.equal(usefulPeek(last,{...live,beat:live.beat+1}),true);
  for(const source of ['archive','last','waiting','offline']){
   assert.equal(usefulPeek(missing,{...live,source}),false);
  }
  assert.equal(usefulPeek(last,{...live,beat:NaN}),false);
  assert.equal(usefulPeek(last,{...live,beat:live.beat-1}),false);
 });
 test('A missed optional peek preserves a fresh overview without renewing its age',()=>{
  const first={...page(),details:null,ground:{status:'waiting'},sharing:null};
  const timeout={failed:true,peek:true},start=500;
  const keep=pageAt(first,start,start+1900,timeout);
  assert.equal(keep,first);
  assert.equal(keep.summary.ended,false);
  assert.equal(keep.space.tenths,420);
  assert.equal(pageAt(keep,start,start+13000,timeout),keep);
  withdrawn(pageAt(keep,start,start+13001,timeout),'last');
  const lost=pageAt(page(),start,start+1,{failed:true,peek:false});
  withdrawn(lost,'last');
  assert.equal(lost.summary,null);assert.equal(lost.space,null);
 });
 test('An already populated first live response never arms a later peek',()=>{
  const p=scheduler(page(),()=>assert.fail('unexpected peek'));
  p.check();p.current={...page(),details:null};p.check();
  assert.equal(p.jobs.length,0);
 });
 test('A frozen final map and recording-only pages keep their original observation',async()=>{
  const s=viewer();
  s.view.EndGameStatus=s.map.Overview.EndGameStatus='EndGame';
  await s.warm();
  const end=s.getState(true),archive=viewer(0).getState(true);
  assert.equal(end.board.end,true);
  assert.equal(archive.source,'archive');
  for(const d of [end,archive]){
   assert.ok(d.details);
   assert.equal(pageAt(d,10,90010),d);
   const lost=pageAt(d,10,90011,{failed:true,peek:false});
   assert.equal(lost.board,d.board);assert.equal(lost.details,d.details);
   assert.equal(lost.ground,d.ground);assert.equal(lost.source,d.source);
  }
 });
};
