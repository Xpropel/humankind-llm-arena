'use strict';

// Validate a staged spectator publication before interpreting it as a map.
// The loader uses fixed filenames. No path, identity or hash enters the UI.
const {createHash}=require('node:crypto');
const {gunzipSync}=require('node:zlib');
const {sharingSnapshot}=require('./seat-counts.cjs');
const decoder=new TextDecoder('utf-8',{fatal:true,ignoreBOM:true});
const requireFact=ok=>{if(!ok)throw Error('observer window')};
const obj=x=>x!==null&&typeof x==='object'&&!Array.isArray(x);
const shape=(x,keys)=>obj(x)&&Object.keys(x).length===keys.length&&keys.every(k=>Object.hasOwn(x,k));
const point=['SandboxFrame','CapturedAtUtc'];
const sample=[...point,'Sha256'];
const fields=['Schema','Mode','Turn','Basis','Summary','Grid','Player'];

function ordered(a,b,utcKey){
 const at=utcKey(a.CapturedAtUtc),bt=utcKey(b.CapturedAtUtc);
 requireFact(at&&bt&&a.SandboxFrame<=b.SandboxFrame&&
  (a.SandboxFrame===b.SandboxFrame?at<=bt:at<bt));
}

// A null entry is a deliberate omission. Never search for an older file to fill it.
function descriptor(bytes,turn,utcKey){
 requireFact(bytes.length>0&&bytes.length<=8192);
 const text=decoder.decode(bytes),w=JSON.parse(text);
 requireFact(shape(w,fields)&&w.Schema===1&&w.Mode==='BeforePlayerOpening'&&
  Number.isSafeInteger(turn)&&turn>0&&w.Turn===turn&&shape(w.Basis,point)&&shape(w.Player,sample));
 const sequence=[w.Basis,w.Summary,w.Grid,w.Player].filter(p=>p!==null);
 // JSON.parse alone would let a second key replace a previous digest or omit a sample.
 const keys=text.match(/"(?:[^"\\]|\\.)*"\s*:/g);
 requireFact(keys?.length===fields.length+point.length+(sequence.length-1)*sample.length);
 for(const [i,p] of sequence.entries()){
  requireFact((i===0||shape(p,sample))&&Number.isSafeInteger(p.SandboxFrame)&&p.SandboxFrame>=0&&
   p.SandboxFrame<=2147483647&&utcKey(p.CapturedAtUtc));
  if(i>0){
   requireFact(typeof p.Sha256==='string'&&/^[0-9A-F]{64}$/.test(p.Sha256));
   ordered(sequence[i-1],p,utcKey);
  }
 }
 return w;
}

function authenticatedBytes(bytes,entry,compressed){
 const raw=compressed?gunzipSync(bytes,{maxOutputLength:384*1024*1024}):bytes;
 requireFact(createHash('sha256').update(raw).digest('hex').toUpperCase()===entry.Sha256);
 return JSON.parse(decoder.decode(raw));
}

function roster(v){
 const alive=Array(4);
 for(const e of v.MajorEmpires){
  requireFact(typeof e.IsAlive==='boolean');
  alive[e.EmpireIndex]=e.IsAlive;
 }
 return alive;
}
function lifeOrder(a,b){
 // The basis carries a clock only. Start the life comparison at the first
 // independently available roster. Reordering an array never renumbers seats.
 for(let i=0;i<4;i++)if(a.alive[i]!==b.alive[i])
  requireFact(a.alive[i]&&!b.alive[i]&&a.utc<b.utc);
}

function checkSeats(g,v,m,full,playerBound,utcKey){
 requireFact(Array.isArray(g.MajorEmpireViews)&&g.MajorEmpireViews.length===4);
 const seen=new Set();
 for(const p of g.MajorEmpireViews){
  const meta=p?.Meta;
  requireFact(playerBound(m,v,meta)&&!seen.has(meta.EmpireIndex)&&typeof meta.IsAlive==='boolean'&&
   meta.WorldSeed==null&&utcKey(meta.CapturedAtUtc)===utcKey(v.CapturedAtUtc)&&
   (meta.BridgeVersion==null||meta.BridgeVersion===''||meta.BridgeVersion===v.PluginVersion));
  seen.add(meta.EmpireIndex);
  if(!full&&p.Map!=null)requireFact(obj(p.Map)&&(p.Map.HexTilesIncluded==null||p.Map.HexTilesIncluded===false)&&
   (p.Map.ExploredHexTiles==null||Array.isArray(p.Map.ExploredHexTiles)&&!p.Map.ExploredHexTiles.length));
 }
 requireFact(g.HexTilesIncluded===full&&Array.isArray(g.AllGodHexTiles));
 if(!full){requireFact(!g.AllGodHexTiles.length);return}
 // The normal atlas validator checks index uniqueness, coordinates and topology.
 requireFact(g.AllGodHexTiles.length===m.w*m.h&&g.AllGodHexTiles.every(t=>t?.VisibilityState==='GodOmniscient')&&
  Array.isArray(g.AllCuriosities)&&Array.isArray(g.AllTerritories)&&g.AllTerritories.every(t=>obj(t)&&
   (t.ExploredResourceDeposits==null||Array.isArray(t.ExploredResourceDeposits)&&t.ExploredResourceDeposits.every(obj)))&&
  (g.DiagnosticsWarnings==null||Array.isArray(g.DiagnosticsWarnings)&&
    !g.DiagnosticsWarnings.some(s=>typeof s==='string'&&s.startsWith('GodView.AllTerritories:'))));
}

function windowRecord(bytes,read,m,turn,{opening,playerBound,utcKey},versions){
 const w=descriptor(bytes,turn,utcKey);
 for(const key of ['Player','Grid','Summary'])requireFact(w[key]===null||versions[key]);
 function bind(v,entry){
  opening(m,v,turn);
  const utc=utcKey(v.CapturedAtUtc);
  requireFact(v.IsInGame===true&&v.SandboxFrame===entry.SandboxFrame&&utc===utcKey(entry.CapturedAtUtc)&&
   typeof v.PluginVersion==='string'&&v.PluginVersion.trim());
  return {alive:roster(v),utc};
 }
 const player=authenticatedBytes(read('Player'),w.Player,false);
 const end=bind(player,w.Player);
 let sharing=null;
 function capture(name){
  const g=authenticatedBytes(read(name),w[name],true);
  const clock=bind(g.Overview,w[name]);
  requireFact(g.Overview.PluginVersion===player.PluginVersion);
  checkSeats(g,g.Overview,m,name==='Grid',playerBound,utcKey);
  lifeOrder(clock,end);
  if(name==='Summary')sharing=sharingSnapshot(m,g,'opening',playerBound,utcKey);
  // Do not retain a second full object graph while decoding the grid.
  return name==='Grid'?{g,clock}:{clock};
 }
 const prior=w.Summary===null?null:capture('Summary').clock;
 if(w.Grid===null)return {g:null};
 const {g,clock}=capture('Grid');
 if(prior)lifeOrder(prior,clock);
 const before=clock.utc<end.utc;
 return {g,earlier:before?player.SandboxFrame:null,...(sharing?{sharing}:{})};
}
// An atomic retry may begin between background checks. Hide a superseded
// layer immediately without reopening or inflating its snapshot files.
function publishedLayer(probe,version){
 if(!probe.layer)return probe;
 try{return probe.stamp===version()?probe:{status:'sync'}}
 catch{return {status:'unavailable'}}
}
module.exports={windowRecord,publishedLayer};
