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
const count=x=>Number.isFinite(x)?x.toLocaleString("en-US",{maximumFractionDigits:1}):"—";
const exact=x=>Number.isFinite(x)?x.toLocaleString("en-US",{maximumFractionDigits:12}):"Unrecorded";
const perc=x=>Number.isFinite(x)?count(x*100)+"%":"—";
const signed=x=>Number.isFinite(x)&&x>0?"+"+count(x):count(x);
const human=(dict,word)=>Object.hasOwn(dict,word)?dict[word]:String(word||"").replace(/([a-z])([A-Z])/g,"$1 $2").replaceAll("_"," ");

const cname={
    DefaultTribe:"Tribe",Phoenicia:"Phoenicia",ZhouChina:"Zhou",MycenaeanCivilization:"Mycenae",Assyria:"Assyria",AksumiteEmpire:"Aksum",
    Carthage:"Carthage",Goths:"Goths",Huns:"Huns",AztecEmpire:"Aztecs",FrankishKingdom:"Franks",Mississippi:"Mississippians",
    MongolEmpire:"Mongols",CaribbeanPirates:"Caribbean Pirates",OttomanEmpire:"Ottomans",PolishKingdom:"Poland",VenetianRepublic:"Venice",
    AfsharidPersia:"Afsharid Persia",Germany:"Germany",Siam:"Siam",ZuluKingdom:"Zulu",Brazil:"Brazil",India:"India",Turkey:"Turkey",USSR:"USSR",USA:"United States"
};
const rname={Horses:"Horses",Copper:"Copper",Iron:"Iron",Saltpetre:"Saltpeter",Coal:"Coal",Oil:"Oil",Aluminium:"Aluminum",Uranium:"Uranium",Salt:"Salt",Sage:"Sage",Coffee:"Coffee",Tea:"Tea",Saffron:"Saffron",Dye:"Dye",Ebony:"Ebony",Marble:"Marble",Obsidian:"Obsidian",Silk:"Silk",Incense:"Incense",Porcelain:"Porcelain",Pearls:"Pearls",Gold:"Gold",Gemstone:"Gemstones",Ambergris:"Ambergris",Papyrus:"Papyrus",Lead:"Lead",Mercury:"Mercury",Silver:"Silver",Weapons:"Weapons",Pharmaceuticals:"Pharmaceuticals","Salted Beef":"Salted beef",Paper:"Paper"};

Object.assign(cname,{
    AncientGreece:"Ancient Greece",Babylon:"Babylon",EgyptianKingdom:"Ancient Egypt",HarappanCivilization:"Harappans",KhmerEmpire:"Khmer",
    MauryaEmpire:"Mauryans",MayaCivilization:"Maya",MedievalEngland:"England",MughalEmpire:"Mughals",OlmecCivilization:"Olmecs",
    Persia:"Persia",UmayyadCaliphate:"Umayyads",Holland:"Dutch",RomanEmpire:"Rome",China:"China",Japan:"Japan",France:"France",
    GreatBritain:"Great Britain",BritishEmpire:"British Empire",RussianEmpire:"Russia",Mexico:"Mexico",Australia:"Australia",Sweden:"Sweden",
    Joseon:"Joseon",ByzantineEmpire:"Byzantium",Norsemen:"Norsemen",ChinaMing:"Ming",Celts:"Celts",AncientRome:"Ancient Rome",
    AchaemenidPersia:"Achaemenid Persia",CelticTribes:"Celts",YamatoJapan:"Yamato",CarthaginianEmpire:"Carthage"
});
const words={
    ActiveBattle:"Battle pending",SurrenderTerms:"Surrender terms",NarrativeEvent:"Narrative event",PendingEvent:"Pending event",
    TechnologyResearch:"Choose technology",EraEvolution:"Era transition",CityConstruction:"City construction",DiplomaticDemand:"Diplomatic demand",
    ActiveSiege:"Siege",Siege:"Siege",SiegeContinued:"Siege continues · waiting for next turn",Observed:"Battle observed",
    Initialized:"Battle initialized",Start:"Battle started",Unstack:"Unstacking units",UnstackAcknowledge:"Confirm unstacking",
    DeploymentAcknowledge:"Confirm deployment",WaitingSandboxTurnBegin:"Waiting for next turn",WaitingStrike:"Awaiting strike",
    InstantResolve:"Instant resolution",DefenderEmpty:"No defending units",DefenderRetreat:"Defender retreated",AttackerRetreat:"Attacker retreated",
    Result:"Result",ResultAcknowledge:"Confirm result",Cancelled:"Canceled",ContenderRound:"In combat",ContenderRoundAcknowledge:"Confirm round",
    Deployment:"Deployment",Confirmation:"Awaiting confirmation",Finished:"Battle ended",Ocean:"Ocean",CoastalWater:"Coastal water",Lake:"Lake",
    Forest:"Forest",WoodLand:"Woodland",Prairie:"Prairie",DryGrass:"Dry grass",Sterile:"Barren land",Mountain:"Mountain",StoneField:"Stone field",
    RockyField:"Rocky field",CityTerrain:"Urban area",CityCenter:"City center",AdministrativeCenter:"Administrative center",Industry:"Makers Quarter",
    Food:"Farmers Quarter",Money:"Market Quarter",Science:"Research Quarter",Military:"Garrison",Airfield:"Airfield",Harbour:"Harbor",Luxury:"Artisans Quarter",
    PublicOrder:"Commons Quarter",HolySite:"Holy Site",Spies:"Spies",Janissaries:"Janissaries",Halberdiers:"Halberdiers",Knights:"Knights",
    MississippiHeadHunters:"Head Hunters",Draftees:"Draftees",MainBattleTanks:"Main battle tanks",ArmouredPersonnelCarriers:"Armored personnel carriers",
    Riflemen:"Riflemen",Commandos:"Commandos",SiegeHowitzers:"Siege howitzers",Militia:"Militia",Archers:"Archers",Swordsmen:"Swordsmen",
    city_queue:"City queue",move_army:"Move army",end_turn:"End turn",inspect_definition:"Look up definition",
    siege_command:"Siege order",battle_command:"Battle order",develop_deposit:"Develop deposit",surrender_terms:"Surrender terms",
    BattleAftermath:"Battle ended",BattleLost:"Battle lost",BattleWon:"Battle won",CityOwnerChanged:"City changed hands",
    ResourceTraded:"Resource traded",DemandCreated:"Demand made",DemandsReceived:"Demands received",
    attach_outpost:"Attach outpost",army_transfer:"Transfer units",adopt_religion:"Adopt religion",repeal_civic:"Repeal civic",research_queue:"Research queue",city_buyout:"City buyout",diplomacy:"Diplomacy",
    battle_preview:"Preview battle",city_workers:"Assign workers",resolve_event:"Resolve event",army_upkeep:"Army upkeep",trade_buy:"Buy resources",
    use_affinity:"Use affinity",send_message:"Send message",attack:"Attack",found_outpost:"Found outpost",grievance:"Manage grievances",
    air_command:"Air order",auto_explore:"Auto-explore",city_admin:"City management",enact_civic:"Enact civic",upgrade_outpost:"Upgrade outpost",
    advance_era:"Advance era",end_battle_round:"End battle round",view_report:"View report",send_diplomatic_message:"Diplomatic message",
    ReligiousConversionStarted:"Religious conversion started",ReligiousConversionEnded:"Religious conversion ended",DiplomaticReaction:"Diplomatic response",
    DiplomaticStateChanged:"Relations changed",OpponentBadgeUpdated:"Rival badge changed",WarDeclared:"War declared",PopulationGain:"Population grew",
    StatusCategoryCanceled:"Status ended",TechnologyCompleted:"Research completed",YourMoraleLow:"Low morale",
    WarDeclaredBetweenThirdParties:"War between other empires",AllianceEndedBetweenThirdParties:"Alliance between other empires ended",
    PopulationLossStarvation:"Population lost to starvation",OpponentMoraleLow:"Rival morale low",WarAllOutWarStarted:"All-out war began",
    EraStarUnlocked:"Era Star earned",CuriosityCollected:"Curiosity collected",GrievanceAvailable:"Grievance available",StealthActivity:"Stealth activity",
    ArmyNewlyLostAtSea:"Army lost at sea",CompetitiveDeedLocked:"Competitive deed locked",CulturalOsmosisEventTriggered:"Cultural osmosis event",
    NeolithicObjectives:"Neolithic objectives",ArtificialWonderCompletedByYou:"Wonder completed",PollutionTerritoryIncreased:"Territory pollution increased",
    claim_wonder:"Claim wonder",rename_entity:"Rename",change_unit_spawn_position:"Change spawn point",
    detach_territory:"Detach territory",pick_tenet:"Choose tenet",army_cursor_order:"Army tile order",
    army_action:"Army action",agent_action:"Agent action",acknowledge_report:"Acknowledge report",
    minor_action:"Independent people",map_ping:"Map ping",consulate_action:"Consulate action",
    congress_action:"Congress",culture_transition:"Culture transition"
};
const opsLabel={StealingTerritory:"Annexing territory",Ransacking:"Ransacking",CuttingForest:"Clearing forest",
    StealingTrade:"Stealing trade",Infiltrating:"Infiltrating",Infiltrated:"Infiltrated"};
const operationText=a=>human(opsLabel,a.operation)+(a.turns!=null?" · Turns left: "+a.turns:"");
const era=["Neolithic","Ancient","Classical","Medieval","Early Modern","Industrial","Contemporary"];
const terrain=z=>human(words,z.type)||"Unknown terrain";
const unit=v=>human(words,v?.split("_").at(-1))||"Unit";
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
    liveTrack.lastSync=new Date().toLocaleTimeString("en-US",{hour12:false});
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
    return p?modelId(p.model)||"LLM (model unrecorded)":"";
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
    return key&&Object.hasOwn(cname,key)?cname[key]:human({},key)||"Unverified";
}
function nextChoice(s){
    if(s?.nextCulture==null)return "";
    const target=s.culture===s.nextCulture?"Keep current culture":cultureLabel(s.nextCulture);
    return (s.confirmed===true?"Confirmed · ":s.confirmed===false?"Provisional · ":"Selected · ")+target;
}
function name(i){
    if(i==null||i<0)return "Unknown";
    if(i>=state.match?.count){
        const people=state.frame?.peoples?.find(p=>p.id===i);
        if(people?.name?.match(/^Rebels from/i))return "Rebels";
        return people?.name||"Independent people";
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
    if(z.sight)return "Battlefield contact";
    if(z.fog)return terrain(z)+" · Explored";
    return z.city?.name||feature(z.district)||feature(z.deposit)||terrain(z);
}
function pin(z){
    const box=$("tileFacts");
    box.replaceChildren();
    show("inspector",!!z);
    if(!z)return;
    const row=(label,v)=>box.append(div("line",span(label,"muted"),span(v)));
    box.append(el("h3",describe(z)));
    row("Coordinates",coord(z.id));
    if(!z.sight)row("Terrain",terrain(z)+(z.river?" · River":"")+"  /  Elevation "+(z.elev??"unrecorded"));
    if(z.fog)row("Visibility","Out of sight");
    if(z.seat>=0&&!z.fog)box.append(div("line",span("Territory","muted"),side(z.seat)));
    if(z.city?.occupied){
        row("City status","Occupied");
        if(z.city.original!=null)row("Original owner",name(z.city.original));
        if(z.city.production!=null)row("Production",z.city.production?"Available":"Unavailable");
    }else if(z.city?.besieged)row("City status","Under siege");
    if(z.city?.people!=null)row("City population",count(z.city.people));
    for(const p of state.frame.projects||[])if(p.at===z.id)row(p.kind==="city"?"In production":"Shared project",p.name);
    if(z.district)row("District",feature(z.district));
    if(z.deposit)row("Resource",feature(z.deposit));
    for(const a of z.forces){
        if(a.operation)row("Operation",operationText(a));
        row(name(a.seat)+(a.kind==="air"?" · Air force":" · Army"),(a.count==null?"":count(a.count)+" units  ")+(a.strength==null?"":"Strength "+exact(a.strength)));
    }
    for(const u of z.units||[])row(u.sightOnly?"Battlefield contact":"Combatant",name(u.seat)+" · "+unit(u.unit)+"  "+perc(u.health));
    if(z.wall)row("Fortification health",perc(z.wall.health));
    if(z.point)row("Capture point",z.point.holder<0?"Neutral":name(z.point.holder));
    if(z.arena&&!z.point)row("Battlefield","Inside the visible combat zone");
    if(z.battle)box.append(button("View battle",()=>battleAt(state.frame.battles.indexOf(z.battle)),"jump","target"));
}
function hover(z,x,y){
    const box=$("tip");
    if(!z){show("tip",false);box.replaceChildren();return;}
    const info=[z.units?.length>1?"Units in combat "+z.units.length:z.unit&&unit(z.unit.unit)+" "+perc(z.unit.health),describe(z),z.seat>=0&&name(z.seat),coord(z.id)];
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
const stages={Native:"Native AI in progress",Setup:"Setting up scenario",Held:"Paused at handoff",Playing:"Model turn",
    Result:"Paused at result",Paused:"Experiment paused",Stopped:"Experiment interrupted",Completed:"Experiment complete"};
const workNames={Request:"Awaiting model",Executing:"Processing response",Submitted:"Turn submitted",
    Responded:"Phase complete",Budget:"Phase limit reached",ProviderFailed:"Model call failed",
    Expired:"Response expired",Interrupted:"Processing interrupted",WaitingForOpponent:"Waiting for opponent",InputLimit:"Input limit exceeded. Nothing sent."};
const outcomeName={ok:"Success",blocked:"Blocked",pending:"Unverified",expired:"Expired",notice:"Notice"};
const podiumAuditBadges={
    "truncated-tie-order-differs-from-decimal":"Audit note: Native tie order after truncation differs from the ranking by decimal Fame. Native ranks retained.",
    "native-order-differs-from-truncated-tie-rule":"Audit note: Native ranks differ from the tie rule for truncated scores. Native ranks retained."
};
// A tool label is metadata. Never fall back to arbitrary text from an activity row.
const actionName=a=>Object.hasOwn(words,a.name)?words[a.name]:a.outcome==="notice"?"Game notice":"Other tool";
const actionLabel=a=>actionName(a)+" · "+outcomeName[a.outcome];
function progressReport(){
    const frame=state.frame,r=frame?.runtime,end=frame?.podium;
    if(isGod()&&end){
        const board=div("runState resultBoard",div("line",bold("Final standings"),small("Result T"+end.turn)));
        for(const [i,row] of end.standings.entries()){
            const label=div("line finalName",small(String(i+1)),dot(row.seat),span("E"+row.seat),span(name(row.seat)));
            const score=Number(row.fame).toLocaleString("en-US",{maximumFractionDigits:12});
            board.append(div("line finalScore",label,bold(score)));
        }
        if(end.tieBreakAuditBadge!=null&&Object.hasOwn(podiumAuditBadges,end.tieBreakAuditBadge))
            board.append(small(podiumAuditBadges[end.tieBreakAuditBadge],"auditBadge"));
        board.append(small("Final ranks and Fame come from the game. The map and seat cards use T"+frame.turn+" records."));
        panel.append(board);
        return;
    }
    const limit=frame?.nativeTurnLimit;
    if(!r||!Object.hasOwn(stages,r.stage)){
        if(limit>0)panel.append(div("runState",div("line",bold("Turn limit"),small("Turn "+frame.turn+" / "+limit))));
        return;
    }
    const target=limit>0&&frame.turn<=limit?"T"+frame.turn+" / "+limit:"T"+frame.turn;
    const box=div("runState",div("line",bold(stages[r.stage]),small(target)));
    if(limit>0&&frame.turn<=limit){
        const scale=el("progress");scale.max=limit;scale.value=frame.turn;
        scale.setAttribute("aria-label","Turn progress");
        box.append(scale);
    }
    if(isGod()&&r.target>frame.turn&&(!limit||r.target<=limit))
        box.append(small("Experiment stops at T"+r.target));
    if(r.stage==="Playing"&&r.players.length){
        const pending=r.players.filter(p=>p.stage==="Request").length;
        box.append(small(isGod()?r.players.length+" model seats"+(pending?" · "+pending+" awaiting replies":""):
            "Showing this seat’s decisions only"));
    }else if(r.stage==="Held")box.append(small("Awaiting scenario review or player handoff"));
    else if(r.stage==="Result")box.append(small("Experiment stop turn reached"));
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
            chips.push("Civic vote"+(Number.isInteger(cong.civicBallotCount)?" ("+cong.civicBallotCount+" votes)":""));
        if(Number.isInteger(cong.activeCrisisCount)&&cong.activeCrisisCount>0)
            chips.push("Crisis votes "+cong.activeCrisisCount);
        if(Number.isInteger(cong.consensusCount)&&cong.consensusCount>0)
            chips.push("Consensus "+cong.consensusCount);
        if(!chips.length&&(cong.civicVoteUnlocked===true||cong.crisisVoteUnlocked===true||cong.consensusUnlocked===true))
            chips.push("Congress unlocked");
    }
    const am=lg.airAndMissiles;
    if(am){
        const showAir=strikes.length>0||am.ownSquadrons>0||am.visibleForeignSquadrons>0||am.visibleAirports>0||am.visibleMissileSilos>0;
        if(showAir){
            if(Number.isInteger(am.ownSquadrons))chips.push((isGod()?"All squadrons ":"Own squadrons ")+am.ownSquadrons);
            if(!isGod()&&Number.isInteger(am.visibleForeignSquadrons))chips.push("Visible rival squadrons "+am.visibleForeignSquadrons);
            if(Number.isInteger(am.visibleAirports))chips.push("Visible airports "+am.visibleAirports);
            if(Number.isInteger(am.visibleMissileSilos))chips.push("Visible silos "+am.visibleMissileSilos);
        }
    }
    if(!strikes.length&&!chips.length)return;
    const box=div("runState lateGameStrip",div("line",bold(strikes.length?"Nuclear alerts and late game":"Late game"),
        small(strikes.length?strikes.length+" strike alerts":"Visible summary")));
    for(const st of strikes){
        const canceled=st.canceled===true||st.isCanceled===true;
        const from=Number.isInteger(st.instigator)?"E"+st.instigator:"Unknown";
        const to=Number.isInteger(st.target)?"E"+st.target:"Unknown";
        const countdown=canceled?"Canceled":
            Number.isInteger(st.turnsUntilDetonation)?(st.turnsUntilDetonation>=0?"T-"+st.turnsUntilDetonation:"Due T"+st.turnsUntilDetonation):
            Number.isInteger(st.turnToTrigger)?"Trigger T"+st.turnToTrigger:"Unknown timer";
        const extra=Number.isInteger(st.radius)?" · Radius "+st.radius:"";
        const hasSite=Number.isInteger(st.at)&&st.at>=0;
        const row=hasSite?button(null,()=>locate(st.at),"locator nukeRow"):div("line nukeRow");
        row.append(span("Nuclear strike "+from+" → "+to+extra),
            small(hasSite?coord(st.at):"Target tile undisclosed","muted"),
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
    p.age>900&&["Request","Executing","WaitingForOpponent"].includes(p.stage)?"Progress unconfirmed":workNames[p.stage];
function progressDetail(p){
    if(!p||!Object.hasOwn(workNames,p.stage))return null;
    const phase=(p.reply===true?"Follow-up decision":p.reply===false?"Regular decision":"Decision")+
        (p.round>0?" · Round "+p.round:"");
    const duration=!Number.isFinite(p.age)?null:p.age<60?p.age+" s":Math.floor(p.age/60)+" m "+p.age%60+" s";
    const ongoing=["Request","Executing","WaitingForOpponent"].includes(p.stage);
    const status=stageLabel(p);
    const color=["ProviderFailed","Interrupted","Expired","Budget","InputLimit"].includes(p.stage)?"bad":ongoing?"accent":"good";
    const box=div("pilotDetail",div("line",span(status,color),small(phase)),
        div("line",small("Changes confirmed this phase: "+count(p.verified)),small(!duration?"":ongoing?"Waiting "+duration:duration+" ago")));
    return tooltip(box,(p.phase>0?"Decision phase "+p.phase+". ":"")+"Each queue batch counts as one change. Times are relative to this sample.");
}
function seatCard(s,top){
    const id=s.id,card=team(div("card"),id);
    const sub=small("E"+id,"tag");
    const score=div("score",div("row",dot(id),sub,bold(name(id),"title")),tooltip(bold(count(s.fame),"num"),exact(s.fame)));
    if(isGod()){
        const enter=button(null,()=>changeScope("e"+id),"score");
        enter.append(...score.children);enter.title="Switch to E"+id+" view";card.append(enter);
    }else card.append(score);
    const status=[era[s.era],s.alive===false?"Eliminated":s.ready?"Ready":""].filter(Boolean).join(" · ");
    const who=model(id)||(state.match?.state==="SaveSeries"?"Native AI":"");
    const rank=isGod()&&Number.isSafeInteger(s.rank)&&s.rank>=0?"Fame rank "+(s.rank+1):"";
    if(who||rank||status)card.append(div("line model",span([who,rank].filter(Boolean).join(" · ")),span(status)));
    if(s.fame!=null&&top>0)card.append(meter(id,s.fame,top));
    const stats=div("entries");
    tally(stats,"Cities",s.cities);tally(stats,"Armies",s.armies);
    tally(stats,"Treasury",s.money,s.money<0?"bad":"");
    stats.append(div("value",small("Net income"),tooltip(span(signed(s.net),s.net<0?"bad":s.net>0?"good":""),exact(s.net))));
    if(!isGod()){
        tally(stats,"Influence",s.influence);tally(stats,"Science",s.science);
        tally(stats,"City pop.",s.population);tally(stats,"Air units",s.air);
        if(s.stars!=null)stats.append(div("value",small("Era Stars"),span(count(s.stars)+(s.needed>0?" / "+s.needed:""))));
        if(state.frame.fameLeaderboardEnabled===true)
            stats.append(div("value",small("Fame rank"),span(s.rank==null?"—":"#"+(s.rank+1))));
    }
    card.append(stats);
    if(Number.isSafeInteger(s.warCounter)){
        const line=div("flagline warStatus",tooltip(span("Direct wars "+s.warCounter),"The game counts direct wars. Vassal ties can bring in additional opponents."));
        const linked=state.frame.wars.filter(w=>w.a===id||w.b===id);
        if(linked.length>s.warCounter)line.append(span("Visible opponents "+linked.length));
        card.append(line);
    }
    if(s.control){
        const c=s.control;
        const line=div("flagline cityStatus",span("Managed: "+count(c.managed)));
        if(c.captured)line.append(span("Occupying: "+count(c.captured)));
        if(c.occupied)line.append(span("Occupied by rivals: "+count(c.occupied)));
        card.append(line);
    }
    if(s.reputation?.length){
        const tag={Monster:"Monster",Hero:"Hero",Warrior:"Warrior",Pacifist:"Pacifist",Thief:"Thief",Merchant:"Merchant"};
        const line=div("flagline badges");
        for(const b of s.reputation){
            const lineText=human(tag,b.name)+" · Level "+b.level+(b.remaining!=null?" · Turns left: "+b.remaining:"");
            line.append(tooltip(span(lineText),"Diplomatic badge · "+b.name));
        }
        card.append(line);
    }
    const choice=nextChoice(s);
    if(choice)card.append(tooltip(div("line nextCulture",span(choice),small(s.confirmed?"Effective at turn resolution":"Next era")),
        "Current culture: "+name(id)+". Changes only after the era transition."));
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
    detail.append(el("summary","Resource sources · "+goods.length+" types"+(gaps?" · "+gaps+" shortfalls":"")));
    goods.sort((a,b)=>Number(short(b))-Number(short(a))||Number(b.strategic)-Number(a.strategic)||b.count-a.count);
    for(const g of goods){
        const r=g.receipt,values=[["Cities",r.cities],["Outposts",r.outposts],["Foreign",r.foreign],
            ["Espionage",r.spy],["Trade interceptions",r.leech],["Other",g.count-r.cities-r.outposts-r.foreign-r.spy-r.leech]];
        const item=div("receipt");
        const line=div("line",bold(human(rname,g.label)||g.name),span("Available "+count(g.count),"muted"));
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
        if(r.licenses>0)orders.push("Purchased "+count(r.licenses)+" · Delivered "+exact(r.delivered));
        if(r.shared>0)orders.push("Shared licenses "+count(r.shared));
        if(orders.length)item.append(small(orders.join(" · "),short(g)?"shortage":"muted"));
        detail.append(item);
    }
    detail.append(small("Foreign counts all deliveries, including shared licenses. Purchased and delivered totals cover paid licenses only. Only resources with a breakdown are listed.","muted"));
    root.append(detail);
}
function resources(id){
    const all=state.frame.resources.filter(r=>r.seat===id);
    if(!all.length)return;
    panel.append(title("Resource access","Available"));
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
        detail.append(el("summary","Other resources · "+extras.length),showList(extras));panel.append(detail);
    }
}
function status(){
    const v=state.frame,board=v.fameLeaderboardEnabled;
    const compare=isGod()||board===true;
    const all=v.seats.slice().sort((a,b)=>compare?
        (b.fame??-Infinity)-(a.fame??-Infinity)||a.id-b.id:a.id-b.id);
    const archivedEnd=isGod()&&v.podium;
    panel.append(title(archivedEnd?"T"+v.turn+" standings":isGod()?"Empire rankings":"Seat overview",
        archivedEnd?"By Fame at that turn":isGod()?"By Fame":"Seat Fame"));
    const scores=all.map(s=>s.fame).filter(Number.isFinite);
    const best=compare&&scores.length>1?Math.max(0,...scores):0;
    for(const s of all.filter(s=>s.participant))panel.append(seatCard(s,best));
    if(!isGod()){
        const note=board===true?"Fame ranking enabled":board===false?"Fame ranking disabled":"Fame ranking status unknown";
        const info=div("fameScope",span(note),small(compare?"Known data only":"Own Fame only"));
        info.dataset.leaderboard=compare?"shown":board===false?"off":"unknown";
        panel.append(info);
        const rest=all.filter(z=>!z.participant);
        panel.append(title("Known rivals",compare?"Era · Fame":"Era"));
        if(!rest.length)panel.append(el("p","No known rivals recorded for this seat."));
        for(const s of rest){
            const row=div("contactLine",div("row",dot(s.id),small("E"+s.id,"tag"),span(name(s.id),"contactName")),
                small(s.alive===false?"Eliminated":era[s.era]||"Era unknown"));
            if(compare)row.append(tooltip(span(count(s.fame),"contactPoints"),exact(s.fame)));
            panel.append(row);
        }
        resources(viewer());
    }
    if(v.battles.length){
        panel.append(title("Battle zones",String(v.battles.length)));
        v.battles.forEach((b,i)=>panel.append(fightCard(b,i)));
    }
    const cities=v.cities.slice().sort((a,b)=>+b.capital-+a.capital);
    if(cities.length){
        panel.append(title("Visible cities",String(cities.length)));
        for(const c of cities){
            const b=button(null,()=>locate(c.at),"locator");
            b.append(dot(c.seat),span((c.capital?"★  ":"")+c.name),small(c.besieged?"Under siege":c.occupied?"Occupied":c.people!=null?count(c.people)+" people":"",c.besieged?"bad":""));
            b.append(icon("pin"));panel.append(b);
        }
    }
}
function economy(){
    const v=state.frame;
    const civ={Zoroastrianism:"Zoroastrianism",Islam:"Islam",Buddhism:"Buddhism",Shamanism:"Shamanism",Hinduism:"Hinduism",
        Christianity:"Christianity",Taoism:"Taoism",Judaism:"Judaism",Polytheism:"Polytheism",Shintoism:"Shinto",
        Atheism:"Atheism",Sikhism:"Sikhism",Confucianism:"Confucianism"};
    panel.append(title(isGod()?"Development by seat":"Development","Current frame"));
    for(const a of v.accounts||[]){
        const s=seat(a.seat);
        if(!s?.participant)continue;
        const card=team(div("card"),s.id);
        const label=div("line",side(s.id),small(era[s.era]||""));
        const stats=div("entries");
        tally(stats,"Stability",a.stability);tally(stats,"Pollution",a.pollution);
        if(a.pollutionNet!=null)tally(stats,"Net pollution",a.pollutionNet);
        if(a.warStabilityPenalty!=null)tally(stats,"All-out war penalty",a.warStabilityPenalty);
        tally(stats,"Technologies",a.technologies);tally(stats,"Science",s.science);
        tally(stats,"Influence",s.influence);tally(stats,"Per turn",a.influenceNet);
        tally(stats,"City pop.",s.population);tally(stats,"Air units",s.air);
        card.append(label,stats);
        if(a.faith)card.append(div("line flagline",span(human(civ,a.faith)),small("Followers "+count(a.followers))));
        const work=(v.projects||[]).filter(p=>p.seat===s.id);
        const cityTasks=work.filter(p=>p.kind==="city");
        function progress(p){
            const city=v.cities.find(c=>c.seat===s.id&&c.at===p.at);
            const kind=p.kind==="project"?"Shared project":p.kind==="research"?"Current research":city?.name||"City production";
            const eta=p.paused?"Production paused":p.besieged?"Under siege · ETA unknown":
                p.uiTurns!=null?"UI: "+p.uiTurns+" turns":p.turns!=null?"Est. "+p.turns+" turns":"";
            const box=div("work",div("line",small(kind),small(eta,p.besieged||p.paused?"accent":"")));
            if(p.uiTurns!=null&&p.turns!=null&&p.turns!==p.uiTurns)
                box.append(small("At current output: "+p.turns+" turns","muted"));
            if((p.besieged||p.paused)&&p.uiTurns!=null)
                box.append(small("UI: "+p.uiTurns+" turns, delays possible","muted"));
            if(p.at>=0){
                const go=button(p.name,()=>locate(p.at),"jump","pin");box.append(go);
            }else box.append(span(p.name));
            if(p.kind==="project"){
                if(Number.isFinite(p.productionPerTurn))
                    box.append(div("line",small("Industry per turn"),small(exact(p.productionPerTurn))));
                if(p.uiTurns==null&&!p.paused&&!p.besieged&&Number.isInteger(p.rawTimer)){
                    if(p.rawTimer>=0&&p.rawTimer<2147483647)
                        box.append(small("Game timer "+exact(p.rawTimer),"muted"));
                    else if(p.turns==null)box.append(small("Completion time unknown","muted"));
                }
            }
            if(p.done!=null||p.cost!=null){
                const detail=exact(p.done)+" / "+exact(p.cost);
                if(p.done!=null&&p.cost>0)box.append(tooltip(meter(s.id,p.done,p.cost),detail));
                box.append(div("line",small(p.kind==="research"?"Science invested":"Industry invested"),small(detail)));
            }
            return box;
        }
        for(const p of work.filter(k=>k.kind!=="city"))card.append(progress(p));
        if(cityTasks.length){
            const detail=el("details");detail.dataset.section="cities"+s.id;
            detail.append(el("summary","City production · "+cityTasks.length));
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
    if(!v.accounts?.length)panel.append(el("p","No verifiable domestic data in this frame.","empty"));
}
function fightTitle(b){
    if(!b.participant&&b.visibleEndpoint===true)return "Visible battle location";
    const c=state.frame.cities.find(x=>x.at===b.at);
    return [c?.name,b.siege?"Siege":human(words,b.state)].filter(Boolean).join(" · ");
}
function fightCard(b,i){
    const card=button(null,()=>battleAt(i),"battle");
    if(!b.participant&&b.visibleEndpoint===true){
        card.append(div("line",bold("Visible battle location","accent"),icon("target")),
            div("line",span(b.siege?"Siege":"Battle"),span(coord(b.at))),
            small("This seat can see the battle location. Units and rounds are undisclosed."));
        return card;
    }
    card.append(div("line",bold(fightTitle(b),"accent"),icon("target")),
        div("row",side(b.a),icon("battle"),side(b.b)));
    const phase=watchPhase(b,s=>human(words,s)),actor=watchActor(b);
    card.append(div("line",span(phase),span(actor!=null?name(actor)+" to act":b.at==null?"Location unrecorded":"Coordinates "+coord(b.at))));
    if(watchContest(b))
        card.append(div("line tactical",small("Attacker E"+b.a),small("Defender E"+b.b)));
    if(b.participant&&deploymentCount(b)){
        const {attack:a,defense:d,other:rest}=watchDeployment(b);
        const history=historicalRoster.get(b);
        card.append(div("line",small(history?"Recorded deployment":"Visible deployment"),small("Atk "+a+"  /  Def "+d+(rest?"  /  Unknown side "+rest:""))));
        if(history)card.append(small("Earlier archive lists "+history.count+" friendly units by count only."));
    }
    if(b.points?.length)card.append(div("line",small("Visible capture points"),small(String(b.points.length))));
    if(b.walls.length){
        const known=b.walls.filter(w=>Number.isFinite(w.health)),dmg=known.filter(w=>w.health<1);
        card.append(div("line",small("Visible fortifications "+b.walls.length),small(dmg.length?"Lowest known health "+perc(Math.min(...dmg.map(t=>t.health))):
            known.length===b.walls.length?"No visible damage":"Incomplete health data",dmg.length?"bad":"")));
    }
    return card;
}
function battleDetails(b,i){
    const sides=b.sides||[],progress=div("phaseList");
    for(const s of sides){
        const flags=[];
        if(s.deployment!=null)flags.push(s.deployment?"Deployment confirmed":"Deploying");
        if(s.acknowledged!=null)flags.push(s.acknowledged?"Confirmed":"Awaiting confirmation");
        if(s.withdraw)flags.push("Withdrawing");
        if(s.retreat===true)flags.push("Can retreat");
        if(s.surrender===true)flags.push("Can surrender");
        const q=s.siege;
        if(s.continueSiege===true&&b.state==="Siege"&&q?.stage==="WaitTurn"&&q.fromFallback===false&&
            q.first===true&&b.a===q.besieger&&b.b===q.defender&&q.besieger!==q.defender){
            if(s.seat===q.besieger&&s.role==="Attacker")flags.push("Can maintain siege");
            if(s.seat===q.defender&&s.role==="Defender")flags.push("Can hold out");
        }
        if(s.abandonSiege===true)flags.push("Can lift siege");
        if(s.reserves!=null)flags.push("Reserves "+s.reserves+" units"+(s.openEntries!=null?" · Open entries "+s.openEntries:""));
        if(s.siege?.assault===true)flags.push("Can assault");
        if(s.siege?.sortie===true)flags.push("Can sortie");
        if(flags.length)progress.append(div("line",side(s.seat),small(flags.join(" · "))));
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
        const stage=({WaitTurn:b.state==="SiegeContinued"?"Siege continues":q.first===true?"Waiting for first besieger action":"Waiting",
            Sortie:"Defender sortie",Assault:"Assault"})[q.stage]||"In progress";
        const suffix=sides.filter(t=>t.siege).length>1&&!sides.every(t=>{
            if(!t.siege)return false;
            const {assault,sortie,...rest}=t.siege;
            return JSON.stringify(rest)===stamp;
        })?" · E"+s.seat:"";
        box.append(div("line",bold("Siege status"+suffix),small(stage,"accent")));
        if(Number.isInteger(q.besieger)&&q.besieger>=0&&Number.isInteger(q.defender)&&q.defender>=0){
            box.append(div("line",small("Besieger E"+q.besieger),small("Defender E"+q.defender)));
            if(!q.fromFallback&&q.stage==="Sortie"&&q.defender===b.a&&q.besieger===b.b)
                box.append(small("Defender sortie. E"+b.a+" is the tactical attacker.","accent"));
        }
        if(q.fromFallback)box.append(small("Fallback reading. Timing unverified.","muted"));
        if(q.besiegerPower!=null||q.defenderPower!=null){
            box.append(div("line",small("Besieger "+exact(q.besiegerPower)),small("Defender "+exact(q.defenderPower))));
            if(q.besiegerPower!=null&&q.defenderPower!=null&&q.besiegerPower+q.defenderPower>0){
                const bar=div("power");
                bar.append(team(el("i"),q.besieger),team(el("i"),q.defender));
                bar.firstChild.style.flexGrow=q.besiegerPower;bar.lastChild.style.flexGrow=q.defenderPower;box.append(bar);
            }
        }
        const row=(label,n,max,rate,owner)=>{
            if(n==null&&max==null&&rate==null)return;
            const note=rate!=null?" · "+(rate>0?"+":"")+exact(rate)+"/turn":"";
            box.append(div("line",small(label),span(exact(n)+(max!=null?" / "+exact(max):"")+note)));
            if(max>0&&n!=null)box.append(meter(owner,n,max));
        };
        row("Militia",q.militia,q.maximum,null,q.defender);
        row("Militia fatigue",q.fatigue,q.fatigueMax,q.fatigueRate,q.defender);
        row("City fortifications",q.fortification);
        row("Siege engines",q.engines);
        row("Siege works",q.works,q.worksMax,q.worksRate,q.besieger);
        panel.append(box);
    }
    for(const p of b.points||[]){
        const buttonAt=button(null,()=>locate(p.at),"locator point");
        buttonAt.append(p.holder>=0?dot(p.holder):span("○"),span("Capture point · "+coord(p.at)),small(p.holder>=0?name(p.holder):"Neutral"),icon("pin"));
        panel.append(buttonAt);
    }
}
function fight(){
    const {wars,battles}=state.frame;
    panel.append(title("Active battles",String(battles.length)));
    if(!battles.length)panel.append(el("p","No battles visible in this view.","empty"));
    battles.forEach((b,i)=>{
        panel.append(fightCard(b,i));
        battleDetails(b,i);
        for(const w of b.walls.filter(w=>Number.isFinite(w.health)&&w.health<1)){
            const btn=button(null,()=>locate(w.at),"locator");
            btn.append(dot(w.seat),span("Fortification · "+coord(w.at)),small("Health "+perc(w.health),"bad"),icon("pin"));panel.append(btn);
        }
        if(b.units.length){
            const detail=el("details");detail.dataset.section="units"+i;
            detail.append(el("summary",(historicalRoster.has(b)?"Located units":"Deployed units")+" · "+b.units.length));
            for(const u of b.units){
                const btn=button(null,()=>locate(u.at),"locator");
                btn.append(dot(u.seat),span(unit(u.unit)),small(perc(u.health),u.health!=null&&u.health<.6?"bad":""),icon("pin"));
                btn.title=coord(u.at);detail.append(btn);
            }
            panel.append(detail);
        }
    });
    operations();
    panel.append(title("Wars","War support by side"));
    if(!wars.length)panel.append(el("p","No wars visible in this view."));
    for(const w of wars){
        const wrap=el("section");
        const info=small(w.since!=null?"Since T"+w.since:w.type==="Linked"?"Linked":"");
        const describe=(x,cap)=>count(x)+(cap!=null?" / "+count(cap):"");
        wrap.append(div("conflict",side(w.a),info,side(w.b)),
            div("line",span(describe(w.supportA,w.maximumA)),span(describe(w.supportB,w.maximumB))));
        if(w.maximumA>0||w.maximumB>0){
            const support=(id,n,cap)=>cap>0&&n!=null?meter(id,n,cap):div("meters missingScale");
            wrap.append(div("bars",support(w.a,w.supportA,w.maximumA),support(w.b,w.supportB,w.maximumB)));
        }
        if(w.scoreA!=null||w.scoreB!=null)
            wrap.append(div("line",small("War score"),span(exact(w.scoreA)+" / "+exact(w.scoreB))));
        if(w.supportChange!=null)
            wrap.append(div("line",small(name(w.a)+" · Immediate support change"),span((w.supportChange>0?"+":"")+exact(w.supportChange))));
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
    panel.append(title("Diplomacy",String(rows.length)));
    for(const q of rows){
        const offer=q.kind==="Surrender"||q.kind==="Forced";
        const kind={Demand:"Demand",Agreement:"Agreement",Treaty:"Treaty",Surrender:"Surrender terms",Forced:"Forced surrender"}[q.kind];
        const tag={Draft:"Draft · Unsent",Countered:"Counteroffer",Proposed:"Awaiting reply",WaitingForValidation:"Awaiting confirmation",Valid:"Valid"}[q.state];
        const box=div("meeting");
        box.append(div("line",bold(kind),small(tag,q.state==="Draft"?"accent":"muted")));
        box.append(div("line",side(q.a),small(q.state==="Draft"?"Drafter · Other party":offer?"Winner · Loser":"→"),side(q.b)));
        if(q.amount!=null||q.since!=null)
            box.append(div("line",small(q.since!=null?"Proposed T"+q.since:""),span(q.amount!=null?"Money "+exact(q.amount):"")));
        panel.append(box);
    }
}
function diplomacy(){
    negotiation();
    const links=state.frame?.relations||[];
    if(!links.length)return;
    const rules={PartialyKnown:"One-way contact",Alliance:"Alliance",Peace:"Peace",Truce:"Truce",VassalToLiege:"Liege and vassal",LiegeToVassal:"Liege and vassal",VassalToFellowVassal:"Fellow vassals",
        VassalToExternal:"Vassal to outsider",ExternalToVassal:"Outsider to vassal",VassalToVassal:"Vassal relations",NonAggression:"Non-aggression"};
    panel.append(title("Other relations","Known status"));
    for(const r of links){
        const state=r.liege===r.a?"Liege → Vassal":r.liege===r.b?"Vassal → Liege":human(rules,r.state);
        const tag=small(state);
        if(r.since!=null)tag.title="Since turn "+r.since;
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
        if(p.culture&&s.culture&&p.culture!==s.culture)add(s.id,"Culture changed to "+name(s.id));
        const pending=nextChoice(s),old=nextChoice(p);
        if(pending!==old&&pending)add(s.id,pending);
        if(old&&!pending&&s.culture===p.culture&&s.era===p.era)add(s.id,"Previous culture selection cleared");
        const metrics=[["fame","Fame"],["money","Treasury"],["cities","Cities"],["armies","Armies"],["population","City population"]];
        const events=metrics.filter(([key])=>number(s[key],p[key])&&Math.abs(s[key]-p[key])>=.05)
            .map(([key,title])=>title+" "+signed(s[key]-p[key]));
        if(events.length)add(s.id,events.join(" · "));
    }
    for(const c of current.cities){
        const old=prior.cities.find(x=>x.at===c.at&&x.name===c.name);
        if(!old||old.seat===c.seat&&old.occupied===c.occupied)continue;
        if(c.occupied)add(c.seat,name(c.seat)+" occupied "+c.name);
        else if(c.seat!==old.seat)add(c.seat,c.name+" now controlled by "+name(c.seat));
        else if(old.occupied&&c.occupied===false)add(c.seat,c.name+" is no longer occupied");
    }
    for(const b of current.battles){
        if(b.at==null)continue;
        const priorSite=prior.battles.filter(q=>q.at===b.at&&(q.a===b.a&&q.b===b.b||
            b.siege&&q.siege&&q.a===b.b&&q.b===b.a));
        if(priorSite.length!==1){
            if(!priorSite.length)add(b.a,"Battle first seen · "+coord(b.at));
            continue;
        }
        const p=priorSite[0];
        if(p.a!==b.a&&p.a>=0&&b.a>=0)add(b.a,name(b.a)+" became the tactical attacker");
        if(p.state!==b.state)add(b.a,human(words,p.state)+" → "+human(words,b.state));
        if(watchRound(b)!=null&&watchRound(p)!=null&&watchRound(b)!==watchRound(p))
            add(b.a,"Battle round "+watchRound(p)+" → "+watchRound(b));
        if(watchActor(b)!=null&&watchActor(b)!==watchActor(p))add(b.playing,name(b.playing)+" can now act");
        if(deploymentCount(p)!==deploymentCount(b))add(b.a,
            (historicalRoster.has(p)||historicalRoster.has(b)?"Recorded deployment ":"Visible deployment ")+deploymentCount(p)+" → "+deploymentCount(b));
        for(const point of b.points||[]){
            const orig=(p.points||[]).find(z=>z.at===point.at);
            if(orig&&orig.holder!==point.holder) add(point.holder,"Capture point "+coord(point.at)+" · "+
                (orig.holder>=0?name(orig.holder):"Neutral")+" → "+(point.holder>=0?name(point.holder):"Neutral"));
        }
        for(const s of b.sides||[]){
            const priorSide=(p.sides||[]).find(z=>z.seat===s.seat);
            if(!priorSide)continue;
            if(priorSide.deployment===false&&s.deployment===true)add(s.seat,name(s.seat)+" confirmed deployment");
            if(number(s.reserves,priorSide.reserves)&&s.reserves!==priorSide.reserves)
                add(s.seat,name(s.seat)+" reserves "+priorSide.reserves+" → "+s.reserves);
        }
        for(const wall of b.walls){
            const old=p.walls.find(w=>w.at===wall.at&&w.seat===wall.seat);
            if(old&&number(wall.health,old.health)&&wall.health!==old.health)
                add(wall.seat,"Fortification "+coord(wall.at)+" · "+perc(old.health)+" → "+perc(wall.health));
        }
    }
    for(const f of current.forces){
        if(f.operation&&!prior.forces.some(x=>x.seat===f.seat&&x.at===f.at&&x.operation===f.operation))
            add(f.seat,coord(f.at)+" · "+operationText(f));
    }
    for(const f of prior.forces){
        if(f.operation&&current.forces.some(x=>x.seat===f.seat&&x.at===f.at&&x.kind===f.kind&&!x.operation))
            add(f.seat,coord(f.at)+" · "+human(opsLabel,f.operation)+" no longer listed");
    }
    for(const w of current.wars){
        if(!prior.wars.some(r=>r.a===w.a&&r.b===w.b||r.b===w.a&&r.a===w.b))
            add(w.a,name(w.a)+" and "+name(w.b)+" now listed at war");
    }
    const match=(a,b)=>a.a===b.a&&a.b===b.b||a.b===b.a&&a.a===b.b;
    for(const rel of current.relations||[]){
        if(rel.state==="Peace" && prior.wars.some(w=>match(w,rel)))add(rel.a,name(rel.a)+" and "+name(rel.b)+" made peace");
        if(rel.state==="Alliance" && prior.relations?.some(p=>match(p,rel)&&p.state!=="Alliance"))
            add(rel.a,name(rel.a)+" and "+name(rel.b)+" formed an alliance");
        if(rel.liege!=null && prior.relations?.some(p=>match(p,rel)&&p.liege==null&&!p.state.includes("Vassal")))
            add(rel.liege,name(rel.a===rel.liege?rel.b:rel.a)+" became "+name(rel.liege)+"’s vassal");
    }
    const priorTalks=discussions(prior);
    for(const q of discussions(current)){
        if(priorTalks.some(p=>p.a===q.a&&p.b===q.b&&p.kind===q.kind&&p.state===q.state&&p.since===q.since))continue;
        if(q.kind==="Demand")add(q.a,name(q.a)+" made a demand of "+name(q.b));
        if(q.state==="Draft")add(q.a,name(q.a)+" is drafting surrender terms");
    }
    const t=prior.turn===current.turn?"F"+prior.frame+" → F"+current.frame:"T"+prior.turn+" → T"+current.turn;
    return {t,lines};
}
function operations(){
    const all=state.frame.forces.filter(f=>f.operation);
    if(!all.length)return;
    panel.append(title("Ongoing actions",isGod()?"All seats":"This seat"));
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
    container.append(div("line",bold("Recent tools"),small("Visible this frame: "+ops.length)));
    const labels={ok:"Success",blocked:"Blocked",pending:"Unverified",expired:"Expired"};
    for(const id of [...new Set(ops.map(q=>q.seat))].sort((a,b)=>a-b)){
        const group=ops.filter(a=>a.seat===id);
        const line=div("outcomeRow");
        for(const key of Object.keys(labels)){
            const n=group.filter(q=>q.outcome===key).length;
            if(n)line.append(small(labels[key]+" "+n,key));
        }
        container.append(team(div("ledgerSeat",div("line",bold("E"+id),span(actionLabel(group[0]))),line),id));
    }
    container.append(small("Recent calls from this turn only. One call may include several actions. Success does not confirm their effects."));
    panel.append(container);
}
function activity(){
    const {activity,turn}=state.frame,ops=activity.filter(t=>t.outcome!=="notice"),notes=activity.filter(t=>t.outcome==="notice");
    const describe=outcomeName;
    const item=a=>{
        const who=tooltip(div("row",dot(a.seat),small("E"+a.seat,"tag")),name(a.seat));
        const action=span(actionName(a));
        if(Object.hasOwn(words,a.name))action.title=a.name;
        if(a.round!=null)action.append(small(" · Logged round "+a.round));
        const status=small(describe[a.outcome],({ok:"good",blocked:"bad",pending:"accent"})[a.outcome]);
        return div("action",who,action,status);
    };
    ledger(ops);
    if(state.delta){
        panel.append(title("Changes since last frame",state.delta.t));
        if(!state.delta.lines.length)panel.append(el("p","No confirmed changes to key metrics."));
        for(const [id,label] of state.delta.lines){
            panel.append(div("action",tooltip(dot(id),name(id)),span(label)));
        }
    }
    operations();
    panel.append(title("Seat actions","Turn "+turn));
    if(ops.length){
        panel.append(el("p","Recent calls this turn, newest first."+(state.match.live?"":state.points[state.idx]?.frame!=null?" Through this frame’s capture time.":" Some actions may follow the snapshot.")));
        for(const a of ops)panel.append(item(a));
    }else panel.append(el("p",state.match.state==="SaveSeries"?"Native AI simulation. Snapshots show the start of each turn. Choose another turn on the trends chart.":
        "No model actions linked to this view.","empty"));
    panel.append(title("Game notifications","Current frame"));
    if(!notes.length)panel.append(el("p","No new notifications visible."));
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
    $("focusFight").title=state.frame.battles.length>1?"Find next battle":"Find battle";
}


function navigation(){
    const match=state.match,holder=$("perspectives");
    if(!match){holder.replaceChildren();return;}
    const focused=document.activeElement?.dataset?.scope,scroll=holder.scrollLeft;
    const choices=[];
    for(let i=-1;i<match.count;i++){
        const id=i<0?"god":"e"+i;
        const caption=i<0?"World view":"E"+i;
        const b=button(null,()=>changeScope(id),null,i<0?"eye":null);
        b.dataset.scope=id;pressed(b,state.scope===id);
        if(i>=0){
            team(b,i);b.append(dot(i));
            const player=seat(i);
            b.append(span(caption,player?"tag":""));
            if(player)b.append(span(name(i)));
            const taken=model(i);
            if(taken)b.append(small("LLM","tag pilot"));
            b.title=caption+(taken?" · "+taken:"")+(state.points.length&&!available(state.points[state.idx],id)?" · No record at this point":"");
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
    const kind=v.coverage==="world"?"World":v.coverage==="combined"?"Combined vision":"Visible";
    $("coverage").replaceChildren(span(kind),bold(count(n)),span(" / "+count(total)+" tiles"));
    const info=v.coverage==="combined"?"Older replay · Combined vision for this frame":isGod()?"World view":"E"+viewer()+" "+name(viewer())+" · Player view";
    const tag=v.coverage==="world"?[v.cities.length+" cities",v.wars.length+" known wars",v.battles.length+" battles"].join("   ·   "):
        "Visible "+count(n)+" tiles  /  Explored "+count(v.tiles.length)+" tiles";
    $("mapLabel").replaceChildren(bold(info),span(" · "+tag));show("mapLabel",true);
    earth.setAttribute("aria-label",info+". Turn "+v.turn+" , "+tag);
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
    range.setAttribute("aria-valuetext",p?"Turn "+turn+(frame!=null?", frame "+frame:""):"No records");
    $("openSeek").disabled=live||!p||n<2;
    show("trends",!live&&p&&(m?.state==="SaveSeries"||n>=2));
    $("back").disabled=back<0;
    $("next").disabled=next<0;
    $("play").disabled=live?!liveTrack.frames.length:first<0||nextPoint(1,first)<0;
    $("speed").disabled=live?!paused:$("play").disabled;
    txt("speed",live?(paused?"Go live":"Live"):state.speed+"×");
    $("speed").title=live?"Return to live view":"Change playback speed";
    $("play").replaceChildren(icon(moving?"pause":"play"));
    const verb=live?(paused?"Return to live view":"Pause live updates"):state.playing?"Pause":"Play";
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
    if(live&&n===1)marks.append(span("Records appear here as the game advances."));
    txt("progress",live?(paused?"Paused "+(index+1)+" / "+n:v?"Synced "+liveTrack.lastSync:"Waiting for a frame"):p?(index+1)+" / "+n+" samples":"No records");
    $("progress").title=live?"Syncs only while this view is active":state.points.filter(x=>available(x)).length+" available samples";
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
        row.append(bold((city?.name||"")+(city&&b.siege?" · ":"")+(b.siege?"Siege":city?"":"Battle")),
            span(watchPhase(b,s=>human(words,s))));
        if(watchActor(b)!=null)row.append(team(bold("E"+b.playing+" to act","actor"),b.playing));
        else if(watchContest(b))
            row.append(small("Atk E"+b.a+" / Def E"+b.b));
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
    const change=state.delta?.lines.find(([,s])=>s.startsWith("Fortification ")||s.startsWith("Visible deployment "));
    if(recent||change){
        const log=button(null,()=>focus("log"),"briefLog","activity");
        if(change)log.append(span(change[1]));
        else{
            const timed=state.match.live||state.points[state.idx]?.frame!=null;
            log.append(small(timed?"Recent":"This turn"),dot(recent.seat),span("E"+recent.seat+" "+actionLabel(recent)));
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
    earth.setAttribute("aria-label","No frame available");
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
        job.done();pause();clear("This view was not recorded here. Use the arrows to find another frame for this seat.");return;
    }
    if(reset||!state.frame)clear("Loading "+(isGod()?"world":"E"+viewer())+" view…");
    else if(!m.live){txt("progress","Loading "+keyOf(p));$("scrub").value=index;}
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
        clear(m.live?"This match is changing or offline. Refresh the list to see other matches.":"Record could not be verified. Try again or select another sample.",true);
    }finally{
        job.done();if(job.valid())schedule();
    }
}
function changeScope(scope){
    if(!state.match||!validScope(scope)||scope===state.scope||scope!=="god"&&+scope[1]>=state.match.count)return;
    journal.reset();seek.reset();const waiting=!state.points.length;
    cancel();clearLive();state.playing=false;state.scope=scope;
    if(state.match.live){state.points=[nowPoint(state.match)];state.idx=0;header();}
    clear("Switching views…");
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
    const date=m.title==="\u5386\u53f2\u5bf9\u5c40"&&Number.isFinite(d.getTime())?" "+d.toLocaleString("en-US",{month:"2-digit",day:"2-digit",hour:"2-digit",minute:"2-digit",hour12:false}):"";
    const range=m.live?" · T"+(frame?.scope===scope?frame.turn:m.last):
        m.first>0?" · T"+m.first+(m.last>m.first?"–"+m.last:""):"";
    const title=(m.title==="\u5386\u53f2\u5bf9\u5c40"?"Archived match":m.title)+date+range;
    // All select options remain in the DOM across perspective changes.
    // The global roster belongs only in the operator's overview.
    if(scope!=="god")return title;
    const names=registered(m,scope,frame).map(p=>modelId(p.model));
    if(!names.length)return title;
    const ids=[...new Set(names.filter(Boolean))];
    if(!ids.length)return "LLM (model unrecorded) · "+title;
    const missing=names.includes("");
    if(ids.length===1&&!missing)return "Registered model "+ids[0]+" · "+title;
    return (ids.length>1?"Mixed models":"LLM")+(missing?" (some unrecorded)":"")+" · "+title+" · "+ids.join(" / ");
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
    txt("status",m.live?(liveTrack.paused?"Paused":"Live"):offline?"Offline replay":"Replay");$("status").classList.toggle("live",m.live);
    show("render",!!(m.live&&state.render));
    txt("render",m.live?(state.render==="ZeroRender"?"Zero render":state.render||"")+(state.minimized?" · Minimized":""):"");
}
async function selectMatch(id,at){
    const match=state.matches.find(m=>m.id===id);if(!match)return;
    journal.reset();seek.reset();
    const job=request();clearLive();state.playing=false;state.match=match;state.points=[];state.idx=-1;
    $("source").value=match.id;header();
    if(!isGod()&&viewer()>=match.count){
        job.done();clear("This seat is unavailable in this match. Choose another view.");return;
    }
    clear("Building timeline…");
    try{
        const pts=match.live?[nowPoint(match)]:
            await read("points",{source:id},job);
        if(!job.valid())return;
        state.points=pts;
        let index=pts.findIndex(p=>p.key===at);
        if(at?.startsWith("turn:")){
            index=pts.findIndex(p=>p.turn===Number(at.slice(5)));
            if(index<0){clear("This turn was not recorded. Choose another from the menu.");return;}
        }
        if(index<0)index=nextPoint(1,-1);
        if(index<0)index=pts.length?0:-1;
        if(index<0){clear("No records available for this match.",true);return;}
        job.done();loadFrame(index,true);
    }catch(err){
        if(job.valid())clear("Could not load the timeline. Try again.",true);
    }finally{job.done();}
}
async function catalog(first=false){
    journal.reset();seek.reset();
    const prev=first?query.get("source"):state.match?.id;
    const point=first?(query.get("point")||offline?.initial):state.points[state.idx]?.key;
    const job=request();
    clearLive();state.match=null;state.points=[];state.idx=-1;state.playing=false;state.matches=[];
    clear("Loading match list…");show("render",false);
    try{
        const data=await read("catalog",{},job);
        if(!job.valid())return;
        state.render=data.render;state.minimized=data.minimized;
        const matches=state.matches=[data.live,...data.matches].filter(Boolean);
        options($("source"),matches.map(m=>[m.id,label(m,state.scope)]));
        if(first&&query.has("bank")){
            const key=query.get("bank"),items=matches.filter(m=>m.seriesKey===key&&m.state==="SaveSeries");
            if(items.length!==1||!/^[a-f0-9]{24}$/.test(key)||!/^\d+$/.test(query.get("turn")||"")){
                txt("status","No match");clear("Save branch mismatch. Choose a replay from the menu.");return;
            }
            job.done();selectMatch(items[0].id,"turn:"+query.get("turn"));return;
        }
        const match=matches.find(m=>m.id===prev)??matches[0];
        if(!match){txt("status","Standby");clear("The game has not started. No replay available.",true);return;}
        job.done();selectMatch(match.id,match.id===prev||!prev?point:null);
    }catch(err){
        if(job.valid()){txt("status","Offline");clear("Viewer service unavailable.",true);}
    }finally{job.done();}
}


function showLayers(on){
    show("layerPanel",on);$("layers").setAttribute("aria-expanded",String(on));
}
function wide(on){
    $("arena").classList.toggle("wide",on);
    $("expand").title=on?"Restore sidebar":"Expand map";$("expand").setAttribute("aria-label",$("expand").title);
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
