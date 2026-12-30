"use strict";
(()=>{
const $=id=>document.getElementById(id);
const node=(kind,value,cls)=>{
    const n=document.createElement(kind);
    if(value!=null)n.textContent=String(value);
    if(cls)n.className=cls;
    return n;
};
const opts=(id,rows)=>$(id).replaceChildren(...rows.map(([key,name])=>new Option(name,key)));
const dataText=$("library").textContent.trim();
if(!dataText || dataText.startsWith("<")){
    $("summary").textContent="Open the local Scenario Lab page generated from a save catalog. This template has no save data.";
    $("workspace").hidden=true;return;
}
const library=JSON.parse(dataText),banks=[library,...(library.branches||[])];
const initial=document.querySelector("main").cloneNode(true);
function mount(bankNumber,wanted){
if(wanted!==undefined)document.querySelector("main").replaceWith(initial.cloneNode(true));
const {rows,presets,resources}=banks[bankNumber];
if(banks.length>1){
    $("branches").hidden=false;
    opts("branch",banks.map((bank,i)=>[i,bank.name||"Original"]));
    $("branch").value=bankNumber;
    $("branchNote").textContent="Branches load independently. Switching keeps the same turn when possible and reloads the seats, resources and fingerprint.";
    $("branch").onchange=()=>mount(+$("branch").value,current?.SourceTurn??rows[0].SourceTurn);
}
const byTurn=new Map(rows.map(r=>[r.SourceTurn,r]));
const clone=obj=>JSON.parse(JSON.stringify(obj));
const sortNumber=(a,b)=>a-b;
const number=measured;
const eras=["Neolithic","Ancient","Classical","Medieval","Early Modern","Industrial","Contemporary"];
const era=n=>Number.isInteger(n)?"Era "+n+" · "+(eras[n]??"Other"):"Unknown era";
const cname={
    DefaultTribe:"Tribe",Phoenicia:"Phoenicians",ZhouChina:"Zhou",MycenaeanCivilization:"Mycenaeans",Assyria:"Assyrians",AksumiteEmpire:"Aksumites",
    Carthage:"Carthaginians",Goths:"Goths",Huns:"Huns",AztecEmpire:"Aztecs",FrankishKingdom:"Franks",Mississippi:"Mississippians",
    MongolEmpire:"Mongols",CaribbeanPirates:"Caribbean Pirates",OttomanEmpire:"Ottomans",PolishKingdom:"Poles",VenetianRepublic:"Venetians",
    AfsharidPersia:"Afsharid Persians",Germany:"Germans",Siam:"Siamese",ZuluKingdom:"Zulu",Brazil:"Brazilians",India:"Indians",Turkey:"Turks",USSR:"Soviets",USA:"Americans"
};

const textCulture=v=>{const k=(v||"").replace(/^Civilization_Era\d+_/,"");return cname[k]||k||"Unrecorded";};
const textResource=k=>resourceLabel(resources[k]||k);
const recordName=p=>"E"+p.Seat+" · "+textCulture(p.Culture);
const pickCulture=new Map();
const allSeats=new Set();
const allEras=new Set();
for(const r of rows)for(const p of r.Seats){
    allSeats.add(p.Seat);if(Number.isInteger(p.Era))allEras.add(p.Era);
    if(p.Culture)pickCulture.set(p.Culture,textCulture(p.Culture));
}
const cultureList=[...pickCulture];
const empty=["","Any"];
const availCultures=[...new Set([...pickCulture.keys(),...rows.flatMap(r=>r.Seats.flatMap(s=>s.Choices||[])),
    ...presets.flatMap(p=>(p.plan.Require||[]).map(s=>s.Culture).filter(Boolean))])].sort();
const sitLabels={CanAcceptDemandIntoDebt:"Can accept a demand that creates debt",UnderSiege:"Under siege",Besieging:"Besieging",InBattle:"In battle",ActingInBattle:"Taking tactical actions",MinAircraft:"Has aircraft"};
let current,basePreset,filtered=[],tests=[],players=[],activeSeat=0,manualPin;
const checked=e=>$(e).checked;
const two=n=>String(n).padStart(3,"0");
const idFor=(kind,seat)=>kind+seat;
const condition=()=>tests[activeSeat];
const pick=()=>current.Seats[activeSeat];
const claimName=(x)=>x.replace(/^T(\d+)-/,"T$1 · ");
const countVerified=rows.filter(r=>r.Fingerprint).length;
$("summary").textContent="Candidate turns "+rows.length+" · Verified on reload "+countVerified+" · T"+rows[0].SourceTurn+" to T"+rows.at(-1).SourceTurn;
opts("who",[empty,...[...allSeats].map(i=>[i,"Seat E"+i])]);
opts("epoch",[empty,...[...allEras].sort(sortNumber).map(i=>[i,era(i)])]);
opts("culture",[empty,...cultureList]);
opts("requireCulture",[empty,...availCultures.map(x=>[x,textCulture(x)])]);
opts("requireEra",[empty,...[...new Set([...allEras,...eras.keys()])].sort(sortNumber).map(n=>[n,era(n)])]);
opts("preset",[["","Custom plan"],...presets.map((p,i)=>[String(i),claimName(p.name)])]);
opts("findRes",[empty,...[...new Set(rows.flatMap(r=>r.Seats.flatMap(s=>Object.keys(s.Access))))].sort()
    .map(key=>[key,textResource(key)+" · "+key])]);
opts("findPeer",[empty,...[...allSeats].map(id=>[id,"E"+id])]);
const diplomacy={
    DeclareFormalWar:"Declare formal war",DeclareSurpriseWar:"Declare surprise war",DeclareEndOfAlliance:"End alliance",
    ProposeAllianceTreaty:"Propose alliance",ProposeEndWarTreaty:"Propose white peace",ProposeEconomicalAgreement:"Propose economic agreement",
    ProposeMilitaryAgreement:"Propose military agreement",ProposeCulturalAgreement:"Propose cultural agreement",ProposeInformationAgreement:"Propose information agreement"
};
const states={PartialyKnown:"One-way contact",War:"War",Peace:"Peace",Alliance:"Alliance",VassalToLiege:"Liege and vassal",VassalToExternal:"Vassal and third party",VassalToFellowVassal:"Same liege"};
const orderLabels={diplomacy:"Diplomacy",enact_civic:"Enact civic",minor_action:"Independent people",upgrade_outpost:"Upgrade outpost",
    attach_outpost:"Attach outpost",detach_territory:"Detach territory",army_upkeep:"Army upkeep",trade_buy:"Trade",advance_era:"Advance era",
    research_queue:"Research queue",city_queue:"Construction queue",change_unit_spawn_position:"Unit spawn point",city_workers:"Workplaces",
    city_buyout:"Buy out construction",move_army:"Move army",attack:"Attack",develop_deposit:"Develop deposit"};
const minLabels={MinWars:"Opponents including linked wars",MinDirectWars:"Direct opponents",MinLinkedConflicts:"Liege or vassal conflicts",
    MinOccupiedCities:"Own cities under occupation",MinCapturedCities:"Captured foreign cities",MinControlledCities:"Controlled cities",MaxControlledCities:"Controlled cities",
    MinSurrenderDrafts:"Own surrender drafts",MinIncomingSurrenders:"Incoming surrender terms",MinActiveBattles:"Active battles",MinVisibleArmies:"Visible foreign armies",MinAircraft:"Aircraft",
    MinOwnSquadrons:"Squadrons",MinArmies:"Armies",MinCities:"Cities counted toward cap",MinPopulation:"City population",MinFame:"Fame",MinEraStars:"Era stars",
    MinIncomingDemands:"Incoming demands",MinIncomingProposals:"Incoming treaties or agreements",MinCampRequests:"Eligible outpost requests",
    MinMercenaryContracts:"Mercenary contracts",MinNarrativeEvents:"Pending narrative events",MinOsmosis:"Osmosis events"};
opts("metric",Object.entries(minLabels).filter(([key])=>key!=="MinAircraft"));
const ops=()=>pick().Orders||[];
function actionLabel(tool,a,info){
    if(tool==="develop_deposit"){
        const xy="("+a.x+", "+a.y+")";
        const [id,who,mode,price,gain,shared]=info||[];
        const site=(who!=null?"E"+who+" ":"")+(id?textResource(id)+" ":"")+xy;
        if(a.op==="buyout")return "Settlement "+a.cityId+" · Buy out "+a.item+" · "+site+" · "+
            (info?displayQuote(price,a.currency):a.currency);
        if(a.op!=="invest")return "Choose a method · "+site;
        return (mode==="build"?"Build an extractor":"Invest in a deposit")+" · "+site+
            (info?" · "+displayQuote(price,"Influence"):"")+
            (gain==null?"":" · Own Money change "+number(gain))+(shared==null?"":" · Owner Money change "+number(shared));
    }
    if(tool==="diplomacy")return "→ E"+a.empireId+" · "+(diplomacy[a.action]||a.action);
    if(tool==="enact_civic")return (info?info+" · ":"")+a.civic+" · Option "+a.choice;
    if(tool==="minor_action")return "Independent people "+a.minorId+" · "+(a.treaty||a.op==="give_camp"&&"Give outpost "+a.outpostId+" → Army "+a.armyId||a.op);
    if(tool==="trade_buy"){
        const resource=a.resource?textResource(a.resource):a.category||"License";
        return "E"+a.empireId+" · "+resource+(a.op==="reduce"?
            " · Keep "+a.count:isYes(a.buyAllAffordable)?" · Buy all affordable copies":a.category?" · Buy category":" · Buy to reach "+a.count);
    }
    if(tool==="advance_era")return "Confirm on load · "+(isYes(a.transcend)?"Keep current culture":textCulture(a.culture));
    if(tool==="attach_outpost")return "Outpost "+a.outpostId+" → City "+a.cityId+(info?" · "+displayQuote(...info):"");
    if(tool==="detach_territory")return "City "+a.cityId+" · Detach territory "+a.territoryId;
    if(tool==="upgrade_outpost")return "Outpost "+a.outpostId+(info!=null?" · "+displayQuote(...(Array.isArray(info)?info:[info])):"");
    if(tool==="move_army"||tool==="attack")return orderLabels[tool]+" "+a.armyId+" → ("+a.x+", "+a.y+")"+
        (a.targetId?" · Target "+a.targetId:"")+(a.mode==="direct"?(isYes(a.useInstantResolve)?" · Instant resolution":" · Standard battle"):" · Turn limit "+a.maxTurns);
    return (orderLabels[tool]||tool)+(a.op?" · "+a.op:"")+(a.armyId?" "+a.armyId:"");
}
function fillOps(){
    const list=ops().map(([t,a,info],i)=>[String(i),actionLabel(t,a,info),t])
        .filter(q=>q[2]===$("opKind").value).map(q=>q.slice(0,2));
    opts("opValue",list.length?list:[["","No available actions"]]);
    disabled("opValue",!list.length);disabled("opWhen",!list.length);disabled("addOp",!list.length);opHint();
}
function opHint(){
    const choice=ops()[+$("opValue").value];
    if(!choice||$("opValue").value===""){$("opHint").textContent="You can still edit supported actions below.";return;}
    const [tool,args,info]=choice;
    const note=tool==="develop_deposit"?"The game rechecks cost, effect and eligibility.":
        tool==="diplomacy"&&args.action.startsWith("Declare")?"This changes the relationship. Both embassies are checked after a declaration of war.":
        tool==="enact_civic"?"An enacted civic may change the prices of later actions.":
        tool==="minor_action"&&args.op==="give_camp"?"This transfers the outpost. The recipient must still be visible and requesting it.":
        tool==="minor_action"&&args.op==="treaty"?"Treaties in the same group replace one another.":"";
    $("opHint").textContent=actionLabel(tool,args,info)+". "+note;
}
function tags(id,items){
    const root=$(id);root.replaceChildren();
    for(const [label,remove] of items){
        const b=node("button",label+" ×");b.title="Remove requirement";b.onclick=()=>{remove();showGoals();review();};root.append(b);
    }
}
function showGoals(){
    const s=condition(),items=[];
    for(const [name,values] of Object.entries({Relations:s.Relations,MinWarSupport:s.MinWarSupport}))
        for(const [id,n]of Object.entries(values||{})){
            const label="E"+id+" · "+(name==="Relations"?(states[n]||n):"War support ≥ "+n);
            items.push([label,()=>{delete s[name][id];if(!Object.keys(s[name]).length)delete s[name];}]);
        }
    tags("peerChecks",items);
    tags("metricChecks",Object.entries(minLabels).filter(([key])=>key!=="MinAircraft"&&s[key]!=null)
        .map(([k,label])=>[label+(k.startsWith("Max")?" ≤ ":" ≥ ")+s[k],()=>{delete s[k];}]));
}
function strategicSeat(){
    const p=pick(),others=current.Seats.filter(x=>x.Seat!==p.Seat&&x.Alive);
    const summary=$("seatFacts");summary.replaceChildren();
    for(const [k,key] of [["Population","Population"],["Visible foreign armies","VisibleArmies"],["Net Money per turn","MoneyNet"],
        ["Influence per turn","InfluenceNet"],["Pending events","Narrative"],["Incoming demands","IncomingDemands"],["Controlled cities","Controlled"],
        ["Occupied own cities","Occupied"],["Captured cities","Captured"],["Editable surrender drafts","PeaceDrafts"]]){
        if(p[key]!=null)summary.append(node("span",k+" "+number(p[key])));
    }
    for(const [peer,amount,balance] of p.DebtChoices||[])summary.append(node("span",
        "Accepting the demand from E"+peer+" would cost "+number(amount)+". Remaining Money "+number(balance),"money"));
    $("contacts").replaceChildren(...(p.Peers||[]).map(([id,state,support])=>node("span",
        "E"+id+" · "+(states[state]||state)+(support!=null?" · Own war support "+number(support):""))));
    opts("peer",others.map(x=>[x.Seat,recordName(x)]));disabled("addPeer",!others.length);
    $("support").value="";$("peerState").value="";
    const kinds=[...new Set(ops().map(x=>x[0]))];
    opts("opKind",kinds.length?kinds.map(x=>[x,orderLabels[x]||x]):[["","No options"]]);
    disabled("opKind",!kinds.length);$("opWhen").value="opening";fillOps();showGoals();
}
$("opKind").onchange=fillOps;$("opValue").onchange=opHint;
$("addOp").onclick=()=>{
    try{
        const entry=$("opValue").value!==""&&ops()[+$("opValue").value];if(!entry)throw new Error("Choose an action for this seat.");
        const [tool,args]=entry,when=$("opWhen").value,steps=readList(when);
        const next={Seat:activeSeat,Tool:tool,Args:clone(args)};
        if(when==="prior")next.Turn=current.SourceTurn;
        validatePreparationOrder(next,current,when==="opening");
        if(steps.some(s=>s.Seat===activeSeat&&s.Tool===tool&&s.Turn===next.Turn&&JSON.stringify(s.Args)===JSON.stringify(args)))
            throw new Error("This action is already in the plan.");
        steps.push(next);
        if(when==="prior"){steps.sort((a,b)=>a.Turn-b.Turn);$("target").value=Math.max(next.Turn+1,+$("target").value);}
        setList(when,steps);review();
    }catch(e){showError(e.message);}
};
$("metric").onchange=()=>{
    const ceiling=$("metric").value.startsWith("Max");
    $("metricLabel").firstChild.textContent=ceiling?"At most":"At least";
    $("metricCount").min=ceiling?0:1;
    if(!ceiling&&+$("metricCount").value===0)$("metricCount").value=1;
};
$("addMetric").onclick=()=>{
    try{
        const key=$("metric").value;
        const countPeers=["MinWars","MinDirectWars","MinLinkedConflicts","MinSurrenderDrafts","MinIncomingSurrenders"].includes(key);
        condition()[key]=getNumber($("metricCount").value,minLabels[key],key.startsWith("Max")?0:1,countPeers?current.Seats.length-1:2147483647);
        showGoals();review();
    }catch(e){showError(e.message);}
};
$("addPeer").onclick=()=>{
    try{
        const id=$("peer").value,state=$("peerState").value,sup=$("support").value;
        if(!id||!state&&!sup)throw new Error("Choose a relationship or enter minimum war support.");
        if($("support").validity.badInput||sup!==""&&(!Number.isFinite(+sup)||+sup<0))throw new Error("Enter valid war support.");
        if(state)(condition().Relations??={})[id]=state;
        if(sup!=="")(condition().MinWarSupport??={})[id]=+sup;
        showGoals();review();
    }catch(e){showError(e.message);}
};
function stepList(plan){
    const root=$("steps");root.replaceChildren();root.hidden=true;
    for(const [key,id]of [["BeforeHandoff","prior"],["AtHandoff","opening"]]){
        (plan[key]||[]).forEach((s,i)=>{
            if(root.hidden){root.hidden=false;root.append(node("h4","Setup order"));}
            const row=node("div"),remove=node("button","Remove","ghost");
            row.append(node("span","T"+(id==="prior"?s.Turn:plan.TargetTurn)+" · E"+s.Seat+"  "+actionLabel(s.Tool,s.Args)));
            remove.setAttribute("aria-label","Remove step "+(i+1)+" · "+(id==="prior"?"Before handoff":"At handoff"));
            remove.onclick=()=>{try{const steps=readList(id);steps.splice(i,1);setList(id,steps);review();}catch(e){showError(e.message);}};
            row.append(remove);root.append(row);
        });
    }
}
function getNumber(x,title,min,max=2147483647){
    if(x===""||!Number.isSafeInteger(Number(x))||Number(x)<min||Number(x)>max)throw new Error(title+" must be an integer from "+min+" to "+max+".");
    return Number(x);
}
function disabled(id,flag){$(id).disabled=!!flag;}
function readList(id){
    let v;
    try{v=operatorList($(id).value||"[]",id==="extra");}catch(error){throw new Error(id+" · "+error.message);}
    if(!Array.isArray(v)||v.some(x=>!x||typeof x!=="object"||Array.isArray(x)))throw new Error(id+" requires a JSON array of objects.");
    return v;
}
function setList(id,v){$(id).value=JSON.stringify(v||[],null,2);}
const kept=[];
const filterFields=["who","epoch","culture","situation","findRes","findQty","findPeer","findState"];
function resetFields(){
    for(const id of filterFields)$(id).value=id==="findQty"?"1":"";
}
function selected(){
    return Object.fromEntries(filterFields.map(id=>[id,$(id).value]));
}
function matches(r,f){
    const {who,epoch,culture,situation,findRes,findQty,findPeer,findState}=f;
    return r.Seats.some(p=>{
        if(who!==""&&+who!==p.Seat||epoch!==""&&+epoch!==p.Era||culture&&culture!==p.Culture)return false;
        if(findRes&&(!isCount(findQty)||!Number.isInteger(p.Access[findRes])||p.Access[findRes]<+findQty))return false;
        if(findPeer&&!(p.Peers||[]).some(([n,st])=>n===+findPeer&&(!findState||st===findState)))return false;
        return !situation||(Array.isArray(p[situation])?p[situation].length>0:p[situation]>0);
    });
}
function filterTags(){
    tags("constraints",kept.map(({label},i)=>[label,()=>{kept.splice(i,1);filterTags();fresh(current?.SourceTurn);}]));
}
$("keepFilter").onclick=()=>{
    const f=selected(),hint=$("filterHint");
    if(!f.who){hint.textContent="Select a seat before keeping these filters.";return;}
    if(!f.epoch&&!f.culture&&!f.situation&&!f.findRes&&!f.findPeer){
        hint.textContent="Add an era, culture, situation, resource or relationship filter.";return;
    }
    if(!filtered.length){hint.textContent="Adjust the filters to find a matching start.";return;}
    if(kept.some(x=>JSON.stringify(x.f)===JSON.stringify(f))){hint.textContent="These filters are already saved.";return;}
    const label=["E"+f.who,f.epoch&&era(+f.epoch),f.culture&&textCulture(f.culture),
        f.situation&&$("situation").selectedOptions[0].textContent,
        f.findRes&&(textResource(f.findRes)+" ≥ "+f.findQty),
        f.findPeer&&("With E"+f.findPeer+" "+$("findState").selectedOptions[0].textContent)].filter(Boolean).join(" · ");
    kept.push({label,f});resetFields();filterTags();fresh(current?.SourceTurn);
    hint.textContent="Filters saved for the load turn. Set handoff requirements for each seat separately.";
};
const repKind=r=>!r?.Replication?"":r.Replication.Loads<2?"single":r.Replication.Variants>1?"varied":"same";
const selectedRep=r=>!$("repFilter").value||repKind(r)===$("repFilter").value;
$("repControl").hidden=!rows.some(r=>r.Replication);
function drawRep(r){
    const area=$("repNotice"),data=r?.Replication;
    area.replaceChildren();area.hidden=!data;
    if(!data)return;
    area.classList.toggle("varied",data.Variants>1);
  let note="Independent loads · "+data.Loads+". ";
    if(data.Loads===1)note+="One observation. Repeatability is unknown.";
    else if(data.Variants===1)note+="All opening fingerprints matched.";
  else note+="Distinct fingerprints · "+data.Variants+". Matching loads · "+data.Equal+".";
  if(data.Blocked>0)note+=" Handoffs blocked by fingerprint mismatch · "+data.Blocked+".";
    area.append(node("strong",note));
    const guide=node("details");
    guide.append(node("summary",data.Variants>1?"Differences and scope":"Comparison scope"));
    if(data.ChangeAreas.length)guide.append(node("div",data.ChangeAreas.join(", ")));
    guide.append(node("div","Each independent load counts once. The comparison covers recorded player state at handoff, including the map, visible armies and decisions. Later turns can differ. Verify the opening again after changing settings or setup actions."));
    area.append(guide);
}
function turnChoices(turn){
    const f=selected();
    disabled("findQty",!f.findRes);disabled("findState",!f.findPeer);
    filtered=rows.filter(r=>selectedRep(r)&&(!checked("onlyHeld")||r.Fingerprint)&&kept.every(x=>matches(r,x.f))&&matches(r,f));
    const none=!filtered.length;
    $("workspace").hidden=none;$("none").hidden=!none;
    ["source","turnBar","prev","next"].forEach(id=>disabled(id,none));
    $("matches").textContent="Matches "+filtered.length;
    $("lo").textContent=none?"":"T"+filtered[0].SourceTurn;
    $("hi").textContent=none?"":"T"+filtered.at(-1).SourceTurn;
    $("turnBar").min=0;$("turnBar").max=Math.max(0,filtered.length-1);
    opts("source",filtered.map(r=>[r.SourceTurn,"T"+two(r.SourceTurn)]));
    if(none){$("qualification").textContent="No match";return;}
    const match=filtered.find(r=>r.SourceTurn===turn)||filtered.at(-1);
    $("source").value=match.SourceTurn;
}
function changeSource(row,plan=null){
    if(!row)return;
    current=row;basePreset=plan;manualPin=undefined;
    const seriesKey=banks[bankNumber].seriesKey;
    if(library.watchFile&&/^[a-f0-9]{24}$/.test(seriesKey)){
        const link=$("watchTie");
        link.href="./"+encodeURIComponent(library.watchFile)+"?"+new URLSearchParams({bank:seriesKey,turn:row.SourceTurn,scope:"god"});
        link.hidden=false;link.textContent="Watch the original T"+row.SourceTurn+" opening ↗";
    }
    $("filterHint").textContent="";
    const source=row.SourceTurn,i=filtered.findIndex(x=>x.SourceTurn===source);
    $("source").value=source;$("turnBar").value=i;$("turnBar").setAttribute("aria-valuetext","Turn "+source);
    disabled("prev",i<=0);disabled("next",i>=filtered.length-1);disabled("turnBar",filtered.length===1);
    drawRep(row);
    $("qualification").classList.toggle("held",!!row.Fingerprint&&repKind(row)!=="varied");
    $("qualification").textContent=repKind(row)==="varied"?"Reloads differ":repKind(row)==="same"?"Reloads match":row.Fingerprint?"Verified start":"Mid-turn reading";
    $("origin").textContent=row.SourceTitle+"  ·  "+(row.Fingerprint?"Values reflect the start of the saved turn, before opening actions.":"Values come from a mid-turn record. Reloaded values and battle phases may differ.");
    $("target").min=source;$("target").value=plan?.TargetTurn||source;
    $("duration").value=plan?.Players?.Turns||1;
    $("manual").checked=!!plan?.Players?.ManualBattles;
    $("checkpoint").value="";
    $("lockCulture").checked=false;
    players=plan?.Players?.Seats?[...plan.Players.Seats]:row.Seats.filter(x=>x.Alive).map(x=>x.Seat);
    if(!plan&&$("who").value!==""&&players.includes(+$("who").value))players=[+$("who").value];
    tests=row.Seats.map(p=>({Seat:p.Seat}));
    setList("extra",plan?.Require);setList("opening",plan?.AtHandoff);setList("prior",plan?.BeforeHandoff);
    $("seats").replaceChildren();
    opts("active",row.Seats.map(p=>[p.Seat,recordName(p)]));
    for(const s of row.Seats){
        const tr=node("tr");const id=s.Seat;
        const cell=node("td"),box=node("input");box.type="checkbox";box.id=idFor("model",id);box.checked=players.includes(id);
        box.setAttribute("aria-label","Give model control of "+recordName(s));box.disabled=!s.Alive;cell.append(box);tr.append(cell);
        const name=node("td"),bold=node("strong");bold.append(node("b","E"+id),textCulture(s.Culture));name.title=s.Culture;
        name.append(bold,node("small",(eras[s.Era]||era(s.Era))+" · Cities "+number(s.Controlled??s.Cities)+(s.Occupied?", occupied "+s.Occupied:"")+(s.Captured?", captured "+s.Captured:"")+" · Armies "+number(s.Armies)));
        tr.append(name);
        const status=node("td");
        const wars=s.Wars.map(t=>(s.LinkedWars?.includes(t)?"Linked war with":"At war with")+" E"+t);
        if(s.WarStatusComplete===false)wars.push("Some war statuses unknown");
        const war=wars.length?wars.join(", "):"No major wars";
        status.append(node("span",s.Alive?war:"Eliminated"),node("small",[s.Battles.length?"Battles "+s.Battles.length:"",s.Sieges.length?"Siege":"",s.Aircraft?s.Aircraft+" aircraft":"",!s.Battles.length&&!s.Sieges.length&&!s.Aircraft?"Technologies "+s.Researched:""].filter(Boolean).join(" · ")));
        tr.append(status);
        const applied=plan?.Stocks?.find(x=>x.Seat===id)||{};
        for(const [kind,label]of [["Money","Money"],["Influence","Influence"]]){
            const col=node("td"),input=node("input");input.type="number";input.step=1;input.id=idFor(kind,id);
            input.placeholder=number(s[kind]);input.disabled=!s.Alive;input.setAttribute("aria-label","E"+id+" "+label+" starting balance");
            input.step="any";
            input.title=s.FixedPointScale==null?"Precision unknown. The game will check the amount before use.":"Amounts use increments of 1/"+s.FixedPointScale;
            input.value=applied[kind]??"";
            col.append(input,node("small","Original "+number(s[kind]),s[kind]<0?"money":""));tr.append(col);
        }
        $("seats").append(tr);
    }
    const selected=$("who").value!==""?+$("who").value:plan?.Players?.Seats?.[0]??plan?.Stocks?.[0]?.Seat??plan?.Require?.[0]?.Seat??0;
    $("active").value=Math.min(selected,row.Seats.length-1);
    renderActive();review();
}
function renderActive(){
    activeSeat=+$("active").value;
    const p=pick(),s=condition();
    const chain=p.CultureHistory?.length?p.CultureHistory:[p.Culture];
    $("history").replaceChildren(node("b","Culture history · "),chain.map(textCulture).join("  →  ")+" · Fame "+(p.Fame==null?"unknown":number(p.Fame)));
    $("requireEra").value=s.Era??"";$("requireCulture").value=s.Culture??"";
    $("requireState").value=Object.keys(sitLabels).find(k=>s[k])||"";
    const keys=Object.keys(p.Access).sort((a,b)=>b.startsWith("Strategic")-a.startsWith("Strategic")||a.localeCompare(b));
    opts("resource",keys.map(k=>[k,textResource(k)+" · "+k]));
    $("resources").replaceChildren();
    for(const k of keys.filter(k=>k.startsWith("Strategic")||p.Access[k]>0)){
        const button=node("button",textResource(k));button.append(node("b",number(p.Access[k])));button.dataset.key=k;button.title=k;
        button.onclick=()=>{$("resource").value=k;highlight();};
        $("resources").append(button);
    }
    if(!keys.length)$("resources").append("No resources discovered by this seat.");
    disabled("addCheck",keys.length===0);highlight();
    const trades=(p.Trade||[]).map(([id,k,n,c,owned],i)=>[i,"E"+id+" · "+textResource(k)+" · Available to add "+number(n)+" · Quote "+number(c),owned,n])
        .filter(([, ,owned,n])=>Number.isInteger(owned)&&isCount(owned)&&Number.isInteger(n)&&isCount(n,1)).map(r=>r.slice(0,2));
    opts("trade",trades.length?trades:[["","No eligible offers"]]);disabled("addTrade",!trades.length);
    $("pieces").value="";tradeHint();
    const cuts=(p.Reductions||[]).map(([id,k,n,got],i)=>[i,"E"+id+" · "+textResource(k)+" · Purchased "+n+" · Delivered "+(got??"unknown")]);
    $("reduceBox").hidden=!cuts.length;
    opts("cutTrade",cuts);showReduction(true);
    const cultures=(p.Choices||[]).filter(isText).map(code=>[code,(code===p.Culture?"Keep ":"Choose ")+textCulture(code)+" · "+code]);
    opts("advance",[["",cultures.length?"Choose a culture or keep the current one":"No culture choices recorded"],...cultures]);disabled("addCulture",true);
    showChecks();strategicSeat();
}
function highlight(){
    for(const el of $("resources").children)el.setAttribute("aria-pressed",el.dataset.key===$("resource").value?"true":"false");
}
function showChecks(){
    $("checks").replaceChildren();
    for(const type of ["MinimumAccess","ExactAccess"])for(const [key,num]of Object.entries(condition()[type]||{})){
        const b=node("button",textResource(key)+(type==="MinimumAccess"?" ≥ ":" = ")+num+"  ×");
        b.title="Remove this requirement";b.onclick=()=>{delete condition()[type][key];if(!Object.keys(condition()[type]).length)delete condition()[type];showChecks();review();};
        $("checks").append(b);
    }
}
function merge(target,key,value){
    if(["__proto__","constructor","prototype"].includes(key))throw new Error("Unsupported field.");
    if(target[key]===undefined){target[key]=clone(value);return;}
    if(value!==null&&typeof value==="object"&&!Array.isArray(value)&&target[key]!==null&&typeof target[key]==="object"&&!Array.isArray(target[key])){
        for(const [k,v]of Object.entries(value))merge(target[key],k,v);return;
    }
    if(JSON.stringify(target[key])!==JSON.stringify(value))throw new Error("Conflicting requirements. Check "+key+" and the additional requirements.");
}
function build(){
    const row=current,t=row.SourceTurn,n=row.Seats.length;
    const target=getNumber($("target").value,"Target turn",t);
    const count=getNumber($("duration").value,"Model turns",1,2147483647-target);
    const seats=row.Seats.filter(s=>checked(idFor("model",s.Seat))).map(s=>s.Seat);
    if(!seats.length)throw new Error("Select at least one living seat for model control.");
    const plan={SourceTitle:row.SourceTitle,SourceFile:row.SourceFile,SourceSha256:row.SourceSha256,
        SourceTurn:t,TargetTurn:target,SeatCount:n,Players:{Seats:seats,Turns:count,ManualBattles:checked("manual")}};
    const plain=clone(plan);
    if(t===target&&row.Fingerprint)plain.ExpectedFingerprint=row.Fingerprint;
    const stocks=[],req=clone(tests);
    for(const s of row.Seats){
        let a={Seat:s.Seat};
        for(const kind of ["Money","Influence"]){
            const field=$(idFor(kind,s.Seat));if(field.validity.badInput)throw new Error("Check the starting balances.");
            if(field.value!==""){
                const f=enteredAmount(field.value);
                if(f==null)throw new Error("Cannot export the exact balance for "+recordName(s)+". Use fewer significant digits.");
                if(!validStock(f,s.FixedPointScale))
                    throw new Error("Check the balance for "+recordName(s)+". Use a value within the allowed range"+(s.FixedPointScale==null?".":" in increments of 1/"+s.FixedPointScale+"."));
                a[kind]=f;
            }
        }
        if(Object.keys(a).length>1)stocks.push(a);
        if(checked("lockCulture")){
            if(!Number.isInteger(s.Era)||!isText(s.Culture))throw new Error("E"+s.Seat+" lacks a complete era and culture record. Cannot lock all seats.");
            merge(req[s.Seat],"Era",s.Era);merge(req[s.Seat],"Culture",s.Culture);
        }
    }
    for(const group of readList("extra")){
        if(!Number.isInteger(group.Seat)||group.Seat<0||group.Seat>=n)throw new Error("Each additional requirement needs a valid Seat.");
        for(const [k,v]of Object.entries(group))merge(req[group.Seat],k,v);
    }
    const require=req.filter(x=>Object.keys(x).length>1);
    for(const s of require){
        if(s.MinControlledCities>s.MaxControlledCities)throw new Error("Minimum controlled cities exceeds the maximum.");
        if((s.MinDirectWars||0)+(s.MinLinkedConflicts||0)>=n)throw new Error("Direct and linked opponents exceed the available seats.");
    }
    for(const s of require)for(const [k,v]of Object.entries(s.ExactAccess||{}))if(s.MinimumAccess?.[k]>v)throw new Error("Conflicting resource quantities for "+k);
    if(stocks.length)plan.Stocks=stocks;
    if(require.length)plan.Require=require;
    const prior=readList("prior"),opening=readList("opening");
    validatePreparation(row,target,prior,opening);
    if(prior.length)plan.BeforeHandoff=prior;
    if(opening.length)plan.AtHandoff=opening;
    const save=$("checkpoint").value.trim();
    if(save){
        if(!/^[\p{L}\p{Nd}][\p{L}\p{Nd} _-]{0,63}$/u.test(save)||/^(auto[ _-]?save|quick[ _-]?save|initial[ _-]?save|(?:con|prn|aux|nul|com[1-9]|lpt[1-9])$)/i.test(save))throw new Error("Use a new, nonreserved save name. Start with a letter or digit. Only letters, digits, spaces, hyphens and underscores are allowed.");
        plan.CheckpointTitle=save;
    }
    const same=(p,k)=>JSON.stringify(p[k]||[])===JSON.stringify(plan[k]||[]);
    const presetMatch=!!basePreset?.ExpectedFingerprint&&target===basePreset.TargetTurn&&["Stocks","BeforeHandoff","AtHandoff"].every(k=>same(basePreset,k));
    const hash=presetMatch?basePreset.ExpectedFingerprint:t===target&&!prior.length&&!opening.length&&!stocks.length?row.Fingerprint:null;
    disabled("pin",!hash);
    $("pin").checked=!!hash&&(manualPin??true);
    if(checked("pin"))plan.ExpectedFingerprint=hash;
    $("fingerprint").textContent=hash?hash.slice(0,16)+"…"+hash.slice(-10):"No verified fingerprint for this plan. Prepare it first, review the report and start from that report.";
    $("schedule").textContent=(target===t?"Load directly":"Native AI turns "+(target-t))+" · Model T"+target+" – T"+(target+count-1);
    const command=pairSuggestion(row,plan);
    $("pairCommand").textContent=command.text;
    $("pairNote").textContent=command.note;
    return {plan,plain};
}
function showError(msg){
    $("error").hidden=false;$("error").textContent=msg;disabled("export",true);disabled("baseline",true);
}
function showBudget(plan){
    const host=$("tradeBudget");
    const budget=tradeBudgets(current,plan.AtHandoff||[],plan.Stocks);
    if(!budget.length)return;
    host.hidden=false;host.append(node("h4","Import budget"));
    const delayed=plan.SourceTurn!==plan.TargetTurn;
    for(const item of budget){
        const seat="E"+item.seat;
        let line=seat+" · Orders "+item.orders;
        if(!item.known)line+=" · Quote or availability unverified";
        else {
            line+=" · Estimated cost "+number(item.total);
            if(item.after!=null&&!delayed){
                line+=" · Balance after trade only "+number(item.after);
                if(item.after<0)line+=" · Shortfall "+number(-item.after);
            }
        }
        const alert=item.after<0&&!delayed||!item.known;
        host.append(node("p",line,alert?"attention":""));
        if(item.limited)host.append(node("small","The original balance is too low. The game rechecks funds after adjustments."));
        if(item.after<0&&!delayed&&item.total>0&&validStock(item.total,current.Seats[item.seat].FixedPointScale)&&current.Seats[item.seat].Alive){
            const action=node("button","Set "+seat+" starting Money to "+number(item.total),"small");
            action.onclick=()=>{$("Money"+item.seat).value=item.total;review();};
            host.append(action);
        }
    }
    host.append(node("small",(delayed?"Quotes may change across turns. Verify the treasury at handoff. ":"")+
        "Estimates exclude upkeep and other setup actions. Actual charges and handoff requirements still apply."));
}
function review(){
    if(!current)return;
    $("tradeBudget").hidden=true;$("tradeBudget").replaceChildren();
    $("pairCommand").textContent="";$("pairNote").textContent="Correct the plan requirements first.";
    $("preview").textContent="";$("outcome").replaceChildren();$("error").hidden=true;$("steps").hidden=true;
    try{
        const {plan}=build();stepList(plan);showBudget(plan);
        const items=[["Model seats",plan.Players.Seats.map(v=>"E"+v).join(", ")],
            ["Balance edits",(plan.Stocks||[]).reduce((n,x)=>n+Object.keys(x).length-1,0)],
            ["Setup actions",((plan.BeforeHandoff||[]).length+(plan.AtHandoff||[]).length)],
            ["Seats with checks",(plan.Require||[]).length],["Fingerprint check",plan.ExpectedFingerprint?"On":"Unpinned"]];
        for(const [k,v]of items){const l=node("div");l.append(node("span",k),node("strong",v));$("outcome").append(l);}
        $("preview").textContent=JSON.stringify(plan,null,2);disabled("export",false);disabled("baseline",false);
    }catch(e){showError(e.message);}
}
function download(key){
    try{
        const spec=build()[key],link=node("a");
        const url=URL.createObjectURL(new Blob([JSON.stringify(spec,null,2)+"\n"],{type:"application/json"}));
        link.href=url;link.download="T"+two(spec.TargetTurn)+(key==="plan"?"-Experiment":"-Baseline")+".json";link.click();
        setTimeout(()=>URL.revokeObjectURL(url),3000);
    }catch(e){showError(e.message);}
}
function fresh(turn){
    $("preset").value="";turnChoices(turn);changeSource(byTurn.get(+$("source").value));
}
function clear(){
    kept.length=0;filterTags();resetFields();$("filterHint").textContent="";
    $("onlyHeld").checked=false;$("repFilter").value="";
}
for(const id of ["who","epoch","culture","situation","onlyHeld","findRes","findQty","findPeer","findState"])$(id).onchange=()=>fresh(current?.SourceTurn);
$("repFilter").onchange=()=>{fresh(current?.SourceTurn);updateGoalList();};
$("clear").onclick=()=>{clear();fresh(current?.SourceTurn);updateGoalList();};
$("preset").onchange=()=>{
    const i=$("preset").value;
    if(i===""){fresh(current.SourceTurn);return;}
    const plan=presets[+i].plan;clear();turnChoices(plan.SourceTurn);changeSource(byTurn.get(plan.SourceTurn),plan);
};
$("prev").onclick=()=>fresh(filtered[+$("turnBar").value-1]?.SourceTurn);
$("next").onclick=()=>fresh(filtered[+$("turnBar").value+1]?.SourceTurn);
$("turnBar").oninput=()=>{const row=filtered[+$("turnBar").value];$("preset").value="";changeSource(row);};
$("source").onchange=()=>fresh(+$("source").value);
$("active").onchange=renderActive;
$("resource").onchange=highlight;
$("requireEra").onchange=()=>{if($("requireEra").value!=="")condition().Era=+$("requireEra").value;else delete condition().Era;review();};
$("requireCulture").onchange=()=>{if($("requireCulture").value)condition().Culture=$("requireCulture").value;else delete condition().Culture;review();};
$("requireState").onchange=()=>{
    for(const k of Object.keys(sitLabels))delete condition()[k];
    const val=$("requireState").value;if(val)condition()[val]=val==="MinAircraft"?1:true;review();
};
$("addCheck").onclick=()=>{
    try{
        const q=getNumber($("quantity").value,"Copies",0),type=$("relation").value,k=$("resource").value;
        if(!Object.hasOwn(pick().Access,k))throw new Error("No record of that resource.");
        for(const key of ["MinimumAccess","ExactAccess"]){
            const d=condition()[key];
            if(d){delete d[k];if(!Object.keys(d).length)delete condition()[key];}
        }
        (condition()[type]??={})[k]=q;showChecks();review();
    }catch(e){showError(e.message);}
};
function showReduction(reset=false){
    const row=pick().Reductions?.[+$("cutTrade").value];
    if(!row)return;
    const [who,k,n,got]=row;
    const keep=$("keepPieces");
    keep.max=n-1;
    if(reset)keep.value="";
    keep.placeholder=" to "+(n-1);
    disabled("cutOrder",!isCount(keep.value,0,n-1));
    $("cutHint").textContent=textResource(k)+" · Purchased from E"+who+" × "+n+". "+
        (got==null?"Delivery unknown. ":"Delivered "+got+". ")+
        "Keeping 0 cancels only this resource from this supplier. The game confirms upkeep and access.";
}
$("cutTrade").onchange=()=>showReduction(true);
$("keepPieces").oninput=()=>showReduction();
$("cutOrder").onclick=()=>{
    try{
        const [who,k,n,got]=pick().Reductions[+$("cutTrade").value];
        const keep=getNumber($("keepPieces").value,"Copies to keep",0,n-1);
        const steps=readList("opening");
        if(steps.some(s=>s.Seat===activeSeat&&s.Tool==="trade_buy"&&+s.Args?.empireId===who&&s.Args.resource===k))
            throw new Error("An action already exists for this supplier and resource. Edit it first.");
        steps.push(reduceOrder(activeSeat,who,k,n,keep,got));
        setList("opening",steps);$("opening").closest("details").open=true;review();
    }catch(e){showError(e.message);}
};
function tradeHint(){
    const offer=$("trade").value===""?null:pick().Trade?.[+$("trade").value];
    $("pieces").disabled=!offer;
    disabled("addTrade",!offer||!isCount($("pieces").value,1,offer[2]));
    if(!offer){$("tradeHint").textContent="";return;}
    const [seller,,left,,owned]=offer;
    $("pieces").max=String(left);
    $("pieces").placeholder="1 to "+left;
    const delta=+$("pieces").value;
    $("tradeHint").textContent="Purchased from E"+seller+" × "+owned+". "+
        (Number.isInteger(delta)&&delta>0&&delta<=left?"Total after purchase · "+(owned+delta)+". ":"Additional copies · 1 to "+left+". ")+
        "The handoff pauses if the existing quantity changes.";
}
$("trade").onchange=()=>{$("pieces").value="";tradeHint();};
$("pieces").oninput=tradeHint;
$("addTrade").onclick=()=>{
    try{
        const offer=pick().Trade[+$("trade").value],[partner,resource,n]=offer;
        const order=purchaseOrder(activeSeat,offer,getNumber($("pieces").value,"Copies to add",1,n));
        const steps=readList("opening");
        if(steps.some(s=>s.Seat===activeSeat&&s.Tool==="trade_buy"&&+s.Args?.empireId===partner&&s.Args.resource===resource))
            throw new Error("This purchase is already scheduled for that seat. Edit the existing opening action.");
        steps.push(order);
        setList("opening",steps);$("opening").closest("details").open=true;review();
    }catch(e){showError(e.message);}
};
$("advance").onchange=()=>disabled("addCulture",!$("advance").value);
$("addCulture").onclick=()=>{
    try{
        const c=$("advance").value,t=current.SourceTurn,steps=readList("prior");
        if(!pick().Choices?.includes(c))throw new Error("This culture is unavailable to the selected seat.");
        if(steps.some(s=>s.Turn===t&&s.Seat===activeSeat&&s.Tool==="advance_era"))throw new Error("This seat already has an era change on this turn.");
        steps.push(cultureOrder(pick(),c,t));
        setList("prior",steps.sort((a,b)=>a.Turn-b.Turn));$("target").value=Math.max(t+1,+$("target").value);
        if(+$("target").value===t+1){condition().Culture=c;condition().Era=pick().Era+1;}
        renderActive();review();
    }catch(e){showError(e.message);}
};
$("pin").onchange=()=>{manualPin=checked("pin");review();};
$("selectAll").onclick=()=>{for(const p of current.Seats)$(idFor("model",p.Seat)).checked=p.Alive;review();};
$("clearStock").onclick=()=>{for(const p of current.Seats)for(const k of ["Money","Influence"])$(idFor(k,p.Seat)).value="";review();};
$("reset").onclick=()=>fresh(current.SourceTurn);
$("workspace").addEventListener("input",e=>{if(e.target.id!=="pin")review();});
$("export").onclick=()=>download("plan");$("baseline").onclick=()=>download("plain");
// Multi-seat planning is independent of the raw save filters, so a currently
// impossible condition can be corrected without destroying the previous edit.
const goals=new Map();
for(const [here,origin]of [["goalResource","findRes"],["goalEra","requireEra"],["goalCulture","requireCulture"]])
    $(here).replaceChildren(...Array.from($(origin).options,x=>new Option(x.text,x.value)));
opts("goalSeat",[...allSeats].map(i=>[i,"E"+i]));
$("goalTurn").value=byTurn.has(wanted)?wanted:byTurn.has(300)?300:rows.at(-1).SourceTurn;
function updateGoalList(){
    const results=$("goalResults"),info=$("goalInfo"),tagArea=$("goalTags");
    tagArea.replaceChildren();results.replaceChildren();
    const add=(s,k,title,remove)=>{
        const button=node("button","E"+s.Seat+" · "+title+"  ×");
        button.onclick=()=>{
            remove();
            if(!Object.keys(s[k]||{}).length)delete s[k];
            if(Object.keys(s).length===1)goals.delete(s.Seat);
            updateGoalList();
        };
        tagArea.append(button);
    };
    for(const s of goals.values()){
        if(s.Era!=null)add(s,"Era",era(s.Era),()=>delete s.Era);
        if(s.Culture)add(s,"Culture",textCulture(s.Culture),()=>delete s.Culture);
        for(const mode of ["MinimumAccess","ExactAccess"])for(const [k,n]of Object.entries(s[mode]||{}))
            add(s,mode,textResource(k)+(mode==="ExactAccess"?" = ":" ≥ ")+n,()=>delete s[mode][k]);
    }
    if(!goals.size){info.textContent="Add a handoff goal to see matching plans.";return;}
    try{
        const t=getNumber($("goalTurn").value,"Target turn",1,2147483646);
        const required=Array.from(goals.values()).sort((a,b)=>a.Seat-b.Seat);
        const proposals=proposeHandoffs(rows.filter(selectedRep),required,t,checked("allowOrders"));
        const exact=proposals.filter(x=>x.turn===t);
        if(!proposals.length){
            info.textContent="No verified start meets every goal in this branch. Relax the quantity, culture or era. Undiscovered resources have unknown counts.";
            return;
        }
        info.textContent=exact.length?"T"+t+" · Candidate plans "+exact.length+".":"T"+t+" has no match. Applying a nearby plan uses its displayed handoff turn.";
        for(const item of (exact.length?exact:proposals.slice(0,4))){
            const {row,turn,prior,opening,notes}=item;
            const line=node("div",null,"goalResult");
            const desc=node("div");
            desc.append(node("b","Load T"+row.SourceTurn+" → Handoff T"+turn));
            const summary=notes.map(a=>"E"+a.seat+(a.culture?
                (a.from===a.culture?" · Keep on load · ":" · Choose on load · ")+textCulture(a.culture)+" ("+era(a.era)+")":
                a.cut?" · From E"+a.partner+", reduce "+textResource(a.resource)+" by "+a.cut+" and keep "+a.keep:
                " · From E"+a.partner+", buy "+textResource(a.resource)+" × "+a.buy));
            desc.append(node("p",summary.join(". ")||"Load directly. Recorded conditions match."));
            for(const entry of tradeBudgets(row,opening)){
                const hint=entry.known?"Estimated cost "+number(entry.total):"Incomplete quote";
                const warning=entry.after<0&&row.SourceTurn===turn?" · Insufficient Money. Adjust after applying.":"";
                desc.append(node("p","E"+entry.seat+" "+hint+warning,warning?"attention":""));
            }
            if(repKind(row)==="varied")desc.append(node("p","Reloads differed. Pin and verify the fingerprint before handoff."));
            const use=node("button","Apply T"+turn,"small");
            use.onclick=()=>{
                clear();$("preset").value="";turnChoices(row.SourceTurn);
                changeSource(row,{TargetTurn:turn,BeforeHandoff:prior,AtHandoff:opening});
                for(const g of required)tests[g.Seat]=clone(g);
                $("active").value=required[0].Seat;
                renderActive();review();
                info.textContent="Applied T"+turn+". Review the seats and balances below before exporting.";
                $("workspace").scrollIntoView({block:"start"});
            };
            line.append(desc,use);results.append(line);
        }
    }catch(e){info.textContent=e.message;}
}
$("addGoal").onclick=()=>{
    try{
        const seat=+$("goalSeat").value,resource=$("goalResource").value,mode=$("goalRule").value;
        const g=clone(goals.get(seat)||{Seat:seat});
        if(!$("goalEra").value&&!$("goalCulture").value&&!resource)throw new Error("Specify at least one era, culture or resource.");
        if($("goalEra").value)g.Era=+$("goalEra").value;
        if($("goalCulture").value)g.Culture=$("goalCulture").value;
        if(resource){
            const n=getNumber($("goalQty").value,"Copies",0);
            for(const k of ["MinimumAccess","ExactAccess"])if(g[k]){
                delete g[k][resource];if(!Object.keys(g[k]).length)delete g[k];
            }
            (g[mode]??={})[resource]=n;
        }
        goals.set(seat,g);
        for(const key of ["goalEra","goalCulture","goalResource"])$(key).value="";
        $("goalQty").value=1;
        updateGoalList();
    }catch(e){$("goalInfo").textContent=e.message;}
};
$("goalTurn").oninput=updateGoalList;
$("allowOrders").onchange=updateGoalList;
$("resetGoals").onclick=()=>{goals.clear();updateGoalList();};
updateGoalList();
clear();fresh(byTurn.has(wanted)?wanted:byTurn.has(300)?300:rows.at(-1).SourceTurn);
}
const query=new URLSearchParams(location.search);
if(query.has("bank")){
    const key=query.get("bank"),turn=Number(query.get("turn"));
    const linked=banks.filter(x=>x.seriesKey===key&&x.rows.some(r=>r.SourceTurn===turn));
    if(linked.length===1&&/^[a-f0-9]{24}$/.test(key))mount(banks.indexOf(linked[0]),turn);
    else{
        document.querySelector("main").replaceChildren(node("h2","This turn belongs to another save series. Open the matching Scenario Lab page."));
    }
}else mount(0);
})();
