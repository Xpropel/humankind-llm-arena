'use strict';

// Exercise the same pure functions as the viewer, entirely in memory.
// No paths to recordings, file fixtures, browser sessions or bridge calls.
const assert=require('node:assert/strict');
const {test}=require('node:test');

const {parse,manifestData,bound,overview,opening,seat,tile,nonnegative,atlas,topology,admit,checkTopology,playerBound,utcKey,reference,turnLayer}=require('./survey.cjs');
const {project,mapCurrent,battleView,groundView}=require('./observer.cjs');
const render=require('./landscape.cjs');

function sample(start=1,load='first'){
 const record={GameId:'synthetic',LastLoadId:load,WorldSeed:0,WorldWidth:3,WorldHeight:2,WorldWrap:false,
  NumberOfMajorEmpires:4,FirstRecordedTurn:start,LastRecordedTurn:start+1,ConfirmedGameEnd:false};
 const m=manifestData(parse(Buffer.from(JSON.stringify(record))));
 const v={GameId:m.game,LoadId:m.load,WorldSeed:m.seed,WorldWidth:m.w,WorldHeight:m.h,WorldWrap:m.wrap,
  Turn:start,SandboxFrame:4,NumberOfMajorEmpires:4,CapturedAtUtc:'2024-02-28T15:30:40.0000003Z',
  MajorEmpires:[0,1,2,3].map(EmpireIndex=>({EmpireIndex,IsAlive:EmpireIndex===0,ArmyCount:EmpireIndex===0?1:0}))};
 const edges=[[1,3],[0,2,3,4],[1,4,5],[0,1,4],[1,2,3,5],[2,4]];
 const g={Overview:v,HexTilesIncluded:true,AllActiveBattles:[],
  AllGodHexTiles:edges.map((adj,i)=>({TileIndex:i,Column:i%3,Row:Math.floor(i/3),TerritoryIndex:i<3?0:1,
   Elevation:4,IsWater:false,HasRiver:false,Biome:'Biome_Temperate',TerrainType:'TerrainType_Prairie',
   Neighbors:adj.map(TileIndex=>({TileIndex}))})),
  AllTerritories:[{TerritoryIndex:0,VisualCenterTileIndex:0,OwnerEmpireIndex:0},
                  {TerritoryIndex:1,VisualCenterTileIndex:3,OwnerEmpireIndex:-1}],
  MajorEmpireViews:[{Meta:{GameId:m.game,LoadId:m.load,EmpireIndex:0,Turn:start,SandboxFrame:4,IsAlive:true,
   WorldSeed:null,WorldWidth:m.w,WorldHeight:m.h,NumberOfMajorEmpires:4,WorldWrap:m.wrap},
   Military:{OwnArmies:[{OwnerEmpireIndex:0,ArmyGuid:71,TileIndex:0,Column:0,Row:0,UnitsTotalCount:2}]}}]};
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

function pendingSample(){
 const {m,v,g}=sample(),p=g.MajorEmpireViews[0],a=g.AllTerritories[0];
 v.MajorEmpires[0].CityCount=0;
 // The geographic label belongs at tile 0. The pending outpost belongs at tile 1.
 Object.assign(a,{SettlementGuid:42,SettlementCenterTileIndex:1,SettlementStatus:'BeingSettled'});
 const c={SettlementGuid:42,Status:'BeingSettled',MainTerritoryIndex:0,TileIndex:1,Column:1,Row:0,
  OriginalEmpireIndex:-1,Population:99,Name:'synthetic-untrusted'};
 p.Settlements=[c];
 const grid=atlas(m,g);
 return {p,a,c,g,read:()=>project(m,grid,g).details};
}

test('Pending outposts have a separate label and never supply population, capital or city totals',()=>{
 const {place}=require('./arena.js'),{a,c,g,read}=pendingSample();
 const pin={s:0,t:1,city:false,settling:true,capital:false,pop:null};
 for(const full of [true,false]){
  if(!full){g.HexTilesIncluded=false;delete g.AllGodHexTiles}
  const d=read();
  assert(!d.partialCities);
  assert.deepEqual(d.settlements,[pin]);
  assert.equal(place(d.settlements[0]),'前哨筹建中');
 }
 a.SettlementStatus=c.Status='Camp';
 const camp=read();
 assert(!camp.partialCities);
 assert.equal(place(camp.settlements[0]),'前哨站');
 a.SettlementStatus=c.Status='City';
 assert(read().partialCities);
 g.Overview.MajorEmpires[0].CityCount=1;
 assert(!read().partialCities);
 assert.equal(place(read().settlements[0]),'城市');
});

test('A pending claim cannot borrow a stale, absent or foreign owner view',()=>{
 for(const changes of [{GameId:'other'},{LoadId:'other'},{Turn:2},{SandboxFrame:3},
   {EmpireIndex:1,IsAlive:false},{WorldWidth:4},{WorldSeed:9},{IsAlive:null},{IsAlive:false}]){
  const {p,read}=pendingSample();
  Object.assign(p.Meta,changes);
  const d=read();
  assert(d.partialCities&&!d.settlements.length);
 }
 for(const edit of [
  ({g})=>g.MajorEmpireViews.pop(),({p})=>p.Settlements=null,({p})=>p.Settlements=[],
  ({p,g})=>{g.Overview.MajorEmpires[1].IsAlive=true;p.Meta.EmpireIndex=1},
  ({p,c,g})=>{
   g.Overview.MajorEmpires[1].IsAlive=true;
   g.MajorEmpireViews.push({Meta:{...p.Meta,EmpireIndex:1},Settlements:[{...c}],Military:{OwnArmies:[]}});
  },
  ({a})=>a.OwnerEmpireIndex=null,({a})=>a.OwnerEmpireIndex=-1,({a})=>a.OwnerEmpireIndex=1,
  ({c})=>c.OwnerEmpireIndex=1,({c})=>c.IsCapital=true,({c})=>c.Status='Camp',({a})=>a.SettlementStatus='Camp',
  ({c})=>c.SettlementGuid=43,({a})=>a.SettlementGuid='42',({a,c})=>a.SettlementGuid=c.SettlementGuid=0,
  ({a,c})=>a.SettlementGuid=c.SettlementGuid=Number.MAX_SAFE_INTEGER+1,
  ({c})=>c.Column=0,({c})=>c.Row=1,({c})=>c.MainTerritoryIndex=1,({c})=>c.TileIndex=2,
  ({a})=>a.SettlementCenterTileIndex=null,({a})=>a.SettlementCenterTileIndex=0,
  ({a,c})=>{a.SettlementCenterTileIndex=c.TileIndex=4;c.Row=1},
  ({p})=>p.Settlements.push(null),({g})=>g.AllTerritories.shift(),
  ({p,c})=>p.Settlements.push({...c,TileIndex:2,Column:2,MainTerritoryIndex:1,Status:'Camp'}),
  ({p,c})=>p.Settlements.push({...c}),({p,c})=>p.Settlements.push({...c,SettlementGuid:43,Status:'City'}),
  ({g})=>g.AllTerritories[1].SettlementGuid=42,({g})=>g.AllTerritories[1].SettlementCenterTileIndex=1]){
  const x=pendingSample();edit(x);
  const d=x.read();
  assert(d.partialCities&&!d.settlements.length);
 }
});

test('A disputed pending site does not hide a separate completed city',()=>{
 const {p,c,g,read}=pendingSample();
 Object.assign(g.AllTerritories[1],{SettlementGuid:71,SettlementCenterTileIndex:4,SettlementStatus:'City',OwnerEmpireIndex:0});
 p.Settlements.push({SettlementGuid:71,Status:'City',TileIndex:4,MainTerritoryIndex:1,Population:3});
 g.Overview.MajorEmpires[0].CityCount=1;
 assert(!read().partialCities);
 c.SettlementGuid=0;
 const d=read();
 assert(d.partialCities);
 assert.deepEqual(d.settlements,[{s:0,t:4,city:true,pop:3,capital:false}]);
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

function construction(){
 const {m,v,g}=sample();
 const world=atlas(m,g),base=reference(world);
 v.Turn=2;v.SandboxFrame=9;
 const p=g.MajorEmpireViews[0];
 p.Meta.Turn=v.Turn;p.Meta.SandboxFrame=v.SandboxFrame;
 for(let i=1;i<4;i++)g.MajorEmpireViews.push({
  Meta:{...p.Meta,EmpireIndex:i,IsAlive:false},Settlements:[],Military:{OwnArmies:[]}
 });
 const district=(i,holy)=>({DistrictGuid:300+i,TileIndex:i,Column:i,Row:0,
  DefinitionName:'synthetic-extension-'+i,IsHolySite:holy,DistrictType:'Extension'});
 const city={SettlementGuid:44,BuiltDistrictCount:0,Districts:[district(0,true),district(1,false)],
  ConstructionQueue:[{TargetTileIndex:2,IsHolySite:true}]};
 p.Settlements=[city];
 for(const t of g.AllGodHexTiles.slice(0,3)){
  t.DistrictName='synthetic-extension-'+t.TileIndex;
  t.TerrainType='TerrainType_CityTerrain';
 }
 g.AllGodHexTiles[0].VisibleDistrictGuid=0;
 const layer=()=>turnLayer(m,base,g,2);
 return {m,v,g,world,base,city,p,layer};
}

test('A city surface and a queued project cannot create a holy site',()=>{
 const {world,layer,g,city}=construction();
 const before=JSON.stringify([world,g]);
 const sites=layer(),code=world.types.indexOf('CityTerrain');
 assert(code>0);
 assert.deepEqual(sites.rows,[[0,2,code],[1,1,code],[2,0,code]]);
 assert.equal(sites.holy,1);
 assert.equal(sites.changed,3);
 assert.equal(sites.partial,false);
 assert.equal(JSON.stringify([world,g]),before);
 assert(!JSON.stringify(sites).includes('synthetic-extension'));
 g.AllGodHexTiles.reverse();
 assert.deepEqual(layer(),sites);
 city.Districts=[];
 assert(layer().rows.every(row=>row[1]===0));
 g.AllGodHexTiles[0].TerrainType='TerrainType_untrustedLabel';
 const missing=layer();
 assert.equal(missing.unknown,1);
 assert.equal(missing.changed,3);
 assert(!JSON.stringify(missing).includes('untrustedLabel'));
 assert.deepEqual(missing.rows.at(-1),[5,0,-1]);
});

test('Conflicting district identities and coordinates withdraw just the affected pins',()=>{
 for(const patch of [{Row:1},{Column:2},{DefinitionName:'different'},{DistrictGuid:0},
    {DistrictType:'Exploitation'},{ConstructibleType:'ExploitationDistrict'}]){
  const {city,layer}=construction();
  Object.assign(city.Districts[0],patch);
  const d=layer();
  assert(d.partial&&d.holy===0&&d.rows[1][1]===1);
 }
 const {g,layer,city}=construction();
 g.AllGodHexTiles[0].VisibleDistrictGuid=301;
 assert.equal(layer().holy,0);
 g.AllGodHexTiles[0].VisibleDistrictGuid=300;
 assert.equal(layer().holy,1);
 city.Districts.push({...city.Districts[0],DistrictGuid:302});
 assert(layer().partial&&layer().holy===0);
 city.Districts.pop();
 city.Districts[1].DistrictGuid=300;
 assert(layer().partial&&layer().rows.every(row=>row[1]===0));
 city.Districts[1].TileIndex=-1;
 assert(layer().partial&&layer().holy===0);
});

test('Only player metadata may omit the seed and the grid must match the recorded world',()=>{
 const {m,g,v,world,layer,p}=construction();
 assert(playerBound(m,v,p.Meta));
 delete p.Meta.WorldSeed;
 assert(playerBound(m,v,p.Meta)&&layer().holy===1);
 for(const patch of [{WorldSeed:9},{GameId:'elsewhere'},{LoadId:'elsewhere'},{Turn:3},{SandboxFrame:7},
    {WorldWidth:4},{WorldHeight:3},{WorldWrap:true},{NumberOfMajorEmpires:3},{IsAlive:false}]){
  const bad=construction();
  Object.assign(bad.p.Meta,patch);
  assert(!playerBound(m,v,bad.p.Meta));
  assert(bad.layer().partial&&bad.layer().holy===0&&bad.layer().changed===3);
  assert.equal(project(m,world,bad.g).details.pieces.length,0);
 }
 for(const patch of [{WorldSeed:null},{WorldSeed:9},{GameId:'elsewhere'},{LoadId:'elsewhere'},
    {WorldWidth:4},{WorldHeight:3},{WorldWrap:true},{NumberOfMajorEmpires:3},{Turn:1}]){
  const bad=construction();
  Object.assign(bad.v,patch);
  assert.throws(bad.layer);
 }
 g.AllGodHexTiles[2].TerritoryIndex=1;
 assert.throws(layer,/topology/);
 g.AllGodHexTiles[2].TerritoryIndex=0;
 g.AllGodHexTiles[0].Neighbors.pop();
 assert.throws(layer,/asymmetric/);
});

test('The current turn layer cannot run ahead of either view by a frame or a single clock tick',()=>{
 const {m,world,g,layer}=construction();
 const at=patch=>project(m,world,{...g,Overview:{...g.Overview,...patch}}).board;
 const board=at({}),probe={layer:layer()};
 const okay=groundView(probe,board,board);
 assert.equal(okay.status,'ready');
 assert(!Object.hasOwn(okay,'utc'));
 assert(!JSON.stringify(board).includes('2024-02'));
 assert.equal(utcKey('2024-02-28T15:30:40.0000003+00:00'),probe.layer.utc);
 for(const date of ['2024-02-30T12:00:00Z','2024-02-28T15:30:40','2024-02-28T16:30:40+01:00','0001-01-01T00:00:00Z'])
  assert.equal(utcKey(date),'');
 for(const patch of [{SandboxFrame:8},{Turn:1},{CapturedAtUtc:null},{CapturedAtUtc:'2024-02-28T15:30:40.0000002Z'}]){
  const old=at(patch);
  assert.deepEqual(groundView(probe,board,old),{status:'sync'});
  assert.deepEqual(groundView(probe,old,board),{status:'sync'});
 }
 assert.equal(groundView(probe,at({SandboxFrame:11}),board).status,'ready');
 assert.equal(groundView(probe,board,at({SandboxFrame:11})).status,'sync');
 assert.deepEqual(groundView({status:'unavailable'},board,board),{status:'unavailable'});
 assert(!mapCurrent(board,at({SandboxFrame:10}),0));
 assert(!mapCurrent(board,board,-1));
});

test('Army jump targets do not move a battlefield or expose contact names and order IDs',()=>{
 const {m,v,g}=sample(),map=atlas(m,g);
 const battle={IsFinished:false,AttackerEmpireIndex:0,DefenderEmpireIndex:1,
  BattleState:'Confirmation',BattleTileIndex:-1,AttackerMainArmyGuid:71,DefenderMainArmyGuid:72,
  BattleGuid:78901,CurrentRound:-1};
 g.AllActiveBattles.push(battle);
 const details=()=>project(m,map,g).details;
 const marker=()=>details().battles[0];
 const shown=marker();
 assert.deepEqual([shown.t,shown.aa,shown.da,shown.state,shown.round],[-1,0,-1,'Confirmation',null]);
 battle.BattleState='untrusted-phase';
 assert.equal(marker().state,null);
 assert(!JSON.stringify(marker()).includes('untrusted-phase'));
 assert(!JSON.stringify(marker()).includes('78901'));
 battle.BattleTileIndex=2;
 assert.equal(marker().t,2);
 battle.BattleColumn=0;
 assert.equal(marker().t,-1);
 const armies=g.MajorEmpireViews[0].Military.OwnArmies;
 armies.push({...armies[0]});
 assert.equal(marker().aa,-1);
 armies.pop();
 armies[0].OwnerEmpireIndex=1;
 assert.equal(marker().aa,-1);
 armies[0].OwnerEmpireIndex=0;
 g.MajorEmpireViews[0].Meta.SandboxFrame=3;
 assert.equal(marker().aa,-1);
 const old=details();
 v.SandboxFrame++;
 v.MajorEmpires[0].IsInBattle=false;
 const current=project(m,map,g).board;
 const stale=battleView(current,old);
 assert(!stale.battlesKnown&&stale.battles.length===0&&old.battles.length===1);
 current.roster[0].battle=true;
 assert.equal(battleView(current,old),old);
});

{
// Synthetic values only. Importing the browser helpers does not construct the UI.
const {test}=require('node:test');
const assert=require('node:assert/strict');
const {manifestData}=require('./survey.cjs');
const {project}=require('./observer.cjs');
const {battleLabel,runLabel,overviewLabels,orderLabels,siteLabel,isTap}=require('./arena.js');

const record={GameId:'example',LastLoadId:'example-load',WorldSeed:0,WorldWidth:4,WorldHeight:3,
 WorldWrap:false,NumberOfMajorEmpires:4,FirstRecordedTurn:1,LastRecordedTurn:2,ConfirmedGameEnd:false};
const m=manifestData(record);
function sample(state,round){
 const Overview={GameId:m.game,LoadId:m.load,WorldSeed:m.seed,WorldWidth:m.w,WorldHeight:m.h,
  WorldWrap:m.wrap,NumberOfMajorEmpires:4,Turn:1,SandboxFrame:9,
  MajorEmpires:[0,1,2,3].map(EmpireIndex=>({EmpireIndex,IsAlive:EmpireIndex===2,IsReady:true}))};
 const battle={BattleState:state,CurrentRound:round,IsFinished:false,BattleTileIndex:-1,
  AttackerEmpireIndex:2,DefenderEmpireIndex:1};
 return project(m,{regions:{}},{Overview,MajorEmpireViews:[],AllTerritories:[],AllActiveBattles:[battle]});
}

test('Battle phases are translated, including the first observed round and acknowledgements',()=>{
 const labels={Initialized:'准备战斗',Start:'战斗开始',Confirmation:'确认阶段',Deployment:'部署',
  DeploymentAcknowledge:'部署确认',Unstack:'展开部队',UnstackAcknowledge:'确认展开',
  Siege:'围城',SiegeContinued:'继续围城',WaitingSandboxTurnBegin:'等待下一回合',WaitingStrike:'等待打击',
  InstantResolve:'即时结算',DefenderEmpty:'守方空缺',DefenderRetreat:'守方撤退',AttackerRetreat:'攻方撤退',
  Result:'战果结算',ResultAcknowledge:'战果确认',WaitTurn:'等待回合'};
 for(const [key,text] of Object.entries(labels)){
  const row=sample(key,-1).details.battles[0];
  assert.equal(row.state,key);
  assert.equal(row.round,null);
  assert.equal(battleLabel(row),text);
 }
 for(const state of ['ContenderRound','ContenderRoundAcknowledge']){
  const label=state==='ContenderRound'?'作战阶段':'战斗轮次确认';
  for(const [round,suffix] of [[0,'轮次 0'],[2,'轮次 2'],[-1,'轮次待核'],[null,'轮次待核']]){
   assert.equal(battleLabel(sample(state,round).details.battles[0]),label+' · '+suffix);
  }
 }
});

test('The latest segment state is distinct from engine settlement and the transport',()=>{
 const board=sample('Confirmation',null).board;
 const expected={Running:'运行中',Paused:'已暂停',PausedProviderOutage:'模型服务待恢复',
  PausedForPlayerInput:'等待玩家操作',Failed:'运行失败',Interrupted:'已中断',Stopped:'已停止',Completed:'已完成'};
 for(const [state,text] of Object.entries(expected)){
  const report=manifestData({...record,Status:state});
  assert.equal(runLabel(report.runState),text);
  const page=overviewLabels(board,'live',report);
  assert.equal(page.connection,'实况');
  assert.match(page.notice,/等待引擎确认结算/);
  assert.doesNotMatch(page.notice,/对局已结束|最后存活/);
  if(state!=='Running'&&state!=='Completed')assert(page.notice.includes(text));
 }
 const frozen=overviewLabels(board,'last',{ended:true});
 assert.equal(frozen.phase,'结算待核');
 assert.equal(frozen.ready,'–');
 assert.doesNotMatch(frozen.notice,/最后存活/);
 const recorded=overviewLabels(board,'archive',{ended:true});
 assert.equal(recorded.phase,'录制画面');
 assert.doesNotMatch(recorded.notice,/最后存活/);
 const offline=overviewLabels(board,'offline',null);
 assert.equal(offline.connection,'录制快照');
 assert.match(offline.notice,/无法核对/);
 const final=overviewLabels({...board,end:true},'live',null);
 assert.match(final.notice,/最后存活的帝国为 E2/);
 assert.equal(final.ready,'–');
 board.roster[0].alive=null;
 const partial=overviewLabels({...board,end:true},'live',null);
 assert.equal(partial.alive,'–');
 assert.match(partial.notice,/对局已结束/);
 assert.match(partial.notice,/存活状态待核/);
 assert.doesNotMatch(partial.notice,/最后存活/);
});

test('Untrusted labels do not enter status projections or the displayed phase',()=>{
 for(const bad of ['unlisted-phase','<script>','constructor','__proto__',null,['Running']]){
  const report=manifestData({...record,Status:bad});
  assert.equal(report.runState,null);
  assert.equal(runLabel(bad),'状态待核');
  const marker=sample(bad,-1).details.battles[0];
  assert.equal(marker.state,null);
  assert.equal(battleLabel(marker),'阶段待核');
 }
});

test('Order counts stay separate, site categories avoid invented names and taps differ from drags',()=>{
 const report=manifestData({...record,AppliedOrders:2,VerifiedQueueMembers:3,PendingOrders:0,RejectedOrders:1});
 assert.deepEqual(orderLabels.map(([title,key])=>[title,report.totals[key]]),
  [['效果已核实',2],['已核队列明细',3],['待核指令',0],['被拒指令',1]]);
 assert.equal(m.totals.PendingOrders,null);
 assert.equal(siteLabel(2),'圣地');
 assert.equal(siteLabel(1),'城区或奇观');
 for(const k of [0,-1,'2',null])assert.equal(siteLabel(k),'');
 assert(isTap(0,0)&&isTap(-5,5)&&!isTap(6,0)&&!isTap(0,-6));
});
}
require('./atlas-state-check.cjs')({sample,pendingSample});
require('./atlas-window-check.cjs')({construction});
