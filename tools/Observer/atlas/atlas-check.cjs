'use strict';

// Exercise the same pure functions as the viewer, entirely in memory.
// No paths to recordings, file fixtures, browser sessions or bridge calls.
const assert=require('node:assert/strict');
const {test}=require('node:test');

const {parse,manifestData,bound,overview,opening,seat,tile,nonnegative,atlas,topology,admit,checkTopology}=require('./survey.cjs');
const {project,mapCurrent}=require('./observer.cjs');
const render=require('./landscape.cjs');

function sample(start=1,load='first'){
 const record={GameId:'synthetic',LastLoadId:load,WorldSeed:0,WorldWidth:3,WorldHeight:2,WorldWrap:false,
  NumberOfMajorEmpires:4,FirstRecordedTurn:start,LastRecordedTurn:start+1,ConfirmedGameEnd:false};
 const m=manifestData(parse(Buffer.from(JSON.stringify(record))));
 const v={GameId:m.game,LoadId:m.load,WorldSeed:m.seed,WorldWidth:m.w,WorldHeight:m.h,WorldWrap:m.wrap,
  Turn:start,SandboxFrame:4,NumberOfMajorEmpires:4,
  MajorEmpires:[0,1,2,3].map(EmpireIndex=>({EmpireIndex,IsAlive:EmpireIndex===0,ArmyCount:EmpireIndex===0?1:0}))};
 const edges=[[1,3],[0,2,3,4],[1,4,5],[0,1,4],[1,2,3,5],[2,4]];
 const g={Overview:v,HexTilesIncluded:true,AllActiveBattles:[],
  AllGodHexTiles:edges.map((adj,i)=>({TileIndex:i,Column:i%3,Row:Math.floor(i/3),TerritoryIndex:i<3?0:1,
   Elevation:4,IsWater:false,HasRiver:false,Biome:'Biome_Temperate',TerrainType:'TerrainType_Prairie',
   Neighbors:adj.map(TileIndex=>({TileIndex}))})),
  AllTerritories:[{TerritoryIndex:0,VisualCenterTileIndex:0,OwnerEmpireIndex:0},
                  {TerritoryIndex:1,VisualCenterTileIndex:3,OwnerEmpireIndex:-1}],
  MajorEmpireViews:[{Meta:{GameId:m.game,LoadId:m.load,EmpireIndex:0,Turn:start,SandboxFrame:4,IsAlive:true},
   Military:{OwnArmies:[{OwnerEmpireIndex:0,TileIndex:0,Column:0,Row:0,UnitsTotalCount:2}]}}]};
 return {m,v,g,record};
}

test('Parse UTF-8 and validate the recorded opening against its manifest',()=>{
 const raw='{"a":0,"b":false,"c":null}';
 for(const prefix of ['','\uFEFF'])assert.deepEqual(parse(Buffer.from(prefix+raw)),{a:0,b:false,c:null});
 for(const bad of ['','{"a":','{}{}'])assert.throws(()=>parse(Buffer.from(bad)),SyntaxError);
 const {m,v,g,record}=sample();
 assert.equal(m.seed,0);
 assert.equal(m.wrap,false);
 assert.equal(opening(m,{...v,SandboxFrame:3}).Turn,m.start);
 assert.equal(opening(m,g.Overview),g.Overview);
 assert.throws(()=>opening(m,{...v,Turn:m.start+1}),/opening turn/);
 assert.throws(()=>manifestData({...record,WorldSeed:null}),/world/);
 assert.throws(()=>manifestData({...record,LastLoadId:''}),/identity/);
 assert.throws(()=>manifestData({...record,LastRecordedTurn:0}),/turns/);
 assert.throws(()=>atlas(m,{...g,HexTilesIncluded:false}),/full grid/);
});

test('The four-seat overview rejects foreign loads, missing seats and invalid clocks',()=>{
 const {m,v}=sample();
 assert.equal(overview(m,v),v);
 assert(bound(m,v));
 for(const change of [{GameId:'other'},{LoadId:'different'}]){
  assert(!bound(m,{...v,...change}));
  assert.throws(()=>overview(m,{...v,...change}),/overview/);
 }
 for(const change of [{WorldWidth:4},{WorldHeight:3},{WorldSeed:1},{WorldWrap:true},{NumberOfMajorEmpires:3}])
  assert.throws(()=>overview(m,{...v,...change}),/overview/);
 for(const change of [{Turn:0},{SandboxFrame:-1},{SandboxFrame:'4'},{SandboxFrame:null}])
  assert.throws(()=>overview(m,{...v,...change}),/clock/);
 for(const list of [[0,1,2],[0,1,1,3],[0,1,2,4],[0,1,2,'3']])
  assert.throws(()=>overview(m,{...v,MajorEmpires:list.map(EmpireIndex=>({EmpireIndex}))}),/roster/);
 assert(seat(0)&&seat(3)&&tile(m,0)&&tile(m,5)&&nonnegative(0));
 for(const bad of [null,'0',-1,1.5,Number.MAX_SAFE_INTEGER+1])assert(!seat(bad)&&!tile(m,bad)&&!nonnegative(bad));
 assert(!seat(4)&&!tile(m,6));
});

test('The six-tile renderer returns both PNG sizes without modifying the grid',()=>{
 const {m,g}=sample(),grid=atlas(m,g);
 const before=JSON.stringify(grid),images=render(grid);
 for(const [name,w,h] of [['relief.png',112,65],['preview.png',28,16]]){
  const image=images[name];
  assert.equal(image.toString('ascii',1,4),'PNG');
  assert.equal(image.readUInt32BE(16),w);
  assert.equal(image.readUInt32BE(20),h);
 }
 assert.equal(JSON.stringify(grid),before);
});

test('Topology ignores vegetation and input order but preserves territory membership',()=>{
 const {m,g}=sample(),base=atlas(m,g);
 assert.equal(base.stagger,0);
 const changed=sample().g;
 changed.AllGodHexTiles[0].TerrainType='TerrainType_Forest';
 changed.AllGodHexTiles[0].Neighbors.reverse();
 changed.AllGodHexTiles.reverse();
 const planted=atlas(m,changed);
 assert.notEqual(planted.cells[0][1],base.cells[0][1]);
 assert.equal(topology(planted),topology(base));
 changed.AllGodHexTiles[0].TerritoryIndex=0;
 const moved=atlas(m,changed);
 assert.notEqual(topology(moved),topology(base));
 assert.throws(()=>checkTopology(topology(base),topology(moved)),/topology/);
 const bad=sample().g;
 bad.AllGodHexTiles[0].Neighbors.pop();
 assert.throws(()=>atlas(m,bad),/asymmetric/);
 const dup=sample().g;
 dup.AllGodHexTiles[1].TileIndex=0;
 assert.throws(()=>atlas(m,dup),/coordinates/);
 const seam=sample().g;
 for(const [a,b] of [[0,2],[3,5],[0,5]]){
  seam.AllGodHexTiles[a].Neighbors.push({TileIndex:b});
  seam.AllGodHexTiles[b].Neighbors.push({TileIndex:a});
 }
 assert.throws(()=>atlas(m,seam),/grid projection/);
 seam.Overview.WorldWrap=true;
 const wrapped=atlas({...m,wrap:true},seam);
 assert(wrapped.cells[0][6].includes(5)&&wrapped.cells[5][6].includes(0));
});

test('Missing life, stale readings and unknown holders stay distinct from confirmed absence',()=>{
 const {m,g}=sample(),map=atlas(m,g);
 const tag='synthetic-untrusted-label';
 g.Overview.MajorEmpires[0].EmpireName=tag;
 g.AllTerritories[0].SettlementName=tag;
 g.MajorEmpireViews[0].Military.OwnArmies[0].Name=tag;
 const out=project(m,map,g),base=out.details;
 assert(!JSON.stringify(out).includes(tag));
 assert(mapCurrent(out.board,out.board,25000));
 assert(!mapCurrent(out.board,out.board,25001));
 assert(!mapCurrent({...out.board,turn:2},out.board,1));
 const end={...out.board,end:true};
 assert(!mapCurrent(end,out.board,0));
 assert(!mapCurrent({...end,frame:5},end,0));
 assert(mapCurrent(end,end,30000));
 assert.equal(base.pieces.length,1);
 assert.equal(base.pieces[0].t,0);
 assert.equal(base.partialArmies,false);
 assert.deepEqual([base.owners[0],base.owners[1],base.unknown],[0,-1,0]);
 for(const bad of [{SandboxFrame:3},{Turn:0},{LoadId:'other'}]){
  const copy=sample().g;
  Object.assign(copy.MajorEmpireViews[0].Meta,bad);
  const d=project(m,map,copy).details;
  assert(d.partialArmies&&d.pieces.length===0);
 }
 const page=sample().g;
 delete page.Overview.MajorEmpires[3].IsAlive;
 page.MajorEmpireViews=[];
 page.AllTerritories.pop();
 page.AllTerritories[0].OwnerEmpireIndex=null;
 const {board,details}=project(m,map,page);
 assert.equal(board.roster[3].alive,null);
 assert(!mapCurrent(board,out.board,0));
 assert(details.partialArmies&&details.pieces.length===0);
 assert.equal(details.owners[0],null);
 assert(!Object.hasOwn(details.owners,1));
 assert.equal(details.unknown,2);
 page.AllTerritories.push({...page.AllTerritories[0]});
 assert.throws(()=>project(m,map,page),/territory/);
});

test('Ordered continuations require fresh load identity and matching topology',()=>{
 const first=sample(),second=sample(3,'second');
 const prior=first.m,next=second.m,known=new Set(['older',prior.load]);
 const firstShape=topology(atlas(prior,first.g));
 const secondShape=topology(atlas(next,second.g));
 assert.doesNotThrow(()=>admit(null,prior,new Set()));
 assert.doesNotThrow(()=>checkTopology(null,firstShape));
 assert.doesNotThrow(()=>admit(prior,next,known));
 assert.doesNotThrow(()=>checkTopology(firstShape,secondShape));
 assert.equal(opening(next,second.g.Overview).Turn,3);
 assert.throws(()=>opening(next,first.g.Overview),/overview/);
 for(const change of [{start:2},{start:4},{game:'other'},{seed:1},{wrap:true},{w:4},{h:3}])
  assert.throws(()=>admit(prior,{...next,...change},known),/continuation/);
 for(const load of ['first','older'])assert.throws(()=>admit(prior,{...next,load},known),/load reuse/);
 assert.throws(()=>admit({...prior,ended:true},next,known),/continuation/);
 second.g.AllGodHexTiles[1].TerritoryIndex=1;
 const wrongShape=topology(atlas(next,second.g));
 assert.throws(()=>checkTopology(firstShape,wrongShape),/topology/);
 assert.deepEqual([...known],['older','first']);
});
