'use strict';

const http=require('node:http'),{parseArgs}=require('node:util'),{createHash}=require('node:crypto');
const {directory,newCache,saveCache,localFile,survey,overview,seat,tile,playerBound,nonnegative,parse,utcKey}=require('./survey.cjs');
const landscape=require('./landscape.cjs');
const {seatCounts,sharingSnapshot,sharingFor}=require('./seat-counts.cjs');
const HOST='127.0.0.1';
const OVERVIEW='/api/v1/game/overview?fresh=false';
const MAP='/api/v1/spectator/god-view?includeHexes=false&fresh=false';
const usage='node observer.cjs --run DIR --cache NEW_DIR [--continuation DIR ...] [--bridge-port N] [--port N]';

function options(){
 const {values:v,tokens}=parseArgs({options:{
  run:{type:'string'},cache:{type:'string'},continuation:{type:'string',multiple:true},
  port:{type:'string'},'bridge-port':{type:'string'}
 },strict:true,allowPositionals:false,tokens:true});
 const seen=new Set();
 for(const t of tokens){
  if(t.kind!=='option'||(t.name!=='continuation'&&seen.has(t.name)))throw Error('option');
  seen.add(t.name);
 }
 function port(s){
  if(s===undefined)return 0;
  if(!/^[1-9]\d{3,4}$/.test(s)||+s<1024||+s>65535)throw Error('port');
  return +s;
 }
 const web=port(v.port),bridge=port(v['bridge-port']);
 if(web&&web===bridge)throw Error('port conflict');
 const roots=[v.run,...(v.continuation||[])].map(directory);
 if(roots.length>64||new Set(roots).size!==roots.length)throw Error('runs');
 return {web,bridge,roots,cache:newCache(v.cache,[__dirname,...roots])};
}

const num=x=>Number.isFinite(x)?x:null;
const flag=x=>typeof x==='boolean'?x:null;
const count=x=>nonnegative(x)?x:null;
// Older recordings can omit these lists. A malformed list cannot clear a section.
// Match only the source tag. Diagnostic text stays out of the viewer projection.
function sectionClear(row,key,section){
 if(!Object.hasOwn(row,key))return true;
 const entries=row[key];
 if(!Array.isArray(entries))return false;
 for(const entry of entries){
  if(typeof entry!=='string')return false;
  const tag=entry.split(':',1)[0].trim();
  if(!tag||tag===section)return false;
 }
 return true;
}
// Keep exact clocks and protocol identity on the server, outside the JSON response.
const captured=Symbol('capture'),protocol=Symbol('protocol');
function board(m,v){
 overview(m,v);
 const utc=utcKey(v.CapturedAtUtc);
 const end=v.EndGameStatus==='EndGame'||v.CurrentSandboxState==='SandboxState_GameOver';
 const roster=Array(4),{tileTotal,sameTileCounts,rows}=seatCounts(v);
 for(const e of v.MajorEmpires){
  const s=e.EmpireIndex;
  roster[s]={seat:s,alive:flag(e.IsAlive),ready:flag(e.IsReady),battle:flag(e.IsInBattle),
   era:count(e.EraIndex),fame:num(e.FameExact)??num(e.Fame),cities:count(e.CityCount),
   area:count(e.TerritoryCount),armies:count(e.ArmyCount),strength:num(e.CombatStrength),
   money:num(e.MoneyStockExact)??num(e.MoneyStock),science:num(e.ResearchNetExact)??num(e.ResearchNet),
   influence:num(e.InfluenceStockExact)??num(e.InfluenceStock),...rows[s]};
 }
 return {turn:v.Turn,frame:v.SandboxFrame,end,roster,tileTotal,sameTileCounts,at:utc?Date.parse(v.CapturedAtUtc):null,
  [captured]:utc,[protocol]:typeof v.PluginVersion==='string'&&v.PluginVersion.trim()?v.PluginVersion:null};
}

// Project only numbers, flags and approved battle phases. Never forward free text.
const phases=new Set(['Confirmation','Deployment','Targeting','Retreat','Resolution','Battle',
 'Siege','AutoResolve','Conclusion','ContenderRound','ContenderRoundAcknowledge',
 'Initialized','Start','Unstack','UnstackAcknowledge','DeploymentAcknowledge',
 'WaitingSandboxTurnBegin','WaitingStrike','InstantResolve','DefenderEmpty',
 'DefenderRetreat','AttackerRetreat','Result','ResultAcknowledge','SiegeContinued','WaitTurn']);
function mainArmyTile(armies,s,guid){
 const row=armies.get(guid);
 return seat(s)&&row?.s===s?row.t:-1;
}
// Pending outposts need both views. Completed sites retain the territory's
// location even when a player's population and capital cannot be reconciled.
function settlementProof(m,world,territories,rows,settlements){
 const lands=[...territories.values()],sites=[],eligible=new Set();
 for(const [s,p] of rows)if(Array.isArray(p.Settlements)){
  if(p.Meta.IsAlive===true&&p.Settlements.every(c=>nonnegative(c?.SettlementGuid)&&c.SettlementGuid>0))eligible.add(s);
  for(const c of p.Settlements)if(c)sites.push({s,c});
 }
 const starts=lands.filter(a=>a.SettlementStatus==='BeingSettled');
 const own=sites.filter(v=>v.c.Status==='BeingSettled');

 const ids=new Set(),tiles=new Set(),regions=new Set();
 function reserve(id,t,k){
  if(nonnegative(id)&&id>0)ids.add(id);
  if(tile(m,t))tiles.add(t);
  if(nonnegative(k))regions.add(k);
 }
 for(const {c} of own)reserve(c.SettlementGuid,c.TileIndex,c.MainTerritoryIndex);
 function unique(list,key){
  const out=new Map();
  for(const v of list){const k=key(v);out.set(k,out.has(k)?null:v)}
  return out;
 }
 const byId=unique(sites,v=>v.c.SettlementGuid),byTile=unique(sites,v=>v.c.TileIndex);
 const main=unique(sites,v=>v.c.MainTerritoryIndex);
 function completed(a,t,s){
  const v=byTile.get(t),c=v?.c;
  if(!c||v.s!==s||rows.get(s)?.Meta.IsAlive!==true||
     !nonnegative(c.SettlementGuid)||!c.SettlementGuid||c.SettlementGuid!==a.SettlementGuid||
     byId.get(c.SettlementGuid)!==v||c.Status!==a.SettlementStatus||
     c.MainTerritoryIndex!==a.TerritoryIndex||main.get(a.TerritoryIndex)!==v||
     (Object.hasOwn(c,'OwnerEmpireIndex')&&c.OwnerEmpireIndex!==s)||
     (Object.hasOwn(c,'Column')&&c.Column!==t%m.w)||
     (Object.hasOwn(c,'Row')&&c.Row!==Math.floor(t/m.w))||
     (c.IsCapital===true&&c.Status!=='City'))return null;
  return c;
 }
 if(!starts.length&&!own.length)return {partial:false,blocks:()=>false,completed};
 const centers=unique(lands,a=>a.SettlementCenterTileIndex),holders=unique(lands,a=>a.SettlementGuid);
 let valid=0;
 for(const a of starts){
  const {OwnerEmpireIndex:s,SettlementCenterTileIndex:t,SettlementGuid:id,TerritoryIndex:k}=a;
  reserve(id,t,k);
  const v=byId.get(id),c=v?.c;
  if(!eligible.has(s)||v?.s!==s||!tile(m,t)||!nonnegative(k)||
     !nonnegative(id)||!id||world.cells[t]?.[0]!==k||centers.get(t)!==a||holders.get(id)!==a||
     byTile.get(t)!==v||main.get(k)!==v||c.Status!=='BeingSettled'||(c.IsCapital!=null&&c.IsCapital!==false)||
     (Object.hasOwn(c,'OwnerEmpireIndex')&&c.OwnerEmpireIndex!==s)||
     c.Column!==t%m.w||c.Row!==Math.floor(t/m.w))continue;
  settlements.push({s,t,city:false,settling:true,capital:false,pop:null});
  valid++;
 }
 for(const {c} of sites)if(ids.has(c.SettlementGuid))tiles.add(c.TileIndex);
 return {partial:valid!==starts.length||valid!==own.length,completed,
  blocks:(a,t)=>tiles.has(t)||regions.has(a.TerritoryIndex)||ids.has(a.SettlementGuid)};
}
function project(m,world,g){
 const b=board(m,g.Overview);
 const armies=new Map(),empires=[],settlements=[],battles=[],owners={};
 const rows=new Map(),centers=new Map(),taken=new Set(),territories=new Map();
 let partialArmies=false,partialCities=false;
 for(const p of g.MajorEmpireViews||[]){
  const meta=p?.Meta,s=meta?.EmpireIndex;
  if(!seat(s)||taken.has(s))throw Error('seat');
  taken.add(s);
  if(!playerBound(m,g.Overview,meta)){
   partialArmies=true;continue;
  }
  rows.set(s,p);
  const dip=sectionClear(p,'UnavailableSections','Domain10.Diplomacy')&&
   sectionClear(p,'DiagnosticsWarnings','Domain10.Diplomacy')?p.Diplomacy:null;
  empires[s]={wars:count(dip?.NumberOfWars),allies:count(dip?.NumberOfAlliances)};
  const list=p.Military?.OwnArmies;
  if(!Array.isArray(list)){partialArmies=true;continue}
  if(b.roster[s].armies!==null&&list.length!==b.roster[s].armies)partialArmies=true;
  for(const a of list){
   // Keep one index for the map, the unit sum and battle jump targets.
   // A dead seat cannot supply a marker. Its duplicate still withdraws both claims.
   const key=a?.ArmyGuid;
   if(!nonnegative(key)||!key){partialArmies=true;continue}
   if(b.roster[s].alive===false||armies.has(key)||a.OwnerEmpireIndex!==s||!tile(m,a.TileIndex)||
      a.Column!==a.TileIndex%m.w||a.Row!==Math.floor(a.TileIndex/m.w)){
    partialArmies=true;armies.set(key,null);continue;
   }
   const total=count(a.UnitsTotalCount);
   const units=total!=null&&!(a.Units?.length>total)?total:null;
   if(units===null)partialArmies=true;
   armies.set(key,{s,t:a.TileIndex,units});
  }
 }
 if(b.roster.some(e=>e.alive!==false&&!rows.has(e.seat)))partialArmies=true;

 for(const a of g.AllTerritories||[]){
  const k=a.TerritoryIndex;
  if(!Number.isInteger(k)||!Object.hasOwn(world.regions,k)||Object.hasOwn(owners,k))throw Error('territory');
  const [origin,water]=world.regions[k],center=a.VisualCenterTileIndex;
  if(typeof water==='boolean'&&typeof a.IsOcean==='boolean'&&water!==a.IsOcean)throw Error('ocean');
  if(tile(m,center)&&tile(m,origin)&&world.cells[origin][0]===k&&world.cells[center][0]!==k)throw Error('center');
  // -1 means unclaimed. A null reading cannot establish the absence of an owner.
  const s=a.OwnerEmpireIndex;
  owners[k]=(seat(s)||s===-1)?s:nonnegative(s)?4:null;
  territories.set(k,a);
  if(a.SettlementStatus==='BeingSettled')continue;
  const t=a.SettlementCenterTileIndex;
  if(!seat(s)||!tile(m,t))continue;
  if(centers.has(t)&&centers.get(t)!==s)throw Error('disputed center');
  centers.set(t,s);
 }
 let unknown=0;
 for(const k of Object.keys(world.regions))if(owners[k]==null)unknown++;
 const proof=settlementProof(m,world,territories,rows,settlements);
 partialCities=proof.partial;
 for(const [t,s] of centers){
  const a=territories.get(world.cells[t][0]);
  if(!a||proof.blocks(a,t)||a.SettlementCenterTileIndex!==t||a.OwnerEmpireIndex!==s||
     (a.SettlementStatus!=='City'&&a.SettlementStatus!=='Camp')){partialCities=true;continue}
  const city=proof.completed(a,t,s);
  if(!city)partialCities=true;
  settlements.push({s,t,city:a.SettlementStatus==='City',pop:count(city?.Population),capital:city?.IsCapital===true});
 }
 for(const e of b.roster)if(e.cities!=null&&settlements.filter(c=>c.s===e.seat&&c.city).length!==e.cities)partialCities=true;
 // An interrupted extraction can leave an empty list or a plausible partial list.
 const battlesKnown=sectionClear(g,'DiagnosticsWarnings','GodView.AllActiveBattles')&&
  Array.isArray(g.AllActiveBattles)&&g.AllActiveBattles.every(x=>typeof x?.IsFinished==='boolean');
 if(battlesKnown)for(const v of g.AllActiveBattles)if(v?.IsFinished===false){
  const a=v.AttackerEmpireIndex,d=v.DefenderEmpireIndex;
  const atk=seat(a)?a:-1,def=seat(d)?d:-1;
  const t=v.BattleTileIndex;
  // Army positions are optional jump targets, never substitutes for the battlefield.
  const exact=tile(m,t)&&(v.BattleColumn==null||v.BattleColumn===t%m.w)&&
   (v.BattleRow==null||v.BattleRow===Math.floor(t/m.w));
  battles.push({t:exact?t:-1,atk,def,round:count(v.CurrentRound),
   state:phases.has(v.BattleState)?v.BattleState:null,
   aa:mainArmyTile(armies,atk,v.AttackerMainArmyGuid),da:mainArmyTile(armies,def,v.DefenderMainArmyGuid),
   wildA:flag(v.AttackerIsWildlife),wildD:flag(v.DefenderIsWildlife),
   minorA:nonnegative(a)&&a>=4,minorD:nonnegative(d)&&d>=4});
 }
 const pieces=[...armies.values()].filter(Boolean);
 const details={turn:b.turn,frame:b.frame,at:b.at,pieces,empires,owners,settlements,battles,unknown,partialArmies,partialCities,battlesKnown};
 return {board:b,details:battleView(b,details)};
}

const budget=route=>route===MAP?18000:6500;
const timely=(start,now,route)=>Number.isSafeInteger(start)&&start>0&&Number.isSafeInteger(now)&&now>=start&&now-start<budget(route);
function readBridge(port,route){
 if(!port||(route!==OVERVIEW&&route!==MAP))throw Error('route');
 const limit=route===MAP?128*1024*1024:8*1024*1024;
 return new Promise((resolve,reject)=>{
  const req=http.get({hostname:HOST,port,path:route,agent:false,headers:{Connection:'close',Accept:'application/json'}},res=>{
   const chunks=[];
   let size=0;
   res.on('error',reject);
   res.on('data',c=>{size+=c.length;if(size>limit)res.destroy(Error('size'));else chunks.push(c)});
   res.on('end',()=>{
    try{
     if(res.statusCode!==200||!res.complete)throw Error('response');
     resolve(parse(Buffer.concat(chunks)));
    }catch(err){reject(err)}
   });
  });
  const timer=setTimeout(()=>req.destroy(Error('timeout')),budget(route));
  req.on('close',()=>clearTimeout(timer));
  req.on('error',reject);
 });
}

// Both boards have passed the same game and load checks before this comparison.
// A capture may be reused, including with different UTC spellings. A new
// frame requires a later tick. Keep legacy unversioned coarse clocks usable.
function clockConflict(a,b){
 if(!a?.[captured]||!b?.[captured]||a.turn===b.turn&&a.frame===b.frame)return false;
 if(a[captured]===b[captured])return !!(a[protocol]||b[protocol]);
 return (a.turn===b.turn?a.frame<b.frame:a.turn<b.turn)!==(a[captured]<b[captured]);
}
function compatibleMap(a,b){
 return (!a[protocol]||!b[protocol]||a[protocol]===b[protocol])&&!clockConflict(a,b);
}
function sameTurnRoster(current,map){
 return current.turn===map.turn&&current.end===map.end&&compatibleMap(current,map)&&
  current.roster.every((e,i)=>e.alive===map.roster[i].alive);
}
// A second synchronization pass can publish a new reading without advancing the frame.
// Compare the exact capture keys, never the millisecond display times.
function earlierInFrame(a,b){
 return a&&b&&a.turn===b.turn&&a.frame===b.frame&&a[captured]&&b[captured]&&a[captured]<b[captured];
}
function mapOverview(current,map){
 return compatibleMap(current,map)&&(map.frame>current.frame||earlierInFrame(current,map))?map:current;
}
// Both overviews were admitted against the same game and load. The frame alone
// cannot identify a capture. A later tick can legitimately change either count.
function coverageConflict(current,map){
 if(current.turn!==map.turn||current.frame!==map.frame||!current[captured]||current[captured]!==map[captured])return false;
 return current.roster.some((e,i)=>['explored','sight'].some(key=>
  e[key]!=null&&map.roster[i][key]!=null&&e[key]!==map.roster[i][key]));
}
// An older map cannot repair a conflicting pair. At the original tick require positive agreement.
function coverageRestored(blocked,fresh,map){
 if(!blocked||map.turn!==blocked.turn)return true;
 if(map.frame<blocked.frame||map[captured]<blocked[captured])return false;
 if(map[captured]>blocked[captured])return true;
 return map.frame===blocked.frame&&fresh.frame===map.frame&&fresh[captured]===map[captured]&&
  map.roster.every((e,i)=>['explored','sight'].every(k=>e[k]!=null&&e[k]===fresh.roster[i][k]&&e[k]===blocked.roster[i][k]));
}
function countConflict(current,map){
 return coverageConflict(current,map)||current.frame===map.frame&&current.roster.some((e,i)=>{
  const other=map.roster[i];
  return ['cities','armies','area'].some(key=>e[key]!=null&&other[key]!=null&&e[key]!==other[key]);
 });
}
function mapCurrent(current,map,age){
 return sameTurnRoster(current,map)&&map.frame<=current.frame&&!countConflict(current,map)&&
  (current.end?current.frame===map.frame:age>=0&&age<=25000);
}
// Repeated receipt is not a new observation while the overview advances.
// A stationary board can still be refreshed by a matching map at its frame.
function mapReceipt(current,prior,next,received,now){
 if(!sameTurnRoster(current,next)||(current.end&&next.frame<current.frame)||
    (prior&&prior.frame>next.frame)||earlierInFrame(next,prior)||clockConflict(prior,next)||
    countConflict(mapOverview(current,next),next))return null;
 const repeated=prior?.turn===next.turn&&prior.frame===next.frame&&!earlierInFrame(prior,next);
 const unchangedBehind=earlierInFrame(next,current)&&next[captured]===prior?.[captured];
 return repeated&&(next.frame<current.frame||unchangedBehind)?received:now;
}
// A contradictory explicit battle flag can also occur within the same frame.
function battleView(current,d){
 if(d.turn!==current.turn||d.frame>current.frame)return {...d,battles:[],battlesKnown:false};
 const conflict=current.roster.some(e=>{
  if(e.battle==null)return false;
  const main=d.battles.some(b=>b.atk===e.seat||b.def===e.seat);
  // A same-frame list of main parties need not name a supporting empire.
  // Keep the stricter check when reusing an earlier map.
  return e.battle?(!main&&(d.frame<current.frame||!d.battles.length)):main;
 });
 return conflict?{...d,battles:[],battlesKnown:false}:d;
}
function groundView(probe,current,map){
 const layer=probe?.layer;
 if(!layer)return {status:probe?.status||'waiting'};
 if(!mapCurrent(current,map,0)||layer.turn!==current.turn||layer.frame>current.frame||
    layer.frame>map.frame||!current[captured]||!map[captured]||!layer.utc||
    layer.utc>current[captured]||layer.utc>map[captured])return {status:'sync'};
 const {turn,frame,rows,changed,unknown,partial,holy}=layer;
 const out={status:'ready',turn,frame,revision:layer.revision??0,rows,changed,unknown,partial,holy};
 if(nonnegative(layer.beforePlayerFrame)&&layer.beforePlayerFrame>=frame)
  out.beforePlayerFrame=layer.beforePlayerFrame;
 return out;
}
// Only the validated, unversioned document can request a warm-up. Ignore speculative loads.
function warmHome(url,headers,warm,schedule=setImmediate){
 if(url!=='/'||headers['sec-purpose']||headers.purpose||headers['x-moz']||
    (headers['sec-fetch-dest']&&headers['sec-fetch-dest']!=='document'))return;
 schedule(warm);
}
function source(input,bridge,request=readBridge,clock=Date.now){
 let current=null,layer=null,beat=0,received=0,checking=null,nextPoll=0,nextMap=0;
 let liveSharing=null,blocked=null;
 let summary=input.counters(),nextStats=0,offline=false,mapIssue=false;
 const recorded=input.recorded;
 const opening=groundView({layer:input.openingLayer,status:'sync'},recorded.board,recorded.board);
 const read=async()=>{
  // Charge transport and parsing time to each reading, even if a timer callback was delayed.
  const start=clock(),data=await request(bridge,OVERVIEW);
  const fresh=board(input.current,data),mapStart=clock();
  if(!timely(start,mapStart,OVERVIEW)||(data.IsInGame!==true&&!fresh.end)||(current?.end&&!fresh.end)||
    (current&&(fresh.turn<current.turn||fresh.frame<current.frame||earlierInFrame(fresh,current)||
     clockConflict(current,fresh))))throw Error('clock');
  current=fresh;beat=start;offline=false;
  // Keep the last accepted clock for anti-regression checks, but do not fall
  // back to a cached map after a conflict until a map passes validation again.
  if(layer&&coverageConflict(fresh,layer.board)){blocked=fresh;mapIssue=true}
  if(mapStart<nextMap)return;
  nextMap=mapStart+12000;
  try{
   const g=await request(bridge,MAP);
   const page=project(input.current,input.world,g);
   const frame=page.board,accepted=mapReceipt(fresh,layer?.board,frame,received,mapStart);
   if(!timely(mapStart,clock(),MAP))throw Error('map deadline');
   if(accepted===null&&coverageConflict(fresh,frame))blocked=fresh;
   if((g.Overview.IsInGame!==true&&!frame.end)||accepted===null)throw Error('map clock');
   if(!coverageRestored(blocked,fresh,frame))throw Error('map coverage');
   current=mapOverview(fresh,frame);
   if(current===frame)beat=mapStart;
   liveSharing=sharingSnapshot(input.current,g,'live',playerBound,utcKey);
   layer=page;received=accepted;blocked=null;mapIssue=false;
  }catch{mapIssue=true}
 };
 // Every tab and the regular state endpoint share this in-flight read and cooldown.
 function refresh(){
  if(!bridge||checking||clock()<nextPoll)return checking;
  checking=read().catch(()=>{offline=true}).finally(()=>{checking=null;nextPoll=clock()+2800});
  return checking;
 }
 function warm(){
  if(!current?.end&&summary?.ended!==true&&(!current||clock()-beat>25000))return refresh();
 }
 // A fresh overview must corroborate the last segment's completed boundary.
 // Do not publish the reason string, digest, internal clock or resume claims.
 function shownSummary(live){
  if(!summary)return null;
  const {pauseFrame,...out}=summary;
  if(live&&current?.end===false&&out.ended===false&&out.runState==='Paused'&&
     nonnegative(pauseFrame)&&nonnegative(out.last)&&current.turn===out.last+1&&current.frame>=pauseFrame)
   out.spacePauseAfter=out.last;
  return out;
 }
 function getState(peek=false){
  const now=clock();
  if(now>=nextStats){
   nextStats=now+3000;
   try{summary=input.counters()}catch{summary=null}
  }
  if(!peek)void refresh();
  if(!current){
   const sharing=!bridge&&summary&&opening.status==='ready'?
    sharingFor(input.current,recorded.board,recorded.board[captured],null,input.openingLayer.sharing,recorded.board[protocol]):null;
   return {now,source:!bridge?'archive':offline?'offline':'waiting',summary:shownSummary(false),...recorded,ground:opening,sharing};
  }
  const stale=!current.end&&(offline||now<beat||now-beat>25000||summary?.ended===true);
  const show=layer&&!blocked&&!stale&&mapCurrent(current,layer.board,now-received);
  const details=show?battleView(current,layer.details):null;
  const available=details&&summary&&!mapIssue&&!offline;
  const probe=available?input.layerAt(current.turn,now):null;
  const ground=available?groundView(probe,current,layer.board):{status:'waiting'};
  const sharing=available?sharingFor(input.current,current,current[captured],liveSharing,
    ground.status==='ready'?probe.layer.sharing:null,current[protocol]):null;
  return {now,source:stale?'last':'live',summary:shownSummary(!stale&&now>=beat),board:current,details,ground,sharing,beat,received,mapIssue};
 }
 return {getState,warm};
}

function filesFor(world,images){
 const assets=new Map();
 for(const [name,mime] of [['arena.html','text/html'],['arena.js','text/javascript'],['arena.css','text/css']]){
  assets.set(name==='arena.html'?'/':'/'+name,{mime:mime+'; charset=utf-8',body:localFile(__dirname,name,2*1024*1024)});
 }
 for(const name of ['relief.png','preview.png'])assets.set('/'+name,{mime:'image/png',body:images[name]});
 // Only the numeric geography and fixed enum labels enter the browser's map.
 const {w,h,wrap,stagger,cells,types,biomes,regions,baseTurn}=world;
 assets.set('/map',{mime:'application/json; charset=utf-8',body:Buffer.from(JSON.stringify({w,h,wrap,stagger,cells,types,biomes,regions,baseTurn}))});
 const hash=createHash('sha256');
 for(const [name,file] of assets)hash.update(name+'='+file.body.length+'|').update(file.body);
 const revision=hash.digest('hex').slice(0,24),suffix='?v='+revision;
 const html=assets.get('/');
 html.body=html.body.toString('utf8').replace('name="atlas-revision" content=""','name="atlas-revision" content="'+revision+'"')
  .replace(/(href|src)="(\/(?:arena\.css|arena\.js|preview\.png))"/g,(_,attr,file)=>attr+'="'+file+suffix+'"');
 return {assets,revision,suffix};
}

// One asynchronous sample per server, shared by all tabs. Only the last
// recording directory is probed. No path or filesystem error leaves this closure.
function recordingSpace(run,statfs=require('node:fs').statfs){
 let sample=null,busy=false,next=0;
 return now=>{
  if(!Number.isSafeInteger(now)||now<0)return null;
  if(sample&&(now<sample.at||now-sample.at>=60000))sample=null;
  if(!busy&&(now>=next||now<next-30000)){
   busy=true;next=now+30000;
   const finish=(err,stat)=>{
    busy=false;sample=null;
    if(err||typeof stat?.bsize!=='bigint'||stat.bsize<=0n||
       typeof stat.blocks!=='bigint'||stat.blocks<=0n||
       typeof stat.bavail!=='bigint'||stat.bavail<0n||stat.bavail>stat.blocks)return;
    // Round down so even a one-byte shortfall triggers the warning.
    const tenths=stat.bavail*stat.bsize*10n/1073741824n;
    if(tenths<=BigInt(Number.MAX_SAFE_INTEGER))sample={at:now,tenths:Number(tenths)};
   };
   try{statfs(run,{bigint:true},finish)}catch{finish(true)}
  }
  return sample;
 };
}

function start(){
 const opts=options(),input=survey(opts.roots,project);
 const disk=recordingSpace(opts.roots.at(-1));
 const images=landscape(input.world);
 const {assets,revision,suffix}=filesFor(input.world,images);
 const {getState,warm}=source(input,opts.bridge);
 // This is the only write. The server serves immutable buffers, never a path.
 saveCache(opts.cache,{...images,'atlas-map.json':assets.get('/map').body});
 const server=http.createServer((req,res)=>{
  res.setHeader('X-Content-Type-Options','nosniff');
  res.setHeader('X-Frame-Options','DENY');
  res.setHeader('Cross-Origin-Resource-Policy','same-origin');
  res.setHeader('Referrer-Policy','no-referrer');
  res.setHeader('Content-Security-Policy',"default-src 'none'; style-src 'self' 'unsafe-inline'; script-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'");
  res.setHeader('Cache-Control','no-store');
  const send=(code,body,mime='text/plain; charset=utf-8')=>{
   res.writeHead(code,{'Content-Type':mime});res.end(body);
  };
  const authority=HOST+':'+server.address().port;
  if(req.socket.remoteAddress!==HOST||req.headers.host!==authority||req.method!=='GET'||
    (req.headers.origin&&req.headers.origin!=='http://'+authority)||
    (req.headers['sec-fetch-site']&&!['same-origin','none'].includes(req.headers['sec-fetch-site'])))
   return send(403,'拒绝访问');
  try{
   if(req.url==='/state'){
    const state=getState(req.headers['x-atlas-peek']==='1');
    const space=state.summary?disk(state.now):null;
    return send(200,JSON.stringify({...state,space,revision}),'application/json; charset=utf-8');
   }
   const versioned=req.url.endsWith(suffix);
   const key=versioned?req.url.slice(0,-suffix.length):req.url;
   const file=assets.get(key);
   if(!file||(key==='/'&&versioned))return send(404,'页面不存在');
   if(versioned&&key!=='/map')res.setHeader('Cache-Control','private, max-age=3600, immutable');
   send(200,file.body,file.mime);
   if(key==='/')warmHome(req.url,req.headers,warm);
  }catch{return send(503,'暂时无法读取')}
 });
 server.requestTimeout=6000;server.headersTimeout=6000;server.maxConnections=24;
 server.on('error',()=>{console.error('Unable to bind the local spectator.');process.exitCode=1});
 server.listen(opts.web,HOST,()=>console.log('Local spectator: http://'+HOST+':'+server.address().port+'/'));
}
module.exports={project,mapCurrent,mapReceipt,mapOverview,battleView,groundView,source,warmHome,recordingSpace};
if(require.main===module){
 try{start()}catch{
  console.error('Unable to prepare the spectator. Check the run sequence, complete maps and unused cache path.');
  console.error(usage);process.exitCode=1;
 }
}
