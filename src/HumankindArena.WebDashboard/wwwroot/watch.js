"use strict";
(()=>{
const $=id=>document.getElementById(id);
const paths={
    refresh:"M20 4v6h-6M20 10a8 8 0 1 0-.6 6",
    help:"M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0M9 9a3 3 0 0 1 6 0c0 2-3 2-3 5m0 3h.02",
    chart:"M3 3v18h18M8 16V9m5 7V5m5 11v-5",
    layers:"m2 7 10-5 10 5-10 5Zm0 5 10 5 10-5M2 17l10 5 10-5",
    battle:"M4 3l4 1 11 13-2 2L4 7ZM14 20l6-6m-2 4 3 3M14.5 8 18 4l3-1-1 4-4 4M9 14l-4 4m-2-4 7 7m-4-3-3 3",
    fit:"M3 9V3h6m6 0h6v6m0 6v6h-6M9 21H3v-6M16 12a4 4 0 1 1-8 0 4 4 0 1 1 8 0",
    expand:"M3 9V3h6m6 0h6v6m0 6v6h-6M9 21H3v-6M3 3l6 6M21 3l-6 6m6 12-6-6M3 21l6-6",
    close:"m5 5 14 14M19 5 5 19",plus:"M5 12h14M12 5v14",minus:"M5 12h14",
    flag:"M5 22V3m0 1c5-5 9 5 15 0v11c-5 5-11-5-15 0",
    activity:"M2 13h5l3-9 4 16 3-9 2 2h3",
    prev:"M5 5v14M19 5 9 12l10 7Z",next:"M19 5v14M5 5l10 7-10 7Z",
    play:"M6 4v16l13-8Z",pause:"M6 5h4v14H6ZM14 5h4v14h-4Z",
    eye:"M2 12q10-16 20 0-10 16-20 0ZM15 12a3 3 0 1 1-6 0 3 3 0 1 1 6 0",
    pin:"M12 22S4 15 4 9a8 8 0 1 1 16 0c0 6-8 13-8 13ZM15 9a3 3 0 1 1-6 0 3 3 0 1 1 6 0",
    target:"M4 12a8 8 0 1 1 16 0 8 8 0 1 1-16 0M2 12h4m6-10v4m10 6h-4m-6 10v-4m0-6h.01"
};
function icon(key){
    const el=document.createElementNS("http://www.w3.org/2000/svg","svg");
    const path=document.createElementNS(el.namespaceURI,"path");
    path.setAttribute("d",paths[key]);
    for(const [k,v] of Object.entries({class:"sym",viewBox:"0 0 24 24",fill:["play","pause"].includes(key)?"currentColor":"none",
        "aria-hidden":"true",stroke:"currentColor","stroke-linecap":"round","stroke-linejoin":"round","stroke-width":"1.7"}))el.setAttribute(k,v);
    el.append(path);return el;
}
document.querySelectorAll("[data-icon]").forEach(n=>n.prepend(icon(n.dataset.icon)));
function el(tag,text,klass){
    const e=document.createElement(tag);
    if(klass)e.className=klass;
    if(text!=null)e.textContent=text;
    return e;
}
const span=(s,cl)=>el("span",s,cl),small=(s,cl)=>el("small",s,cl),bold=(s,cl)=>el("strong",s,cl);
function div(cls,...parts){
    const e=el("div",null,cls);e.append(...parts);return e;
}
function button(txt,fn,cls,mark){
    const b=el("button",txt,cls);
    if(mark)b.prepend(icon(mark));
    b.addEventListener("click",fn);return b;
}
function tooltip(e,title){e.title=title;return e;}
function show(id,yes){$(id).hidden=!yes;}
function txt(id,text){$(id).textContent=text;}
function listen(id,fn,ev="click"){$(id).addEventListener(ev,fn);}
function pressed(el,on){el.setAttribute("aria-pressed",String(on));}
function options(s,opts){s.replaceChildren(...opts.map(([k,v])=>new Option(v,k)));}
const validScope=s=>typeof s==="string"&&/^(god|e[0-9])$/.test(s);
const count=x=>Number.isFinite(x)?x.toLocaleString("zh-CN",{maximumFractionDigits:1}):"—";
const exact=x=>Number.isFinite(x)?x.toLocaleString("zh-CN",{maximumFractionDigits:12}):"未记录";
const perc=x=>Number.isFinite(x)?count(x*100)+"%":"—";
const signed=x=>Number.isFinite(x)&&x>0?"+"+count(x):count(x);
const human=(dict,word)=>Object.hasOwn(dict,word)?dict[word]:String(word||"").replace(/([a-z])([A-Z])/g,"$1 $2").replaceAll("_"," ");

const cname={
    DefaultTribe:"部落",Phoenicia:"腓尼基",ZhouChina:"周",MycenaeanCivilization:"迈锡尼",Assyria:"亚述",AksumiteEmpire:"阿克苏姆",
    Carthage:"迦太基",Goths:"哥特",Huns:"匈人",AztecEmpire:"阿兹特克",FrankishKingdom:"法兰克",Mississippi:"密西西比",
    MongolEmpire:"蒙古",CaribbeanPirates:"加勒比海盗",OttomanEmpire:"奥斯曼",PolishKingdom:"波兰",VenetianRepublic:"威尼斯",
    AfsharidPersia:"阿夫沙尔波斯",Germany:"德国",Siam:"暹罗",ZuluKingdom:"祖鲁",Brazil:"巴西",India:"印度",Turkey:"土耳其",USSR:"苏联",USA:"美国"
};
const rname={Horses:"马",Copper:"铜",Iron:"铁",Saltpetre:"硝石",Coal:"煤",Oil:"石油",Aluminium:"铝",Uranium:"铀",Salt:"盐",Sage:"鼠尾草",Coffee:"咖啡",Tea:"茶",Saffron:"藏红花",Dye:"染料",Ebony:"乌木",Marble:"大理石",Obsidian:"黑曜石",Silk:"丝绸",Incense:"香",Porcelain:"瓷器",Pearls:"珍珠",Gold:"黄金",Gemstone:"宝石",Ambergris:"龙涎香",Papyrus:"纸莎草",Lead:"铅",Mercury:"汞",Silver:"白银",Weapons:"武器",Pharmaceuticals:"药品","Salted Beef":"咸牛肉",Paper:"纸"};

Object.assign(cname,{
    AncientGreece:"古希腊",Babylon:"巴比伦",EgyptianKingdom:"古埃及",HarappanCivilization:"哈拉帕",KhmerEmpire:"高棉",
    MauryaEmpire:"孔雀王朝",MayaCivilization:"玛雅",MedievalEngland:"英格兰",MughalEmpire:"莫卧儿",OlmecCivilization:"奥尔梅克",
    Persia:"波斯",UmayyadCaliphate:"倭马亚",Holland:"荷兰",RomanEmpire:"罗马",China:"中国",Japan:"日本",France:"法国",
    GreatBritain:"英国",BritishEmpire:"大英帝国",RussianEmpire:"俄罗斯",Mexico:"墨西哥",Australia:"澳大利亚",Sweden:"瑞典",
    Joseon:"朝鲜",ByzantineEmpire:"拜占庭",Norsemen:"诺斯",ChinaMing:"明",Celts:"凯尔特",AncientRome:"古罗马",
    AchaemenidPersia:"阿契美尼德波斯",CelticTribes:"凯尔特",YamatoJapan:"大和",CarthaginianEmpire:"迦太基"
});
const words={
    ActiveBattle:"战斗待处理",SurrenderTerms:"投降条款",NarrativeEvent:"叙事事件",PendingEvent:"待处理事件",
    TechnologyResearch:"选择科技",EraEvolution:"时代演进",CityConstruction:"城市建造",DiplomaticDemand:"外交要求",
    ActiveSiege:"围城",Siege:"围城",SiegeContinued:"继续围城 · 等待回合推进",Observed:"可见交战",
    Initialized:"战斗初始化",Start:"战斗开始",Unstack:"展开部队",UnstackAcknowledge:"确认展开",
    DeploymentAcknowledge:"确认部署",WaitingSandboxTurnBegin:"等待下一回合",WaitingStrike:"等待打击",
    InstantResolve:"即时结算",DefenderEmpty:"守方无部队",DefenderRetreat:"守方撤退",AttackerRetreat:"攻方撤退",
    Result:"战果",ResultAcknowledge:"确认战果",Cancelled:"已取消",ContenderRound:"交战中",ContenderRoundAcknowledge:"战斗确认",
    Deployment:"部署",Confirmation:"等待确认",Finished:"战斗结束",Ocean:"深海",CoastalWater:"近海",Lake:"湖泊",
    Forest:"森林",WoodLand:"林地",Prairie:"草原",DryGrass:"干草原",Sterile:"荒地",Mountain:"山地",StoneField:"石地",
    RockyField:"砾石地",CityTerrain:"城区",CityCenter:"城市中心",AdministrativeCenter:"行政中心",Industry:"工业区",
    Food:"农业区",Money:"商业区",Science:"研究区",Military:"驻军区",Airfield:"机场",Harbour:"港口",Luxury:"奢侈品区",
    PublicOrder:"公共秩序区",HolySite:"圣地",Spies:"间谍",Janissaries:"禁卫军",Halberdiers:"戟兵",Knights:"骑士",
    MississippiHeadHunters:"猎首者",Draftees:"征召兵",MainBattleTanks:"坦克",ArmouredPersonnelCarriers:"装甲车",
    Riflemen:"步兵",Commandos:"突击队",SiegeHowitzers:"攻城炮",Militia:"民兵",Archers:"弓手",Swordsmen:"剑士",
    city_queue:"安排城市生产",move_army:"移动军队",end_turn:"结束回合",inspect_definition:"查阅条目",
    siege_command:"围城指令",battle_command:"战场指令",develop_deposit:"开发资源",surrender_terms:"投降条款",
    BattleAftermath:"战斗结束",BattleLost:"战败",BattleWon:"战胜",CityOwnerChanged:"城市易主",
    ResourceTraded:"发生资源交易",DemandCreated:"提出要求",DemandsReceived:"收到要求",
    attach_outpost:"附属前哨站",army_transfer:"转移部队",adopt_religion:"接受宗教",repeal_civic:"废除市政",research_queue:"安排研究",city_buyout:"购买生产项目",diplomacy:"处理外交",
    battle_preview:"预览交战",city_workers:"调配市民",resolve_event:"处理事件",army_upkeep:"整编军队",trade_buy:"购买资源",
    use_affinity:"使用文化特性",send_message:"发送消息",attack:"发起进攻",found_outpost:"建立前哨站",grievance:"处理不满",
    air_command:"空军指令",auto_explore:"自动探索",city_admin:"城市管理",enact_civic:"制定市政",upgrade_outpost:"升级前哨站",
    advance_era:"演进时代",end_battle_round:"结束战斗轮",view_report:"查看报告",send_diplomatic_message:"发送外交消息",
    ReligiousConversionStarted:"宗教转化开始",ReligiousConversionEnded:"宗教转化结束",DiplomaticReaction:"外交回应",
    DiplomaticStateChanged:"外交关系变化",OpponentBadgeUpdated:"对手徽章变化",WarDeclared:"宣战",PopulationGain:"人口增长",
    StatusCategoryCanceled:"状态结束",TechnologyCompleted:"完成研究",YourMoraleLow:"己方士气低落",
    WarDeclaredBetweenThirdParties:"其他势力间爆发战争",AllianceEndedBetweenThirdParties:"其他势力结束同盟",
    PopulationLossStarvation:"饥荒导致人口减少",OpponentMoraleLow:"对手士气低落",WarAllOutWarStarted:"全面战争开始",
    EraStarUnlocked:"获得时代星",CuriosityCollected:"收集奇珍",GrievanceAvailable:"出现外交不满",StealthActivity:"隐蔽活动",
    ArmyNewlyLostAtSea:"部队迷失海上",CompetitiveDeedLocked:"竞争事迹已锁定",CulturalOsmosisEventTriggered:"文化渗透事件",
    NeolithicObjectives:"新石器时代目标",ArtificialWonderCompletedByYou:"建成奇观",PollutionTerritoryIncreased:"领土污染增加",
    claim_wonder:"宣称奇观",rename_entity:"修改名称",change_unit_spawn_position:"调整出生点",
    detach_territory:"剥离领土",pick_tenet:"选择教义",army_cursor_order:"军队地块指令",
    army_action:"军队行动",agent_action:"特工行动",acknowledge_report:"确认战报",
    minor_action:"城邦事务",map_ping:"地图标记",consulate_action:"领事馆行动",
    congress_action:"国际议会",culture_transition:"文化过渡"
};
const opsLabel={StealingTerritory:"兼并领土",Ransacking:"劫掠",CuttingForest:"砍伐森林",
    StealingTrade:"窃取贸易",Infiltrating:"渗透中",Infiltrated:"渗透完成"};
const operationText=a=>human(opsLabel,a.operation)+(a.turns!=null?" · 剩 "+a.turns+" 回合":"");
const era=["新石器","远古","古典","中世纪","近代早期","工业","当代"];
const terrain=z=>human(words,z.type)||"未知地形";
const unit=v=>human(words,v?.split("_").at(-1))||"单位";
const baseColors=["#547af1","#f8a850","#cc4996","#b9d954","#53ccbf","#ad92f3","#e96e57","#d1b792","#b4e6ec","#a98874"];
const query=new URLSearchParams(location.search);
const offline=(()=>{
    const holder=$("recording"),raw=holder.textContent.trim();
    holder.remove();
    return raw?JSON.parse(raw):null;
})();
let tileAnchor=null;
if(offline){show("research",!!offline.resultsFile);show("sync",false);}
const state={match:null,matches:[],points:[],idx:-1,scope:validScope(query.get("scope"))?query.get("scope"):"god",
    frame:null,busy:false,pane:"status",playing:false,speed:1,seq:0,req:null,poll:null,playTimer:null,focusIndex:0};
const panel=$("panel"),earth=$("earth");
const liveTrack={frames:[],paused:false,lastSync:""};
function clearLive(){
    liveTrack.frames=[];liveTrack.paused=false;liveTrack.lastSync="";
}
function nowPoint(match){
    return {key:"now",turn:match.last,frame:null,god:true,seats:Array.from({length:match.count},(_,i)=>i)};
}
function rememberLive(v){
    const list=liveTrack.frames,prev=list.at(-1);
    if(prev&&prev.scope!==v.scope)throw new Error("changed viewer");
    if(prev&&(prev.turn>v.turn||prev.turn===v.turn&&prev.frame>v.frame))throw new Error("stale frame");
    // A held world can keep its frame number while models make progress.
    // Retain meaningful session transitions without accumulating a timer tick.
    const revision=f=>JSON.stringify([f.runtime?.stage,f.runtime?.target,f.nativeTurnLimit,f.podium,f.lateGame,
        f.runtime?.players.map(p=>[p.seat,modelId(p.model),p.stage,p.reply,p.phase,p.round,p.verified]),f.activity]);
    if(prev&&prev.turn===v.turn&&prev.frame===v.frame&&revision(prev)===revision(v))list.pop();
    list.push(v);
    // Bound memory also for large worlds. This buffer is discarded on source or
    // perspective changes. Nothing is written into storage or a model timeline.
    while(list.length>60||list.length>1&&list.reduce((n,f)=>n+f.tiles.length,0)>200000)list.shift();
    const p=nowPoint(state.match);
    state.points=list.map(f=>({...p,turn:f.turn,frame:f.frame}));
    // Rolling history can evict its first sample without changing the last index.
    state.idx=list.length-1;
    if(prev&&state.frame===prev)state.lastIndex=state.idx-1;
    liveTrack.lastSync=new Date().toLocaleTimeString("zh-CN",{hour12:false});
}
function seekLive(k){
    const v=liveTrack.frames[k];
    if(!v||v.scope!==state.scope)return;
    cancel();liveTrack.paused=true;state.idx=k;state.playing=false;
    display(v,false);header();
}
function follow(){
    if(!state.match?.live)return;
    liveTrack.paused=false;header();
    loadFrame(Math.max(0,state.points.length-1));
}
// These are configured model IDs, not provider names or a history of API calls.
function modelId(value){
    return typeof value==="string"&&/^[A-Za-z0-9][A-Za-z0-9_.:+/-]{0,57}$/.test(value)&&
        !/sk-|:\/\//i.test(value)?value:"";
}
function registered(m,scope,frame){
    if(!m||!validScope(scope))return [];
    const allowed=i=>Number.isInteger(i)&&i>=0&&i<m.count&&(scope==="god"||i===+scope[1]);
    if(m.live){
        // A frame can outlive its original catalog, including during a provider change.
        const r=frame?.scope===scope?frame.runtime:null;
        return ["Playing","Paused"].includes(r?.stage)&&Array.isArray(r.players)?
            r.players.filter(p=>allowed(p?.seat)):[];
    }
    if(!Array.isArray(m.players))return [];
    // WatchMatch.Models is indexed by empire, never by position in Players.
    const indexed=Array.isArray(m.models)&&m.models.length===m.count;
    return [...new Set(m.players.filter(allowed))].map(seat=>({seat,model:indexed?m.models[seat]:""}));
}
function pilot(i){
    if(state.frame?.scope!==state.scope)return;
    return registered(state.match,state.scope,state.frame).find(p=>p.seat===i);
}
function model(i){
    const p=pilot(i);
    return p?modelId(p.model)||"LLM（模型未记录）":"";
}
const isGod=()=>state.scope==="god",viewer=()=>isGod()?-1:+state.scope[1];
const seat=i=>state.frame?.seats.find(p=>p.id===i);
function color(i){
    const s=seat(i);
    if(i>=state.match?.count)return "#8fc4be";
    return /^[\da-f]{6}$/i.test(s?.color||"")?"#"+s.color:baseColors[i]||"#c3cacc";
}
function team(e,i){e.style.setProperty("--team",color(i));return e;}
function cultureLabel(raw){
    const key=raw?.replace(/^Civilization_Era\d+_/,"");
    return key&&Object.hasOwn(cname,key)?cname[key]:human({},key)||"待核对";
}
function nextChoice(s){
    if(s?.nextCulture==null)return "";
    const target=s.culture===s.nextCulture?"延续现有文化":cultureLabel(s.nextCulture);
    return (s.confirmed===true?"已确认 · ":s.confirmed===false?"预选 · ":"已选择 · ")+target;
}
function name(i){
    if(i==null||i<0)return "未知";
    if(i>=state.match?.count){
        const people=state.frame?.peoples?.find(p=>p.id===i);
        if(people?.name?.match(/^Rebels from/i))return "叛军";
        return people?.name||"独立势力";
    }
    const s=seat(i),key=s?.culture?.replace(/^Civilization_Era\d+_/,"");
    return key&&Object.hasOwn(cname,key)?cname[key]:s?.name||human({},key)||"E"+i;
}
const dot=i=>team(span("","dot"),i);
const coord=at=>Number.isInteger(at)&&at>=0&&state.frame?[at%state.frame.width,Math.floor(at/state.frame.width)].join(", "):"—";
const title=(text,note="")=>div("side-head",el("h3",text),small(note));
const side=i=>div("color-key",dot(i),span(name(i)));
function feature(x){
    const known=state.frame.resources.find(t=>(t.deposit===x||t.name===x)&&x);
    if(known)return human(rname,known.label)||known.name;
    return human(words,x?.replace(/^Extension_Base_/,""));
}


function describe(z){
    if(!z)return "";
    if(z.sight)return "战场接触";
    if(z.fog)return terrain(z)+" · 已探索";
    return z.city?.name||feature(z.district)||feature(z.deposit)||terrain(z);
}
function pin(z){
    const box=$("tileFacts");
    box.replaceChildren();
    show("inspector",!!z);
    if(!z)return;
    const row=(label,v)=>box.append(div("line",span(label,"muted"),span(v)));
    box.append(el("h3",describe(z)));
    row("坐标",coord(z.id));
    if(!z.sight)row("地形",terrain(z)+(z.river?" · 河流":"")+"  /  海拔 "+(z.elev??"未记录"));
    if(z.fog)row("视野","当前不可见");
    if(z.seat>=0&&!z.fog)box.append(div("line",span("领土","muted"),side(z.seat)));
    if(z.city?.occupied){
        row("城市状态","占领中");
        if(z.city.original!=null)row("原属",name(z.city.original));
        if(z.city.production!=null)row("生产",z.city.production?"可用":"当前不可用");
    }else if(z.city?.besieged)row("城市状态","围城中");
    if(z.city?.people!=null)row("城市人口",count(z.city.people));
    for(const p of state.frame.projects||[])if(p.at===z.id)row(p.kind==="city"?"正在生产":"联合项目",p.name);
    if(z.district)row("城区",feature(z.district));
    if(z.deposit)row("资源",feature(z.deposit));
    for(const a of z.forces){
        if(a.operation)row("正在执行",operationText(a));
        row(name(a.seat)+(a.kind==="air"?" · 空军":" · 军队"),(a.count==null?"":count(a.count)+" 单位  ")+(a.strength==null?"":"战力 "+exact(a.strength)));
    }
    for(const u of z.units||[])row(u.sightOnly?"战场视野":"参战单位",name(u.seat)+" · "+unit(u.unit)+"  "+perc(u.health));
    if(z.wall)row("工事耐久",perc(z.wall.health));
    if(z.point)row("占领点",z.point.holder<0?"中立":name(z.point.holder));
    if(z.arena&&!z.point)row("战场","处于可见交战区域");
    if(z.battle)box.append(button("查看交战",()=>battleAt(state.frame.battles.indexOf(z.battle)),"jump","target"));
}
function hover(z,x,y){
    const box=$("tip");
    if(!z){show("tip",false);box.replaceChildren();return;}
    const info=[z.units?.length>1?"参战单位 "+z.units.length:z.unit&&unit(z.unit.unit)+" "+perc(z.unit.health),describe(z),z.seat>=0&&name(z.seat),coord(z.id)];
    box.textContent=info.filter(Boolean).join(" · ");show("tip",true);
    box.style.left=Math.max(5,Math.min(earth.clientWidth-box.offsetWidth-6,x+12))+"px";
    box.style.top=Math.max(5,Math.min(earth.clientHeight-box.offsetHeight-6,y+17))+"px";
}
const atlas=new window.WatchAtlas(earth,{tip:hover,pick:pin,color,unit});
const tally=(e,label,val,cls="")=>e.append(div("value",small(label),tooltip(span(count(val),cls),exact(val))));
function meter(i,value,total){
    const fill=team(el("i"),i);
    fill.style.width=(Number.isFinite(value)&&total>0?Math.max(0,Math.min(100,value*100/total)):0)+"%";
    return div("meters",fill);
}
function locate(at){
    if(!atlas.index.has(at))return;
    atlas.focus(at);atlas.pick(at);
}
const stages={Native:"原生 AI 推进",Setup:"正在执行场景操作",Held:"交接点已暂停",Playing:"模型回合",
    Result:"结果已暂停",Paused:"实验已暂停",Stopped:"实验中断",Completed:"实验结束"};
const workNames={Request:"等待模型回复",Executing:"处理回复",Submitted:"已提交结束回合",
    Responded:"本阶段已结束",Budget:"本阶段已达上限",ProviderFailed:"模型调用失败",
    Expired:"回复已过期",Interrupted:"处理已中断",WaitingForOpponent:"等待对手行动",InputLimit:"本地输入超限，未发送"};
const outcomeName={ok:"成功",blocked:"未通过",pending:"待核实",expired:"已过期",notice:"通知"};
const podiumAuditBadges={
    "truncated-tie-order-differs-from-decimal":"审计提示：原生取整同分裁决顺序与小数声望排序不同（保留原生名次，未重排）",
    "native-order-differs-from-truncated-tie-rule":"审计提示：原生名次顺序与取整同分规则不一致（保留原生名次，未重排）"
};
// A tool label is metadata. Never fall back to arbitrary text from an activity row.
const actionName=a=>Object.hasOwn(words,a.name)?words[a.name]:a.outcome==="notice"?"游戏通知":"其他工具";
const actionLabel=a=>actionName(a)+" · "+outcomeName[a.outcome];
function progressReport(){
    const frame=state.frame,r=frame?.runtime,end=frame?.podium;
    if(isGod()&&end){
        const board=div("runState resultBoard",div("line",bold("游戏最终排名"),small("结算 T"+end.turn)));
        for(const [i,row] of end.standings.entries()){
            const label=div("line finalName",small(String(i+1)),dot(row.seat),span("E"+row.seat),span(name(row.seat)));
            const score=Number(row.fame).toLocaleString("zh-CN",{maximumFractionDigits:12});
            board.append(div("line finalScore",label,bold(score)));
        }
        if(end.tieBreakAuditBadge!=null&&Object.hasOwn(podiumAuditBadges,end.tieBreakAuditBadge))
            board.append(small(podiumAuditBadges[end.tieBreakAuditBadge],"auditBadge"));
        board.append(small("游戏公布的结算名次和声望。下方卡片和地图沿用 T"+frame.turn+" 的记录。"));
        panel.append(board);
        return;
    }
    const limit=frame?.nativeTurnLimit;
    if(!r||!Object.hasOwn(stages,r.stage)){
        if(limit>0)panel.append(div("runState",div("line",bold("限时对局"),small("第 "+frame.turn+" / "+limit+" 回合"))));
        return;
    }
    const target=limit>0&&frame.turn<=limit?"T"+frame.turn+" / "+limit:"T"+frame.turn;
    const box=div("runState",div("line",bold(stages[r.stage]),small(target)));
    if(limit>0&&frame.turn<=limit){
        const scale=el("progress");scale.max=limit;scale.value=frame.turn;
        scale.setAttribute("aria-label","游戏回合进度");
        box.append(scale);
    }
    if(isGod()&&r.target>frame.turn&&(!limit||r.target<=limit))
        box.append(small("实验暂停点 T"+r.target));
    if(r.stage==="Playing"&&r.players.length){
        const pending=r.players.filter(p=>p.stage==="Request").length;
        box.append(small(isGod()?r.players.length+" 个模型席位"+(pending?" · "+pending+" 席等待回复":""):
            "仅显示本席的决策进度"));
    }else if(r.stage==="Held")box.append(small("正在等待场景核对或玩家接手"));
    else if(r.stage==="Result")box.append(small("已到达实验的停止回合"));
    panel.append(box);
}
function lateGameStrip(){
    const lg=state.frame?.lateGame;
    if(!lg)return;
    const strikes=Array.isArray(lg.nuclearStrikes)?lg.nuclearStrikes:[];
    const chips=[];
    const cong=lg.congress;
    if(cong){
        if(cong.anyActiveCivicVote===true)
            chips.push("市政投票中"+(Number.isInteger(cong.civicBallotCount)?" ("+cong.civicBallotCount+" 票)":""));
        if(Number.isInteger(cong.activeCrisisCount)&&cong.activeCrisisCount>0)
            chips.push("危机投票 "+cong.activeCrisisCount);
        if(Number.isInteger(cong.consensusCount)&&cong.consensusCount>0)
            chips.push("共识 "+cong.consensusCount);
        if(!chips.length&&(cong.civicVoteUnlocked===true||cong.crisisVoteUnlocked===true||cong.consensusUnlocked===true))
            chips.push("议会已解锁");
    }
    const am=lg.airAndMissiles;
    if(am){
        const showAir=strikes.length>0||am.ownSquadrons>0||am.visibleForeignSquadrons>0||am.visibleAirports>0||am.visibleMissileSilos>0;
        if(showAir){
            if(Number.isInteger(am.ownSquadrons))chips.push((isGod()?"全局空军 ":"本方空军 ")+am.ownSquadrons);
            if(!isGod()&&Number.isInteger(am.visibleForeignSquadrons))chips.push("可见敌机 "+am.visibleForeignSquadrons);
            if(Number.isInteger(am.visibleAirports))chips.push("可见机场 "+am.visibleAirports);
            if(Number.isInteger(am.visibleMissileSilos))chips.push("可见发射井 "+am.visibleMissileSilos);
        }
    }
    if(!strikes.length&&!chips.length)return;
    const box=div("runState lateGameStrip",div("line",bold(strikes.length?"核威慑与后期态势":"后期态势"),
        small(strikes.length?strikes.length+" 枚预警":"可见摘要")));
    for(const st of strikes){
        const canceled=st.canceled===true||st.isCanceled===true;
        const from=Number.isInteger(st.instigator)?"E"+st.instigator:"未知";
        const to=Number.isInteger(st.target)?"E"+st.target:"未知";
        const countdown=canceled?"已取消":
            Number.isInteger(st.turnsUntilDetonation)?(st.turnsUntilDetonation>=0?"T-"+st.turnsUntilDetonation:"已到期 T"+st.turnsUntilDetonation):
            Number.isInteger(st.turnToTrigger)?"触发 T"+st.turnToTrigger:"倒计时未知";
        const extra=Number.isInteger(st.radius)?" · 半径 "+st.radius:"";
        const hasSite=Number.isInteger(st.at)&&st.at>=0;
        const row=hasSite?button(null,()=>locate(st.at),"locator nukeRow"):div("line nukeRow");
        row.append(span("核打击 "+from+" → "+to+extra),
            small(hasSite?coord(st.at):"目标格未公开","muted"),
            small(countdown,canceled?"muted":"nukeCount"));
        box.append(row);
    }
    if(chips.length){
        const chipRow=div("lateChips");
        for(const text of chips)chipRow.append(span(text));
        box.append(chipRow);
    }
    panel.append(box);
}
const stageLabel=p=>!Object.hasOwn(workNames,p.stage)||
    p.age>900&&["Request","Executing","WaitingForOpponent"].includes(p.stage)?"进度待确认":workNames[p.stage];
function progressDetail(p){
    if(!p||!Object.hasOwn(workNames,p.stage))return null;
    const phase=(p.reply===true?"追加决策":p.reply===false?"常规决策":"决策")+
        (p.round>0?" · 第 "+p.round+" 轮":"");
    const duration=!Number.isFinite(p.age)?null:p.age<60?p.age+" 秒":Math.floor(p.age/60)+" 分 "+p.age%60+" 秒";
    const ongoing=["Request","Executing","WaitingForOpponent"].includes(p.stage);
    const status=stageLabel(p);
    const color=["ProviderFailed","Interrupted","Expired","Budget","InputLimit"].includes(p.stage)?"bad":ongoing?"accent":"good";
    const box=div("pilotDetail",div("line",span(status,color),small(phase)),
        div("line",small("本阶段确认 "+count(p.verified)+" 项变动"),small(!duration?"":ongoing?"已等待 "+duration:duration+"前")));
    return tooltip(box,(p.phase>0?"第 "+p.phase+" 个决策阶段。":"")+"一次批量队列操作按一次变动计数。时长取自当前采样点。");
}
function seatCard(s,top){
    const id=s.id,card=team(div("card"),id);
    const sub=small("E"+id,"tag");
    const score=div("score",div("row",dot(id),sub,bold(name(id),"title")),tooltip(bold(count(s.fame),"num"),exact(s.fame)));
    if(isGod()){
        const enter=button(null,()=>changeScope("e"+id),"score");
        enter.append(...score.children);enter.title="切换到 E"+id+" 玩家视角";card.append(enter);
    }else card.append(score);
    const status=[era[s.era],s.alive===false?"已退出":s.ready?"已就绪":""].filter(Boolean).join(" · ");
    const who=model(id)||(state.match?.state==="SaveSeries"?"原生 AI":"");
    const rank=isGod()&&Number.isSafeInteger(s.rank)&&s.rank>=0?"名望第 "+(s.rank+1)+" 名":"";
    if(who||rank||status)card.append(div("line model",span([who,rank].filter(Boolean).join(" · ")),span(status)));
    if(s.fame!=null&&top>0)card.append(meter(id,s.fame,top));
    const stats=div("entries");
    tally(stats,"城市",s.cities);tally(stats,"军队",s.armies);
    tally(stats,"国库",s.money,s.money<0?"bad":"");
    stats.append(div("value",small("净收入"),tooltip(span(signed(s.net),s.net<0?"bad":s.net>0?"good":""),exact(s.net))));
    if(!isGod()){
        tally(stats,"影响力",s.influence);tally(stats,"科研",s.science);
        tally(stats,"城内人口",s.population);tally(stats,"空军",s.air);
        if(s.stars!=null)stats.append(div("value",small("时代星"),span(count(s.stars)+(s.needed>0?" / "+s.needed:""))));
        if(state.frame.fameLeaderboardEnabled===true)
            stats.append(div("value",small("名望排名"),span(s.rank==null?"—":"#"+(s.rank+1))));
    }
    card.append(stats);
    if(Number.isSafeInteger(s.warCounter)){
        const line=div("flagline warStatus",tooltip(span("直接战争 "+s.warCounter),"游戏的战争计数。附庸关系可能使实际交战方更多。"));
        const linked=state.frame.wars.filter(w=>w.a===id||w.b===id);
        if(linked.length>s.warCounter)line.append(span("可见交战方 "+linked.length));
        card.append(line);
    }
    if(s.control){
        const c=s.control;
        const line=div("flagline cityStatus",span("常规 "+count(c.managed)+" 城"));
        if(c.captured)line.append(span("占领他方 "+count(c.captured)+" 城"));
        if(c.occupied)line.append(span("本方被占 "+count(c.occupied)+" 城"));
        card.append(line);
    }
    if(s.reputation?.length){
        const tag={Monster:"恶名",Hero:"英雄",Warrior:"战士",Pacifist:"和平主义者",Thief:"盗贼",Merchant:"商人"};
        const line=div("flagline badges");
        for(const b of s.reputation){
            const lineText=human(tag,b.name)+" "+b.level+" 级"+(b.remaining!=null?" · 余 "+b.remaining+" 回合":"");
            line.append(tooltip(span(lineText),"外交徽章 · "+b.name));
        }
        card.append(line);
    }
    const choice=nextChoice(s);
    if(choice)card.append(tooltip(div("line nextCulture",span(choice),small(s.confirmed?"回合结算时生效":"下个时代")),
        "当前文化仍为"+name(id)+"，仅在完成时代结算后变更。"));
    const detail=progressDetail(pilot(id));
    if(detail)card.append(detail);
    if(s.blockers.length){
        const pills=div("flagline");
        for(const key of new Set(s.blockers))pills.append(span(human(words,key)));
        card.append(pills);
    }
    return card;
}
function receipts(id,root){
    const goods=state.frame.resources.filter(g=>g.seat===id&&g.receipt&&(g.count>0||g.receipt.licenses>0||g.receipt.shared>0));
    if(!goods.length)return;
    const detail=el("details",null,"receipts");detail.dataset.section="receipts"+id;
    const short=g=>g.receipt.delivered!=null&&g.receipt.licenses>g.receipt.delivered;
    const gaps=goods.filter(short).length;
    detail.append(el("summary","资源来源 · "+goods.length+" 种"+(gaps?"　"+gaps+" 种到货不足":"")));
    goods.sort((a,b)=>Number(short(b))-Number(short(a))||Number(b.strategic)-Number(a.strategic)||b.count-a.count);
    for(const g of goods){
        const r=g.receipt,values=[["城市",r.cities],["前哨",r.outposts],["外来",r.foreign],
            ["间谍",r.spy],["贸易截取",r.leech],["其他",g.count-r.cities-r.outposts-r.foreign-r.spy-r.leech]];
        const item=div("receipt");
        const line=div("line",bold(human(rname,g.label)||g.name),span("可用 "+count(g.count),"muted"));
        const bar=div("receiptBar"),caption=div("receiptLabels");
        values.forEach(([label,n],ix)=>{
            if(!(n>0)&&!(ix===2&&(r.licenses>0||r.shared>0)))return;
            if(n>0){
                const fill=el("i",null,"src"+ix);fill.style.flexGrow=n;bar.append(fill);
            }
            caption.append(span(label+" "+count(n),"src"+ix));
        });
        item.append(line,bar,caption);
        const orders=[];
        if(r.licenses>0)orders.push("已购 "+count(r.licenses)+"　到货 "+exact(r.delivered));
        if(r.shared>0)orders.push("共享许可 "+count(r.shared));
        if(orders.length)item.append(small(orders.join("　"),short(g)?"shortage":"muted"));
        detail.append(item);
    }
    detail.append(small("外来为实际收到的总份数，含共享。已购和到货单列付费许可。仅列有明细的资源。","muted"));
    root.append(detail);
}
function resources(id){
    const all=state.frame.resources.filter(r=>r.seat===id);
    if(!all.length)return;
    panel.append(title("资源使用权","可用份数"));
    const showList=rows=>{
        const flow=div("chips");
        rows.forEach(r=>{
            const v=span(human(rname,r.label)||r.name,r.count>0?"":"muted");
            v.append(bold(count(r.count),r.count>0?"accent":""));flow.append(v);
        });
        return flow;
    };
    panel.append(showList(all.filter(r=>r.strategic)));
    receipts(id,panel);
    const extras=all.filter(r=>!r.strategic);
    if(extras.length){
        const detail=el("details");detail.dataset.section="resources";
        detail.append(el("summary","其他资源 · "+extras.length),showList(extras));panel.append(detail);
    }
}
function status(){
    const v=state.frame,board=v.fameLeaderboardEnabled;
    const compare=isGod()||board===true;
    const all=v.seats.slice().sort((a,b)=>compare?
        (b.fame??-Infinity)-(a.fame??-Infinity)||a.id-b.id:a.id-b.id);
    const archivedEnd=isGod()&&v.podium;
    panel.append(title(archivedEnd?"T"+v.turn+" 势力快照":isGod()?"势力排名":"本席状态",
        archivedEnd?"按当时名望排序":isGod()?"按名望排序":"本席名望"));
    const scores=all.map(s=>s.fame).filter(Number.isFinite);
    const best=compare&&scores.length>1?Math.max(0,...scores):0;
    for(const s of all.filter(s=>s.participant))panel.append(seatCard(s,best));
    if(!isGod()){
        const note=board===true?"名望榜已开启":board===false?"名望榜已关闭":"名望榜状态未知";
        const info=div("fameScope",span(note),small(compare?"仅显示已知数据":"仅显示本席名望"));
        info.dataset.leaderboard=compare?"shown":board===false?"off":"unknown";
        panel.append(info);
        const rest=all.filter(z=>!z.participant);
        panel.append(title("已知对手",compare?"时代 · 名望":"时代"));
        if(!rest.length)panel.append(el("p","该席记录中还没有已知对手。"));
        for(const s of rest){
            const row=div("contactLine",div("row",dot(s.id),small("E"+s.id,"tag"),span(name(s.id),"contactName")),
                small(s.alive===false?"已退出":era[s.era]||"时代未知"));
            if(compare)row.append(tooltip(span(count(s.fame),"contactPoints"),exact(s.fame)));
            panel.append(row);
        }
        resources(viewer());
    }
    if(v.battles.length){
        panel.append(title("交战区域",v.battles.length+" 处"));
        v.battles.forEach((b,i)=>panel.append(fightCard(b,i)));
    }
    const cities=v.cities.slice().sort((a,b)=>+b.capital-+a.capital);
    if(cities.length){
        panel.append(title("可见城市",cities.length+" 座"));
        for(const c of cities){
            const b=button(null,()=>locate(c.at),"locator");
            b.append(dot(c.seat),span((c.capital?"★  ":"")+c.name),small(c.besieged?"围城中":c.occupied?"占领中":c.people!=null?count(c.people)+" 人":"",c.besieged?"bad":""));
            b.append(icon("pin"));panel.append(b);
        }
    }
}
function economy(){
    const v=state.frame;
    const civ={Zoroastrianism:"祆教",Islam:"伊斯兰教",Buddhism:"佛教",Shamanism:"萨满教",Hinduism:"印度教",
        Christianity:"基督教",Taoism:"道教",Judaism:"犹太教",Polytheism:"多神教",Shintoism:"神道教",
        Atheism:"无神论",Sikhism:"锡克教",Confucianism:"儒教"};
    panel.append(title(isGod()?"各席发展":"发展进度","当前帧"));
    for(const a of v.accounts||[]){
        const s=seat(a.seat);
        if(!s?.participant)continue;
        const card=team(div("card"),s.id);
        const label=div("line",side(s.id),small(era[s.era]||""));
        const stats=div("entries");
        tally(stats,"稳定度",a.stability);tally(stats,"污染",a.pollution);
        if(a.pollutionNet!=null)tally(stats,"污染净变化",a.pollutionNet);
        if(a.warStabilityPenalty!=null)tally(stats,"全面战争稳定度惩罚",a.warStabilityPenalty);
        tally(stats,"科技数",a.technologies);tally(stats,"科研",s.science);
        tally(stats,"影响力",s.influence);tally(stats,"每回合",a.influenceNet);
        tally(stats,"城内人口",s.population);tally(stats,"空军",s.air);
        card.append(label,stats);
        if(a.faith)card.append(div("line flagline",span(human(civ,a.faith)),small("信徒 "+count(a.followers))));
        const work=(v.projects||[]).filter(p=>p.seat===s.id);
        const cityTasks=work.filter(p=>p.kind==="city");
        function progress(p){
            const city=v.cities.find(c=>c.seat===s.id&&c.at===p.at);
            const kind=p.kind==="project"?"联合工程":p.kind==="research"?"当前研究":city?.name||"城市生产";
            const eta=p.paused?"生产暂停":p.besieged?"围城中 · 进度待定":
                p.uiTurns!=null?"界面显示 "+p.uiTurns+" 回合":p.turns!=null?"估计 "+p.turns+" 回合":"";
            const box=div("work",div("line",small(kind),small(eta,p.besieged||p.paused?"accent":"")));
            if(p.uiTurns!=null&&p.turns!=null&&p.turns!==p.uiTurns)
                box.append(small("按当前产出估计 "+p.turns+" 回合","muted"));
            if((p.besieged||p.paused)&&p.uiTurns!=null)
                box.append(small("界面显示 "+p.uiTurns+" 回合，可能延后","muted"));
            if(p.at>=0){
                const go=button(p.name,()=>locate(p.at),"jump","pin");box.append(go);
            }else box.append(span(p.name));
            if(p.kind==="project"){
                if(Number.isFinite(p.productionPerTurn))
                    box.append(div("line",small("每回合工业"),small(exact(p.productionPerTurn))));
                if(p.uiTurns==null&&!p.paused&&!p.besieged&&Number.isInteger(p.rawTimer)){
                    if(p.rawTimer>=0&&p.rawTimer<2147483647)
                        box.append(small("游戏计时读数 "+exact(p.rawTimer),"muted"));
                    else if(p.turns==null)box.append(small("完工时间待定","muted"));
                }
            }
            if(p.done!=null||p.cost!=null){
                const detail=exact(p.done)+" / "+exact(p.cost);
                if(p.done!=null&&p.cost>0)box.append(tooltip(meter(s.id,p.done,p.cost),detail));
                box.append(div("line",small(p.kind==="research"?"已投入科研":"已投入工业"),small(detail)));
            }
            return box;
        }
        for(const p of work.filter(k=>k.kind!=="city"))card.append(progress(p));
        if(cityTasks.length){
            const detail=el("details");detail.dataset.section="cities"+s.id;
            detail.append(el("summary","城市生产 · "+cityTasks.length));
            for(const p of cityTasks)detail.append(progress(p));
            card.append(detail);
        }
        const goods=(v.resources||[]).filter(r=>r.seat===s.id&&r.strategic);
        if(goods.length){
            const flow=div("chips");
            for(const g of goods){
                const chip=span(human(rname,g.label)||g.name);
                chip.append(bold(count(g.count),"accent"));flow.append(chip);
            }
            card.append(flow);
        }
        receipts(s.id,card);
        panel.append(card);
    }
    if(!v.accounts?.length)panel.append(el("p","该帧没有可验证的内政记录。","empty"));
}
function fightTitle(b){
    if(!b.participant&&b.visibleEndpoint===true)return "可见交战端点";
    const c=state.frame.cities.find(x=>x.at===b.at);
    return [c?.name,b.siege?"围城":human(words,b.state)].filter(Boolean).join(" · ");
}
function fightCard(b,i){
    const card=button(null,()=>battleAt(i),"battle");
    if(!b.participant&&b.visibleEndpoint===true){
        card.append(div("line",bold("可见交战端点","accent"),icon("target")),
            div("line",span(b.siege?"围城":"交战"),span(coord(b.at))),
            small("地点取自本席当前可见的交战端点。双方单位和轮次未公开。"));
        return card;
    }
    card.append(div("line",bold(fightTitle(b),"accent"),icon("target")),
        div("row",side(b.a),icon("battle"),side(b.b)));
    const phase=watchPhase(b,s=>human(words,s)),actor=watchActor(b);
    card.append(div("line",span(phase),span(actor!=null?name(actor)+" 行动":b.at==null?"位置未记录":"坐标 "+coord(b.at))));
    if(watchContest(b))
        card.append(div("line tactical",small("战术进攻 E"+b.a),small("战术防守 E"+b.b)));
    if(b.participant&&deploymentCount(b)){
        const {attack:a,defense:d,other:rest}=watchDeployment(b);
        const history=historicalRoster.get(b);
        card.append(div("line",small(history?"部署记录":"可见部署"),small("攻 "+a+"  /  守 "+d+(rest?"  /  未知阵营 "+rest:""))));
        if(history)card.append(small("旧档含 "+history.count+" 个仅保留数量的本方单位。"));
    }
    if(b.points?.length)card.append(div("line",small("可见占领点"),small(b.points.length+" 处")));
    if(b.walls.length){
        const known=b.walls.filter(w=>Number.isFinite(w.health)),dmg=known.filter(w=>w.health<1);
        card.append(div("line",small("可见工事 "+b.walls.length),small(dmg.length?"最低已知耐久 "+perc(Math.min(...dmg.map(t=>t.health))):
            known.length===b.walls.length?"未见受损":"耐久未完整记录",dmg.length?"bad":"")));
    }
    return card;
}
function battleDetails(b,i){
    const sides=b.sides||[],progress=div("phaseList");
    for(const s of sides){
        const flags=[];
        if(s.deployment!=null)flags.push(s.deployment?"已确认部署":"部署中");
        if(s.acknowledged!=null)flags.push(s.acknowledged?"已确认":"等待确认");
        if(s.withdraw)flags.push("正在撤退");
        if(s.retreat===true)flags.push("可撤退");
        if(s.surrender===true)flags.push("可投降");
        const q=s.siege;
        if(s.continueSiege===true&&b.state==="Siege"&&q?.stage==="WaitTurn"&&q.fromFallback===false&&
            q.first===true&&b.a===q.besieger&&b.b===q.defender&&q.besieger!==q.defender){
            if(s.seat===q.besieger&&s.role==="Attacker")flags.push("可继续围城");
            if(s.seat===q.defender&&s.role==="Defender")flags.push("可继续坚守");
        }
        if(s.abandonSiege===true)flags.push("可解除围城");
        if(s.reserves!=null)flags.push("预备队 "+s.reserves+" 单位"+(s.openEntries!=null?" · 可入场队列 "+s.openEntries:""));
        if(s.siege?.assault===true)flags.push("可发起强攻");
        if(s.siege?.sortie===true)flags.push("可出城迎战");
        if(flags.length)progress.append(div("line",side(s.seat),small(flags.join("　"))));
    }
    if(progress.childElementCount)panel.append(progress);
    const shown=new Set();
    for(const s of sides){
        const q=s.siege;
        if(!q)continue;
        // Show identical reports once. If the two views disagree, keep each reading attributed.
        const {assault,sortie,...facts}=q,stamp=JSON.stringify(facts);
        if(shown.has(stamp))continue;
        shown.add(stamp);
        const box=div("siegeDetail");
        const stage=({WaitTurn:b.state==="SiegeContinued"?"围城延续":q.first===true?"等待围城方首次行动":"等待中",
            Sortie:"守方出城",Assault:"强攻中"})[q.stage]||"进行中";
        const suffix=sides.filter(t=>t.siege).length>1&&!sides.every(t=>{
            if(!t.siege)return false;
            const {assault,sortie,...rest}=t.siege;
            return JSON.stringify(rest)===stamp;
        })?" · E"+s.seat:"";
        box.append(div("line",bold("围城态势"+suffix),small(stage,"accent")));
        if(Number.isInteger(q.besieger)&&q.besieger>=0&&Number.isInteger(q.defender)&&q.defender>=0){
            box.append(div("line",small("围城 E"+q.besieger),small("守城 E"+q.defender)));
            if(!q.fromFallback&&q.stage==="Sortie"&&q.defender===b.a&&q.besieger===b.b)
                box.append(small("守城方出击，当前由 E"+b.a+" 战术进攻。","accent"));
        }
        if(q.fromFallback)box.append(small("备用读数，时效未确认","muted"));
        if(q.besiegerPower!=null||q.defenderPower!=null){
            box.append(div("line",small("围城方 "+exact(q.besiegerPower)),small("守城方 "+exact(q.defenderPower))));
            if(q.besiegerPower!=null&&q.defenderPower!=null&&q.besiegerPower+q.defenderPower>0){
                const bar=div("power");
                bar.append(team(el("i"),q.besieger),team(el("i"),q.defender));
                bar.firstChild.style.flexGrow=q.besiegerPower;bar.lastChild.style.flexGrow=q.defenderPower;box.append(bar);
            }
        }
        const row=(label,n,max,rate,owner)=>{
            if(n==null&&max==null&&rate==null)return;
            const note=rate!=null?"　"+(rate>0?"+":"")+exact(rate)+"/回合":"";
            box.append(div("line",small(label),span(exact(n)+(max!=null?" / "+exact(max):"")+note)));
            if(max>0&&n!=null)box.append(meter(owner,n,max));
        };
        row("民兵",q.militia,q.maximum,null,q.defender);
        row("民兵疲劳",q.fatigue,q.fatigueMax,q.fatigueRate,q.defender);
        row("城市防御工事",q.fortification);
        row("围城器械",q.engines);
        row("围城工程",q.works,q.worksMax,q.worksRate,q.besieger);
        panel.append(box);
    }
    for(const p of b.points||[]){
        const buttonAt=button(null,()=>locate(p.at),"locator point");
        buttonAt.append(p.holder>=0?dot(p.holder):span("○"),span("占领点 · "+coord(p.at)),small(p.holder>=0?name(p.holder):"中立"),icon("pin"));
        panel.append(buttonAt);
    }
}
function fight(){
    const {wars,battles}=state.frame;
    panel.append(title("当前交战",battles.length+" 处"));
    if(!battles.length)panel.append(el("p","本视角暂无可见交战。","empty"));
    battles.forEach((b,i)=>{
        panel.append(fightCard(b,i));
        battleDetails(b,i);
        for(const w of b.walls.filter(w=>Number.isFinite(w.health)&&w.health<1)){
            const btn=button(null,()=>locate(w.at),"locator");
            btn.append(dot(w.seat),span("工事 · "+coord(w.at)),small("耐久 "+perc(w.health),"bad"),icon("pin"));panel.append(btn);
        }
        if(b.units.length){
            const detail=el("details");detail.dataset.section="units"+i;
            detail.append(el("summary",(historicalRoster.has(b)?"已定位单位":"已部署单位")+" · "+b.units.length));
            for(const u of b.units){
                const btn=button(null,()=>locate(u.at),"locator");
                btn.append(dot(u.seat),span(unit(u.unit)),small(perc(u.health),u.health!=null&&u.health<.6?"bad":""),icon("pin"));
                btn.title=coord(u.at);detail.append(btn);
            }
            panel.append(detail);
        }
    });
    operations();
    panel.append(title("战争关系","双方战争支持度"));
    if(!wars.length)panel.append(el("p","本视角没有可展示的战争关系。"));
    for(const w of wars){
        const wrap=el("section");
        const info=small(w.since!=null?"T"+w.since+" 起":w.type==="Linked"?"联动":"");
        const describe=(x,cap)=>count(x)+(cap!=null?" / "+count(cap):"");
        wrap.append(div("conflict",side(w.a),info,side(w.b)),
            div("line",span(describe(w.supportA,w.maximumA)),span(describe(w.supportB,w.maximumB))));
        if(w.maximumA>0||w.maximumB>0){
            const support=(id,n,cap)=>cap>0&&n!=null?meter(id,n,cap):div("meters missingScale");
            wrap.append(div("bars",support(w.a,w.supportA,w.maximumA),support(w.b,w.supportB,w.maximumB)));
        }
        if(w.scoreA!=null||w.scoreB!=null)
            wrap.append(div("line",small("战争分数"),span(exact(w.scoreA)+" / "+exact(w.scoreB))));
        if(w.supportChange!=null)
            wrap.append(div("line",small(name(w.a)+" · 支持度即时变化"),span((w.supportChange>0?"+":"")+exact(w.supportChange))));
        panel.append(wrap);
    }
}
function coherentSight(v){
    const size=v.width*v.height;
    if(!Number.isSafeInteger(v.width)||!Number.isSafeInteger(v.height)||size>250000||v.tiles.length>size)return false;
    const seen=new Set(),live=new Set();
    for(const t of v.tiles){
        if(!Array.isArray(t)||t.length!==8||!t.every((x,i)=>Number.isSafeInteger(x)||(i===2&&x===null))||
            t[0]<0||t[0]>=size||seen.has(t[0])||t[1]<0||t[1]>=v.terrain.length||
            t[6]<0||t[6]>=v.labels.length||t[7]<0||t[7]>=v.labels.length)return false;
        seen.add(t[0]);
        if(t[4]&4){
            if(t[3]!==-1||t[6]||t[7])return false;
        }else live.add(t[0]);
    }
    if(v.scope==="god")return v.coverage==="combined"||v.coverage==="world"&&live.size===size;
    const ids=new Set([...v.seats,...(v.peoples||[])].map(s=>s.id));
    if(v.tiles.some(t=>t[3]!==-1&&!ids.has(t[3]))||
        [...v.forces,...v.cities].some(z=>!live.has(z.at)||!ids.has(z.seat))||
        (v.projects||[]).some(p=>p.at!==-1&&!live.has(p.at)))return false;
    for(const b of v.battles){
        if(offline&&v.scope===state.scope)trimLegacyBattle(b,live,size,viewer());
        for(const side of b.sides||[]){
            const q=side.siege;
            if(q&&(!watchContest(b)||![b.a,b.b].includes(side.seat)||
                !((q.besieger===b.a&&q.defender===b.b)||(q.besieger===b.b&&q.defender===b.a))))return false;
        }
        if(!b.participant&&(b.units.length||b.walls.length||b.playing>=0||b.state!=="Observed"))return false;
        const tactical=b.participant&&["ContenderRound","ContenderRoundAcknowledge"].includes(b.state)&&
            b.sides?.some(s=>s.seat===viewer());
        if((b.arena||[]).some(i=>!live.has(i))||[...(b.points||[]),...b.walls].some(q=>!live.has(q.at)))return false;
        for(const u of b.units){
            if(!ids.has(u.seat)||!Number.isSafeInteger(u.at)||u.at<0||u.at>=size)return false;
            if(live.has(u.at)?u.sightOnly===true:!tactical||u.sightOnly!==true)return false;
        }
        if(b.at===null&&b.participant)continue;
        if(!live.has(b.at)&&!b.units.some(u=>u.at===b.at&&u.sightOnly===true))return false;
    }
    return true;
}
function coherentLateGame(v,m,scope){
    const lg=v.lateGame;
    if(lg==null)return true;
    const isObj=x=>x!=null&&typeof x==="object"&&!Array.isArray(x);
    const optInt=(x,min=null,max=null)=>x==null||(Number.isInteger(x)&&(min==null||x>=min)&&(max==null||x<=max));
    const optBool=x=>x==null||typeof x==="boolean";
    const optNum=x=>x==null||Number.isFinite(x);
    const optStr=x=>x==null||(typeof x==="string"&&x.length<=128);
    if(!isObj(lg))return false;
    if(lg.nuclearStrikes!=null){
        if(!Array.isArray(lg.nuclearStrikes))return false;
        const size=v.width*v.height;
        const live=scope!=="god"&&lg.nuclearStrikes.some(st=>isObj(st)&&st.at!=null)
            ?new Set(v.tiles.filter(t=>!(t[4]&4)).map(t=>t[0])):null;
        for(const st of lg.nuclearStrikes){
            if(!isObj(st)||!optInt(st.instigator,0,m.count-1)||!optInt(st.target,0,m.count-1)||
                !optInt(st.at,0,size-1)||!optInt(st.radius,0)||!optInt(st.turnLaunched,0)||
                !optInt(st.turnToTrigger,0)||!optInt(st.turnsUntilDetonation)||
                !optBool(st.canceled)||!optBool(st.isCanceled))return false;
            if(live&&st.at!=null&&!live.has(st.at))return false;
        }
    }
    if(lg.congress!=null){
        const c=lg.congress;
        if(!isObj(c)||!optBool(c.snapshotKnown)||!optBool(c.civicVoteUnlocked)||!optBool(c.anyActiveCivicVote)||
            !optStr(c.activeCivicName)||!optStr(c.activeCivicState)||!optInt(c.civicBallotCount,0)||
            !optBool(c.crisisVoteUnlocked)||!optInt(c.activeCrisisCount,0)||
            !optBool(c.consensusUnlocked)||!optInt(c.consensusCount,0))return false;
    }
    if(lg.airAndMissiles!=null){
        const a=lg.airAndMissiles;
        if(!isObj(a)||!optInt(a.ownSquadrons,0)||!optInt(a.visibleForeignSquadrons,0)||
            !optInt(a.visibleAirports,0)||!optInt(a.visibleMissileSilos,0))return false;
    }
    if(lg.stealth!=null){
        const s=lg.stealth;
        if(scope==="god"||!isObj(s)||!optInt(s.ownStealthArmies,0)||!optInt(s.ownStealthDetails,0)||
            !optInt(s.anonymousStealthSightings,0)||!optNum(s.ownAgentHardCap)||
            !optNum(s.ownAgentCount)||!optNum(s.ownStealthDetectionBonus))return false;
    }
    return true;
}
function coherentDiplomacy(v){
    const ids=new Set(v.seats.map(s=>s.id));
    const pair=q=>q.a!==q.b&&ids.has(q.a)&&ids.has(q.b);
    const mine=v.scope==="god"?null:viewer();
    const allowed=q=>pair(q)&&(mine==null||q.a===mine);
    if(ids.size!==v.seats.length||
        (v.wars||[]).some(q=>!allowed(q)||(mine!=null&&q.maximumB!=null))||
        (v.relations||[]).some(q=>!allowed(q)||q.liege!=null&&
            (!["VassalToLiege","LiegeToVassal"].includes(q.state)||![q.a,q.b].includes(q.liege))))return false;
    return v.seats.every(s=>(s.exchanges||[]).every(q=>s.participant&&pair(q)&&
        (mine==null||mine===s.id)&&[q.a,q.b].includes(s.id)&&
        (q.state!=="Draft"||q.a===s.id&&q.kind==="Surrender"&&q.since==null)&&
        (q.amount==null||q.kind==="Demand"&&Number.isFinite(q.amount)&&q.amount>=0)&&
        (q.since==null||Number.isInteger(q.since)&&q.since>=0&&q.since<=v.turn)));
}
function discussions(v){
    const union=new Map();
    for(const participant of v.seats.filter(s=>s.participant)){
        const index=new Map();
        for(const row of participant.exchanges||[]){
            if(row.a===row.b||![row.a,row.b].includes(participant.id))continue;
            if(row.state==="Draft"&&row.a!==participant.id)continue;
            if(!["Demand","Agreement","Treaty","Surrender","Forced"].includes(row.kind))continue;
            const key=JSON.stringify([row.kind,row.a,row.b,row.state,row.since,row.amount]);
            const n=index.get(key)||0;
            index.set(key,n+1);
            union.set(key+"-"+n,row);
        }
    }
    return [...union.values()].sort((a,b)=>Number(b.state==="Draft")-Number(a.state==="Draft")||a.a-b.a);
}
function negotiation(){
    const rows=discussions(state.frame);
    if(!rows.length)return;
    panel.append(title("外交议程",rows.length+" 项"));
    for(const q of rows){
        const offer=q.kind==="Surrender"||q.kind==="Forced";
        const kind={Demand:"索赔",Agreement:"协定",Treaty:"条约",Surrender:"投降条款",Forced:"强制投降"}[q.kind];
        const tag={Draft:"草案 · 未送达",Countered:"还价中",Proposed:"待答复",WaitingForValidation:"等待确认",Valid:"有效"}[q.state];
        const box=div("meeting");
        box.append(div("line",bold(kind),small(tag,q.state==="Draft"?"accent":"muted")));
        box.append(div("line",side(q.a),small(q.state==="Draft"?"拟定方 · 对方":offer?"胜方 · 败方":"→"),side(q.b)));
        if(q.amount!=null||q.since!=null)
            box.append(div("line",small(q.since!=null?"T"+q.since+" 提出":""),span(q.amount!=null?"金钱 "+exact(q.amount):"")));
        panel.append(box);
    }
}
function diplomacy(){
    negotiation();
    const links=state.frame?.relations||[];
    if(!links.length)return;
    const rules={PartialyKnown:"单向接触",Alliance:"同盟",Peace:"和平",Truce:"停战",VassalToLiege:"宗主与附庸",LiegeToVassal:"宗主与附庸",VassalToFellowVassal:"同一宗主",
        VassalToExternal:"附庸对外关系",ExternalToVassal:"对方为附庸",VassalToVassal:"附庸关系",NonAggression:"互不侵犯"};
    panel.append(title("其他外交关系","已知状态"));
    for(const r of links){
        const state=r.liege===r.a?"宗主 → 附庸":r.liege===r.b?"附庸 → 宗主":human(rules,r.state);
        const tag=small(state);
        if(r.since!=null)tag.title="从第 "+r.since+" 回合开始";
        panel.append(div("conflict",side(r.a),tag,side(r.b)));
    }
}
function changes(current,prior){
    if(!prior||prior.scope!==current.scope||prior.turn>current.turn||
        prior.turn===current.turn&&prior.frame>=current.frame||
        prior.width!==current.width||prior.height!==current.height)return null;
    const lines=[];
    const signed=(x,unit="")=>(x>0?"+":"")+count(x)+unit;
    const add=(id,label)=>lines.push([id,label]);
    const number=(x,y)=>Number.isFinite(x)&&Number.isFinite(y);
    for(const s of current.seats.filter(s=>s.participant)){
        const p=prior.seats.find(t=>t.id===s.id&&t.participant);
        if(!p)continue;
        if(p.culture&&s.culture&&p.culture!==s.culture)add(s.id,"当前文化变为 "+name(s.id));
        const pending=nextChoice(s),old=nextChoice(p);
        if(pending!==old&&pending)add(s.id,pending);
        if(old&&!pending&&s.culture===p.culture&&s.era===p.era)add(s.id,"上次的文化选择已清除");
        const metrics=[["fame","名望"],["money","国库"],["cities","城市"],["armies","军队"],["population","城内人口"]];
        const events=metrics.filter(([key])=>number(s[key],p[key])&&Math.abs(s[key]-p[key])>=.05)
            .map(([key,title])=>title+" "+signed(s[key]-p[key]));
        if(events.length)add(s.id,events.join(" · "));
    }
    for(const c of current.cities){
        const old=prior.cities.find(x=>x.at===c.at&&x.name===c.name);
        if(!old||old.seat===c.seat&&old.occupied===c.occupied)continue;
        if(c.occupied)add(c.seat,name(c.seat)+" 占领 "+c.name);
        else if(c.seat!==old.seat)add(c.seat,c.name+" 转由 "+name(c.seat)+" 控制");
        else if(old.occupied&&c.occupied===false)add(c.seat,c.name+" 的占领状态已解除");
    }
    for(const b of current.battles){
        if(b.at==null)continue;
        const priorSite=prior.battles.filter(q=>q.at===b.at&&(q.a===b.a&&q.b===b.b||
            b.siege&&q.siege&&q.a===b.b&&q.b===b.a));
        if(priorSite.length!==1){
            if(!priorSite.length)add(b.a,"新观察到交战 · "+coord(b.at));
            continue;
        }
        const p=priorSite[0];
        if(p.a!==b.a&&p.a>=0&&b.a>=0)add(b.a,name(b.a)+" 转为战术进攻方");
        if(p.state!==b.state)add(b.a,human(words,p.state)+" → "+human(words,b.state));
        if(watchRound(b)!=null&&watchRound(p)!=null&&watchRound(b)!==watchRound(p))
            add(b.a,"战术轮次 "+watchRound(p)+" → "+watchRound(b));
        if(watchActor(b)!=null&&watchActor(b)!==watchActor(p))add(b.playing,name(b.playing)+" 获得行动权");
        if(deploymentCount(p)!==deploymentCount(b))add(b.a,
            (historicalRoster.has(p)||historicalRoster.has(b)?"部署记录 ":"可见部署 ")+deploymentCount(p)+" → "+deploymentCount(b));
        for(const point of b.points||[]){
            const orig=(p.points||[]).find(z=>z.at===point.at);
            if(orig&&orig.holder!==point.holder) add(point.holder,"占领点 "+coord(point.at)+" 　"+
                (orig.holder>=0?name(orig.holder):"中立")+" → "+(point.holder>=0?name(point.holder):"中立"));
        }
        for(const s of b.sides||[]){
            const priorSide=(p.sides||[]).find(z=>z.seat===s.seat);
            if(!priorSide)continue;
            if(priorSide.deployment===false&&s.deployment===true)add(s.seat,name(s.seat)+" 已确认部署");
            if(number(s.reserves,priorSide.reserves)&&s.reserves!==priorSide.reserves)
                add(s.seat,name(s.seat)+" 预备队 "+priorSide.reserves+" → "+s.reserves);
        }
        for(const wall of b.walls){
            const old=p.walls.find(w=>w.at===wall.at&&w.seat===wall.seat);
            if(old&&number(wall.health,old.health)&&wall.health!==old.health)
                add(wall.seat,"工事 "+coord(wall.at)+"　"+perc(old.health)+" → "+perc(wall.health));
        }
    }
    for(const f of current.forces){
        if(f.operation&&!prior.forces.some(x=>x.seat===f.seat&&x.at===f.at&&x.operation===f.operation))
            add(f.seat,coord(f.at)+"　"+operationText(f));
    }
    for(const f of prior.forces){
        if(f.operation&&current.forces.some(x=>x.seat===f.seat&&x.at===f.at&&x.kind===f.kind&&!x.operation))
            add(f.seat,coord(f.at)+"　"+human(opsLabel,f.operation)+"已不在当前行动列表");
    }
    for(const w of current.wars){
        if(!prior.wars.some(r=>r.a===w.a&&r.b===w.b||r.b===w.a&&r.a===w.b))
            add(w.a,name(w.a)+" 与 "+name(w.b)+" 进入可见战争列表");
    }
    const match=(a,b)=>a.a===b.a&&a.b===b.b||a.b===b.a&&a.a===b.b;
    for(const rel of current.relations||[]){
        if(rel.state==="Peace" && prior.wars.some(w=>match(w,rel)))add(rel.a,name(rel.a)+" 与 "+name(rel.b)+" 恢复和平");
        if(rel.state==="Alliance" && prior.relations?.some(p=>match(p,rel)&&p.state!=="Alliance"))
            add(rel.a,name(rel.a)+" 与 "+name(rel.b)+" 结盟");
        if(rel.liege!=null && prior.relations?.some(p=>match(p,rel)&&p.liege==null&&!p.state.includes("Vassal")))
            add(rel.liege,name(rel.a===rel.liege?rel.b:rel.a)+" 成为 "+name(rel.liege)+" 的附庸");
    }
    const priorTalks=discussions(prior);
    for(const q of discussions(current)){
        if(priorTalks.some(p=>p.a===q.a&&p.b===q.b&&p.kind===q.kind&&p.state===q.state&&p.since===q.since))continue;
        if(q.kind==="Demand")add(q.a,name(q.a)+" 向 "+name(q.b)+" 提出索赔");
        if(q.state==="Draft")add(q.a,name(q.a)+" 正在拟定投降条款");
    }
    const t=prior.turn===current.turn?"F"+prior.frame+" → F"+current.frame:"T"+prior.turn+" → T"+current.turn;
    return {t,lines};
}
function operations(){
    const all=state.frame.forces.filter(f=>f.operation);
    if(!all.length)return;
    panel.append(title("持续行动",isGod()?"所有席位":"本席"));
    for(const op of all){
        const buttonEl=button(null,()=>locate(op.at),"locator operation");
        buttonEl.append(dot(op.seat),span(name(op.seat)+" · "+operationText(op)),small(coord(op.at)),icon("target"));
        panel.append(buttonEl);
    }
}
// The Watch service publishes the recent tail only. The same call can reappear
// in the next sample. Count the current tail once, never accumulate across ticks.
function ledger(ops){
    if(!ops.length)return;
    const container=div("ledger");
    container.append(div("line",bold("近期工具记录"),small("本帧可读 "+ops.length+" 条")));
    const labels={ok:"成功",blocked:"未通过",pending:"待核实",expired:"过期"};
    for(const id of [...new Set(ops.map(q=>q.seat))].sort((a,b)=>a-b)){
        const group=ops.filter(a=>a.seat===id);
        const line=div("outcomeRow");
        for(const key of Object.keys(labels)){
            const n=group.filter(q=>q.outcome===key).length;
            if(n)line.append(small(labels[key]+" "+n,key));
        }
        container.append(team(div("ledgerSeat",div("line",bold("E"+id),span(actionLabel(group[0]))),line),id));
    }
    container.append(small("仅含本回合近期记录。一次调用可能包含多项操作，成功不代表效果已核实。"));
    panel.append(container);
}
function activity(){
    const {activity,turn}=state.frame,ops=activity.filter(t=>t.outcome!=="notice"),notes=activity.filter(t=>t.outcome==="notice");
    const describe=outcomeName;
    const item=a=>{
        const who=tooltip(div("row",dot(a.seat),small("E"+a.seat,"tag")),name(a.seat));
        const action=span(actionName(a));
        if(Object.hasOwn(words,a.name))action.title=a.name;
        if(a.round!=null)action.append(small("　日志轮次 "+a.round));
        const status=small(describe[a.outcome],({ok:"good",blocked:"bad",pending:"accent"})[a.outcome]);
        return div("action",who,action,status);
    };
    ledger(ops);
    if(state.delta){
        panel.append(title("与上次画面相比",state.delta.t));
        if(!state.delta.lines.length)panel.append(el("p","关键指标暂无可确认的变化。"));
        for(const [id,label] of state.delta.lines){
            panel.append(div("action",tooltip(dot(id),name(id)),span(label)));
        }
    }
    operations();
    panel.append(title("席位操作","第 "+turn+" 回合"));
    if(ops.length){
        panel.append(el("p","本回合已记录的近期调用，按记录时间倒序。"+(state.match.live?"":state.points[state.idx]?.frame!=null?"截至本帧采集时间。":"操作可能发生在快照之后。")));
        for(const a of ops)panel.append(item(a));
    }else panel.append(el("p",state.match.state==="SaveSeries"?"原生 AI 推演。此回放逐回合记录开局状态，可在趋势图上选择其他回合。":
        "本记录暂未关联该视角的模型操作。","empty"));
    panel.append(title("游戏通知","当前帧"));
    if(!notes.length)panel.append(el("p","暂无可见的新通知。"));
    for(const a of notes)panel.append(item(a));
}
function drawPanel(restore=false){
    const scroll=restore?panel.scrollTop:0;
    const opened=restore?Array.from(panel.querySelectorAll("details[open]")).map(x=>x.dataset.section):[];
    panel.replaceChildren();
    document.querySelectorAll("#tabs button").forEach(b=>pressed(b,b.dataset.pane===state.pane));
    if(!state.frame)return;
    progressReport();
    lateGameStrip();
    ({status,economy,combat:fight,log:activity})[state.pane]();
    if(state.pane==="combat")diplomacy();
    for(const d of panel.querySelectorAll("details"))d.open=opened.includes(d.dataset.section);
    panel.scrollTop=scroll;
}
function battleAt(i){
    const b=state.frame?.battles[i];if(!b)return;
    state.focusIndex=i;state.pane="combat";brief(state.frame);drawPanel();atlas.pick(-1);atlas.battle(b);
    panel.querySelectorAll(".battle")[i]?.scrollIntoView({block:"nearest"});
    $("focusFight").title=state.frame.battles.length>1?"定位下一处交战":"定位交战";
}


function navigation(){
    const match=state.match,holder=$("perspectives");
    if(!match){holder.replaceChildren();return;}
    const focused=document.activeElement?.dataset?.scope,scroll=holder.scrollLeft;
    const choices=[];
    for(let i=-1;i<match.count;i++){
        const id=i<0?"god":"e"+i;
        const caption=i<0?"上帝视角":"E"+i;
        const b=button(null,()=>changeScope(id),null,i<0?"eye":null);
        b.dataset.scope=id;pressed(b,state.scope===id);
        if(i>=0){
            team(b,i);b.append(dot(i));
            const player=seat(i);
            b.append(span(caption,player?"tag":""));
            if(player)b.append(span(name(i)));
            const taken=model(i);
            if(taken)b.append(small("LLM","tag pilot"));
            b.title=caption+(taken?" · "+taken:"")+(state.points.length&&!available(state.points[state.idx],id)?" · 此点未记录":"");
        }else b.append(span(caption));
        choices.push(b);
    }
    holder.replaceChildren(...choices);holder.scrollLeft=scroll;
    if(focused)choices.find(b=>b.dataset.scope===focused)?.focus({preventScroll:true});
    const active=choices.find(b=>b.getAttribute("aria-pressed")==="true");
    if(active&&(active.offsetLeft+active.offsetWidth>holder.getBoundingClientRect().left+holder.clientWidth+holder.scrollLeft||
       active.offsetLeft<holder.getBoundingClientRect().left+holder.scrollLeft)){
        active.scrollIntoView({block:"nearest",inline:"nearest"});
    }
}
function coverage(){
    const v=state.frame;
    if(!v){txt("coverage","");txt("mapLabel","");show("mapLabel",false);return;}
    const n=v.tiles.filter(z=>!(z[4]&4)).length,total=v.height*v.width;
    const kind=v.coverage==="world"?"全球":v.coverage==="combined"?"合并视野":"当前可见";
    $("coverage").replaceChildren(span(kind+"  "),bold(count(n)),span(" / "+count(total)+" 格"));
    const info=v.coverage==="combined"?"旧档 · 仅合并当帧视野":isGod()?"全图":"E"+viewer()+" "+name(viewer())+" · 玩家视野";
    const tag=v.coverage==="world"?[v.cities.length+" 城",v.wars.length+" 组已知战争",v.battles.length+" 处交战"].join("   ·   "):
        "可见 "+count(n)+" 格  /  已探索 "+count(v.tiles.length)+" 格";
    $("mapLabel").replaceChildren(bold(info),span("　"+tag));show("mapLabel",true);
    earth.setAttribute("aria-label",info+"。第 "+v.turn+" 回合，"+tag);
}
const keyOf=p=>p?.frame==null?"T"+p?.turn:"F"+p.frame;
const available=(p,scope=state.scope)=>p&&(scope==="god"?p.god:p.seats.includes(Number(scope[1])));
function nextPoint(step,from=state.idx){
    for(let k=from+step;k>=0&&k<state.points.length;k+=step)if(available(state.points[k]))return k;
    return -1;
}
function showTime(index=state.idx){
    const p=state.points[index],v=state.frame,m=state.match;
    const live=!!m?.live;
    const turn=index===state.idx&&v?v.turn:p?.turn;
    const frame=index===state.idx&&v?v.frame:p?.frame;
    txt("turn",turn??"—");txt("tick",frame!=null?"F"+frame:"");
    const n=state.points.length;
    const back=nextPoint(-1,index),next=nextPoint(1,index);
    const paused=live&&liveTrack.paused;
    const moving=live?!paused:state.playing;
    const first=nextPoint(1,-1);
    const range=$("scrub");
    range.max=Math.max(n-1,1);range.value=Math.max(index,0);range.disabled=n<2;
    range.setAttribute("aria-valuetext",p?"第 "+turn+" 回合"+(frame!=null?"，帧 "+frame:""):"暂无记录");
    $("openSeek").disabled=live||!p||n<2;
    show("trends",!live&&p&&(m?.state==="SaveSeries"||n>=2));
    $("back").disabled=back<0;
    $("next").disabled=next<0;
    $("play").disabled=live?!liveTrack.frames.length:first<0||nextPoint(1,first)<0;
    $("speed").disabled=live?!paused:$("play").disabled;
    txt("speed",live?(paused?"回到实时":"实时"):state.speed+"×");
    $("speed").title=live?"回到实时画面":"切换播放速度";
    $("play").replaceChildren(icon(moving?"pause":"play"));
    const verb=live?(paused?"回到实时画面":"暂停同步"):state.playing?"暂停":"播放";
    $("play").title=verb;$("play").setAttribute("aria-label",verb);
    const marks=$("marks");marks.replaceChildren();
    if(n>1){
        const slots=Math.min(n,Math.max(2,Math.min(9,Math.floor(marks.clientWidth/68))));
        const same=state.points[0].turn===state.points.at(-1).turn;
        for(let k=0;k<slots;k++){
            const item=state.points[Math.round(k*(n-1)/(slots-1))];
            marks.append(span(same?keyOf(item):"T"+item.turn));
        }
    }
    if(live&&n===1)marks.append(span("当前视角的记录将随游戏推进"));
    txt("progress",live?(paused?"暂停 "+(index+1)+" / "+n:v?"已同步 "+liveTrack.lastSync:"等待画面"):p?(index+1)+" / "+n+" 记录点":"暂无记录");
    $("progress").title=live?"仅在前台同步当前视角":state.points.filter(x=>available(x)).length+" 个可用记录点";
}
// This strip remains visible beside every panel. Its inputs are discarded
// synchronously on a change of match, player, or unavailable frame.
function brief(v){
    const strip=$("fieldBrief");
    strip.replaceChildren();
    const focus=(pane)=>{wide(false);state.pane=pane;drawPanel();};
    const activity=v.activity.filter(t=>t.outcome!=="notice");
    const recent=activity[0];
    const f=state.focusIndex>0&&state.focusIndex<v.battles.length?state.focusIndex:0;
    const b=v.battles[f];
    if(b){
        const row=button(null,()=>{wide(false);battleAt(f);},"briefFight","battle");
        const city=v.cities.find(c=>c.at===b.at);
        row.append(bold((city?.name||"")+(city&&b.siege?" · ":"")+(b.siege?"围城":city?"":"交战")),
            span(watchPhase(b,s=>human(words,s))));
        if(watchActor(b)!=null)row.append(team(bold("E"+b.playing+" 行动","actor"),b.playing));
        else if(watchContest(b))
            row.append(small("攻 E"+b.a+" / 守 E"+b.b));
        if(v.battles.length>1)row.append(small((f+1)+"/"+v.battles.length));
        strip.append(row);
    }
    const live=v.runtime?.players||[];
    if(live.length){
        const progress=button(null,()=>focus("status"),"briefPlayers");
        for(const p of live){
            const status=stageLabel(p);
            const item=team(span("E"+p.seat+" "+status,"miniSeat"),p.seat);
            progress.append(item);
        }
        strip.append(progress);
    }
    const change=state.delta?.lines.find(([,s])=>s.startsWith("工事 ")||s.startsWith("可见部署 "));
    if(recent||change){
        const log=button(null,()=>focus("log"),"briefLog","activity");
        if(change)log.append(span(change[1]));
        else{
            const timed=state.match.live||state.points[state.idx]?.frame!=null;
            log.append(small(timed?"近期":"该回合"),dot(recent.seat),span("E"+recent.seat+" "+actionLabel(recent)));
        }
        strip.append(log);
    }
    show("fieldBrief",strip.childElementCount>0);
}
function display(v,reset){
    const previous=state.frame;
    state.frame=v;
    refreshLabels();
    if(state.match?.live&&v.runtime){
        state.render=v.runtime.mode;state.minimized=v.runtime.minimized;header();
    }
    state.delta=reset||state.lastIndex+1!==state.idx?null:changes(v,previous);
    state.lastIndex=state.idx;
    if(reset)state.focusIndex=-1;
    navigation();coverage();showTime();
    show("notice",false);show("focusFight",v.battles.length);show("openJournal",true);
    brief(v);
    atlas.load(v,reset);
    drawPanel(!reset);
    if(v.end&&!["None","NotEnded","Unknown"].includes(v.end))$("mapLabel").append(span(" · "+human(words,v.end)));

}
function announce(msg,retry=false){
    txt("noticeText",msg);show("retry",retry);show("notice",true);
}
function clear(msg,canRetry=false){
    tileAnchor=null;
    state.frame=null;state.delta=null;state.lastIndex=-1;state.focusIndex=-1;
    refreshLabels(true);
    atlas.clear();
    earth.setAttribute("aria-label","尚无画面");
    show("focusFight",false);show("layerPanel",false);show("openJournal",false);
    $("fieldBrief").replaceChildren();show("fieldBrief",false);
    $("layers").setAttribute("aria-expanded","false");
    navigation();coverage();drawPanel();showTime();announce(msg,canRetry);
}
function cancel(){
    state.seq++;
    state.req?.abort();state.req=null;
    clearTimeout(state.poll);state.poll=null;clearTimeout(state.playTimer);
    state.busy=false;
    $("stage").setAttribute("aria-busy","false");
}
function request(){
    cancel();
    state.busy=true;
    $("stage").setAttribute("aria-busy","true");
    const seq=state.seq,controller=new AbortController();
    state.req=controller;
    const cancelAfter=setTimeout(()=>controller.abort(),22000);
    return {signal:controller.signal,valid:()=>seq===state.seq,done:()=>{
        clearTimeout(cancelAfter);
        if(seq===state.seq){state.req=null;state.busy=false;$("stage").setAttribute("aria-busy","false");}
    }};
}
async function unpack(data){
    if(typeof data!=="string"||!data)throw new Error("Missing sample");
    const encoded=Uint8Array.fromBase64?Uint8Array.fromBase64(data):Uint8Array.from(atob(data),c=>c.charCodeAt(0));
    const stream=new Blob([encoded]).stream().pipeThrough(new DecompressionStream("gzip"));
    return await new Response(stream).json();
}
async function expandFrame(frame,args,job){
    const ref=frame.tileSource;
    if(!ref)return frame;
    if(frame.scope!==args.scope||!Array.isArray(frame.tileRows)||frame.tiles||
        !/^(turn_\d{1,9}|T\d{1,9}-F\d{1,9})$/.test(ref)||ref===args.point||
        !Number.isSafeInteger(frame.tileCount)||frame.tileCount<0||frame.tileCount>250000||
        frame.tileCount>frame.width*frame.height)throw new Error("Tile index");
    const key=[args.source,ref,args.scope].join("/");
    let base=tileAnchor?.key===key?tileAnchor:null;
    if(!base){
        const v=await unpack(offline.frames[key]);
        if(!Array.isArray(v.tiles)||v.tileSource||v.scope!==args.scope||v.width!==frame.width||v.height!==frame.height)
            throw new Error("Incorrect source");
        base={key,tiles:v.tiles,width:v.width,height:v.height};
        if(job.valid())tileAnchor=base;
    }
    if(base.width!==frame.width||base.height!==frame.height)throw new Error("Dimensions changed");
    const tiles=[];
    for(const row of frame.tileRows){
        if(row.length===8)tiles.push(row);
        else{
            const [start,len]=row;
            if(row.length!==2||!Number.isSafeInteger(start)||!Number.isSafeInteger(len)||len<1||start<0||
                start+len>base.tiles.length||tiles.length+len>frame.tileCount)throw new Error("Range");
            for(let j=0;j<len;j++)tiles.push(base.tiles[start+j]);
        }
    }
    if(tiles.length!==frame.tileCount)throw new Error("Missing tile");
    frame.tiles=tiles;
    delete frame.tileSource;delete frame.tileRows;delete frame.tileCount;
    return frame;
}
async function read(name,args,job){
    if(offline){
        if(name==="catalog")return offline.catalog;
        if(name==="points")return offline.points[args.source];
        const key=[args.source,args.point,args.scope].join("/");
        const data=name==="series"?offline.series?.[args.source+"/"+args.scope]:offline.frames[key];
        const item=await unpack(data);
        return name==="frame"?expandFrame(item,args,job):item;
    }
    const res=await fetch("/api/watch/"+name+"?"+new URLSearchParams(args),{
        signal:job.signal,cache:"no-store",credentials:"same-origin",redirect:"error"
    });
    if(!res.ok)throw new Error(String(res.status));
    return res.json();
}
function schedule(){
    if(state.busy||document.hidden||$("journal").open)return;
    clearTimeout(state.poll);clearTimeout(state.playTimer);
    if(state.match?.live){
        if(!liveTrack.paused)state.poll=setTimeout(()=>loadFrame(Math.max(0,state.points.length-1)),state.frame?3500:6500);
    }else if(state.playing){
        const next=nextPoint(1);
        if(next<0){pause();return;}
        state.playTimer=setTimeout(()=>loadFrame(next),1500/state.speed);
    }
}
function remember(){
    if(offline||!state.match)return;
    const args=new URLSearchParams({source:state.match.id,scope:state.scope});
    if(state.points[state.idx])args.set("point",state.points[state.idx].key);
    history.replaceState(null,"","?"+args);
}
function checkFrame(v,p,m,scope){
    if(scope!==state.scope||!v||!Array.isArray(v.activity)||v.activity.some(a=>
        !Number.isInteger(a.seat)||a.seat<0||a.seat>=m.count||!Object.hasOwn(outcomeName,a.outcome)||
        typeof a.name!=="string"||!/^[A-Za-z0-9_]{1,128}$/.test(a.name)||
        a.at!=null&&(!Number.isInteger(a.at)||a.at<0)||
        Object.keys(a).some(k=>!["seat","name","outcome","round","at"].includes(k))||
        a.round!=null&&(!Number.isInteger(a.round)||a.round<0)))throw new Error("activity");
    if(v.scope!==scope||(!m.live&&(v.turn!==p.turn||p.frame!=null&&v.frame!==p.frame))||
        !Array.isArray(v.tiles)||!Array.isArray(v.seats)||v.width<=0||v.height<=0)throw new Error("invalid");
    if(v.runtime!=null){
        const pilots=v.runtime.players;
        if(!Array.isArray(pilots)||pilots.some(p=>!Number.isInteger(p?.seat)||p.seat<0||p.seat>=m.count)||
            new Set(pilots.map(p=>p.seat)).size!==pilots.length||
            pilots.length&&!["Playing","Paused"].includes(v.runtime.stage))throw new Error("runtime seats");
    }
    if(v.nativeTurnLimit!=null&&(!Number.isSafeInteger(v.nativeTurnLimit)||v.nativeTurnLimit<1||v.nativeTurnLimit>=2147483647))
        throw new Error("game clock");
    if(v.podium!=null){
        const rows=v.podium.standings;
        if(scope!=="god"||!Number.isInteger(v.podium.turn)||v.podium.turn<v.turn||v.podium.turn>v.turn+1||
            !Array.isArray(rows)||rows.length!==m.count||new Set(rows.map(x=>x.seat)).size!==m.count||
            rows.some(x=>!Number.isInteger(x.seat)||x.seat<0||x.seat>=m.count||!Number.isFinite(x.fame)))
            throw new Error("invalid standings");
        if(v.podium.tieBreakAuditBadge!=null&&
            (typeof v.podium.tieBreakAuditBadge!=="string"||!Object.hasOwn(podiumAuditBadges,v.podium.tieBreakAuditBadge)))
            throw new Error("invalid podium audit badge");
    }
    if(v.seats.some(s=>!Number.isInteger(s.id)||s.id<0||s.id>=m.count||typeof s.participant!=="boolean"||
        s.warCounter!=null&&(!Number.isInteger(s.warCounter)||s.warCounter<0||s.warCounter>=m.count))||
        scope==="god"&&(v.seats.length!==m.count||v.seats.some(s=>!s.participant)))throw new Error("seat");
    // Legacy frames can contain values but no native permission. Redact before
    // caching, comparing, sorting, charting or rendering. Do not change a shared
    // roster used by another projection.
    if(scope!=="god"&&v.fameLeaderboardEnabled!==true)
        v.seats=v.seats.map(s=>({...s,rank:null,fame:s.id===viewer()?s.fame:null}));
    if(!coherentSight(v))throw new Error("Tile visibility");
    if(!coherentLateGame(v,m,scope))throw new Error("invalid lateGame");
    if(!coherentDiplomacy(v))throw new Error("inconsistent diplomacy");
    const privateSeat=["control","warCounter","nextCulture","confirmed","reputation","exchanges","money","net","science",
        "influence","population","cities","armies","stars","needed","air","ready"];
    if(scope!=="god"&&(v.seats.some(s=>s.id!==viewer()&&(s.blockers?.length||privateSeat.some(k=>s[k]!=null)))||
        v.cities.some(c=>c.seat!==viewer()&&(c.people!=null||c.production!=null||c.original!=null))||v.coverage!=="player"||!v.seats.some(s=>s.id===viewer()&&s.participant)||
        v.seats.some(s=>s.participant&&s.id!==viewer())||v.activity.some(a=>a.seat!==viewer())||
        (v.runtime?.players||[]).some(a=>a.seat!==viewer())||
        v.battles.some(b=>(b.sides||[]).some(x=>x.seat!==viewer())||
            !b.participant&&(b.sides?.length||b.arena?.length||b.points?.length))||
        v.resources.some(a=>a.seat!==viewer())||v.forces.some(a=>a.seat!==viewer()&&(a.operation||a.turns!=null))||(v.accounts||[]).some(a=>a.seat!==viewer())||
        (v.projects||[]).some(a=>a.seat!==viewer())))throw new Error("scope");
}
async function loadFrame(index,reset=false){
    const p=state.points[index],m=state.match,scope=state.scope;
    if(!p||!m)return;
    const job=request();
    state.idx=index;remember();
    if(!available(p)){
        job.done();pause();clear("这个记录点没有保存该视角。可用前后按钮查找同一席的记录。");return;
    }
    if(reset||!state.frame)clear("正在读取"+(isGod()?"全局":"E"+viewer())+"画面…");
    else if(!m.live){txt("progress","读取 "+keyOf(p));$("scrub").value=index;}
    try{
        const v=await read("frame",{source:m.id,point:p.key,scope},job);
        if(!job.valid())return;
        checkFrame(v,p,m,scope);
        if(m.live)rememberLive(v);
        display(v,reset);
    }catch(err){
        if(!job.valid())return;
        state.playing=false;
        if(m.live){clearLive();state.points=[nowPoint(m)];state.idx=0;}
        clear(m.live?"当前对局正在切换或已离线。可刷新目录查看其他对局。":"记录暂时无法校验。请重试或切换记录点。",true);
    }finally{
        job.done();if(job.valid())schedule();
    }
}
function changeScope(scope){
    if(!state.match||!validScope(scope)||scope===state.scope||scope!=="god"&&+scope[1]>=state.match.count)return;
    journal.reset();seek.reset();const waiting=!state.points.length;
    cancel();clearLive();state.playing=false;state.scope=scope;
    if(state.match.live){state.points=[nowPoint(state.match)];state.idx=0;header();}
    clear("正在切换视角…");
    if(waiting){selectMatch(state.match.id);return;}
    loadFrame(Math.max(0,state.idx),true);
}
function pause(){clearTimeout(state.playTimer);state.playing=false;showTime();}
function togglePlay(){
    if($("play").disabled)return;
    if(state.match?.live){
        if(liveTrack.paused)follow();else seekLive(state.idx);
        return;
    }
    if(state.playing){pause();return;}
    state.playing=true;showTime();
    const target=nextPoint(1);
    loadFrame(target<0?nextPoint(1,-1):target);
}
function step(dir){
    const k=nextPoint(dir);
    if(k<0)return;
    if(state.match?.live)seekLive(k);else{pause();loadFrame(k);}
}
function label(m,scope,frame){
    const d=new Date(m.date);
    const date=m.title==="历史对局"&&Number.isFinite(d.getTime())?" "+d.toLocaleString("zh-CN",{month:"2-digit",day:"2-digit",hour:"2-digit",minute:"2-digit",hour12:false}):"";
    const range=m.live?" · T"+(frame?.scope===scope?frame.turn:m.last):
        m.first>0?" · T"+m.first+(m.last>m.first?"–"+m.last:""):"";
    const title=m.title+date+range;
    // All select options remain in the DOM across perspective changes.
    // The global roster belongs only in the operator's overview.
    if(scope!=="god")return title;
    const names=registered(m,scope,frame).map(p=>modelId(p.model));
    if(!names.length)return title;
    const ids=[...new Set(names.filter(Boolean))];
    if(!ids.length)return "LLM（模型未记录） · "+title;
    const missing=names.includes("");
    if(ids.length===1&&!missing)return "登记模型 "+ids[0]+" · "+title;
    return (ids.length>1?"混合模型":"LLM")+(missing?"（部分未记录）":"")+" · "+title+" · "+ids.join(" / ");
}
function refreshLabels(all=false){
    const menu=$("source");
    if(!state.matches.length){menu.replaceChildren();menu.removeAttribute("title");return;}
    if(all)for(const [i,m] of state.matches.entries()){
        const option=menu.options[i];
        if(option)option.textContent=label(m,state.scope);
    }
    const option=menu.selectedOptions[0];
    if(!option||option.value!==state.match?.id){menu.removeAttribute("title");return;}
    const text=label(state.match,state.scope,state.frame);
    if(option.textContent!==text)option.textContent=text;
    menu.title=text;
}
function header(){
    const m=state.match;if(!m)return;
    txt("status",m.live?(liveTrack.paused?"暂停":"实时"):offline?"离线回放":"回放");$("status").classList.toggle("live",m.live);
    show("render",!!(m.live&&state.render));
    txt("render",m.live?(state.render==="ZeroRender"?"零渲染":state.render||"")+(state.minimized?" · 已最小化":""):"");
}
async function selectMatch(id,at){
    const match=state.matches.find(m=>m.id===id);if(!match)return;
    journal.reset();seek.reset();
    const job=request();clearLive();state.playing=false;state.match=match;state.points=[];state.idx=-1;
    $("source").value=match.id;header();
    if(!isGod()&&viewer()>=match.count){
        job.done();clear("此对局没有这个席位。请选择可用视角。");return;
    }
    clear("正在整理时间轴…");
    try{
        const pts=match.live?[nowPoint(match)]:
            await read("points",{source:id},job);
        if(!job.valid())return;
        state.points=pts;
        let index=pts.findIndex(p=>p.key===at);
        if(at?.startsWith("turn:")){
            index=pts.findIndex(p=>p.turn===Number(at.slice(5)));
            if(index<0){clear("本次回放没有保存这个回合。请从菜单重新选择。");return;}
        }
        if(index<0)index=nextPoint(1,-1);
        if(index<0)index=pts.length?0:-1;
        if(index<0){clear("该对局暂时没有可用记录。",true);return;}
        job.done();loadFrame(index,true);
    }catch(err){
        if(job.valid())clear("无法读取时间轴，请重试。",true);
    }finally{job.done();}
}
async function catalog(first=false){
    journal.reset();seek.reset();
    const prev=first?query.get("source"):state.match?.id;
    const point=first?(query.get("point")||offline?.initial):state.points[state.idx]?.key;
    const job=request();
    clearLive();state.match=null;state.points=[];state.idx=-1;state.playing=false;state.matches=[];
    clear("正在读取对局目录…");show("render",false);
    try{
        const data=await read("catalog",{},job);
        if(!job.valid())return;
        state.render=data.render;state.minimized=data.minimized;
        const matches=state.matches=[data.live,...data.matches].filter(Boolean);
        options($("source"),matches.map(m=>[m.id,label(m,state.scope)]));
        if(first&&query.has("bank")){
            const key=query.get("bank"),items=matches.filter(m=>m.seriesKey===key&&m.state==="SaveSeries");
            if(items.length!==1||!/^[a-f0-9]{24}$/.test(key)||!/^\d+$/.test(query.get("turn")||"")){
                txt("status","未匹配");clear("存档分支不匹配。请从菜单中选择回放。");return;
            }
            job.done();selectMatch(items[0].id,"turn:"+query.get("turn"));return;
        }
        const match=matches.find(m=>m.id===prev)??matches[0];
        if(!match){txt("status","待机");clear("游戏尚未开局，暂无回放。",true);return;}
        job.done();selectMatch(match.id,match.id===prev||!prev?point:null);
    }catch(err){
        if(job.valid()){txt("status","离线");clear("观战服务暂时不可用。",true);}
    }finally{job.done();}
}


function showLayers(on){
    show("layerPanel",on);$("layers").setAttribute("aria-expanded",String(on));
}
function wide(on){
    $("arena").classList.toggle("wide",on);
    $("expand").title=on?"恢复侧栏":"展开地图";$("expand").setAttribute("aria-label",$("expand").title);
    pressed($("expand"),on);
}
const journal=installWatchJournal({state,$,listen,el,div,small,span,bold,button,pressed,available,read,check:checkFrame,
    words:s=>human(words,s),percent:perc,actionLabel,pause,liveTrack,seekLive,loadFrame,follow,wide});
const seek=installWatchSeries({state,$,show,txt,el,listen,options,count,color,dot,available,read,loadFrame,pause,era,
    editorFile:offline?.editorFile,
    describeCulture:raw=>human(cname,raw?.replace(/^Civilization_Era\d+_/,""))});
listen("source",e=>selectMatch(e.target.value),"change");
listen("sync",()=>catalog());
listen("retry",()=>state.match&&!state.match.live&&state.points.length?loadFrame(state.idx,true):catalog());
listen("play",togglePlay);listen("back",()=>step(-1));listen("next",()=>step(1));
listen("speed",()=>{
    if(state.match?.live){follow();return;}
    state.speed=({1:2,2:4,4:.5,.5:1})[state.speed];txt("speed",state.speed+"×");
    if(state.playing)schedule();
});
listen("scrub",e=>{
    const n=+e.target.value;
    if(state.match?.live)seekLive(n);else {pause();showTime(n);}
},"input");
listen("scrub",e=>{const n=+e.target.value;if(state.match?.live)seekLive(n);else{pause();loadFrame(n);}},"change");
listen("tabs",e=>{
    const b=e.target.closest("[data-pane]");if(!b)return;
    state.pane=b.dataset.pane;drawPanel();
});
listen("layers",()=>showLayers($("layerPanel").hidden));
document.querySelectorAll("[data-layer]").forEach(b=>b.addEventListener("change",()=>atlas.change(b.dataset.layer,b.checked)));
listen("fit",()=>{atlas.pick(-1);atlas.fit();});
listen("plus",()=>atlas.zoom(1.48));listen("minus",()=>atlas.zoom(1/1.48));
listen("expand",()=>wide(!$("arena").classList.contains("wide")));
listen("unpin",()=>atlas.pick(-1));
listen("focusFight",()=>{
    if(state.frame?.battles?.length)battleAt((state.focusIndex+1)%state.frame.battles.length);
});
listen("showGuide",()=>{$("guide").showModal();pause();});
listen("hideGuide",()=>$("guide").close());
document.addEventListener("pointerdown",e=>{
    if(!e.target.closest("#layers,#layerPanel"))showLayers(false);
});
document.addEventListener("keydown",e=>{
    if(e.defaultPrevented||e.metaKey||e.altKey||e.ctrlKey||e.isComposing||$("guide").open||$("seekPanel").open||$("journal").open)return;
    if(e.key==="Escape"){
        if(!$("layerPanel").hidden)showLayers(false);
        else if(!$("inspector").hidden)atlas.pick(-1);
        else wide(false);
        return;
    }
    if(e.target.closest?.("input,select,textarea")||e.key===" "&&e.target.closest?.("button,a"))return;
    const k=e.key.toLowerCase();
    if(k===" ")togglePlay();
    else if(k==="arrowleft")step(-1);
    else if(k==="arrowright")step(1);
    else if(k==="j")seek.open();
    else if(k==="k")journal.open();
    else if(k==="g")changeScope("god");
    else if(/^\d$/.test(k))changeScope("e"+k);
    else if(k==="f")$("fit").click();
    else if(k==="b")$("focusFight").click();
    else return;
    e.preventDefault();
});
document.addEventListener("visibilitychange",()=>{
    if(document.hidden){clearTimeout(state.poll);clearTimeout(state.playTimer);}
    else if(state.match?.live&&!state.busy&&!liveTrack.paused&&!$("journal").open)follow();
    else schedule();
});
window.addEventListener("resize",()=>{showTime();navigation();});
catalog(true);
})();
