'use strict';

const http=require('node:http'),{parseArgs}=require('node:util'),{createHash}=require('node:crypto');
const {directory,newCache,saveCache,localFile,survey,overview,seat,tile,bound,nonnegative,parse}=require('./survey.cjs');
const landscape=require('./landscape.cjs');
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
const stamp=v=>typeof v.CapturedAtUtc==='string'&&Number.isFinite(Date.parse(v.CapturedAtUtc))?Date.parse(v.CapturedAtUtc):null;
function board(m,v){
 overview(m,v);
 const end=v.EndGameStatus==='EndGame'||v.CurrentSandboxState==='SandboxState_GameOver';
 const roster=Array(4);
 for(const e of v.MajorEmpires){
  const s=e.EmpireIndex;
  roster[s]={seat:s,alive:flag(e.IsAlive),ready:flag(e.IsReady),battle:flag(e.IsInBattle),
   era:count(e.EraIndex),fame:num(e.FameExact)??num(e.Fame),cities:count(e.CityCount),
   area:count(e.TerritoryCount),armies:count(e.ArmyCount),strength:num(e.CombatStrength),
   money:num(e.MoneyStockExact)??num(e.MoneyStock),science:num(e.ResearchNetExact)??num(e.ResearchNet),
   influence:num(e.InfluenceStockExact)??num(e.InfluenceStock),explored:count(e.ExploredTileCount)};
 }
 return {turn:v.Turn,frame:v.SandboxFrame,end,roster,at:stamp(v)};
}

// Project numeric observations only. No player-authored text crosses this boundary.
function project(m,world,g){
 const b=board(m,g.Overview);
 const pieces=[],empires=[],settlements=[],battles=[],owners={};
 const rows=new Map(),centers=new Map(),taken=new Set(),territories=new Map();
 let partialArmies=false,partialCities=false;
 for(const p of g.MajorEmpireViews||[]){
  const meta=p?.Meta,s=meta?.EmpireIndex;
  if(!seat(s)||taken.has(s))throw Error('seat');
  taken.add(s);
  if(!bound(m,meta)||meta.Turn!==b.turn||meta.SandboxFrame!==b.frame||
     (typeof meta.IsAlive==='boolean'&&meta.IsAlive!==b.roster[s].alive)){
   partialArmies=true;continue;
  }
  rows.set(s,p);
  empires[s]={wars:count(p.Diplomacy?.NumberOfWars),allies:count(p.Diplomacy?.NumberOfAlliances)};
  const list=p.Military?.OwnArmies;
  if(!Array.isArray(list)){partialArmies=true;continue}
  if(b.roster[s].armies!==null&&list.length!==b.roster[s].armies)partialArmies=true;
  for(const a of list){
   if(a?.OwnerEmpireIndex!==s||!tile(m,a.TileIndex)){partialArmies=true;continue}
   const t=a.TileIndex;
   if(a.Column!==t%m.w||a.Row!==Math.floor(t/m.w)){partialArmies=true;continue}
   const total=count(a.UnitsTotalCount);
   const units=total!=null&&!(a.Units?.length>total)?total:null;
   if(units===null)partialArmies=true;
   pieces.push({s,t,units});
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
  const t=a.SettlementCenterTileIndex;
  if(!seat(s)||!tile(m,t))continue;
  if(centers.has(t)&&centers.get(t)!==s)throw Error('disputed center');
  centers.set(t,s);
 }
 let unknown=0;
 for(const k of Object.keys(world.regions))if(owners[k]==null)unknown++;
 for(const [t,s] of centers){
  const matches=rows.get(s)?.Settlements?.filter(v=>v.TileIndex===t)||[];
  const city=matches.length===1?matches[0]:null;
  const a=territories.get(world.cells[t][0]);
  if(!a||a.SettlementCenterTileIndex!==t||a.OwnerEmpireIndex!==s||
     (a.SettlementStatus!=='City'&&a.SettlementStatus!=='Camp')){partialCities=true;continue}
  settlements.push({s,t,city:a.SettlementStatus==='City',pop:count(city?.Population),capital:city?.IsCapital===true});
 }
 for(const e of b.roster)if(e.cities!=null&&settlements.filter(c=>c.s===e.seat&&c.city).length!==e.cities)partialCities=true;
 const battlesKnown=Array.isArray(g.AllActiveBattles)&&g.AllActiveBattles.every(x=>typeof x?.IsFinished==='boolean');
 for(const v of g.AllActiveBattles||[])if(v?.IsFinished===false)battles.push({
  t:tile(m,v.BattleTileIndex)?v.BattleTileIndex:-1,atk:seat(v.AttackerEmpireIndex)?v.AttackerEmpireIndex:-1,
  def:seat(v.DefenderEmpireIndex)?v.DefenderEmpireIndex:-1,round:count(v.CurrentRound)});
 return {board:b,details:{turn:b.turn,frame:b.frame,at:b.at,pieces,empires,owners,settlements,battles,unknown,partialArmies,partialCities,battlesKnown}};
}

function readBridge(port,route){
 if(!port||(route!==OVERVIEW&&route!==MAP))throw Error('route');
 const limit=route===MAP?128*1024*1024:8*1024*1024;
 const timeout=route===MAP?18000:6500;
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
  const timer=setTimeout(()=>req.destroy(Error('timeout')),timeout);
  req.on('close',()=>clearTimeout(timer));
  req.on('error',reject);
 });
}

// Both boards have passed the same game and load checks before this comparison.
function sameTurnRoster(current,map){
 return current.turn===map.turn&&current.end===map.end&&
  current.roster.every((e,i)=>e.alive===map.roster[i].alive);
}
function mapCurrent(current,map,age){
 return sameTurnRoster(current,map)&&(current.end?current.frame===map.frame:age<=25000);
}
function source(input,bridge){
 let current=null,layer=null,beat=0,received=0,checking=false,nextPoll=0,nextMap=0;
 let summary=input.counters(),nextStats=0,offline=false,mapIssue=false;
 const read=async()=>{
  const data=await readBridge(bridge,OVERVIEW);
  const fresh=board(input.current,data);
  if((data.IsInGame!==true&&!fresh.end)||(current?.end&&!fresh.end)||
    (current&&(fresh.turn<current.turn||fresh.frame<current.frame)))throw Error('clock');
  current=fresh;beat=Date.now();offline=false;
  if(beat<nextMap)return;
  nextMap=beat+12000;
  try{
   const g=await readBridge(bridge,MAP);
   const page=project(input.current,input.world,g);
   const frame=page.board;
   if((g.Overview.IsInGame!==true&&!frame.end)||!sameTurnRoster(fresh,frame)||
     (fresh.end&&frame.frame<fresh.frame)||(layer&&layer.board.frame>frame.frame))throw Error('map clock');
   if(frame.frame>fresh.frame){current=frame;beat=Date.now()}
   layer=page;received=Date.now();mapIssue=false;
  }catch{mapIssue=true}
 };
 return ()=>{
  const now=Date.now();
  if(now>=nextStats){
   nextStats=now+3000;
   try{summary=input.counters()}catch{summary=null}
  }
  if(bridge&&!checking&&now>=nextPoll){
   checking=true;
   void read().catch(()=>{offline=true}).finally(()=>{checking=false;nextPoll=Date.now()+2800});
  }
  if(!current)return {now,source:!bridge?'archive':offline?'offline':'waiting',summary,...input.recorded};
  const stale=!current.end&&(offline||now-beat>25000||summary?.ended===true);
  const show=layer&&!stale&&mapCurrent(current,layer.board,now-received);
  return {now,source:stale?'last':'live',summary,board:current,details:show?layer.details:null,
    beat,received,mapIssue};
 };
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

function start(){
 const opts=options(),input=survey(opts.roots,project);
 const images=landscape(input.world);
 const {assets,revision,suffix}=filesFor(input.world,images);
 const getState=source(input,opts.bridge);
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
   if(req.url==='/state')return send(200,JSON.stringify({...getState(),revision}),'application/json; charset=utf-8');
   const versioned=req.url.endsWith(suffix);
   const key=versioned?req.url.slice(0,-suffix.length):req.url;
   const file=assets.get(key);
   if(!file||(key==='/'&&versioned))return send(404,'页面不存在');
   if(versioned&&key!=='/map')res.setHeader('Cache-Control','private, max-age=3600, immutable');
   return send(200,file.body,file.mime);
  }catch{return send(503,'暂时无法读取')}
 });
 server.requestTimeout=6000;server.headersTimeout=6000;server.maxConnections=24;
 server.on('error',()=>{console.error('Unable to bind the local spectator.');process.exitCode=1});
 server.listen(opts.web,HOST,()=>console.log('Local spectator: http://'+HOST+':'+server.address().port+'/'));
}
module.exports={project,mapCurrent};
if(require.main===module){
 try{start()}catch{
  console.error('Unable to prepare the spectator. Check the run sequence, complete maps and unused cache path.');
  console.error(usage);process.exitCode=1;
 }
}
