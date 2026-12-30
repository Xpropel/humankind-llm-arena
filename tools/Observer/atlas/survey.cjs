'use strict';

// Never accept a filename from HTTP. The caller chooses local run roots once.
const fs=require('node:fs'),path=require('node:path'),zlib=require('node:zlib');
const {createHash}=require('node:crypto');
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
function localFile(root,relative,limit){
 const p=path.join(root,relative);
 check(within(root,p)&&path.relative(p,fs.realpathSync.native(p))==='','file path');
 const before=fs.lstatSync(p);
 check(before.isFile()&&before.size>0&&before.size<=limit,'file');
 const fd=fs.openSync(p,fs.constants.O_RDONLY|(fs.constants.O_NOFOLLOW||0));
 try{
  const stat=fs.fstatSync(fd);
  check(stat.isFile()&&stat.ino===before.ino&&stat.dev===before.dev&&stat.size===before.size,'replaced');
  const bytes=Buffer.alloc(stat.size);
  for(let at=0;at<bytes.length;){
   const n=fs.readSync(fd,bytes,at,bytes.length-at,at);
   check(n>0,'short file');at+=n;
  }
  check(fs.fstatSync(fd).size===bytes.length,'changed size');
  return bytes;
 }finally{fs.closeSync(fd)}
}
const mib=1024*1024;
const parse=buf=>JSON.parse(buf.toString('utf8').replace(/^\uFEFF/,''));
const readJson=(run,file)=>parse(localFile(run,file,8*mib));
const fields=['TotalLlmCalls','TotalPromptTokens','TotalCompletionTokens','TotalReasoningTokens',
 'TotalCachedTokens','AppliedOrders','VerifiedQueueMembers','PendingOrders','RejectedOrders','TotalToolCalls'];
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
 return {game:m.GameId,load:m.LastLoadId,seed:m.WorldSeed,w,h,wrap:m.WorldWrap,
   start:m.FirstRecordedTurn,last:m.LastRecordedTurn,ended:m.ConfirmedGameEnd===true,totals};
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

// Accept only known terrain labels. Never forward arbitrary display names.
const types=['Other','Ocean','CoastalWater','Sterile','StoneField','RockyField','DryGrass',
 'WoodLand','Prairie','Mountain','Forest','Lake','MountainSnow'];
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
  if(wall.length)ridges.push([i,...wall]);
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
 return {w,h,wrap,stagger:odd?0:1,cells,types,biomes,rivers,ridges,regions,baseTurn:g.Overview.Turn};
}
function topology(world){
 const {w,h,wrap,cells}=world;
 const fixed=cells.map(c=>[c[0],c[6]]);
 return createHash('sha256').update(JSON.stringify([w,h,wrap,world.stagger,fixed])).digest('hex');
}
function opening(m,v){
 overview(m,v);
 check(v.Turn===m.start,'opening turn');
 return v;
}
function firstView(run,m){
 const turn=path.join('turns','turn_'+String(m.start).padStart(4,'0'));
 opening(m,readJson(run,path.join(turn,'overview_start.json')));
 const packed=localFile(run,path.join(turn,'god_view_full_hexes.json.gz'),96*mib);
 const g=parse(zlib.gunzipSync(packed,{maxOutputLength:384*mib}));
 opening(m,g.Overview);
 return g;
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
  const g=firstView(run,m),world=atlas(m,g),shape=topology(world);
  checkTopology(fingerprint,shape);
  fingerprint=shape;
  last={world,recorded:project(m,world,g)};
  history.push(m);
  previous=m;
 }
 const base=history.pop(),root=roots.at(-1);
 let lastTurn=base.last,endSeen=base.ended;
 function counters(){
  const current=manifest(root);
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
  return {totals,segments:roots.length,last:current.last,ended:current.ended};
 }
 return {...last,current:base,counters};
}
module.exports={directory,newCache,saveCache,localFile,survey,overview,seat,tile,bound,nonnegative,parse,
 manifestData,opening,atlas,topology,admit,checkTopology};
