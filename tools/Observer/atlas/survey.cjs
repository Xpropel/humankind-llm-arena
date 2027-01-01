'use strict';

// Never accept a filename from HTTP. The caller chooses local run roots once.
const fs=require('node:fs'),path=require('node:path'),zlib=require('node:zlib');
const {createHash}=require('node:crypto');
const {Worker,isMainThread,parentPort,workerData}=require('node:worker_threads');
const {windowRecord,publishedLayer}=require('./observer-window.cjs');
const integer=Number.isSafeInteger;
const nonnegative=x=>integer(x)&&x>=0;
const check=(ok,msg)=>{if(!ok)throw new Error(msg)};
const within=(base,target)=>{
 const rel=path.relative(base,target);
 return rel===''||(!path.isAbsolute(rel)&&rel!=='..'&&!rel.startsWith('..'+path.sep));
};
function localPath(value){
 check(typeof value==='string'&&value.trim()&&!/[\x00-\x1f]/.test(value)&&!/^[/\\]{2}/.test(value),'path');
 const p=path.resolve(value);
 check(!/^[/\\]{2}/.test(p)&&p!==path.parse(p).root,'root');
 return p;
}
function directory(value){
 const p=localPath(value);
 check(fs.lstatSync(p).isDirectory()&&path.relative(p,fs.realpathSync.native(p))==='','directory');
 return p;
}
function newCache(value,roots){
 const p=localPath(value),parent=path.dirname(p);
 check(!roots.some(r=>within(r,p)||within(p,r))&&!fs.existsSync(p),'separate cache');
 check(fs.lstatSync(parent).isDirectory()&&path.relative(parent,fs.realpathSync.native(parent))==='','parent');
 if(process.platform==='win32')check(!/:|[. ]$/.test(path.basename(p)),'cache name');
 return p;
}
function saveCache(where,files){
 fs.mkdirSync(where,{recursive:false,mode:0o700});
 for(const name of ['atlas-map.json','relief.png','preview.png']){
  check(directory(where)===where,'cache');
  fs.writeFileSync(path.join(where,name),files[name],{flag:'wx',mode:0o600});
 }
}
function localFile(root,relative,limit,stamp=null){
 const p=path.join(root,relative);
 check(within(root,p)&&path.relative(p,fs.realpathSync.native(p))==='','file path');
 const before=fs.lstatSync(p);
 check(before.isFile()&&before.size>0&&before.size<=limit,'file');
 const fd=fs.openSync(p,fs.constants.O_RDONLY|(fs.constants.O_NOFOLLOW||0));
 try{
  const stat=fs.fstatSync(fd);
  check(stat.isFile()&&stat.ino===before.ino&&stat.dev===before.dev&&stat.size===before.size,'replaced');
  if(stamp!==null)check(fileStamp(fs.fstatSync(fd,{bigint:true}))===stamp,'file identity');
  const bytes=Buffer.alloc(stat.size);
  for(let at=0;at<bytes.length;){
   const n=fs.readSync(fd,bytes,at,bytes.length-at,at);
   check(n>0,'short file');at+=n;
  }
  check(fs.fstatSync(fd).size===bytes.length,'changed size');
  if(stamp!==null)check(fileStamp(fs.fstatSync(fd,{bigint:true}))===stamp,'changed recording');
  return bytes;
 }finally{fs.closeSync(fd)}
}
const mib=1024*1024;
const parse=buf=>JSON.parse(buf.toString('utf8').replace(/^\uFEFF/,''));
const readJson=(run,file)=>parse(localFile(run,file,8*mib));
const fields=['TotalLlmCalls','TotalPromptTokens','TotalCompletionTokens','TotalReasoningTokens',
 'TotalCachedTokens','AppliedOrders','VerifiedQueueMembers','PendingOrders','RejectedOrders','TotalToolCalls'];
// Only these recorded states may reach the observer. Never forward a failure message.
const runStates=new Set(['Running','Paused','PausedForPlayerInput','PausedProviderOutage',
 'Stopped','Interrupted','Failed','Completed','EndedWithoutScoreboard']);
function manifest(run){
 return manifestData(readJson(run,'match_manifest.json'));
}
function manifestData(m){
 for(const v of [m.GameId,m.LastLoadId])check(typeof v==='string'&&v.trim().length>0,'identity');
 const w=m.WorldWidth,h=m.WorldHeight;
 check(integer(w)&&w>=3&&w<=512&&integer(h)&&h>=2&&h<=512&&w*h<=20000,'dimensions');
 check(integer(m.WorldSeed)&&typeof m.WorldWrap==='boolean'&&m.NumberOfMajorEmpires===4,'world');
 check(nonnegative(m.FirstRecordedTurn)&&integer(m.LastRecordedTurn)&&m.LastRecordedTurn>=m.FirstRecordedTurn,'turns');
 const totals={};
 for(const key of fields)totals[key]=nonnegative(m[key])?m[key]:null;
 const pauseFrame=m.Status==='Paused'&&m.CompletionReason==='RecordingSpaceLow'&&m.ConfirmedGameEnd===false&&m.GameResult==null&&
   nonnegative(m.StandingsObservedTurn)&&m.StandingsObservedTurn===m.LastRecordedTurn+1&&nonnegative(m.StandingsObservedFrame)&&
   m.TotalTurnsCompleted===m.StandingsObservedTurn-m.FirstRecordedTurn&&typeof m.BoundaryPauseSha256==='string'&&
   m.BoundaryPauseSha256.length===64&&/^[A-F0-9]{64}$/.test(m.BoundaryPauseSha256)?m.StandingsObservedFrame:null;
 return {game:m.GameId,load:m.LastLoadId,seed:m.WorldSeed,w,h,wrap:m.WorldWrap,
   start:m.FirstRecordedTurn,last:m.LastRecordedTurn,ended:m.ConfirmedGameEnd===true,
   runState:runStates.has(m.Status)?m.Status:null,totals,pauseFrame};
}
function sameWorld(a,b){
 return a.seed===b.seed&&a.w===b.w&&a.h===b.h&&a.wrap===b.wrap;
}
const seat=s=>integer(s)&&s>=0&&s<4;
const tile=(w,t)=>nonnegative(t)&&t<w.w*w.h;
const bound=(m,v)=>v?.GameId===m.game&&v?.LoadId===m.load;
function overview(m,v){
 check(bound(m,v)&&v.WorldWidth===m.w&&v.WorldHeight===m.h&&v.WorldWrap===m.wrap&&
   v.WorldSeed===m.seed&&v.NumberOfMajorEmpires===4,'overview');
 check(nonnegative(v.SandboxFrame)&&integer(v.Turn)&&v.Turn>=m.start,'clock');
 const roster=v.MajorEmpires;
 check(Array.isArray(roster)&&roster.length===4&&roster.every(e=>seat(e?.EmpireIndex))&&
    new Set(roster.map(e=>e.EmpireIndex)).size===4,'roster');
 return v;
}

// The spectator overview must provide the seed. A player view normally omits it.
function playerBound(m,v,meta){
 if(meta?.CapturedAtUtc!=null&&v.CapturedAtUtc!=null){
  const time=utcKey(meta.CapturedAtUtc);
  if(!time||time!==utcKey(v.CapturedAtUtc))return false;
 }
 return bound(m,meta)&&meta.Turn===v.Turn&&meta.SandboxFrame===v.SandboxFrame&&
  meta.WorldWidth===m.w&&meta.WorldHeight===m.h&&meta.WorldWrap===m.wrap&&
  meta.NumberOfMajorEmpires===4&&(meta.WorldSeed==null||meta.WorldSeed===m.seed)&&
  seat(meta.EmpireIndex)&&v.MajorEmpires.some(e=>e.EmpireIndex===meta.EmpireIndex&&
   (meta.IsAlive==null||typeof meta.IsAlive==='boolean'&&meta.IsAlive===e.IsAlive));
}

// Accept only known terrain labels. Never forward arbitrary display names.
const types=['Other','Ocean','CoastalWater','Sterile','StoneField','RockyField','DryGrass',
 'WoodLand','Prairie','Mountain','Forest','Lake','MountainSnow','CityTerrain'];
const biomes=['Arctic','Temperate','Taiga','Grassland','Tropical','Savanna','Mediterranean','Badlands','Desert','Other'];
function code(value,prefix,list){
 const name=typeof value==='string'&&value.startsWith(prefix)?value.slice(prefix.length):value;
 return list.includes(name)?list.indexOf(name):list.indexOf('Other');
}
function atlas(m,g){
 const {w,h,wrap}=m,count=w*h,tiles=g.AllGodHexTiles;
 check(g.HexTilesIncluded===true&&Array.isArray(tiles)&&tiles.length===count,'full grid');
 const cells=new Array(count),rivers=[],ridges=[],regions={};
 let odd=true,even=true;
 for(const t of tiles){
  const i=t.TileIndex;
  check(tile(m,i)&&!cells[i]&&t.Column===i%w&&t.Row===Math.floor(i/w),'coordinates');
  check(integer(t.TerritoryIndex)&&integer(t.Elevation)&&typeof t.IsWater==='boolean'&&
     typeof t.HasRiver==='boolean'&&Array.isArray(t.Neighbors)&&t.Neighbors.length<=6,'tile');
  const adj=[],flow=[],wall=[];
  for(const e of t.Neighbors){
   const j=e.TileIndex;
   if(j===-1)continue;
   check(tile(m,j)&&j!==i&&!adj.includes(j),'neighbor');
   const x=j%w,y=Math.floor(j/w),off=((y&1)-(t.Row&1))*.5;
   const unit=dx=>{
    const step=wrap?Math.min(dx,w-dx):dx;
    return step*step+.75*(y-t.Row)**2===1;
   };
   odd=odd&&unit(Math.abs(x-t.Column+off));
   even=even&&unit(Math.abs(x-t.Column-off));
   check(odd||even,'grid projection');
   adj.push(j);
   if(e.FlowsToNeighbour===true)flow.push(j);
   if(e.HasRidge===true)wall.push(j);
  }
  check(adj.length>0,'adjacency');
  if(flow.length===1)rivers.push([i,flow[0]]);
  if(wall.length)ridges.push([i,...wall.sort((a,b)=>a-b)]);
  cells[i]=[t.TerritoryIndex,code(t.TerrainType,'TerrainType_',types),t.Elevation,+t.IsWater,
    +t.HasRiver,code(t.Biome,'Biome_',biomes),adj.sort((a,b)=>a-b)];
 }
 check(odd!==even,'undetermined row offset');
 // Compare tile membership and neighbor links independently of mutable terrain.
 for(const [i,c] of cells.entries())for(const j of c[6])check(cells[j][6].includes(i),'asymmetric neighbor');
 check(Array.isArray(g.AllTerritories),'territories');
 for(const r of g.AllTerritories){
  const k=r.TerritoryIndex;
  check(integer(k)&&!Object.hasOwn(regions,k),'territory identity');
  const center=tile(m,r.VisualCenterTileIndex)?r.VisualCenterTileIndex:-1;
  regions[k]=[center,typeof r.IsOcean==='boolean'?r.IsOcean:null];
 }
 check(cells.every(c=>c[0]<0||Object.hasOwn(regions,c[0])),'territory coverage');
 // The renderer chooses a tributary to shape each confluence. Neither that
 // choice nor the order of ridge strokes should depend on serialization order.
 rivers.sort((a,b)=>a[0]-b[0]);
 ridges.sort((a,b)=>a[0]-b[0]);
 return {w,h,wrap,stagger:odd?0:1,cells,types,biomes,rivers,ridges,regions,baseTurn:g.Overview.Turn};
}
function topology(world){
 const {w,h,wrap,cells}=world;
 const fixed=cells.map(c=>[c[0],c[6]]);
 return createHash('sha256').update(JSON.stringify([w,h,wrap,world.stagger,fixed])).digest('hex');
}
// Compare capture times at the precision of the recorder, including sub-millisecond ticks.
function utcKey(value){
 if(typeof value!=='string')return '';
 const m=/^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,7}))?(?:Z|\+00:00)$/.exec(value);
 if(!m||/^000[01]-/.test(m[1]))return '';
 const ms=Date.parse(m[1]+'Z');
 return Number.isFinite(ms)&&new Date(ms).toISOString().slice(0,19)===m[1]?m[1]+'.'+(m[2]||'').padEnd(7,'0'):'';
}
function reference(world){
 return {shape:topology(world),types:Uint8Array.from(world.cells,c=>c[1])};
}

function recordedBuildings(m,g,tiles){
 const views=g.MajorEmpireViews,sites=new Map(),ids=new Map(),occupied=new Set();
 const positive=i=>integer(i)&&i>0;
 let partial=false;
 if(!Array.isArray(views)||!views.length||views.length>4)return {sites,partial:true};
 const seats=new Set(),cities=new Set();
 for(const p of views){
  const meta=p?.Meta;
  if(!playerBound(m,g.Overview,meta)||seats.has(meta.EmpireIndex))return {sites,partial:true};
  seats.add(meta.EmpireIndex);
  if(!Array.isArray(p.Settlements)){partial=true;continue}
  for(const c of p.Settlements){
   if(!positive(c?.SettlementGuid)||cities.has(c.SettlementGuid))return {sites,partial:true};
   cities.add(c.SettlementGuid);
  }
 }
 for(const p of views){
  if(!Array.isArray(p.Settlements))continue;
  for(const c of p.Settlements){
   if(!Array.isArray(c.Districts)){partial=true;continue}
   // BuiltDistrictCount excludes administrative districts. It is not a row count.
   for(const d of c.Districts){
    const i=d?.TileIndex,guid=d?.DistrictGuid;
    const duplicateTile=occupied.has(i),duplicateId=positive(guid)&&ids.has(guid);
    occupied.add(i);
    if(duplicateId)sites.delete(ids.get(guid));
    else if(positive(guid))ids.set(guid,i);
    if(!tile(m,i)||duplicateTile||duplicateId){
     sites.delete(i);partial=true;continue;
    }
    const sacred=d?.IsHolySite===true;
    if(!sacred&&d?.DistrictType!=='Extension'&&d?.ConstructibleType!=='ArtificialWonder')continue;
    if(!sacred&&d.IsMainBorough===true)continue;
    const t=tiles[i];
    // The grid can omit VisibleDistrictGuid. A positive marker must agree.
    // A terrain type or a construction in the queue cannot establish a site.
    if(!t||d.Column!==t.Column||d.Row!==t.Row||!positive(guid)||
       typeof d.DefinitionName!=='string'||!d.DefinitionName.trim()||d.DefinitionName!==t.DistrictName||
       d.DistrictType==='Exploitation'||d.ConstructibleType==='ExploitationDistrict'||
       (t.VisibleDistrictGuid!=null&&t.VisibleDistrictGuid!==0&&t.VisibleDistrictGuid!==guid)){
     partial=true;continue;
    }
    sites.set(i,sacred?2:1);
   }
  }
 }
 return {sites,partial:partial||seats.size!==4};
}

// Each row contains a tile index, a site category and a terrain comparison.
// A negative comparison means unknown. Zero means a known, unchanged surface.
function turnLayer(m,base,g,turn){
 const v=overview(m,g.Overview);
 check(v.Turn===turn,'turn grid');
 const utc=utcKey(v.CapturedAtUtc);
 check(utc,'turn clock');
 const grid=atlas(m,g);
 checkTopology(base.shape,topology(grid));
 return projectLayer(m,base,g,grid,utc);
}
function projectLayer(m,base,g,grid,utc){
 const v=g.Overview;
 const tiles=new Array(grid.cells.length);
 for(const t of g.AllGodHexTiles)tiles[t.TileIndex]=t;
 const {sites,partial}=recordedBuildings(m,g,tiles);
 const rows=[];
 let changed=0,unknown=0,holy=0;
 for(const [i,cell] of grid.cells.entries()){
  const kind=sites.get(i)||0,prior=base.types[i],current=cell[1];
  const change=!prior||!current?-1:prior===current?0:current;
  if(kind===2)holy++;
  if(change<0)unknown++;
  else if(change)changed++;
  if(kind||change)rows.push([i,kind,change]);
 }
 return {turn:v.Turn,frame:v.SandboxFrame,utc,rows,partial,changed,unknown,holy};
}

function turnPath(turn){
 check(nonnegative(turn),'turn');
 return path.join('turns','turn_'+String(turn).padStart(4,'0'),'god_view_full_hexes.json.gz');
}
function turnFiles(turn){
 const Grid=turnPath(turn),dir=path.dirname(Grid);
 return {Grid,Player:path.join(dir,'overview_start.json'),Window:path.join(dir,'observer_window.json'),
  Summary:path.join(dir,'god_view_summary.json.gz')};
}
function fileStamp(s){
 // Unreferenced leftovers need only an identity. localFile bounds every actual read.
 if(!s.isFile())throw Error('turn grid file');
 return [s.dev,s.ino,s.size,s.mtimeNs,s.ctimeNs].join('/');
}
async function checkedStamp(file){
 // A dangling link or an invalid marker must never select the legacy reader.
 const stamp=fileStamp(await fs.promises.lstat(file,{bigint:true}));
 const actual=await fs.promises.realpath(file);
 if(path.relative(path.resolve(file),actual)!=='')throw Error('turn grid scope');
 return stamp;
}
function snapshotFiles(root,turn,stamp){
 const files=turnFiles(turn),versions=JSON.parse(stamp);
 return name=>{
  check(versions[name],'missing publication');
  const limit=name==='Window'?8192:name==='Player'?8*mib:96*mib;
  return localFile(root,files[name],limit,versions[name]);
 };
}
function recordedGrid(packed,header,m,turn){
 const initial=opening(m,parse(header),turn);
 const raw=zlib.gunzipSync(packed,{maxOutputLength:384*mib});
 const g=JSON.parse(new TextDecoder('utf-8',{fatal:true}).decode(raw));
 const view=opening(m,g.Overview,turn);
 // A later same-turn grid is legal in older recordings. A legacy grid without
 // a timestamp is usable as a basemap only. turnLayer still requires a time.
 check(view.SandboxFrame>=initial.SandboxFrame,'grid predates opening frame');
 if(initial.CapturedAtUtc!=null&&view.CapturedAtUtc!=null){
  const floor=utcKey(initial.CapturedAtUtc);
  check(floor&&utcKey(view.CapturedAtUtc)>=floor,'grid predates opening time');
 }
 return g;
}
function decodeSnapshot(packed,m,base,turn,header){
 // Only a completed read of stable bytes may produce a cached negative result.
 try{return turnLayer(m,base,recordedGrid(packed,header,m,turn),turn)}
 catch{return null}
}
function markOpening(layer,{earlier,sharing}){
 if(layer&&nonnegative(earlier))layer.beforePlayerFrame=earlier;
 return layer&&sharing?{...layer,sharing}:layer;
}
// Initial survey and subsequent workers use the same publication validator.
// A loader failure is transient. Invalid content can be cached for this version.
function readPublication(m,turn,stamp,read,base=null){
 const versions=JSON.parse(stamp);
 if(versions.Window===null){
  const packed=read('Grid'),header=read('Player');
  return base?decodeSnapshot(packed,m,base,turn,header):{g:recordedGrid(packed,header,m,turn)};
 }
 let loading=false;
 function take(key){
  loading=true;
  const value=read(key);
  loading=false;
  return value;
 }
 try{
  const record=windowRecord(take('Window'),take,m,turn,{opening,playerBound,utcKey},versions);
  if(!base)return record;
  return record.g?markOpening(turnLayer(m,base,record.g,turn),record):{omitted:true};
 }catch(error){
  if(loading||!base)throw error;
  return null;
 }
}
function decodeLayer({root,m,base,turn,stamp}){
 return readPublication(m,turn,stamp,snapshotFiles(root,turn,stamp),base);
}
if(!isMainThread&&require.main===module)parentPort.postMessage(decodeLayer(workerData));
function decodeInWorker(input){
 return new Promise((resolve,reject)=>{
  const worker=new Worker(__filename,{workerData:input,execArgv:[],resourceLimits:{maxOldGenerationSizeMb:768}});
  let result,failed=false;
  const deadline=setTimeout(()=>{failed=true;void worker.terminate().catch(()=>{})},30000);
  worker.once('message',value=>{result=value});
  worker.once('error',()=>{failed=true});
  worker.once('exit',code=>{
   clearTimeout(deadline);
   if(failed||code!==0||result===undefined)reject(Error('turn grid unavailable'));else resolve(result);
  });
 });
}
// One worker at a time. Cache stable content errors by stamp, but never pin
// a transient file error, worker timeout or crash to an unchanged file.
function layerCache(stampAt,decode,clock=Date.now){
 let current=null,reading=null,revision=0;
 async function sample(probe){
  const stamp=await stampAt(probe.turn);
  if(probe!==current||stamp===probe.stamp)return;
  if(stamp!==probe.attempted){probe.failures=0;probe.attempted=stamp}
  probe.layer=null;probe.stamp='';probe.status='loading';
  const layer=await decode(probe.turn,stamp);
  if(probe!==current)return;
  const checked=await stampAt(probe.turn);
  if(probe!==current)return;
  if(checked!==stamp){probe.status='waiting';probe.failures=0;return}
  probe.stamp=stamp;probe.failures=0;
  if(layer===null){probe.status='invalid';return}
  if(layer.omitted){probe.status='omitted';return}
  probe.layer={...layer,revision:++revision};probe.status='ready';
 }
 function poll(turn,now){
  if(current?.turn!==turn)current={turn,next:0,status:'waiting',stamp:'',attempted:'',failures:0,layer:null};
  const probe=current;
  if(!reading&&now>=probe.next){
   reading=sample(probe).catch(error=>{
    probe.status='unavailable';probe.stamp='';probe.layer=null;
    probe.failures=error?.code==='ENOENT'?0:Math.min(4,probe.failures+1);
   }).finally(()=>{
    // Retry absent files after 3.5s. Repeated transient failures back off
    // to 28s, driven only by a later viewer read, with no background loop.
    probe.next=clock()+(probe.stamp?12000:3500*2**Math.max(0,probe.failures-1));
    reading=null;
   });
  }
  return probe;
 }
 return {poll,settled:()=>reading};
}
async function turnStamp(turn,read){
 const files=turnFiles(turn);
 async function optional(file){
  try{return await read(file)}catch(e){if(e?.code==='ENOENT')return null;throw e}
 }
 const Window=await optional(files.Window);
 const [Player,Grid,Summary]=await Promise.all([read(files.Player),
  Window?optional(files.Grid):read(files.Grid),Window?optional(files.Summary):null]);
 return JSON.stringify({Window,Player,Grid,Summary});
}
function publicationClock(read,initialTurn,initialStamp){
 let marked=JSON.parse(initialStamp).Window===null?null:initialTurn;
 return async turn=>{
  const version=await turnStamp(turn,read);
  if(JSON.parse(version).Window!==null)marked=turn;
  else check(marked!==turn,'missing observer window');
  return version;
 };
}
function turnReader(root,m,base,first,openingLayer){
 const stampAt=publicationClock(file=>checkedStamp(path.join(root,file)),m.start,first);
 const poll=layerCache(stampAt,(turn,stamp)=>turn===m.start&&stamp===first&&openingLayer?
  openingLayer:decodeInWorker({root,m,base,turn,stamp})).poll;
 return (turn,now)=>publishedLayer(poll(turn,now),()=>versionAt(root,turn));
}
function opening(m,v,turn=m.start){
 overview(m,v);
 check(v.Turn===turn,'opening turn');
 return v;
}
function versionAt(run,turn){
 const files=turnFiles(turn);
 const read=name=>{
  const s=fs.lstatSync(path.join(run,files[name]),{bigint:true,throwIfNoEntry:false});
  return s?fileStamp(s):null;
 };
 const Window=read('Window');
 return JSON.stringify({Window,Player:read('Player'),Grid:read('Grid'),Summary:Window?read('Summary'):null});
}
function firstView(run,m){
 const stamp=versionAt(run,m.start);
 const record=readPublication(m,m.start,stamp,snapshotFiles(run,m.start,stamp));
 check(record.g&&stamp===versionAt(run,m.start),'opening grid');
 return {...record,stamp};
}
// Check load identity before opening the compressed grid. Check topology
// independently after deriving it from the full recording.
function admit(previous,m,known){
 if(previous)check(previous.game===m.game&&sameWorld(previous,m)&&!previous.ended&&
  previous.last+1===m.start,'continuation');
 check(!known.has(m.load),'load reuse');
}
function checkTopology(expected,actual){
 if(expected!==null)check(actual===expected,'topology');
}
function survey(roots,project){
 const known=new Set(),history=[];
 let previous=null,fingerprint=null,last=null;
 for(const run of roots){
  const m=manifest(run);
  admit(previous,m,known);
  known.add(m.load);
  const record=firstView(run,m),{g,stamp}=record,world=atlas(m,g),shape=topology(world);
  checkTopology(fingerprint,shape);
  fingerprint=shape;
  last={world,recorded:project(m,world,g)};
  if(run===roots.at(-1)){
   const base=reference(world);
   // Archive mode reuses the verified opening in memory, even when newer files exist.
   const utc=utcKey(g.Overview.CapturedAtUtc);
   last.openingLayer=utc?markOpening(projectLayer(m,base,g,world,utc),record):null;
   last.layerAt=turnReader(run,m,base,stamp,last.openingLayer);
  }
  history.push(m);
  previous=m;
 }
 const base=history.pop(),root=roots.at(-1);
 return {...last,current:base,counters:latestCounters(history,base,()=>manifest(root))};
}
function latestCounters(history,base,read){
 let lastTurn=base.last,endSeen=base.ended;
 return ()=>{
  const current=read();
  check(sameWorld(current,base)&&current.game===base.game&&current.load===base.load&&
   current.start===base.start&&current.last>=lastTurn&&(!endSeen||current.ended),'changed manifest');
  lastTurn=current.last;endSeen=current.ended;
  const totals={};
  for(const key of fields){
   let sum=0;
   for(const m of [...history,current]){
    const amount=m.totals[key];
    if(amount==null||!nonnegative(sum+amount)){sum=null;break}
    sum+=amount;
   }
   totals[key]=sum;
  }
  return {totals,segments:history.length+1,last:lastTurn,ended:endSeen,runState:current.runState,pauseFrame:current.pauseFrame};
 };
}
module.exports={directory,newCache,saveCache,localFile,survey,overview,seat,tile,bound,nonnegative,parse,
 manifestData,latestCounters,opening,atlas,topology,admit,checkTopology,playerBound,utcKey,reference,turnLayer,recordedGrid,
 decodeSnapshot,turnStamp,layerCache,readPublication,publicationClock};
