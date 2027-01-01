'use strict';

const {createHash}=require('node:crypto');

// Call only with an admitted overview. The counts and their denominator
// belong to the same reading, even if a different map layer is displayed.
function seatCounts(v){
 const blank=()=>({tileTotal:null,sameTileCounts:false,rows:Array.from({length:4},()=>({explored:null,sight:null}))});
 const {WorldWidth:w,WorldHeight:h,MajorEmpires:seats}=v??{};
 const valid=Number.isSafeInteger;
 if(!valid(w)||w<=0||!valid(h)||h<=0||!valid(w*h*10000)||
    !valid(v.Turn)||v.Turn<1||!valid(v.SandboxFrame)||v.SandboxFrame<0||
    v.NumberOfMajorEmpires!==4||!Array.isArray(seats)||seats.length!==4)return blank();
 const tileTotal=w*h,rows=Array(4);
 const read=n=>valid(n)&&n>=0&&n<=tileTotal?n:null;
 for(const empire of seats){
  const seat=empire?.EmpireIndex;
  if(!valid(seat)||seat<0||seat>3||rows[seat])return blank();
  const explored=read(empire.ExploredTileCount),sight=read(empire.VisibleTileCount);
  rows[seat]=explored!==null&&sight!==null&&sight>explored?
   {explored:null,sight:null}:{explored,sight};
 }
 // Equality here concerns two totals only. It says nothing about the cells
 // that were counted, how they were revealed, or any visibility agreement.
 const sameTileCounts=rows.every(r=>r.explored!==null&&r.sight!==null&&
   r.explored===rows[0].explored&&r.sight===rows[0].sight);
 return {tileTotal,sameTileCounts,rows};
}

// Both callers have already admitted the overview. Validate the four compact
// player maps independently. Do not inspect the world grid, units or treaties.
const empty=list=>Array.isArray(list)&&list.length===0;
// playerBound confirms the life flag against the overview. This one diagnostic
// concerns era stars only. It never supplies a map or a grant for a dead seat.
const mapWarningsClear=(list,alive)=>empty(list)||(alive===false&&Array.isArray(list)&&
 list.length===1&&list[0]==='EraStars.FallbackToAiSnapshot');
const validSeat=n=>Number.isInteger(n)&&n>=0&&n<4;
const bits=n=>Number.isInteger(n)&&n>=0&&n<16?n:null;
const keyTime=t=>typeof t==='string'&&/^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{7}$/.test(t);
// Only this private join key crosses the worker boundary with the readings.
// File integrity remains the responsibility of the existing window validator.
function scopeKey(m,p,protocol){
 return createHash('sha256').update(JSON.stringify([m.game,m.load,m.seed,m.w,m.h,m.wrap,m.start,protocol,
  p.kind,p.turn,p.frame,p.utc,p.rows.map(r=>[r.seat,r.alive,r.explored,r.sight,r.maps,r.vision])])).digest('hex');
}

function sharingSnapshot(m,g,kind,playerBound,utcKey){
 try{
  const v=g.Overview,utc=utcKey(v.CapturedAtUtc);
  if(!['opening','live'].includes(kind)||!keyTime(utc)||v.IsInGame!==true||
     typeof v.PluginVersion!=='string'||!v.PluginVersion.trim()||v.GameId!==m.game||v.LoadId!==m.load||
     v.WorldSeed!==m.seed||v.WorldWrap!==m.wrap||v.WorldWidth!==m.w||v.WorldHeight!==m.h||v.Turn<m.start||
     g.HexTilesIncluded!==false||!empty(g.AllGodHexTiles)||
     !Array.isArray(g.MajorEmpireViews)||g.MajorEmpireViews.length!==4)return null;
  const counts=seatCounts(v),rows=Array(4);
  if(!counts.tileTotal)return null;
  for(const player of g.MajorEmpireViews){
   const a=player?.Meta,s=a?.EmpireIndex,map=player?.Map;
   if(!validSeat(s)||rows[s]||!playerBound(m,v,a)||utcKey(a.CapturedAtUtc)!==utc||
      typeof a.IsAlive!=='boolean'||(a.BridgeVersion!=null&&a.BridgeVersion!==''&&a.BridgeVersion!==v.PluginVersion)||
      !empty(player.UnavailableSections)||!mapWarningsClear(player.DiagnosticsWarnings,a.IsAlive)||
      map?.HexTilesIncluded!==false||!empty(map.ExploredHexTiles)||map.TotalWorldTiles!==counts.tileTotal)return null;
   const {explored,sight}=counts.rows[s];
   if(explored===null||sight===null||map.ExploredTileCount!==explored||map.VisibleTileCount!==sight)return null;
   rows[s]={seat:s,alive:a.IsAlive,explored,sight,
    maps:a.IsAlive?bits(a.ExplorationBits):null,vision:a.IsAlive?bits(a.VisibilityBits):null};
  }
  if(!rows.some(r=>r.maps!==null||r.vision!==null))return null;
  const p={kind,turn:v.Turn,frame:v.SandboxFrame,utc,rows};
  return {...p,key:scopeKey(m,p,v.PluginVersion)};
 }catch{return null}
}

// Only explicitly listed seat numbers leave the server. Counts alone never
// establish sharing. Missing channels are unknown; an explicit zero is empty.
const seatsFor=n=>bits(n)===null?null:[0,1,2,3].filter(s=>(n&(1<<s))!==0);
function sharingFor(m,b,utc,live,opening,protocol){
 try{
  // Historic boards may lack a version. Keep their counts but do not attach
  // a versioned compact snapshot to a board with no matching protocol.
  if(!protocol||!keyTime(utc)||b.end!==false||b.tileTotal!==m.w*m.h||!Array.isArray(b.roster)||b.roster.length!==4)return null;
  function admissible(p,kind){
   return p?.kind===kind&&p.turn===b.turn&&keyTime(p.utc)&&p.frame<=b.frame&&p.utc<=utc&&
    (p.frame===b.frame||p.utc<utc)&&p.rows.length===4&&p.key===scopeKey(m,p,protocol);
  }
  const active=admissible(live,'live'),recorded=admissible(opening,'opening');
  // Even an older pair must not contradict itself at the same instant.
  if(active&&recorded&&live.frame===opening.frame&&live.utc===opening.utc&&
     JSON.stringify(live.rows)!==JSON.stringify(opening.rows))return null;
  function match(p){
   const exact=p.frame===b.frame&&p.utc===utc;
   const rows=[];
   for(const r of p.rows){
    const s=rows.length,e=b.roster[s];
    if(r.seat!==s||e?.seat!==s||e.alive!==r.alive||e.explored==null||e.sight==null||
       (b.frame===p.frame&&(e.explored!==r.explored||e.sight!==r.sight)))return null;
    rows.push({seat:s,maps:seatsFor(r.maps),vision:seatsFor(r.vision)});
   }
   const all=exact&&b.sameTileCounts===true&&p.rows.every(r=>r.alive&&r.maps===15&&r.vision===15&&
    r.explored===p.rows[0].explored&&r.sight===p.rows[0].sight);
   return {kind:p.kind,turn:p.turn,frame:p.frame,rows,all};
  }
  if(active&&live.frame===b.frame&&live.utc===utc)return match(live);
  return recorded?match(opening):null;
 }catch{return null}
}
module.exports={seatCounts,sharingSnapshot,sharingFor};
