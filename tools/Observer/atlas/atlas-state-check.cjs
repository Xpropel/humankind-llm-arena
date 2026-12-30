'use strict';

// Shared synthetic fixtures come from atlas-check. No worker, filesystem,
// browser, HTTP endpoint or external clock is needed for these checks.
const assert=require('node:assert/strict');
const {test}=require('node:test');
const {gzipSync,inflateSync}=require('node:zlib');
const {manifestData,atlas,reference,turnLayer,recordedGrid,decodeSnapshot,turnStamp,layerCache}=require('./survey.cjs');
const {project,mapReceipt,mapCurrent,mapOverview,battleView}=require('./observer.cjs');
const {place,mapViewport,anchoredPan,runLabel,overviewLabels}=require('./arena.js');
const landscape=require('./landscape.cjs');

test('A resized panel retains its focal point and clips only at a map boundary',()=>{
 const offset={x:13.25,y:-6.125};
 for(const [w,h] of [[400,300],[1600,900],[850,390],[980,980]]){
  const v=mapViewport(w,h,120,70,4,offset);
  assert(Math.abs((w/2-v.x)/v.k-(60-offset.x))<1e-9);
  assert(Math.abs((h/2-v.y)/v.k-(35-offset.y))<1e-9);
 }
 const edge=mapViewport(600,350,120,70,2,{x:999,y:-999});
 assert.equal(edge.x,0);
 assert.equal(edge.y+edge.ch,350);
});
test('Zoom retains the tile under an off-centre pointer',()=>{
 const pan={x:4,y:-2},mx=-35,my=84;
 const old=mapViewport(820,470,122,68,2,pan);
 const shifted=anchoredPan(pan,old.k,1.5,mx,my);
 const current=mapViewport(820,470,122,68,3,shifted);
 assert(Math.abs((410+mx-old.x)/old.k-(410+mx-current.x)/current.k)<1e-9);
 assert(Math.abs((235+my-old.y)/old.k-(235+my-current.y)/current.k)<1e-9);
});

// Read the RGB rows written by our own renderer. Each row uses the PNG Sub filter.
function rows(image){
 const width=image.readUInt32BE(16),height=image.readUInt32BE(20);
 const chunks=[];
 for(let i=8;i<image.length;){
  const size=image.readUInt32BE(i);
  if(image.toString('ascii',i+4,i+8)==='IDAT')chunks.push(image.subarray(i+8,i+8+size));
  i+=size+12;
 }
 const raw=inflateSync(Buffer.concat(chunks),{maxOutputLength:(width*3+1)*height});
 return Array.from({length:height},(_,y)=>{
  const start=y*(1+3*width);
  assert.equal(raw[start],1);
  const row=Buffer.from(raw.subarray(start+1,start+1+width*3));
  for(let x=3;x<row.length;x++)row[x]=(row[x]+row[x-3])&255;
  return row;
 });
}
test('Changing one forest does not redraw a distant river or coastline',()=>{
 const w=20,h=8,rivers=[[34,54],[54,74],[74,94],[94,114]];
 const cells=Array.from({length:w*h},(_,i)=>{
  const ocean=i%w>=18;
  return [0,ocean?2:0,ocean?1:3,Number(ocean),0,1,[]];
 });
 const grid={w,h,stagger:0,types:['Prairie','Forest','Water'],cells,rivers,ridges:[]};
 const before=landscape(grid);
 cells[2*w+1][1]=1;
 const after=landscape(grid);
 for(const name of ['relief.png','preview.png']){
  const a=rows(before[name]),b=rows(after[name]);
  assert(a.some((row,y)=>!row.equals(b[y])));
  a.forEach((row,y)=>{
   const middle=3*Math.floor(row.length/6);
   assert(row.subarray(middle).equals(b[y].subarray(middle)));
  });
 }
});

module.exports=({sample,pendingSample})=>{
 test('Changing the order of tiles and edges preserves confluences and ridge strokes',()=>{
  const {m,g}=sample();
  const flow=new Map([[0,1],[2,1],[1,4]]);
  for(const t of g.AllGodHexTiles){
   t.HasRiver=flow.has(t.TileIndex)||t.TileIndex===4;
   for(const edge of t.Neighbors){
    edge.FlowsToNeighbour=flow.get(t.TileIndex)===edge.TileIndex;
    edge.HasRidge=t.TileIndex===1||edge.TileIndex===1;
   }
  }
  const original=atlas(m,g);
  g.AllGodHexTiles.reverse();
  for(const t of g.AllGodHexTiles)t.Neighbors.reverse();
  const shuffled=atlas(m,g);
  assert.deepEqual(shuffled.rivers,[[0,1],[1,4],[2,1]]);
  assert.deepEqual(shuffled.ridges,original.ridges);
  assert.deepEqual(reference(shuffled),reference(original));
  const expected=landscape(original);
  assert.deepEqual(landscape(shuffled),expected);
  for(const edge of g.AllGodHexTiles.find(t=>t.TileIndex===0).Neighbors)edge.FlowsToNeighbour=false;
  assert(!landscape(atlas(m,g))['relief.png'].equals(expected['relief.png']));
 });

 test('An end signal without a scoreboard supplies no ranking or missing life flags',()=>{
  const {record,m,g}=sample();
  const report=manifestData({...record,ConfirmedGameEnd:true,Status:'EndedWithoutScoreboard'});
  assert.equal(runLabel(report.runState),'已结束，排名未确认');
  const b=project(m,atlas(m,g),g).board;
  const old=overviewLabels(b,'last',report);
  assert.equal(old.phase,'结算待核');
  assert.doesNotMatch(old.notice,/最后存活|获胜|第一名/);
  const final=overviewLabels({...b,end:true},'live',report);
  assert.match(final.notice,/最后存活的帝国为 E0/);
  assert.doesNotMatch(final.notice,/获胜|第一名/);
  b.roster[3].alive=null;
  assert.doesNotMatch(overviewLabels({...b,end:true},'live',report).notice,/最后存活/);
  assert.equal(manifestData({...record,Status:'Unrecognized'}).runState,null);
 });

 test('A later publication on the same frame brings its own overview and earlier counts cannot replace it',()=>{
  for(const field of ['CityCount','ArmyCount','TerritoryCount']){
   const {m,v,g}=sample(),grid=atlas(m,g);
   v.MajorEmpires[0][field]=1;
   const before=project(m,grid,g).board;
   v.MajorEmpires[0][field]=2;
   const tied=project(m,grid,g).board;
   assert.equal(mapReceipt(before,null,tied,0,100),null);
   v.CapturedAtUtc='2024-02-28T15:30:40.0000004Z';
   const after=project(m,grid,g).board;
   assert.equal(before.at,after.at);
   assert.equal(mapReceipt(before,before,after,100,200),200);
   assert.equal(mapOverview(before,after),after);
   assert(mapCurrent(after,after,0));
   assert.equal(mapOverview(after,before),after);
   assert.equal(mapReceipt(after,null,before,0,300),null);
   assert(!mapCurrent(after,before,1));
   const missing=sample().g;
   delete missing.Overview.MajorEmpires[0][field];
   assert(mapCurrent(after,project(m,grid,missing).board,1));
   v.MajorEmpires[0].IsAlive=false;
   assert.equal(mapReceipt(before,null,project(m,grid,g).board,0,400),null);
  }
 });

 test('An unchanged earlier clock cannot refresh the lease while a genuinely stationary map can',()=>{
  const {m,g,v}=sample(),grid=atlas(m,g);
  const first=project(m,grid,g).board;
  v.CapturedAtUtc='2024-02-28T15:30:40.0000004Z';
  const middle=project(m,grid,g).board;
  v.CapturedAtUtc='2024-02-28T15:30:40.0000005Z';
  const latest=project(m,grid,g).board;
  const old=mapReceipt(latest,first,first,1000,27000);
  assert.equal(old,1000);
  assert(!mapCurrent(latest,first,27000-old));
  assert.equal(mapReceipt(latest,first,middle,old,28000),28000);
  assert.equal(mapReceipt(latest,middle,first,28000,29000),null);
  assert.equal(mapReceipt(latest,latest,latest,28000,60000),60000);
 });

 test('A new battle uses the matching same-frame overview and a newer contradictory flag still wins',()=>{
  const {m,g,v}=sample(),grid=atlas(m,g);
  v.MajorEmpires[0].IsInBattle=false;
  const initial=project(m,grid,g).board;
  v.CapturedAtUtc='2024-02-28T15:30:40.0000004Z';
  v.MajorEmpires[0].IsInBattle=true;
  g.AllActiveBattles=[{IsFinished:false,AttackerEmpireIndex:0,DefenderEmpireIndex:-1,
   BattleTileIndex:1,BattleState:'Confirmation',AttackerMainArmyGuid:71}];
  const page=project(m,grid,g);
  assert.equal(mapReceipt(initial,null,page.board,0,100),100);
  const selected=mapOverview(initial,page.board);
  assert.equal(battleView(selected,page.details).battles[0].state,'Confirmation');
  v.CapturedAtUtc='2024-02-28T15:30:40.0000005Z';
  v.MajorEmpires[0].IsInBattle=false;
  const latest=project(m,grid,g).board;
  const old=battleView(mapOverview(latest,page.board),page.details);
  assert(!old.battlesKnown&&old.battles.length===0);
  assert.deepEqual(old.pieces,page.details.pieces);
 });

 test('A different explicit seat clock disqualifies only the affected player layer',()=>{
  const {m,g}=sample(),grid=atlas(m,g);
  const read=()=>project(m,grid,g).details;
  const meta=g.MajorEmpireViews[0].Meta;
  assert.equal(read().pieces.length,1);
  meta.CapturedAtUtc='2024-02-28T15:30:40.0000003+00:00';
  assert.equal(read().pieces.length,1);
  meta.CapturedAtUtc='2024-02-28T15:30:40.0000004Z';
  const stale=read();
  assert(stale.partialArmies&&stale.pieces.length===0);
  assert.equal(stale.owners[0],0);
 });

 test('An identical map ages behind the overview but a stationary game can stay visible',()=>{
  const {m,g}=sample(),grid=atlas(m,g);
  const board=project(m,grid,g).board;
  const ahead={...board,frame:board.frame+2};
  const first=mapReceipt(board,null,board,0,1000);
  assert.equal(first,1000);
  const repeated=mapReceipt(ahead,board,board,first,13000);
  assert.equal(repeated,first);
  const again=mapReceipt(ahead,board,board,repeated,26001);
  assert.equal(again,first);
  assert(mapCurrent(ahead,board,26000-again));
  assert(!mapCurrent(ahead,board,26001-again));
  const advanced={...board,frame:board.frame+1};
  assert.equal(mapReceipt(ahead,board,advanced,first,28000),28000);
  assert.equal(mapReceipt(ahead,advanced,board,28000,31000),null);
  const still=mapReceipt(board,board,board,first,40000);
  assert.equal(still,40000);
  assert(mapCurrent(board,board,40001-still));
  assert(!mapCurrent(board,board,65001-still));
  assert.equal(mapReceipt({...board,turn:board.turn+1},board,board,first,13000),null);
  const nextTurn={...board,turn:board.turn+1};
  assert.equal(mapReceipt(nextTurn,board,nextTurn,first,13000),13000);
  const altered={...board,roster:board.roster.map((v,i)=>i?v:{...v,alive:false})};
  assert.equal(mapReceipt(altered,board,board,first,13000),null);
  const end={...ahead,end:true};
  assert.equal(mapReceipt(end,board,{...board,end:true},first,13000),null);
  assert.equal(mapReceipt(end,board,end,first,13000),13000);
  assert(mapCurrent(end,end,60000));
  const earlier=project(m,grid,{...g,Overview:{...g.Overview,CapturedAtUtc:'2024-02-28T15:30:40.0000002Z'}}).board;
  assert.equal(mapReceipt(board,board,earlier,first,13000),null);
 });

 test('A failed diplomacy section withholds only its own counters and preserves a verified zero',()=>{
  const {m,g,v}=sample(),grid=atlas(m,g),p=g.MajorEmpireViews[0];
  v.MajorEmpires[1].IsAlive=true;
  p.Diplomacy={NumberOfWars:0,NumberOfAlliances:1};
  const peer={Meta:{...p.Meta,EmpireIndex:1},Military:{OwnArmies:[]},Diplomacy:{NumberOfWars:2,NumberOfAlliances:0}};
  const read=patch=>project(m,grid,{...g,MajorEmpireViews:[{...p,...patch},peer]}).details;
  assert.deepEqual(read({}).empires[0],{wars:0,allies:1});
  assert.deepEqual(read({UnavailableSections:['Domain8.Map'],DiagnosticsWarnings:['Diplomacy.WarScoreUnavailable: sample']}).empires[0],read({}).empires[0]);
  for(const bad of [['Domain10.Diplomacy'],['Domain10.Diplomacy: sample'],null,{},'other',[null],[' ']]){
   for(const key of ['UnavailableSections','DiagnosticsWarnings']){
    const d=read({[key]:bad});
    assert.deepEqual(d.empires,[{wars:null,allies:null},{wars:2,allies:0}]);
    assert(d.pieces.length===1&&d.battlesKnown&&!JSON.stringify(d).includes('Domain10'));
   }
  }
 });

 test('A failed battle scan supplies neither a false zero nor a partial battle list',()=>{
  const {m,g}=sample(),grid=atlas(m,g),fight={IsFinished:false,AttackerEmpireIndex:0,BattleTileIndex:1};
  const read=patch=>project(m,grid,{...g,...patch}).details;
  const complete=read({AllActiveBattles:[fight],DiagnosticsWarnings:['GodView.AllTerritories: sample']});
  assert(complete.battlesKnown&&complete.battles.length===1);
  assert(read({DiagnosticsWarnings:[]}).battlesKnown&&read({}).battles.length===0);
  const fault=['GodView.AllActiveBattles: sample'];
  for(const patch of [{DiagnosticsWarnings:fault},{DiagnosticsWarnings:fault,AllActiveBattles:[fight]},
   {DiagnosticsWarnings:null},{DiagnosticsWarnings:['']},{DiagnosticsWarnings:[false]},{DiagnosticsWarnings:{}},
   {AllActiveBattles:{}},{AllActiveBattles:null},{AllActiveBattles:[fight,{IsFinished:0}]}]){
   const d=read(patch);
   assert(!d.battlesKnown&&d.battles.length===0&&!JSON.stringify(d).includes('GodView'));
   assert.deepEqual(d.pieces,complete.pieces);
  }
 });

 test('Same-frame battle contradictions withdraw stale combat controls without hiding the map',()=>{
  const {m,g,v}=sample(),grid=atlas(m,g);
  const source={IsFinished:false,AttackerEmpireIndex:0,DefenderEmpireIndex:-1,BattleTileIndex:1,
   BattleState:'Deployment',AttackerMainArmyGuid:71};
  g.AllActiveBattles=[source];
  const read=()=>project(m,grid,g);
  const old=read();
  assert(old.details.battlesKnown&&old.details.battles.length===1);
  v.MajorEmpires[0].IsInBattle=false;
  const current=read();
  for(const d of [current.details,battleView(current.board,old.details)]){
   assert(!d.battlesKnown);
   assert.deepEqual(d.battles,[]);
   assert.deepEqual(d.pieces,old.details.pieces);
   assert.deepEqual(d.owners,old.details.owners);
  }
  assert.equal(old.details.battles.length,1);
  v.MajorEmpires[0].IsInBattle=true;
  assert.equal(read().details.battles[0].state,'Deployment');
  v.MajorEmpires[2].IsAlive=true;
  v.MajorEmpires[2].IsInBattle=true;
  assert.equal(read().details.battles.length,1);
  v.MajorEmpires[2].IsInBattle=null;
  g.AllActiveBattles=[];
  assert(!read().details.battlesKnown);
  v.MajorEmpires[0].IsInBattle=false;
  assert(read().details.battlesKnown);
 });

 test('Duplicate army identities cannot inflate unit totals or serve as army jump targets',()=>{
  for(const position of [{},{TileIndex:1,Column:1},{TileIndex:1,Column:2}]){
   const {m,g,v}=sample(),grid=atlas(m,g);
   const roster=g.MajorEmpireViews[0].Military.OwnArmies;
   v.MajorEmpires[0].ArmyCount=3;
   roster.push({...roster[0],...position},{...roster[0],ArmyGuid:72,UnitsTotalCount:3});
   g.AllActiveBattles=[{IsFinished:false,AttackerEmpireIndex:0,AttackerMainArmyGuid:71,BattleTileIndex:-1}];
   const d=project(m,grid,g).details;
   assert(d.partialArmies);
   assert.deepEqual(d.pieces,[{s:0,t:0,units:3}]);
   assert.equal(d.battles[0].aa,-1);
  }
  const {m,g,v}=sample(),grid=atlas(m,g);
  const roster=g.MajorEmpireViews[0].Military.OwnArmies;
  v.MajorEmpires[0].ArmyCount=2;
  roster.push({...roster[0],ArmyGuid:72});
  const valid=project(m,grid,g).details;
  assert(!valid.partialArmies);
  assert.deepEqual(valid.pieces,[{s:0,t:0,units:2},{s:0,t:0,units:2}]);
  for(const bad of [0,null,Number.MAX_SAFE_INTEGER+1]){
   roster[1].ArmyGuid=bad;
   const d=project(m,grid,g).details;
   assert(d.partialArmies&&d.pieces.length===1);
  }
  v.MajorEmpires[1].IsAlive=true;
  v.MajorEmpires[1].ArmyCount=1;
  g.MajorEmpireViews.push({Meta:{...g.MajorEmpireViews[0].Meta,EmpireIndex:1},
   Military:{OwnArmies:[{...roster[0],OwnerEmpireIndex:1}]}});
  assert.deepEqual(project(m,grid,g).details.pieces,[]);
 });

 function citySample(){
  const fixture=pendingSample(),{a,c,g}=fixture;
  a.SettlementStatus=c.Status='City';
  g.Overview.MajorEmpires[0].CityCount=1;
  Object.assign(c,{OwnerEmpireIndex:0,Population:7,IsCapital:true});
  return fixture;
 }

 test('Completed sites keep verified territory pins but cannot borrow another settlement’s population or capital',()=>{
  const complete=citySample();
  assert.deepEqual(complete.read().settlements,[{s:0,t:1,city:true,pop:7,capital:true}]);
  delete complete.c.OwnerEmpireIndex;
  delete complete.c.Column;
  delete complete.c.Row;
  complete.c.Population=0;
  assert.equal(complete.read().settlements[0].pop,0);
  assert(!complete.read().partialCities);
  for(const mutate of [
   ({a})=>a.SettlementGuid=43,({c})=>c.Status='Camp',({c})=>c.OwnerEmpireIndex=1,
   ({c})=>c.MainTerritoryIndex=1,({c})=>c.Column=2,({c})=>c.Row=1,
   ({c})=>c.SettlementGuid=null,({c})=>c.TileIndex=0,({p})=>p.Meta.IsAlive=null,
   ({p})=>p.Meta.SandboxFrame--,({p})=>p.Settlements=[],
   ({c,p})=>p.Settlements.push({...c,SettlementGuid:43}),
   ({c,p})=>p.Settlements.push({...c,MainTerritoryIndex:1,TileIndex:4,Row:1})
  ]){
   const x=citySample();mutate(x);
   const d=x.read();
   assert(d.partialCities);
   assert.deepEqual(d.settlements,[{s:0,t:1,city:true,pop:null,capital:false}]);
  }
  const camp=citySample();
  camp.g.Overview.MajorEmpires[0].CityCount=0;
  camp.a.SettlementStatus='Camp';
  for(const status of ['City','Camp']){
   camp.c.Status=status;
   const d=camp.read();
   assert(d.partialCities);
   assert.deepEqual(d.settlements,[{s:0,t:1,city:false,pop:null,capital:false}]);
   assert.equal(place(d.settlements[0]),'前哨站');
  }
 });

 test('A full map must cover its own opening and can retain a later independent capture time',()=>{
  const {m,g,v}=sample(),base=reference(atlas(m,g));
  const bytes=gzipSync(JSON.stringify(g));
  const decode=header=>decodeSnapshot(bytes,m,base,1,Buffer.from(JSON.stringify(header)));
  const expected=turnLayer(m,base,g,1);
  assert.deepEqual(decode(v),expected);
  const earlier={...v,CapturedAtUtc:'2024-02-28T15:30:40.0000002Z'};
  assert.deepEqual(decode(earlier),expected);
  assert.deepEqual(decode({...earlier,SandboxFrame:3}),expected);
  const legacy={...earlier};
  delete legacy.CapturedAtUtc;
  assert.deepEqual(decode(legacy),expected);
  const undated=gzipSync(JSON.stringify({...g,Overview:legacy}));
  const header=Buffer.from(JSON.stringify(v));
  assert.deepEqual(atlas(m,recordedGrid(undated,header,m,1)),atlas(m,g));
  assert.equal(decodeSnapshot(undated,m,base,1,header),null);
  assert.equal(decodeSnapshot(bytes,m,base,1),null);
  for(const patch of [{SandboxFrame:5},{CapturedAtUtc:'2024-02-28T15:30:40.0000004Z'},
     {CapturedAtUtc:'bad'},{LoadId:'wrong'},{GameId:'foreign'},{Turn:2},{WorldSeed:9},
     {WorldWidth:4},{MajorEmpires:v.MajorEmpires.slice(0,3)}])
   assert.equal(decode({...v,...patch}),null);
  g.Overview.Turn=2;
  g.MajorEmpireViews[0].Meta.Turn=2;
  const next=decodeSnapshot(gzipSync(JSON.stringify(g)),m,base,2,Buffer.from(JSON.stringify(v)));
  assert.equal(next?.turn,2);
 });

 test('Replacing only the opening invalidates the cached grid until the new grid arrives',async()=>{
  const {m,g,v}=sample(),base=reference(atlas(m,g));
  let now=0,header={...v},gridStamp='a',headStamp='b',attempts=0;
  const key=turn=>turnStamp(turn,name=>name.endsWith('overview_start.json')?headStamp:gridStamp);
  const cache=layerCache(key,async turn=>{
   attempts++;
   return decodeSnapshot(gzipSync(JSON.stringify(g)),m,base,turn,Buffer.from(JSON.stringify(header)));
  },()=>now);
  const poll=async time=>{now=time;const probe=cache.poll(1,now);await cache.settled();return probe};
  assert.equal((await poll(0)).layer.revision,1);
  header.SandboxFrame=5;headStamp='c';
  const stale=await poll(12000);
  assert.equal(stale.status,'invalid');
  assert.equal(stale.layer,null);
  assert.equal((await poll(24000)).status,'invalid');
  assert.equal(attempts,2);
  g.Overview.SandboxFrame=5;g.MajorEmpireViews[0].Meta.SandboxFrame=5;gridStamp='d';
  const restored=await poll(36000);
  assert.equal(restored.status,'ready');
  assert.equal(restored.layer.frame,5);
  assert.equal(restored.layer.revision,2);
  assert.equal(attempts,3);
 });

 test('The decoder distinguishes invalid content from a failed read and caches only stable outcomes',async()=>{
  const {m,g}=sample(),base=reference(atlas(m,g));
  const bytes=gzipSync(JSON.stringify(g));
  const header=Buffer.from(JSON.stringify(g.Overview));
  assert.deepEqual(decodeSnapshot(bytes,m,base,1,header),turnLayer(m,base,g,1));
  assert.equal(decodeSnapshot(bytes,m,base,2,header),null);
  assert.equal(decodeSnapshot(gzipSync('{'),m,base,1,header),null);
  const invalid=Buffer.from('invalid fixture');
  let now=0,attempts=0,stamp='first';
  const cache=layerCache(async()=>stamp,async(turn,key)=>{
   attempts++;
   return decodeSnapshot(key==='first'?invalid:bytes,m,base,turn,header);
  },()=>now);
  const poll=async time=>{now=time;const state=cache.poll(1,now);await cache.settled();return state};
  assert.equal((await poll(0)).status,'invalid');
  assert.equal((await poll(12000)).status,'invalid');
  assert.equal(attempts,1);
  stamp='replacement';
  const result=await poll(24000);
  assert.equal(result.status,'ready');
  assert.equal(result.layer.revision,1);
  assert.equal(attempts,2);
  await poll(36000);
  assert.equal(attempts,2);
 });

 test('A missing file withdraws a previously valid layer and the same file can recover',async()=>{
  let now=0,missing=false,attempts=0;
  const cache=layerCache(async()=>{
   if(missing)throw Object.assign(Error('missing fixture'),{code:'ENOENT'});
   return 'stable';
  },async turn=>{attempts++;return {turn}},()=>now);
  const probe=cache.poll(1,now);
  await cache.settled();
  assert.equal(probe.layer.revision,1);
  missing=true;now=12000;
  cache.poll(1,now);
  await cache.settled();
  assert.equal(probe.status,'unavailable');
  assert.equal(probe.layer,null);
  assert.equal(attempts,1);
  missing=false;now=15500;
  cache.poll(1,now);
  await cache.settled();
  assert.equal(probe.layer.revision,2);
  assert.equal(attempts,2);
 });

 test('A worker failure retries the same stamp with bounded backoff and no automatic loop',async()=>{
  let now=0,attempts=0;
  const cache=layerCache(async()=>'same',async turn=>{
   if(++attempts<=5)throw Error('temporary worker failure');
   return {turn,frame:8};
  },()=>now);
  for(const delay of [3500,7000,14000,28000,28000]){
   const current=cache.poll(1,now);
   await cache.settled();
   assert.equal(current.status,'unavailable');
   assert.equal(current.layer,null);
   assert.equal(current.next,now+delay);
   const count=attempts;
   cache.poll(1,now+delay-1);
   assert.equal(attempts,count);
   now+=delay;
  }
  const ready=cache.poll(1,now);
  await cache.settled();
  assert.equal(attempts,6);
  assert.deepEqual(ready.layer,{turn:1,frame:8,revision:1});
 });

 test('An unfinished or replaced snapshot cannot provide a layer for the next turn',async()=>{
  let now=0,started,release;
  const began=new Promise(resolve=>{started=resolve});
  const wait=new Promise(resolve=>{release=resolve});
  let key='first',attempts=0;
  const cache=layerCache(async()=>key,async turn=>{
   attempts++;
   if(turn===1){started();await wait}
   if(attempts===2)key='second';
   return {turn,frame:turn*10};
  },()=>now);
  cache.poll(1,now);
  await began;
  const next=cache.poll(2,now);
  assert.equal(attempts,1);
  release();
  await cache.settled();
  assert.equal(next.layer,null);
  cache.poll(2,now);
  await cache.settled();
  assert.equal(next.status,'waiting');
  assert.equal(next.layer,null);
  now=3500;
  cache.poll(2,now);
  await cache.settled();
  assert.deepEqual(next.layer,{turn:2,frame:20,revision:1});
 });
};
