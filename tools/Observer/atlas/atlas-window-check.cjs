'use strict';

// All recorder bytes, file revisions and time advances below are synthetic.
const assert=require('node:assert/strict');
const {test}=require('node:test');
const {createHash}=require('node:crypto');
const {gzipSync}=require('node:zlib');
const {readPublication,layerCache,publicationClock,turnStamp}=require('./survey.cjs');
const {publishedLayer}=require('./observer-window.cjs');
const {project,groundView}=require('./observer.cjs');
const {groundTime}=require('./arena.js');
const clone=x=>JSON.parse(JSON.stringify(x));
const bytes=x=>Buffer.from(JSON.stringify(x));
const sha=b=>createHash('sha256').update(b).digest('hex').toUpperCase();
const point=(SandboxFrame,tick)=>({SandboxFrame,CapturedAtUtc:'2024-02-28T15:30:40.000000'+tick+'Z'});
const versions={Window:'w',Player:'p',Grid:'g',Summary:'s'};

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
