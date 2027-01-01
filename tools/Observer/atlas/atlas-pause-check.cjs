'use strict';

// Synthetic manifest revisions and in-memory observations only.
const assert=require('node:assert/strict');
const {test}=require('node:test');
const {manifestData,latestCounters}=require('./survey.cjs');
const {project,source}=require('./observer.cjs');
const {overviewLabels,recordingLabel}=require('./arena.js');

module.exports=fixture=>{
 function session(bridge=1){
  const {world,Grid:g}=fixture(),v=g.Overview;
  const record={GameId:v.GameId,LastLoadId:v.LoadId,WorldSeed:v.WorldSeed,WorldWidth:v.WorldWidth,
   WorldHeight:v.WorldHeight,WorldWrap:v.WorldWrap,NumberOfMajorEmpires:4,FirstRecordedTurn:1,
   LastRecordedTurn:1,TotalTurnsCompleted:1,TotalLlmCalls:3,StandingsObservedTurn:2,StandingsObservedFrame:9,
   ConfirmedGameEnd:false,GameResult:null,Status:'Paused',CompletionReason:'RecordingSpaceLow',
   BoundaryPauseSha256:'A1'.repeat(32)};
  const m=manifestData(record),s={now:100000,record,v};
  const input={current:m,world,recorded:project(m,world,g),layerAt:()=>null,
   counters:latestCounters([],m,()=>manifestData(s.record))};
  const request=async(_,route)=>route.includes('/game/overview')?s.v:g;
  return Object.assign(s,source(input,bridge,request,()=>s.now));
 }
 const notice=(page,space)=>overviewLabels(page.board,page.source,page.summary,space).notice;
 const low=recordingLabel({at:1,tenths:140},1);
 const ample=recordingLabel({at:1,tenths:300},1);
 const cause=/第 1 回合已完成，因记录盘空间不足已暂停后续回合/;

 test('A confirmed boundary pause survives recovered capacity but clears on resume',async()=>{
  const s=session();
  assert.equal(s.getState(true).summary.spacePauseAfter,undefined);
  await s.warm();
  const page=s.getState(true);
  assert.equal(page.summary.spacePauseAfter,1);
  assert.equal(page.summary.runState,'Paused');
  assert.match(notice(page),cause);
  assert.match(notice(page,ample),cause);
  assert.doesNotMatch(notice(page,ample),/低于 25 GiB/);
  assert.match(notice(page,low),/已暂停后续回合.*低于 25 GiB/);
  assert.doesNotMatch(JSON.stringify(page.summary),/RecordingSpaceLow|pauseFrame|Sha256|A1A1A1A1|CompletionReason/);
  s.record.Status='Running';s.now+=3001;
  const resumed=s.getState(true);
  assert.equal(resumed.summary.runState,'Running');
  assert.equal(resumed.summary.spacePauseAfter,undefined);
  assert.doesNotMatch(notice(resumed,low),/已暂停/);
  assert.match(notice(resumed,low),/低于 25 GiB/);
 });

 test('A manual pause, low reading or malformed boundary alone never supplies the reason',async()=>{
  const s=session(),r=s.record;
  for(const patch of [
   {Status:'PausedForPlayerInput'},{Status:'PausedProviderOutage'},{Status:'Interrupted'},
   {CompletionReason:'manual'},{CompletionReason:'RecordingSpaceLow '},{CompletionReason:['RecordingSpaceLow']},
   {ConfirmedGameEnd:true},{ConfirmedGameEnd:null},{GameResult:{}},{TotalTurnsCompleted:0},
   {TotalTurnsCompleted:'1'},{StandingsObservedTurn:1},{StandingsObservedTurn:3},
   {StandingsObservedFrame:null},{StandingsObservedFrame:-1},{StandingsObservedFrame:1.1},
   {BoundaryPauseSha256:undefined},{BoundaryPauseSha256:'A'.repeat(63)},{BoundaryPauseSha256:'a'.repeat(64)},
   {BoundaryPauseSha256:'X'.repeat(64)},{BoundaryPauseSha256:[r.BoundaryPauseSha256]},
   {BoundaryPauseSha256:r.BoundaryPauseSha256+'\n'}
  ])assert.equal(manifestData({...r,...patch}).pauseFrame,null);
  assert.equal(manifestData({...r,StandingsObservedFrame:0}).pauseFrame,0);
  r.CompletionReason='manual';await s.warm();
  const page=s.getState(true);
  assert.match(notice(page,low),/已暂停.*低于 25 GiB/);
  assert.doesNotMatch(notice(page,low),cause);
  assert.doesNotMatch(JSON.stringify(page.summary),/manual/);
 });

 test('Only a current live overview at or beyond the verified boundary frame qualifies',async()=>{
  for(const key of ['archive','foreign','older','later','ahead','final','stale','unreadable']){
   const s=session(key==='archive'?0:1);
   if(key==='foreign')s.v.LoadId='another-load';
   if(key==='older')s.record.StandingsObservedFrame=10;
   if(key==='later')s.v.Turn=3;
   if(key==='ahead')s.record.StandingsObservedTurn=3;
   if(key==='final')s.v.EndGameStatus='EndGame';
   await s.warm();
   if(key==='stale'||key==='unreadable'){
    assert.equal(s.getState(true).summary.spacePauseAfter,1);
    if(key==='stale')s.now+=25001;
    else {s.now+=3001;s.record=null}
   }
   const page=s.getState(true);
   assert.equal(page.summary?.spacePauseAfter,undefined,key);
   assert.doesNotMatch(notice(page),cause,key);
  }
  const s=session();s.record.StandingsObservedFrame=8;await s.warm();
  const live=s.getState(true);
  assert.match(notice(live),cause);
  assert.doesNotMatch(notice({...live,source:'last'}),cause);
 });

 test('Prior segment pauses never carry over and the bound segment cannot change identity',()=>{
  const {record}=session();
  const prior=manifestData(record);
  const next={...record,LastLoadId:'second',Status:'Running',FirstRecordedTurn:2,LastRecordedTurn:3,
   StandingsObservedTurn:4,TotalTurnsCompleted:2,TotalLlmCalls:4};
  const counters=latestCounters([prior],manifestData(next),()=>manifestData(next));
  const current=counters();
  assert.deepEqual([current.segments,current.last,current.totals.TotalLlmCalls,current.pauseFrame],[2,3,7,null]);
  next.Status='Paused';
  assert.equal(counters().pauseFrame,9);
  next.LastLoadId=record.LastLoadId;
  assert.throws(counters,/changed manifest/);
 });
};
