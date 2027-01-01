'use strict';

// Use the existing in-memory bridge and independent server and browser clocks.
const assert=require('node:assert/strict');
const {test}=require('node:test');
const {firstMapPeek,pageAt,sharingText,tileNoteChanged}=require('./arena.js');

function page(){
 const seats=[0,1,2,3];
 const board={turn:3,frame:27,end:false,tileTotal:12,sameTileCounts:true,
  roster:seats.map(seat=>({seat,alive:true,explored:7,sight:0}))};
 return {source:'live',now:124000,beat:112000,received:100000,board,mapIssue:false,
  details:{turn:3,frame:27},summary:{ended:false},space:{at:123000,tenths:420},
  ground:{status:'ready',turn:3,frame:21,revision:2},
  sharing:{kind:'live',turn:3,frame:27,all:true,rows:seats.map(seat=>({seat,maps:seats,vision:seats}))}};
}
function withdrawn(d,source){
 assert.equal(d.source,source);
 assert.equal(d.details,null);
 assert.equal(d.sharing,null);
 assert.deepEqual(d.ground,{status:'waiting'});
 for(let s=0;s<4;s++)assert.equal(sharingText(d,s),'共享情况待核');
}
function scheduler(initial,peek){
 const state={current:initial,time:0,jobs:[]};
 state.check=firstMapPeek(()=>state.current,()=>true,peek,(run,ms)=>{
  assert.equal(ms,700);
  state.jobs.push(run);
 },()=>state.time);
 return state;
}

module.exports=viewer=>{
 test('A slow first basemap counts against both deadlines before the first draw',()=>{
  const d=page(),start=5000;
  d.beat=d.received;
  // The server sample was already 24 seconds old when /state was produced.
  assert.equal(pageAt(d,start,start+1000),d);
  withdrawn(pageAt(d,start,start+1001),'last');
  withdrawn(pageAt(d,start,start+31000),'last');
  withdrawn(pageAt(d,start,start-1),'last');
  assert.equal(d.source,'live');
  assert.equal(d.ground.status,'ready');
 });
 test('An expired grid withdraws both scopes even when the overview stays fresh',()=>{
  for(const kind of ['opening','live']){
   const d=page(),start=8000;
   d.sharing.kind=kind;
   const original=JSON.stringify(d);
   assert.match(sharingText(d,2),/四席共享地图和视野/);
   assert.equal(pageAt(d,start,start+1000),d);
   const partial=pageAt(d,start,start+1001);
   withdrawn(partial,'live');
   assert.equal(partial.board,d.board);
   assert.equal(partial.board.roster[2].sight,0);
   assert.equal(partial.board.roster[2].explored,7);
   assert(tileNoteChanged(d,partial));
   assert.equal(pageAt(partial,start,start+13000),partial);
   withdrawn(pageAt(partial,start,start+13001),'last');
   assert.equal(JSON.stringify(d),original);
   assert.equal(sharingText({...d,details:null},2),'共享情况待核');
  }
 });
 test('Live sharing requires the displayed map while older opening scopes retain their clock',()=>{
  const d=page();
  for(const details of [null,{turn:2,frame:27},{turn:3,frame:26},{turn:3,frame:28},{turn:3}]){
   assert.equal(sharingText({...d,details},0),'共享情况待核');
  }
  const earlier={...d,details:{turn:3,frame:26},sharing:{...d.sharing,kind:'opening',frame:21,all:false}};
  assert.match(sharingText(earlier,0),/^开局 T3 F21 · 地图与视野共享范围/);
  assert.equal(sharingText({...earlier,details:{turn:3,frame:20}},0),'共享情况待核');
 });
 test('Waiting for a first live overview does not spend or loop the cache-only peek',async()=>{
  const s=viewer(),waiting=s.getState(true);
  assert.equal(waiting.source,'waiting');
  assert.ok(waiting.details);
  let reads=0,answer;
  const p=scheduler(waiting,()=>{reads++;answer=s.getState(true)});
  for(let i=0;i<5;i++){p.current=s.getState(true);p.check()}
  assert.equal(p.jobs.length,0);
  assert.deepEqual(s.requests,[]);
  await s.warm();
  const live=s.getState(true);
  p.current={...live,details:null};
  p.check();p.check();
  assert.equal(p.jobs.length,1);
  p.time=700;p.jobs[0]();
  assert.equal(reads,1);
  assert.equal(answer.details.frame,live.board.frame);
  p.current={...live,details:null};p.check();
  assert.equal(p.jobs.length,1);
  assert.deepEqual(s.requests,['view','map']);
 });
 test('An idle tab can peek once after 30 seconds without starting another capture',async()=>{
  const s=viewer();
  await s.warm();
  s.now+=31000;
  const stale=s.getState(true);
  assert.equal(stale.source,'last');
  assert.equal(stale.details,null);
  let seen;
  const p=scheduler(stale,()=>{seen=s.getState(true)});
  p.check();
  assert.equal(p.jobs.length,1);
  await s.warm();
  p.time=700;p.jobs[0]();
  assert.equal(seen.source,'live');
  assert.ok(seen.details);
  p.current=stale;p.check();
  assert.equal(p.jobs.length,1);
  assert.deepEqual(s.requests,['view','map','view','map']);
 });
 test('A missed optional peek preserves a fresh overview without renewing its age',()=>{
  const first={...page(),details:null,ground:{status:'waiting'},sharing:null};
  const timeout={failed:true,peek:true},start=500;
  const keep=pageAt(first,start,start+1900,timeout);
  assert.equal(keep,first);
  assert.equal(keep.summary.ended,false);
  assert.equal(keep.space.tenths,420);
  assert.equal(pageAt(keep,start,start+13000,timeout),keep);
  withdrawn(pageAt(keep,start,start+13001,timeout),'last');
  const lost=pageAt(page(),start,start+1,{failed:true,peek:false});
  withdrawn(lost,'last');
  assert.equal(lost.summary,null);assert.equal(lost.space,null);
 });
 test('An already populated first live response never arms a later peek',()=>{
  const p=scheduler(page(),()=>assert.fail('unexpected peek'));
  p.check();p.current={...page(),details:null};p.check();
  assert.equal(p.jobs.length,0);
 });
 test('A frozen final map and recording-only pages keep their original observation',async()=>{
  const s=viewer();
  s.view.EndGameStatus=s.map.Overview.EndGameStatus='EndGame';
  await s.warm();
  const end=s.getState(true),archive=viewer(0).getState(true);
  assert.equal(end.board.end,true);
  assert.equal(archive.source,'archive');
  for(const d of [end,archive]){
   assert.ok(d.details);
   assert.equal(pageAt(d,10,90010),d);
   const lost=pageAt(d,10,90011,{failed:true,peek:false});
   assert.equal(lost.board,d.board);assert.equal(lost.details,d.details);
   assert.equal(lost.ground,d.ground);assert.equal(lost.source,d.source);
  }
 });
};
