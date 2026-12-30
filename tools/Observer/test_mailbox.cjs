/* Synthetic DOM and delayed responses only. Run with node tools/Observer/test_mailbox.cjs. */
'use strict';
const fs = require('node:fs'), vm = require('node:vm'), path = require('node:path');
const source = fs.readFileSync(path.join(process.argv[2] || path.resolve(__dirname,'../..'),
  'src/HumankindArena.WebDashboard/wwwroot/app.js'), 'utf8');
const block = (start,end) => {
  const i=source.indexOf(start), j=source.indexOf(end,i);
  if(i<0||j<=i) throw Error('Missing dashboard function');
  return source.slice(i,j);
};
let failures=[], checks=0;
const verify=(ok,tag)=> {checks++; if(!ok) failures.push(tag);};
const List={
  html:'',buttons:[],cards:[],
  set innerHTML(value){this.html=value;this.buttons=[];this.cards=[];},
  replaceChildren(){this.innerHTML='';},
  insertAdjacentHTML(_,html){this.html=html+this.html;},
  querySelectorAll(selector) {
    if(selector==='[data-didx]')return this.cards=Array.from(this.html.matchAll(/data-didx="(\d+)"/g),r=>({dataset:{didx:r[1]}}));
    if(selector==='[data-mail-step]')return this.buttons=Array.from(this.html.matchAll(/data-mail-step="(-?\d+)"/g),r=>({dataset:{mailStep:r[1]}}));
    return [];
  }
};
const title={}, runSelect={};
const document={getElementById(key){return {diplomacyList:List,diploTelegramTitle:title,runSelect}[key];}};
const state={runId:'a',telegrams:[],dashboard:null,loadedTelegramCount:-1,telegramsFetching:null,
  telegramKey:'',telegramPageKey:'',telegramPage:0,selectedDiploPair:'',diploEmpFilter:'all',
  dynamicEmpires:new Map(),outpostPatterns:new Map(),cam:{},dockOpen:false,
  analytics:null,feedbacks:[],turnHistory:[],syncInFlight:false};
const deferred=[];
const env={state,document,fetch:url=>new Promise(resolve=>deferred.push({url,resolve})),
  empStyle:i=>({short:'<b>'+i+'</b>',color:'#777'}),esc:v=>String(v??'').replaceAll('<','&lt;').replaceAll('>','&gt;'),
  formatInlineHighlights:v=>v,getActiveSettlements:()=>[],markMapDirty(){},exitReplayMode(){},syncTelemetry(){}};
vm.createContext(env);
let code=block(source.includes('function telegramScopeKey')?'function telegramScopeKey':'async function fetchTelegramsIfNeeded','async function fetchFeedbacksIfNeeded')+
     block('function patchDiplomacyPane','function patchAuditPane')+
     block("document.getElementById('runSelect').onchange","document.querySelectorAll('#chartMetricBtns");
vm.runInContext(code,env);
const scope=(runId='a',loadId='load')=>({runId,gameId:'game',loadId,seats:4});
const row=(i,opts={})=>({telegramId:String(i),turn:4,senderEmpireIndex:0,
   recipientEmpireIndex:1,isPublicBroadcast:false,message:'synthetic',...opts});
function dash(s=scope(),count=1){state.dashboard={runId:s.runId,telegramScope:s,kpis:{totalTelegrams:count}};}
function response(s,values){return {runId:s.runId,telegramScope:s,totalCount:values.length,telegrams:values};}
async function get(data,force=true){
  const wait=env.fetchTelegramsIfNeeded(force);
  deferred.shift()?.resolve({ok:true,json:async()=>data});
  await wait;
}
function view(){env.patchDiplomacyPane();return List.html;}
async function main(){
  dash();await get(response(scope(),[row(9223372036854775807n)]));
  verify(view().includes('9223372036854775807'),'preserve-64-bit');
  verify(!view().includes('<b>0</b>'),'escaped-empire-name');
  verify(state.telegrams.length===1,'verified');
  for(const data of [
    {runId:'a',totalCount:1,telegrams:[row(1)]},response(scope('other'),[row(1)]),
    response(scope('a','old'),[row(1)]),response({...scope(),gameId:'else'},[row(1)]),
    response({...scope(),seats:3},[row(1)]),response({...scope(),seats:null},[row(1)]),
    response({...scope(),gameId:' '},[row(1)]),response({...scope(),loadId:null},[row(1)]),
    {...response(scope(),[row(1)]),totalCount:0},
    response(scope(),[row(1),row(2)]),response(scope(),[row(2),row(2)]),
    response(scope(),[row(2),row(1,{turn:5})]),
    ...[0,'001',-1,'1.0','a','x/y','9223372036854775808','12345678901234567890'].map(x=>response(scope(),[row(x)])),
    ...[{recipientEmpireIndex:-1},{recipientEmpireIndex:0},{senderEmpireIndex:2.1},{senderEmpireIndex:-1},
      {senderEmpireIndex:null},{recipientEmpireIndex:4},{isPublicBroadcast:1},{isPublicBroadcast:true},
      {telegramId:9007199254740993},{message:null},{message:' '},{turn:null},{turn:-1}].map(v=>response(scope(),[row(1,v)]))
  ]) {
    await get(data);verify(!view().includes('synthetic')&&state.telegrams.length===0,'malformed-or-crossed');
  }
  await get(response(scope(),[row(4,{recipientEmpireIndex:-1,isPublicBroadcast:true})]));
  verify(view().includes('Public announcement'),'public');
  dash(scope('a','new'));
  state.dashboard.telegrams=[row(89)];
  verify(!view().includes('synthetic'),'no-inline-or-same-count-fallback');
  await get(response(scope('a','new'),[row(39)]),false);
  verify(view().includes('#39'),'reload-same-count');
  const old=env.fetchTelegramsIfNeeded(true);
  const prior=deferred.shift();
  runSelect.onchange({target:{value:'b'}});
  verify(!List.html.includes('synthetic'),'clear-old-DOM');
  dash(scope('b'));
  await get(response(scope('b'),[row(8)]));
  prior.resolve({ok:true,json:async()=>response(scope('a','new'),[row(6)])});
  await old;
  verify(view().includes('#8')&&!view().includes('#6'),'late-response');
  const letters=Array.from({length:95},(_,i)=>row(95-i));
  await get(response(scope('b'),letters));
  verify(view().includes('#95')&&List.cards.length===40&&List.buttons.length===2,'first-page');
  List.buttons[1]?.onclick();verify(List.html.includes('#55')&&List.cards.length===40,'second-page');
  List.buttons[1]?.onclick();verify(List.html.includes('#1<')&&List.cards.length===15,'last-page');
  List.buttons[0]?.onclick();verify(List.html.includes('#55')&&List.cards.length===40,'previous-page');
  state.diploEmpFilter='1';
  verify(view().includes('#95'),'filter-resets-page');
  state.selectedDiploPair='0-3';verify(!view().includes('synthetic'),'pair-filter');
  state.selectedDiploPair='';
  dash({...scope('b'),loadId:''});
  const pending=env.fetchTelegramsIfNeeded(true);
  const unexpected=deferred.shift();
  if(unexpected)unexpected.resolve({ok:true,json:async()=>response(scope('b'),[row(2)])});
  await pending;
  verify(!unexpected&&!view().includes('synthetic'),'missing-identity-never-fetched');
  console.log(JSON.stringify({checks,passed:checks-failures.length,failed:failures.length,categories:[...new Set(failures)]}));
  if(failures.length)process.exitCode=1;
}
main().catch(e=>{console.error(e.name);process.exitCode=1;});
