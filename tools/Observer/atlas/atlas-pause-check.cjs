'use strict';

// Synthetic manifest revisions and in-memory observations only.
const assert=require('node:assert/strict');
const {test}=require('node:test');
const {manifestData,latestCounters}=require('./survey.cjs');
const {project,source}=require('./observer.cjs');
const {overviewLabels,recordingLabel,sharingText}=require('./arena.js');

module.exports=(fixture,pack)=>{
 function session(bridge=1){
  const {world,Grid:g}=fixture(),v=g.Overview;
  const record={GameId:v.GameId,LastLoadId:v.LoadId,WorldSeed:v.WorldSeed,WorldWidth:v.WorldWidth,
   WorldHeight:v.WorldHeight,WorldWrap:v.WorldWrap,NumberOfMajorEmpires:4,FirstRecordedTurn:1,
   LastRecordedTurn:1,TotalTurnsCompleted:1,TotalLlmCalls:3,StandingsObservedTurn:2,StandingsObservedFrame:9,
   ConfirmedGameEnd:false,GameResult:null,Status:'Paused',CompletionReason:'RecordingSpaceLow',
   BoundaryPauseSha256:'A1'.repeat(32)};
  const m=manifestData(record),s={now:100000,record,v};
  const input={current:m,world,recorded:project(m,world,g),layerAt:()=>null,
   counters:latestCounters([],m,()=>manifestData(s.record))};
  const request=async(_,route)=>route.includes('/game/overview')?s.v:g;
  return Object.assign(s,source(input,bridge,request,()=>s.now));
 }
 const notice=(page,space)=>overviewLabels(page.board,page.source,page.summary,space).notice;
 const low=recordingLabel({at:1,tenths:140},1);
 const ample=recordingLabel({at:1,tenths:300},1);
 const cause=/第 1 回合已完成，因记录盘空间不足已暂停后续回合/;

 test('A confirmed boundary pause survives recovered capacity but clears on resume',async()=>{
  const s=session();
  assert.equal(s.getState(true).summary.spacePauseAfter,undefined);
  await s.warm();
  const page=s.getState(true);
  assert.equal(page.summary.spacePauseAfter,1);
  assert.equal(page.summary.runState,'Paused');
  assert.match(notice(page),cause);
  assert.match(notice(page,ample),cause);
  assert.doesNotMatch(notice(page,ample),/低于 25 GiB/);
  assert.match(notice(page,low),/已暂停后续回合.*低于 25 GiB/);
  assert.doesNotMatch(JSON.stringify(page.summary),/RecordingSpaceLow|pauseFrame|Sha256|A1A1A1A1|CompletionReason/);
  s.record.Status='Running';s.now+=3001;
  const resumed=s.getState(true);
  assert.equal(resumed.summary.runState,'Running');
  assert.equal(resumed.summary.spacePauseAfter,undefined);
  assert.doesNotMatch(notice(resumed,low),/已暂停/);
  assert.match(notice(resumed,low),/低于 25 GiB/);
 });

 test('A manual pause, low reading or malformed boundary alone never supplies the reason',async()=>{
  const s=session(),r=s.record;
  for(const patch of [
   {Status:'PausedForPlayerInput'},{Status:'PausedProviderOutage'},{Status:'Interrupted'},
   {CompletionReason:'manual'},{CompletionReason:'RecordingSpaceLow '},{CompletionReason:['RecordingSpaceLow']},
   {ConfirmedGameEnd:true},{ConfirmedGameEnd:null},{GameResult:{}},{TotalTurnsCompleted:0},
   {TotalTurnsCompleted:'1'},{StandingsObservedTurn:1},{StandingsObservedTurn:3},
   {StandingsObservedFrame:null},{StandingsObservedFrame:-1},{StandingsObservedFrame:1.1},
   {BoundaryPauseSha256:undefined},{BoundaryPauseSha256:'A'.repeat(63)},{BoundaryPauseSha256:'a'.repeat(64)},
   {BoundaryPauseSha256:'X'.repeat(64)},{BoundaryPauseSha256:[r.BoundaryPauseSha256]},
   {BoundaryPauseSha256:r.BoundaryPauseSha256+'\n'}
  ])assert.equal(manifestData({...r,...patch}).pauseFrame,null);
  assert.equal(manifestData({...r,StandingsObservedFrame:0}).pauseFrame,0);
  r.CompletionReason='manual';await s.warm();
  const page=s.getState(true);
  assert.match(notice(page,low),/已暂停.*低于 25 GiB/);
  assert.doesNotMatch(notice(page,low),cause);
  assert.doesNotMatch(JSON.stringify(page.summary),/manual/);
 });

 test('Only a current live overview at or beyond the verified boundary frame qualifies',async()=>{
  for(const key of ['archive','foreign','older','later','ahead','final','stale','unreadable']){
   const s=session(key==='archive'?0:1);
   if(key==='foreign')s.v.LoadId='another-load';
   if(key==='older')s.record.StandingsObservedFrame=10;
   if(key==='later')s.v.Turn=3;
   if(key==='ahead')s.record.StandingsObservedTurn=3;
   if(key==='final')s.v.EndGameStatus='EndGame';
   await s.warm();
   if(key==='stale'||key==='unreadable'){
    assert.equal(s.getState(true).summary.spacePauseAfter,1);
    if(key==='stale')s.now+=25001;
    else {s.now+=3001;s.record=null}
   }
   const page=s.getState(true);
   assert.equal(page.summary?.spacePauseAfter,undefined,key);
   assert.doesNotMatch(notice(page),cause,key);
  }
  const s=session();s.record.StandingsObservedFrame=8;await s.warm();
  const live=s.getState(true);
  assert.match(notice(live),cause);
  assert.doesNotMatch(notice({...live,source:'last'}),cause);
 });

 test('Prior segment pauses never carry over and the bound segment cannot change identity',()=>{
  const {record}=session();
  const prior=manifestData(record);
  const next={...record,LastLoadId:'second',Status:'Running',FirstRecordedTurn:2,LastRecordedTurn:3,
   StandingsObservedTurn:4,TotalTurnsCompleted:2,TotalLlmCalls:4};
  const counters=latestCounters([prior],manifestData(next),()=>manifestData(next));
  const current=counters();
  assert.deepEqual([current.segments,current.last,current.totals.TotalLlmCalls,current.pauseFrame],[2,3,7,null]);
  next.Status='Paused';
  assert.equal(counters().pauseFrame,9);
  next.LastLoadId=record.LastLoadId;
  assert.throws(counters,/changed manifest/);
 });

 test('The latest overview supplies both counts without using the older map layer',async()=>{
  const s=session();
  const base=s.v,tiles=base.WorldWidth*base.WorldHeight;
  s.v={...base,SandboxFrame:base.SandboxFrame+1,
   MajorEmpires:base.MajorEmpires.map(e=>({...e,ExploredTileCount:tiles,VisibleTileCount:e.EmpireIndex})).reverse()};
  await s.warm();
  const page=s.getState(true),b=page.board;
  assert.equal(page.source,'live');
  assert.equal(b.frame,s.v.SandboxFrame);
  assert.equal(b.tileTotal,tiles);
  assert.deepEqual(b.roster.map(e=>e.sight),[0,1,2,3]);
  assert(b.roster.every(e=>e.explored===tiles));
  assert.equal(b.sameTileCounts,false);
 });

 const clone=x=>JSON.parse(JSON.stringify(x));
 function sharingFixture(aligned=false){
  const f=fixture();
  for(const v of [f.Player,f.Grid.Overview,f.Summary.Overview]){
   for(const e of v.MajorEmpires)Object.assign(e,{IsAlive:true,ExploredTileCount:6,VisibleTileCount:2});
  }
  for(const g of [f.Grid,f.Summary])for(const p of g.MajorEmpireViews){
   Object.assign(p.Meta,{IsAlive:true,ExplorationBits:15,VisibilityBits:15});
   Object.assign(p.Map,{TotalWorldTiles:6,ExploredTileCount:6,VisibleTileCount:2});
   p.UnavailableSections=[];p.DiagnosticsWarnings=[];
   p.Diplomacy={CurrentAbilities:'mock-alliance'};
   p.Other='untrusted-detail';
  }
  if(aligned){
   const {SandboxFrame,CapturedAtUtc}=f.Grid.Overview;
   for(const v of [f.Summary.Overview,...f.Summary.MajorEmpireViews.map(p=>p.Meta)])
    Object.assign(v,{SandboxFrame,CapturedAtUtc});
  }
  return f;
 }
 function sharingSource(f,bridge,openingLayer=null){
  const state={now:123000,maps:0,headers:0,view:clone(f.Summary?.Overview??f.Grid.Overview),
   summary:clone(f.Summary),proof:{ended:false}};
  const input={current:f.m,world:f.world,recorded:project(f.m,f.world,f.Grid),openingLayer,
   counters:()=>state.proof,layerAt:()=>openingLayer?{layer:openingLayer,status:'ready'}:null};
  const request=async(_,path)=>{
   if(path.includes('/game/overview')){state.headers++;return state.view}
   state.maps++;return state.summary;
  };
  return Object.assign(state,source(input,bridge,request,()=>state.now));
 }
 const archive=(f,layer)=>sharingSource(f,0,layer).getState(true);
 async function active(f,layer=null){
  const s=sharingSource(f,1,layer);
  await s.warm();
  return s.getState(true);
 }
 const tick=n=>'2024-02-28T15:30:40.000000'+n+'Z';
 function retime(summary,frame,n){
  for(const row of [summary.Overview,...summary.MajorEmpireViews.map(p=>p.Meta)])
   Object.assign(row,{SandboxFrame:frame,CapturedAtUtc:tick(n)});
 }
 test('A live grid cannot promote a larger frame captured earlier or at the same instant',async()=>{
  for(const n of [3,4]){
   const s=sharingSource(sharingFixture(true),1);
   Object.assign(s.view,{SandboxFrame:8,CapturedAtUtc:tick(n)});
   s.view.MajorEmpires[0].ExploredTileCount=5;
   await s.warm();
   const page=s.getState(true);
   assert.deepEqual([page.source,page.board.frame,page.board.roster[0].explored],['live',8,5]);
   assert.equal(page.mapIssue,true);
   assert.equal(page.details,null);
   assert.equal(page.sharing,null);
   assert.deepEqual([s.headers,s.maps],[1,1]);
  }
 });
 test('A cached lower-frame summary cannot come from the future or regress on its own clock',async()=>{
  const s=sharingSource(sharingFixture(true),1);
  Object.assign(s.view,{SandboxFrame:10,CapturedAtUtc:tick(2)});
  await s.warm();
  assert.equal(s.getState(true).details,null);
  const prior=sharingSource(sharingFixture(true),1);
  Object.assign(prior.view,{SandboxFrame:11,CapturedAtUtc:tick(6)});
  await prior.warm();
  assert.equal(prior.getState(true).details.frame,9);
  prior.now+=26000;
  retime(prior.summary,10,2);
  await prior.warm();
  const page=prior.getState(true);
  assert.equal(page.mapIssue,true);
  assert.equal(page.details,null);
  assert.equal(page.sharing,null);
 });
 test('A regressing live overview does not renew counts and the next ordered pair recovers',async()=>{
  const s=sharingSource(sharingFixture(true),1);
  await s.warm();
  const initial=s.getState(true);
  s.now+=26000;
  Object.assign(s.view,{SandboxFrame:10,CapturedAtUtc:tick(2)});
  s.view.MajorEmpires[0].VisibleTileCount=1;
  await s.warm();
  const stale=s.getState(true);
  assert.deepEqual([stale.source,stale.board.frame,stale.board.roster[0].sight],['last',9,2]);
  assert.equal(stale.beat,initial.beat);
  assert.equal(stale.sharing,null);
  assert.deepEqual([s.headers,s.maps],[2,1]);
  s.now+=3001;s.view.CapturedAtUtc=tick(4);
  retime(s.summary,10,4);
  s.summary.Overview.MajorEmpires[0].VisibleTileCount=s.summary.MajorEmpireViews[0].Map.VisibleTileCount=1;
  await s.warm();
  const good=s.getState(true);
  assert.deepEqual([good.source,good.board.frame,good.board.roster[0].sight],['live',10,1]);
  assert.equal(good.sharing.all,false);
  assert.deepEqual([s.headers,s.maps],[3,2]);
 });
 test('One capture can be reused and a later tick in the same frame supplies its own counts',async()=>{
  for(const [frame,n] of [[9,3],[9,2],[8,2]]){
   const s=sharingSource(sharingFixture(true),1);
   Object.assign(s.view,{SandboxFrame:frame,CapturedAtUtc:tick(n).replace('Z','+00:00')});
   if(n<3)s.view.MajorEmpires[2].ExploredTileCount=4;
   await s.warm();
   const page=s.getState(true);
   assert.deepEqual([page.board.frame,page.details.frame,page.board.roster[2].explored],[9,9,6]);
   assert.equal(page.sharing.all,true);
   assert.equal(page.sharing.kind,'live');
  }
 });
 test('A different declared protocol cannot contribute a live map or a shared scope',async()=>{
  const s=sharingSource(sharingFixture(true),1);
  s.view.PluginVersion='other-protocol';
  await s.warm();
  const page=s.getState(true);
  assert.equal(page.board.sameTileCounts,true);
  assert.equal(page.mapIssue,true);
  assert.equal(page.details,null);
  assert.equal(page.sharing,null);
  assert.doesNotMatch(JSON.stringify(page),/other-protocol|PluginVersion/);
 });
 test('Opening masks cannot be reused by a new protocol at an otherwise identical clock',async()=>{
  const f=sharingFixture(true),layer=pack(f).decode();
  f.Summary.Overview.PluginVersion='other-protocol';
  for(const p of f.Summary.MajorEmpireViews){
   p.Meta.BridgeVersion='other-protocol';
   delete p.Meta.ExplorationBits;delete p.Meta.VisibilityBits;
  }
  const page=await active(f,layer);
  assert.equal(page.ground.status,'ready');
  assert.equal(page.details.frame,9);
  assert.equal(page.sharing,null);
  assert.doesNotMatch(JSON.stringify(page),/other-protocol|PluginVersion/);
 });
 test('Legacy boards retain their map and counts without borrowing a versioned sharing label',async()=>{
  const f=sharingFixture(true),layer=pack(f).decode();
  delete f.Grid.Overview.PluginVersion;
  const old=archive(f,layer);
  assert.equal(old.sharing,null);
  assert.equal(old.ground.status,'ready');
  const s=sharingSource(f,1,layer);
  delete s.view.PluginVersion;
  await s.warm();
  const page=s.getState(true);
  assert.equal(page.sharing,null);
  assert.deepEqual([page.details.frame,page.board.tileTotal,page.board.roster[1].sight],[9,6,2]);
  delete s.summary.Overview.PluginVersion;
  s.now+=26000;await s.warm();
  assert.equal(s.getState(true).details.frame,9);
  assert.equal(s.getState(true).sharing,null);
 });
 test('Exactly four aligned map and vision grants are needed for the common label',async()=>{
  const f=sharingFixture();
  f.Summary.MajorEmpireViews.reverse();
  f.Summary.Overview.MajorEmpires.reverse();
  const s=sharingSource(f,1),input=JSON.stringify(s.summary);
  assert.equal(s.getState(true).sharing,null);
  await s.warm();
  const page=s.getState(true);
  assert.equal(page.sharing.all,true);
  for(let i=0;i<4;i++)assert.equal(sharingText(page,i),'四席共享地图和视野');
  assert.equal(JSON.stringify(s.summary),input);
  assert.deepEqual([s.headers,s.maps],[1,1]);
  assert.deepEqual(Object.keys(page.sharing).sort(),['all','frame','kind','rows','turn']);
  assert.deepEqual(page.sharing.rows[2],{seat:2,maps:[0,1,2,3],vision:[0,1,2,3]});
  assert.doesNotMatch(JSON.stringify(page.sharing),/utc|2024-|synthetic|untrusted|mock-alliance|GameId|WorldSeed|key|Bits/);
  f.Summary.MajorEmpireViews[0].Meta.VisibilityBits=8;
  const different=await active(f);
  assert.equal(different.board.sameTileCounts,true);
  assert.equal(different.sharing.all,false);
  assert.match(sharingText(different,3),/视野共享范围 仅本席/);
  assert.doesNotMatch(sharingText(different,0),/四席共享/);
  f.Summary.MajorEmpireViews[0].Meta.VisibilityBits=15;
  f.Summary.MajorEmpireViews[0].Map.VisibleTileCount=f.Summary.Overview.MajorEmpires[0].VisibleTileCount=3;
  const unequal=await active(f);
  assert.equal(unequal.board.sameTileCounts,false);
  assert.equal(unequal.sharing.all,false);
 });
 test('Per-seat scopes preserve zero and unknown and do not infer a grant from alliances or totals',async()=>{
  const f=sharingFixture();
  for(const [s,p] of f.Summary.MajorEmpireViews.entries()){
   p.Meta.ExplorationBits=1<<s;p.Meta.VisibilityBits=1<<s;
  }
  const own=await active(f);
  for(let i=0;i<4;i++)assert.equal(sharingText(own,i),'地图与视野共享范围 仅本席');
  const a=f.Summary.MajorEmpireViews[0].Meta;
  a.ExplorationBits=3;a.VisibilityBits=0;
  assert.equal(sharingText(await active(f),0),'地图共享范围 E0、E1 · 视野共享范围 未列席位');
  for(const invalid of [-1,16,31,15.5,'15',true,null,undefined]){
   a.VisibilityBits=invalid;
   assert.equal(sharingText(await active(f),0),'地图共享范围 E0、E1 · 视野共享范围 待核');
  }
  for(const p of f.Summary.MajorEmpireViews){
   delete p.Meta.ExplorationBits;delete p.Meta.VisibilityBits;
   p.Meta.DetectionBits=15;
  }
  const unknown=await active(f);
  assert.equal(unknown.board.sameTileCounts,true);
  assert.equal(unknown.sharing,null);
  assert.equal(sharingText(unknown,1),'共享情况待核');
 });
 const era='EraStars.FallbackToAiSnapshot';
 function eliminated(){
  const f=sharingFixture(true);
  for(const v of [f.Player,f.Grid.Overview,f.Summary.Overview])v.MajorEmpires[1].IsAlive=false;
  for(const g of [f.Summary,f.Grid])g.MajorEmpireViews[1].Meta.IsAlive=false;
  f.Summary.MajorEmpireViews[1].DiagnosticsWarnings=[era];
  for(const p of f.Summary.MajorEmpireViews)if(p.Meta.IsAlive)Object.assign(p.Meta,{ExplorationBits:13,VisibilityBits:1<<p.Meta.EmpireIndex});
  return f;
 }
 test('Only the surviving seats retain verified scopes after an era fallback',async()=>{
  const f=eliminated();f.Summary.MajorEmpireViews.reverse();
  for(const page of [await active(f),archive(f,pack(f).decode())]){
   assert.equal(page.sharing.all,false);
   assert.deepEqual(page.sharing.rows[1],{seat:1,maps:null,vision:null});
   for(const seat of [0,2,3])assert.deepEqual(page.sharing.rows[seat],{seat,maps:[0,2,3],vision:[seat]});
   assert.doesNotMatch(JSON.stringify(page),/EraStars|FallbackToAiSnapshot/);
  }
 });
 test('The era exception cannot clear other diagnostics or repair missing or conflicting evidence',async()=>{
  for(const change of [
   (p,g)=>g.MajorEmpireViews[0].DiagnosticsWarnings=[era],p=>p.Meta.IsAlive=true,p=>delete p.Meta.IsAlive,
   p=>delete p.UnavailableSections,p=>p.UnavailableSections=['Domain8.Map'],p=>p.Map=null,
   p=>p.Meta.LoadId='other',p=>p.Meta.SandboxFrame++,p=>p.Meta.CapturedAtUtc=tick(4),p=>p.Map.ExploredTileCount--,
   ...[[era,era],[era,'fault'],['fault',era],['fault'],[era+' '],[era+': detail'],[null],era,null,undefined]
    .map(value=>p=>p.DiagnosticsWarnings=value)
  ]){
   const f=eliminated();change(f.Summary.MajorEmpireViews[1],f.Summary);
   assert.equal((await active(f)).sharing,null);
  }
 });
 test('The approved summary is read once, keeps its own clock and never uses grid masks',()=>{
  for(const aligned of [false,true]){
   const f=sharingFixture(aligned),p=pack(f),layer=p.decode();
   assert.deepEqual(p.reads,['Window','Player','Summary','Grid']);
   const page=archive(f,layer);
   assert.equal(page.sharing.frame,aligned?9:8);
   assert.equal(page.sharing.all,aligned);
   assert.equal(page.sharing.kind,'opening');
   assert.match(sharingText(page,2),aligned?/^开局 T2 F9 · 四席共享地图和视野$/:/^开局 T2 F8 · /);
   assert.doesNotMatch(JSON.stringify(page),/synthetic|mock-alliance|untrusted-detail|CapturedAtUtc|WorldSeed|ExplorationBits|VisibilityBits/);
   assert.equal(Object.hasOwn(page.ground,'sharing'),false);
   const initial=pack(f).decode({},null);
   assert.deepEqual(initial.sharing,layer.sharing);
   const other={...f,m:{...f.m,load:'different'},Grid:clone(f.Grid)};
   other.Grid.Overview.LoadId=other.m.load;
   for(const seat of other.Grid.MajorEmpireViews)seat.Meta.LoadId=other.m.load;
   assert.equal(archive(other,layer).sharing,null);
   const altered=clone(layer);
   altered.sharing.rows[0].vision=1;
   assert.equal(archive(f,altered).sharing,null);
  }
  const f=sharingFixture(true),bad=pack(f);
  bad.w.Summary.Sha256='A'.repeat(64);
  assert.equal(bad.decode(),null);
  const omitted=pack(f);
  omitted.w.Summary=null;
  assert.equal(archive(f,omitted.decode()).sharing,null);
  assert.deepEqual(omitted.reads,['Window','Player','Grid']);
  f.Summary.MajorEmpireViews[0].Map.VisibleTileCount=1;
  const layer=pack(f).decode();
  assert.equal(layer.frame,9);
  assert.equal(archive(f,layer).sharing,null);
 });
 test('A different seat clock, missing section, count conflict or bad identity prevents a sharing claim',async()=>{
  for(const mutate of [
   g=>g.MajorEmpireViews.pop(),g=>g.MajorEmpireViews[0].Meta.EmpireIndex=1,
   g=>g.MajorEmpireViews[0].Meta.GameId='other',g=>g.MajorEmpireViews[0].Meta.LoadId='other',
   g=>g.MajorEmpireViews[0].Meta.WorldWrap=true,g=>g.MajorEmpireViews[0].Meta.WorldSeed=3,
   g=>g.MajorEmpireViews[0].Meta.IsAlive=false,g=>g.MajorEmpireViews[0].Meta.SandboxFrame++,
   g=>g.MajorEmpireViews[0].Meta.Turn++,g=>g.MajorEmpireViews[0].Meta.CapturedAtUtc=null,
   g=>g.MajorEmpireViews[0].Meta.CapturedAtUtc=g.Overview.CapturedAtUtc.replace('2Z','3Z'),
   g=>g.MajorEmpireViews[0].Meta.BridgeVersion='other',
   g=>g.MajorEmpireViews[0].Map.ExploredTileCount=4,g=>g.MajorEmpireViews[0].Map.VisibleTileCount=4,
   g=>g.MajorEmpireViews[0].Map.TotalWorldTiles=7,g=>g.MajorEmpireViews[0].Map=null,
   g=>g.MajorEmpireViews[0].UnavailableSections=['Domain8.Map'],g=>g.MajorEmpireViews[0].DiagnosticsWarnings=['fault'],
   g=>g.HexTilesIncluded=true,g=>g.AllGodHexTiles.push({})
  ]){
   const f=sharingFixture();
   mutate(f.Summary);
   assert.equal((await active(f)).sharing,null);
  }
 });
 test('A cached map cannot refresh the clock or conceal conflicting current sharing reports',async()=>{
  const f=sharingFixture(true),layer=pack(f).decode();
  f.Summary.MajorEmpireViews[1].Meta.VisibilityBits=2;
  assert.equal((await active(f,layer)).sharing,null);
  const conflict=sharingSource(f,1,layer);
  conflict.view.SandboxFrame++;conflict.view.CapturedAtUtc=conflict.view.CapturedAtUtc.replace('3Z','4Z');
  await conflict.warm();
  assert.equal(conflict.getState(true).sharing,null);
  f.Summary.MajorEmpireViews[1].Meta.VisibilityBits=15;
  const s=sharingSource(f,1);
  s.view.CapturedAtUtc=s.view.CapturedAtUtc.replace('3Z','4Z');
  await s.warm();
  assert.equal(s.getState(true).sharing,null);
  const later=sharingSource(f,1,layer);
  later.view.SandboxFrame++;later.view.CapturedAtUtc=later.view.CapturedAtUtc.replace('3Z','4Z');
  await later.warm();
  const old=later.getState(true);
  assert.equal(old.sharing.kind,'opening');
  assert.equal(old.sharing.all,false);
  assert.match(sharingText(old,0),/^开局 T2 F9 · /);
  later.now+=25001;
  assert.equal(later.getState(true).sharing,null);
  assert.deepEqual([later.headers,later.maps],[1,1]);
  const expired=sharingSource(f,1,layer);
  expired.view.Turn++;expired.summary.Overview.Turn++;
  await expired.warm();
  assert.equal(expired.getState(true).sharing,null);
  const gone=sharingSource(f,1,layer);
  gone.proof=null;
  await gone.warm();
  assert.equal(gone.getState(true).sharing,null);
 });
};

// Exercise only the safe projections. No recording, browser, or game access.
const {seatCounts}=require('./seat-counts.cjs');
const {tileRead}=require('./arena.js');
function counterSample(){
 const MajorEmpires=[2,0,3,1].map(EmpireIndex=>({EmpireIndex,ExploredTileCount:4+EmpireIndex,
  VisibleTileCount:EmpireIndex,ExplorationBits:7,VisibilityBits:3}));
 return {WorldWidth:4,WorldHeight:2,NumberOfMajorEmpires:4,Turn:6,SandboxFrame:15,MajorEmpires};
}
test('Tile coverage is seat-specific and keeps the overview dimensions',()=>{
 const view=counterSample(),old=JSON.stringify(view),c=seatCounts(view);
 assert.equal(c.tileTotal,8);
 assert.deepEqual(c.rows,[{explored:4,sight:0},{explored:5,sight:1},{explored:6,sight:2},{explored:7,sight:3}]);
 assert.equal(c.sameTileCounts,false);
 assert.equal(JSON.stringify(view),old);
 assert.equal(tileRead(c.rows[2].explored,c.tileTotal),'6/8 75%');
 assert.equal(tileRead(c.rows[2].sight,c.tileTotal),'2/8 25%');
});
test('Only four complete matching pairs supply the equality label',()=>{
 const v=counterSample();
 for(const row of v.MajorEmpires)Object.assign(row,{ExploredTileCount:8,VisibleTileCount:2});
 assert.equal(seatCounts(v).sameTileCounts,true);
 for(const edit of [{VisibleTileCount:1},{ExploredTileCount:7},{VisibleTileCount:null},{ExploredTileCount:9}]){
  const change={...v,MajorEmpires:v.MajorEmpires.map((r,i)=>i?r:{...r,...edit})};
  assert.equal(seatCounts(change).sameTileCounts,false);
 }
 for(const row of v.MajorEmpires)delete row.VisibleTileCount;
 assert.equal(seatCounts(v).sameTileCounts,false);
});
test('Malformed frame, dimensions or roster cannot borrow another denominator',()=>{
 const v=counterSample();
 for(const delta of [{WorldWidth:0},{WorldHeight:'2'},{WorldWidth:1.4},{WorldHeight:Number.MAX_SAFE_INTEGER},
  {Turn:null},{SandboxFrame:-1},{SandboxFrame:null},{NumberOfMajorEmpires:3},
  {MajorEmpires:v.MajorEmpires.slice(1)},{MajorEmpires:[...v.MajorEmpires.slice(0,3),v.MajorEmpires[0]]}]){
  const c=seatCounts({...v,...delta});
  assert.equal(c.tileTotal,null);
  assert.equal(c.sameTileCounts,false);
  assert(c.rows.every(r=>r.explored===null&&r.sight===null));
 }
});
test('Missing counts stay unknown, valid zero remains zero and contradictions stay unconfirmed',()=>{
 for(const bad of [undefined,null,true,'4',-1,1.5,9,NaN,Infinity]){
  const v=counterSample();
  v.MajorEmpires[0].ExploredTileCount=bad;
  v.MajorEmpires[1].VisibleTileCount=bad;
  const c=seatCounts(v);
  assert.deepEqual(c.rows[2],{explored:null,sight:2});
  assert.deepEqual(c.rows[0],{explored:4,sight:null});
  assert.equal(tileRead(bad,8),'待核');
 }
 const v=counterSample();
 v.MajorEmpires[0].VisibleTileCount=7;
 assert.deepEqual(seatCounts(v).rows[2],{explored:null,sight:null});
 assert.equal(tileRead(0,8),'0/8 0%');
 assert.equal(tileRead(1,null),'待核');
 assert.equal(tileRead(0,0),'待核');
});
test('Rounding cannot create completion or erase positive coverage',()=>{
 assert.equal(tileRead(1,3),'1/3 33.33%');
 assert.equal(tileRead(2,3),'2/3 66.67%');
 assert.equal(tileRead(11999,12000),'11999/12000 99.99%');
 assert.equal(tileRead(29999,30000),'29999/30000 >99.99%');
 assert.equal(tileRead(30000,30000),'30000/30000 100%');
 assert.equal(tileRead(1,30000),'1/30000 <0.01%');
});
