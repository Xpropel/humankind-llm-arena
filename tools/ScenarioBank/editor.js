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
    $("summary").textContent="请打开由 studio.py 生成的本地目录页。源模板没有存档数据。";
    $("workspace").hidden=true;return;
}
const library=JSON.parse(dataText),banks=[library,...(library.branches||[])];
const initial=document.querySelector("main").cloneNode(true);
function mount(bankNumber,wanted){
if(wanted!==undefined)document.querySelector("main").replaceWith(initial.cloneNode(true));
const {rows,presets,resources}=banks[bankNumber];
if(banks.length>1){
    $("branches").hidden=false;
    opts("branch",banks.map((bank,i)=>[i,bank.name||"原局"]));
    $("branch").value=bankNumber;
    $("branchNote").textContent="分支各自读档。切换时优先保留回合编号，重新载入该局的席位、资源和指纹。";
    $("branch").onchange=()=>mount(+$("branch").value,current?.SourceTurn??rows[0].SourceTurn);
}
const byTurn=new Map(rows.map(r=>[r.SourceTurn,r]));
const clone=obj=>JSON.parse(JSON.stringify(obj));
const sortNumber=(a,b)=>a-b;
const number=measured;
const eras=["新石器","远古","古典","中世纪","近世","工业","当代"];
const era=n=>Number.isInteger(n)?"时代 "+n+" · "+(eras[n]??"其他"):"时代未知";
const cname={
    DefaultTribe:"部落",Phoenicia:"腓尼基",ZhouChina:"周",MycenaeanCivilization:"迈锡尼",Assyria:"亚述",AksumiteEmpire:"阿克苏姆",
    Carthage:"迦太基",Goths:"哥特",Huns:"匈人",AztecEmpire:"阿兹特克",FrankishKingdom:"法兰克",Mississippi:"密西西比",
    MongolEmpire:"蒙古",CaribbeanPirates:"加勒比海盗",OttomanEmpire:"奥斯曼",PolishKingdom:"波兰",VenetianRepublic:"威尼斯",
    AfsharidPersia:"阿夫沙尔波斯",Germany:"德国",Siam:"暹罗",ZuluKingdom:"祖鲁",Brazil:"巴西",India:"印度",Turkey:"土耳其",USSR:"苏联",USA:"美国"
};

const textCulture=v=>{const k=(v||"").replace(/^Civilization_Era\d+_/,"");return cname[k]||k||"未记录";};
const textResource=k=>rname[resources[k]]||resources[k]||k;
const recordName=p=>"E"+p.Seat+" · "+textCulture(p.Culture);
const pickCulture=new Map();
const allSeats=new Set();
const allEras=new Set();
for(const r of rows)for(const p of r.Seats){
    allSeats.add(p.Seat);if(Number.isInteger(p.Era))allEras.add(p.Era);
    if(p.Culture)pickCulture.set(p.Culture,textCulture(p.Culture));
}
const cultureList=[...pickCulture];
const empty=["","不限"];
const availCultures=[...new Set([...pickCulture.keys(),...rows.flatMap(r=>r.Seats.flatMap(s=>s.Choices||[])),
    ...presets.flatMap(p=>(p.plan.Require||[]).map(s=>s.Culture).filter(Boolean))])].sort();
const sitLabels={CanAcceptDemandIntoDebt:"有可接受的致负债索赔",UnderSiege:"被围城",Besieging:"正在围城",InBattle:"战斗中",ActingInBattle:"战术操作中",MinAircraft:"拥有飞机"};
let current,basePreset,filtered=[],tests=[],players=[],activeSeat=0,manualPin;
const checked=e=>$(e).checked;
const two=n=>String(n).padStart(3,"0");
const idFor=(kind,seat)=>kind+seat;
const condition=()=>tests[activeSeat];
const pick=()=>current.Seats[activeSeat];
const claimName=(x)=>x.replace(/^T(\d+)-/,"T$1 · ");
const countVerified=rows.filter(r=>r.Fingerprint).length;
$("summary").textContent=rows.length+" 个候选回合 · "+countVerified+" 个已重载复核 · T"+rows[0].SourceTurn+" 至 T"+rows.at(-1).SourceTurn;
opts("who",[empty,...[...allSeats].map(i=>[i,"席位 E"+i])]);
opts("epoch",[empty,...[...allEras].sort(sortNumber).map(i=>[i,era(i)])]);
opts("culture",[empty,...cultureList]);
opts("requireCulture",[empty,...availCultures.map(x=>[x,textCulture(x)])]);
opts("requireEra",[empty,...[...new Set([...allEras,...eras.keys()])].sort(sortNumber).map(n=>[n,era(n)])]);
opts("preset",[["","自定义方案"],...presets.map((p,i)=>[String(i),claimName(p.name)])]);
opts("findRes",[empty,...[...new Set(rows.flatMap(r=>r.Seats.flatMap(s=>Object.keys(s.Access))))].sort()
    .map(key=>[key,textResource(key)+" · "+key])]);
opts("findPeer",[empty,...[...allSeats].map(id=>[id,"E"+id])]);
const diplomacy={
    DeclareFormalWar:"正式宣战",DeclareSurpriseWar:"突袭宣战",DeclareEndOfAlliance:"结束同盟",
    ProposeAllianceTreaty:"提议同盟",ProposeEndWarTreaty:"提议白和平",ProposeEconomicalAgreement:"提出经济协议",
    ProposeMilitaryAgreement:"提出军事协议",ProposeCulturalAgreement:"提出文化协议",ProposeInformationAgreement:"提出信息协议"
};
const states={PartialyKnown:"单向接触",War:"战争",Peace:"和平",Alliance:"同盟",VassalToLiege:"宗主与附庸",VassalToExternal:"附庸与第三方",VassalToFellowVassal:"同属一个宗主国"};
const orderLabels={diplomacy:"外交",enact_civic:"颁布政策",minor_action:"独立民族",upgrade_outpost:"前哨升级",
    attach_outpost:"并入城市",detach_territory:"分离领地",army_upkeep:"军队维护",trade_buy:"贸易",advance_era:"文化晋级",
    research_queue:"研究队列",city_queue:"建设队列",change_unit_spawn_position:"出兵地点",city_workers:"岗位配置",
    city_buyout:"立即完成建设",move_army:"移动军队",attack:"发起战斗",develop_deposit:"开发资源"};
const minLabels={MinWars:"敌对席位（含附庸关联）",MinDirectWars:"直接交战的对手",MinLinkedConflicts:"附庸关联冲突",
    MinOccupiedCities:"本方被占城市",MinCapturedCities:"占领的别国城市",MinControlledCities:"本方可控城市",MaxControlledCities:"本方可控城市上限",
    MinSurrenderDrafts:"本席投降草案",MinIncomingSurrenders:"收到的投降条款",MinActiveBattles:"参与的战斗",MinVisibleArmies:"视野中的外国军队",MinAircraft:"飞机",
    MinOwnSquadrons:"飞行中队",MinArmies:"军团",MinCities:"计入上限的城市",MinPopulation:"城市总人口",MinFame:"名望",MinEraStars:"时代星星",
    MinIncomingDemands:"收到的外交要求",MinIncomingProposals:"收到的条约或协议",MinCampRequests:"可接受的前哨请求",
    MinMercenaryContracts:"雇佣合同",MinNarrativeEvents:"待选叙事事件",MinOsmosis:"文化渗透事件"};
opts("metric",Object.entries(minLabels).filter(([key])=>key!=="MinAircraft"));
const ops=()=>pick().Orders||[];
function actionLabel(tool,a,info){
    if(tool==="develop_deposit"){
        const xy="("+a.x+", "+a.y+")";
        const [id,who,mode,price,gain,shared]=info||[];
        const site=(who!=null?"E"+who+" ":"")+(id?textResource(id)+" ":"")+xy;
        if(a.op==="buyout")return "聚落 "+a.cityId+" 买断 "+a.item+" · "+site+" · "+
            (info?displayQuote(price,a.currency):a.currency);
        if(a.op!=="invest")return "开发方式未指定 · "+site;
        return (mode==="build"?"商人新建采集设施":"商人投资")+" · "+site+
            (info?" · "+displayQuote(price,"Influence"):"")+
            (gain==null?"":" · 本席金钱变化 "+number(gain))+(shared==null?"":" · 归属方金钱变化 "+number(shared));
    }
    if(tool==="diplomacy")return "→ E"+a.empireId+" · "+(diplomacy[a.action]||a.action);
    if(tool==="enact_civic")return (info?info+" · ":"")+a.civic+" 选项 "+a.choice;
    if(tool==="minor_action")return "独立民族 "+a.minorId+" · "+(a.treaty||a.op==="give_camp"&&"赠予前哨 "+a.outpostId+" → 军队 "+a.armyId||a.op);
    if(tool==="trade_buy"){
        const resource=a.resource?textResource(a.resource):a.category||"许可";
        return "E"+a.empireId+" · "+resource+(a.op==="reduce"?
            " 减至 "+a.count+" 份":isYes(a.buyAllAffordable)?" 购买全部可负担份数":a.category?" 整类购买":" 购买至 "+a.count+" 份");
    }
    if(tool==="advance_era")return "当回合确认 · "+(isYes(a.transcend)?"延续当前文化":textCulture(a.culture));
    if(tool==="attach_outpost")return "前哨 "+a.outpostId+" → 城市 "+a.cityId+(info?" · "+displayQuote(...info):"");
    if(tool==="detach_territory")return "城市 "+a.cityId+" · 分离领地 "+a.territoryId;
    if(tool==="upgrade_outpost")return "前哨 "+a.outpostId+(info!=null?" · "+displayQuote(...(Array.isArray(info)?info:[info])):"");
    if(tool==="move_army"||tool==="attack")return orderLabels[tool]+" "+a.armyId+" → ("+a.x+", "+a.y+")"+
        (a.targetId?" · 目标 "+a.targetId:"")+(a.mode==="direct"?(isYes(a.useInstantResolve)?" · 即时结算":" · 常规交战"):" · 最多 "+a.maxTurns+" 回合");
    return (orderLabels[tool]||tool)+(a.op?" · "+a.op:"")+(a.armyId?" "+a.armyId:"");
}
function fillOps(){
    const list=ops().map(([t,a,info],i)=>[String(i),actionLabel(t,a,info),t])
        .filter(q=>q[2]===$("opKind").value).map(q=>q.slice(0,2));
    opts("opValue",list.length?list:[["","暂无可选操作"]]);
    disabled("opValue",!list.length);disabled("opWhen",!list.length);disabled("addOp",!list.length);opHint();
}
function opHint(){
    const choice=ops()[+$("opValue").value];
    if(!choice||$("opValue").value===""){$("opHint").textContent="本席仍可在下方编辑支持的准备动作。";return;}
    const [tool,args,info]=choice;
    const note=tool==="develop_deposit"?"费用、效果与行动资格以执行时复核为准。":
        tool==="diplomacy"&&args.action.startsWith("Declare")?"将改变双边关系。宣战后会复核双方使馆记录。":
        tool==="enact_civic"?"政策生效后，后续动作的计价方式和费用可能变化。":
        tool==="minor_action"&&args.op==="give_camp"?"会转交前哨所有权，接收方必须仍在可见范围并提出请求。":
        tool==="minor_action"&&args.op==="treaty"?"同组条约会相互替换。":"";
    $("opHint").textContent=actionLabel(tool,args,info)+"。"+note;
}
function tags(id,items){
    const root=$(id);root.replaceChildren();
    for(const [label,remove] of items){
        const b=node("button",label+" ×");b.title="删除要求";b.onclick=()=>{remove();showGoals();review();};root.append(b);
    }
}
function showGoals(){
    const s=condition(),items=[];
    for(const [name,values] of Object.entries({Relations:s.Relations,MinWarSupport:s.MinWarSupport}))
        for(const [id,n]of Object.entries(values||{})){
            const label="E"+id+" · "+(name==="Relations"?(states[n]||n):"支持度 ≥ "+n);
            items.push([label,()=>{delete s[name][id];if(!Object.keys(s[name]).length)delete s[name];}]);
        }
    tags("peerChecks",items);
    tags("metricChecks",Object.entries(minLabels).filter(([key])=>key!=="MinAircraft"&&s[key]!=null)
        .map(([k,label])=>[label+(k.startsWith("Max")?" ≤ ":" ≥ ")+s[k],()=>{delete s[k];}]));
}
function strategicSeat(){
    const p=pick(),others=current.Seats.filter(x=>x.Seat!==p.Seat&&x.Alive);
    const summary=$("seatFacts");summary.replaceChildren();
    for(const [k,key] of [["人口","Population"],["可见外国军队","VisibleArmies"],["每回合金钱","MoneyNet"],
        ["每回合影响力","InfluenceNet"],["待选事件","Narrative"],["收到要求","IncomingDemands"],["可控城市","Controlled"],
        ["本方被占","Occupied"],["占领别国","Captured"],["可编辑投降草案","PeaceDrafts"]]){
        if(p[key]!=null)summary.append(node("span",k+" "+number(p[key])));
    }
    for(const [peer,amount,balance] of p.DebtChoices||[])summary.append(node("span",
        "接受 E"+peer+" 索赔将支付 "+number(amount)+"，支付后金钱 "+number(balance),"money"));
    $("contacts").replaceChildren(...(p.Peers||[]).map(([id,state,support])=>node("span",
        "E"+id+" · "+(states[state]||state)+(support!=null?" · 我方战争支持度 "+number(support):""))));
    opts("peer",others.map(x=>[x.Seat,recordName(x)]));disabled("addPeer",!others.length);
    $("support").value="";$("peerState").value="";
    const kinds=[...new Set(ops().map(x=>x[0]))];
    opts("opKind",kinds.length?kinds.map(x=>[x,orderLabels[x]||x]):[["","暂无选项"]]);
    disabled("opKind",!kinds.length);$("opWhen").value="opening";fillOps();showGoals();
}
$("opKind").onchange=fillOps;$("opValue").onchange=opHint;
$("addOp").onclick=()=>{
    try{
        const entry=$("opValue").value!==""&&ops()[+$("opValue").value];if(!entry)throw new Error("请选择当前席位的操作");
        const [tool,args]=entry,when=$("opWhen").value,steps=readList(when);
        const next={Seat:activeSeat,Tool:tool,Args:clone(args)};
        if(when==="prior")next.Turn=current.SourceTurn;
        validatePreparationOrder(next,current,when==="opening");
        if(steps.some(s=>s.Seat===activeSeat&&s.Tool===tool&&s.Turn===next.Turn&&JSON.stringify(s.Args)===JSON.stringify(args)))
            throw new Error("这个动作已加入方案。");
        steps.push(next);
        if(when==="prior"){steps.sort((a,b)=>a.Turn-b.Turn);$("target").value=Math.max(next.Turn+1,+$("target").value);}
        setList(when,steps);review();
    }catch(e){showError(e.message);}
};
$("metric").onchange=()=>{
    const ceiling=$("metric").value.startsWith("Max");
    $("metricLabel").firstChild.textContent=ceiling?"至多":"至少";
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
        if(!id||!state&&!sup)throw new Error("请选择双边状态或输入最低支持度");
        if($("support").validity.badInput||sup!==""&&(!Number.isFinite(+sup)||+sup<0))throw new Error("请填写有效的支持度");
        if(state)(condition().Relations??={})[id]=state;
        if(sup!=="")(condition().MinWarSupport??={})[id]=+sup;
        showGoals();review();
    }catch(e){showError(e.message);}
};
function stepList(plan){
    const root=$("steps");root.replaceChildren();root.hidden=true;
    for(const [key,id]of [["BeforeHandoff","prior"],["AtHandoff","opening"]]){
        (plan[key]||[]).forEach((s,i)=>{
            if(root.hidden){root.hidden=false;root.append(node("h4","准备顺序"));}
            const row=node("div"),remove=node("button","移除","ghost");
            row.append(node("span","T"+(id==="prior"?s.Turn:plan.TargetTurn)+" · E"+s.Seat+"  "+actionLabel(s.Tool,s.Args)));
            remove.setAttribute("aria-label","移除第 "+(i+1)+" 项"+(id==="prior"?"提前操作":"开局操作"));
            remove.onclick=()=>{try{const steps=readList(id);steps.splice(i,1);setList(id,steps);review();}catch(e){showError(e.message);}};
            row.append(remove);root.append(row);
        });
    }
}
function getNumber(x,title,min,max=2147483647){
    if(x===""||!Number.isSafeInteger(Number(x))||Number(x)<min||Number(x)>max)throw new Error(title+" 需为 "+min+" 至 "+max+" 之间的整数");
    return Number(x);
}
function disabled(id,flag){$(id).disabled=!!flag;}
function readList(id){
    let v;
    try{v=operatorList($(id).value||"[]",id==="extra");}catch(error){throw new Error(id+" · "+error.message);}
    if(!Array.isArray(v)||v.some(x=>!x||typeof x!=="object"||Array.isArray(x)))throw new Error(id+" 需要 JSON 对象数组");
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
    if(!f.who){hint.textContent="先选择具体席位，再保留当前筛选。";return;}
    if(!f.epoch&&!f.culture&&!f.situation&&!f.findRes&&!f.findPeer){
        hint.textContent="请添加时代、文化、局势、资源或双边条件。";return;
    }
    if(!filtered.length){hint.textContent="暂无匹配的起点，请先调整条件。";return;}
    if(kept.some(x=>JSON.stringify(x.f)===JSON.stringify(f))){hint.textContent="已保留该条件。";return;}
    const label=["E"+f.who,f.epoch&&era(+f.epoch),f.culture&&textCulture(f.culture),
        f.situation&&$("situation").selectedOptions[0].textContent,
        f.findRes&&(textResource(f.findRes)+" ≥ "+f.findQty),
        f.findPeer&&("与 E"+f.findPeer+" "+$("findState").selectedOptions[0].textContent)].filter(Boolean).join(" · ");
    kept.push({label,f});resetFields();filterTags();fresh(current?.SourceTurn);
    hint.textContent="已叠加到读档筛选。交接时的要求请在各席单独设置。";
};
const repKind=r=>!r?.Replication?"":r.Replication.Loads<2?"single":r.Replication.Variants>1?"varied":"same";
const selectedRep=r=>!$("repFilter").value||repKind(r)===$("repFilter").value;
$("repControl").hidden=!rows.some(r=>r.Replication);
function drawRep(r){
    const area=$("repNotice"),data=r?.Replication;
    area.replaceChildren();area.hidden=!data;
    if(!data)return;
    area.classList.toggle("varied",data.Variants>1);
    let note="基准存档独立重载 "+data.Loads+" 次。";
    if(data.Loads===1)note+="仅观察一次，尚未比较重复读档。";
    else if(data.Variants===1)note+="这些读档的开局指纹一致。";
    else note+="共 "+data.Variants+" 种开局指纹，其中 "+data.Equal+" 次与表中起点一致。";
    if(data.Blocked>0)note+="有 "+data.Blocked+" 次未通过指定指纹检查，已阻止接手。";
    area.append(node("strong",note));
    const guide=node("details");
    guide.append(node("summary",data.Variants>1?"查看差异与比较范围":"查看比较范围"));
    if(data.ChangeAreas.length)guide.append(node("div",data.ChangeAreas.join("、")));
    guide.append(node("div","每次独立读档计一次。比对交接时已记录的玩家状态，包括地图、可见军队和决策。后续回合仍可能不同。改变参数或预先执行操作后，应对新起点重新核验。"));
    area.append(guide);
}
function turnChoices(turn){
    const f=selected();
    disabled("findQty",!f.findRes);disabled("findState",!f.findPeer);
    filtered=rows.filter(r=>selectedRep(r)&&(!checked("onlyHeld")||r.Fingerprint)&&kept.every(x=>matches(r,x.f))&&matches(r,f));
    const none=!filtered.length;
    $("workspace").hidden=none;$("none").hidden=!none;
    ["source","turnBar","prev","next"].forEach(id=>disabled(id,none));
    $("matches").textContent=filtered.length+" 个匹配回合";
    $("lo").textContent=none?"":"T"+filtered[0].SourceTurn;
    $("hi").textContent=none?"":"T"+filtered.at(-1).SourceTurn;
    $("turnBar").min=0;$("turnBar").max=Math.max(0,filtered.length-1);
    opts("source",filtered.map(r=>[r.SourceTurn,"T"+two(r.SourceTurn)]));
    if(none){$("qualification").textContent="无匹配";return;}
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
        link.hidden=false;link.textContent="观看 T"+row.SourceTurn+" 原始局势 ↗";
    }
    $("filterHint").textContent="";
    const source=row.SourceTurn,i=filtered.findIndex(x=>x.SourceTurn===source);
    $("source").value=source;$("turnBar").value=i;$("turnBar").setAttribute("aria-valuetext","第 "+source+" 回合");
    disabled("prev",i<=0);disabled("next",i>=filtered.length-1);disabled("turnBar",filtered.length===1);
    drawRep(row);
    $("qualification").classList.toggle("held",!!row.Fingerprint&&repKind(row)!=="varied");
    $("qualification").textContent=repKind(row)==="varied"?"重载有差异":repKind(row)==="same"?"重载一致":row.Fingerprint?"起点已复核":"回合内观察";
    $("origin").textContent=row.SourceTitle+"  ·  "+(row.Fingerprint?"表格来自该存档的回合开端，开局操作另计。":"表格来自本回合的历史记录，读档时的数值与战斗阶段可能不同。");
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
        box.setAttribute("aria-label","模型接管 "+recordName(s));box.disabled=!s.Alive;cell.append(box);tr.append(cell);
        const name=node("td"),bold=node("strong");bold.append(node("b","E"+id),textCulture(s.Culture));name.title=s.Culture;
        name.append(bold,node("small",(eras[s.Era]||era(s.Era))+" · "+number(s.Controlled??s.Cities)+" 城"+(s.Occupied?"，被占 "+s.Occupied:"")+(s.Captured?"，占领 "+s.Captured:"")+" · "+number(s.Armies)+" 军团"));
        tr.append(name);
        const status=node("td");
        const wars=s.Wars.map(t=>(s.LinkedWars?.includes(t)?"关联":"交战")+" E"+t);
        if(s.WarStatusComplete===false)wars.push("部分交战状态未知");
        const war=wars.length?wars.join("、"):"无大国战争";
        status.append(node("span",s.Alive?war:"已淘汰"),node("small",[s.Battles.length?s.Battles.length+" 场战斗":"",s.Sieges.length?"围城":"",s.Aircraft?s.Aircraft+" 架飞机":"",!s.Battles.length&&!s.Sieges.length&&!s.Aircraft?s.Researched+" 科技":""].filter(Boolean).join(" · ")));
        tr.append(status);
        const applied=plan?.Stocks?.find(x=>x.Seat===id)||{};
        for(const [kind,label]of [["Money","金钱"],["Influence","影响力"]]){
            const col=node("td"),input=node("input");input.type="number";input.step=1;input.id=idFor(kind,id);
            input.placeholder=number(s[kind]);input.disabled=!s.Alive;input.setAttribute("aria-label","E"+id+" "+label+"初值");
            input.step="any";
            input.title=s.FixedPointScale==null?"未记录金额精度，执行前将由游戏复核":"游戏金额单位为 1/"+s.FixedPointScale;
            input.value=applied[kind]??"";
            col.append(input,node("small","原值 "+number(s[kind]),s[kind]<0?"money":""));tr.append(col);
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
    $("history").replaceChildren(node("b","文化历程　"),chain.map(textCulture).join("  →  ")+"　·　名望 "+(p.Fame==null?"未知":number(p.Fame)));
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
    if(!keys.length)$("resources").append("本席尚未发现资源。");
    disabled("addCheck",keys.length===0);highlight();
    const trades=(p.Trade||[]).map(([id,k,n,c,owned],i)=>[i,"E"+id+" · "+textResource(k)+" · 可增 "+number(n)+" · 报价 "+number(c),owned,n])
        .filter(([, ,owned,n])=>Number.isInteger(owned)&&isCount(owned)&&Number.isInteger(n)&&isCount(n,1)).map(r=>r.slice(0,2));
    opts("trade",trades.length?trades:[["","暂无符合条件的报价"]]);disabled("addTrade",!trades.length);
    $("pieces").value="";tradeHint();
    const cuts=(p.Reductions||[]).map(([id,k,n,got],i)=>[i,"E"+id+" · "+textResource(k)+" · 已购 "+n+" · 到货 "+(got??"未知")]);
    $("reduceBox").hidden=!cuts.length;
    opts("cutTrade",cuts);showReduction(true);
    const cultures=(p.Choices||[]).filter(isText).map(code=>[code,(code===p.Culture?"延续 ":"选择 ")+textCulture(code)+" · "+code]);
    opts("advance",[["",cultures.length?"请选择文化或延续当前文化":"没有已记录的可选文化"],...cultures]);disabled("addCulture",true);
    showChecks();strategicSeat();
}
function highlight(){
    for(const el of $("resources").children)el.setAttribute("aria-pressed",el.dataset.key===$("resource").value?"true":"false");
}
function showChecks(){
    $("checks").replaceChildren();
    for(const type of ["MinimumAccess","ExactAccess"])for(const [key,num]of Object.entries(condition()[type]||{})){
        const b=node("button",textResource(key)+(type==="MinimumAccess"?" ≥ ":" = ")+num+"  ×");
        b.title="删除这项条件";b.onclick=()=>{delete condition()[type][key];if(!Object.keys(condition()[type]).length)delete condition()[type];showChecks();review();};
        $("checks").append(b);
    }
}
function merge(target,key,value){
    if(["__proto__","constructor","prototype"].includes(key))throw new Error("不支持的字段");
    if(target[key]===undefined){target[key]=clone(value);return;}
    if(value!==null&&typeof value==="object"&&!Array.isArray(value)&&target[key]!==null&&typeof target[key]==="object"&&!Array.isArray(target[key])){
        for(const [k,v]of Object.entries(value))merge(target[key],k,v);return;
    }
    if(JSON.stringify(target[key])!==JSON.stringify(value))throw new Error("条件冲突，检查 "+key+" 或补充验收条件");
}
function build(){
    const row=current,t=row.SourceTurn,n=row.Seats.length;
    const target=getNumber($("target").value,"目标回合",t);
    const count=getNumber($("duration").value,"运行回合数",1,2147483647-target);
    const seats=row.Seats.filter(s=>checked(idFor("model",s.Seat))).map(s=>s.Seat);
    if(!seats.length)throw new Error("请至少选择一个存活的模型席位。");
    const plan={SourceTitle:row.SourceTitle,SourceFile:row.SourceFile,SourceSha256:row.SourceSha256,
        SourceTurn:t,TargetTurn:target,SeatCount:n,Players:{Seats:seats,Turns:count,ManualBattles:checked("manual")}};
    const plain=clone(plan);
    if(t===target&&row.Fingerprint)plain.ExpectedFingerprint=row.Fingerprint;
    const stocks=[],req=clone(tests);
    for(const s of row.Seats){
        let a={Seat:s.Seat};
        for(const kind of ["Money","Influence"]){
            const field=$(idFor(kind,s.Seat));if(field.validity.badInput)throw new Error("请检查库存数值");
            if(field.value!==""){
                const f=enteredAmount(field.value);
                if(f==null)throw new Error(recordName(s)+" 的库存数值无法准确导出，请减少有效位数。");
                if(!validStock(f,s.FixedPointScale))
                    throw new Error(recordName(s)+" 的库存超出有效范围"+(s.FixedPointScale==null?"。":"或不符合游戏金额单位 1/"+s.FixedPointScale+"。"));
                a[kind]=f;
            }
        }
        if(Object.keys(a).length>1)stocks.push(a);
        if(checked("lockCulture")){
            if(!Number.isInteger(s.Era)||!isText(s.Culture))throw new Error("E"+s.Seat+" 没有完整的时代和文化记录，无法锁定全部席位");
            merge(req[s.Seat],"Era",s.Era);merge(req[s.Seat],"Culture",s.Culture);
        }
    }
    for(const group of readList("extra")){
        if(!Number.isInteger(group.Seat)||group.Seat<0||group.Seat>=n)throw new Error("补充条件中需要有效的 Seat");
        for(const [k,v]of Object.entries(group))merge(req[group.Seat],k,v);
    }
    const require=req.filter(x=>Object.keys(x).length>1);
    for(const s of require){
        if(s.MinControlledCities>s.MaxControlledCities)throw new Error("可控城市的下限超过了上限");
        if((s.MinDirectWars||0)+(s.MinLinkedConflicts||0)>=n)throw new Error("直接交战与附庸关联的对手总数超过可用席位");
    }
    for(const s of require)for(const [k,v]of Object.entries(s.ExactAccess||{}))if(s.MinimumAccess?.[k]>v)throw new Error("资源数量冲突，检查 "+k);
    if(stocks.length)plan.Stocks=stocks;
    if(require.length)plan.Require=require;
    const prior=readList("prior"),opening=readList("opening");
    validatePreparation(row,target,prior,opening);
    if(prior.length)plan.BeforeHandoff=prior;
    if(opening.length)plan.AtHandoff=opening;
    const save=$("checkpoint").value.trim();
    if(save){
        if(!/^[\p{L}\p{Nd}][\p{L}\p{Nd} _-]{0,63}$/u.test(save)||/^(auto[ _-]?save|quick[ _-]?save|initial[ _-]?save|(?:con|prn|aux|nul|com[1-9]|lpt[1-9])$)/i.test(save))throw new Error("请输入一个新名称，只用汉字、字母、数字、空格、短横线或下划线。");
        plan.CheckpointTitle=save;
    }
    const same=(p,k)=>JSON.stringify(p[k]||[])===JSON.stringify(plan[k]||[]);
    const presetMatch=!!basePreset?.ExpectedFingerprint&&target===basePreset.TargetTurn&&["Stocks","BeforeHandoff","AtHandoff"].every(k=>same(basePreset,k));
    const hash=presetMatch?basePreset.ExpectedFingerprint:t===target&&!prior.length&&!opening.length&&!stocks.length?row.Fingerprint:null;
    disabled("pin",!hash);
    $("pin").checked=!!hash&&(manualPin??true);
    if(checked("pin"))plan.ExpectedFingerprint=hash;
    $("fingerprint").textContent=hash?hash.slice(0,16)+"…"+hash.slice(-10):"当前方案还没有已复核的指纹。可先准备、查看报告，再从报告接手。";
    $("schedule").textContent=(target===t?"直接加载":"原生 AI 推进 "+(target-t)+" 回合")+" · 模型 T"+target+" – T"+(target+count-1);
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
    host.hidden=false;host.append(node("h4","进口预算"));
    const delayed=plan.SourceTurn!==plan.TargetTurn;
    for(const item of budget){
        const seat="E"+item.seat;
        let line=seat+" · "+item.orders+" 笔";
        if(!item.known)line+="，报价或余量待核";
        else {
            line+="，预计花费 "+number(item.total);
            if(item.after!=null&&!delayed){
                line+="，仅扣贸易费后 "+number(item.after);
                if(item.after<0)line+="，缺 "+number(-item.after);
            }
        }
        const alert=item.after<0&&!delayed||!item.known;
        host.append(node("p",line,alert?"attention":""));
        if(item.limited)host.append(node("small","原档的购买力不足。改动资金后会重新核验。"));
        if(item.after<0&&!delayed&&item.total>0&&validStock(item.total,current.Seats[item.seat].FixedPointScale)&&current.Seats[item.seat].Alive){
            const action=node("button","将 "+seat+" 初始金钱设为 "+number(item.total),"small");
            action.onclick=()=>{$("Money"+item.seat).value=item.total;review();};
            host.append(action);
        }
    }
    host.append(node("small",(delayed?"跨回合报价可能改变，目标回合的国库待核。":"")+
        "仅供估算，不含维护费或其他准备操作。以游戏实际扣款和交接条件为准。"));
}
function review(){
    if(!current)return;
    $("tradeBudget").hidden=true;$("tradeBudget").replaceChildren();
    $("pairCommand").textContent="";$("pairNote").textContent="请先修正实验条件。";
    $("preview").textContent="";$("outcome").replaceChildren();$("error").hidden=true;$("steps").hidden=true;
    try{
        const {plan}=build();stepList(plan);showBudget(plan);
        const items=[["模型席位",plan.Players.Seats.map(v=>"E"+v).join("、")],
            ["库存改动",(plan.Stocks||[]).reduce((n,x)=>n+Object.keys(x).length-1,0)+" 项"],
            ["准备动作",((plan.BeforeHandoff||[]).length+(plan.AtHandoff||[]).length)+" 步"],
            ["验收条件",(plan.Require||[]).length+" 席"],["指纹检查",plan.ExpectedFingerprint?"开启":"未锁定"]];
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
        const q=getNumber($("quantity").value,"数量",0),type=$("relation").value,k=$("resource").value;
        if(!Object.hasOwn(pick().Access,k))throw new Error("没有记录该资源");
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
    keep.placeholder="0 到 "+(n-1);
    disabled("cutOrder",!isCount(keep.value,0,n-1));
    $("cutHint").textContent="从 E"+who+" 购买了 "+n+" 份"+textResource(k)+"许可。"+
        (got==null?"未记录实际到货。":"实际到货 "+got+" 份。")+
        "保留 0 份仅取消该供应方的这种资源。维护费和使用权以实机为准。";
}
$("cutTrade").onchange=()=>showReduction(true);
$("keepPieces").oninput=()=>showReduction();
$("cutOrder").onclick=()=>{
    try{
        const [who,k,n,got]=pick().Reductions[+$("cutTrade").value];
        const keep=getNumber($("keepPieces").value,"保留份数",0,n-1);
        const steps=readList("opening");
        if(steps.some(s=>s.Seat===activeSeat&&s.Tool==="trade_buy"&&+s.Args?.empireId===who&&s.Args.resource===k))
            throw new Error("该供应方和资源已有操作，请先编辑原有安排。");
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
    $("pieces").placeholder="1 到 "+left;
    const delta=+$("pieces").value;
    $("tradeHint").textContent="已从 E"+seller+" 购买 "+owned+" 份。"+
        (Number.isInteger(delta)&&delta>0&&delta<=left?"本次购买后共 "+(owned+delta)+" 份。":"请选择 1 到 "+left+" 份。")+
        "如交接前已有份数发生变化，将暂停交接。";
}
$("trade").onchange=()=>{$("pieces").value="";tradeHint();};
$("pieces").oninput=tradeHint;
$("addTrade").onclick=()=>{
    try{
        const offer=pick().Trade[+$("trade").value],[partner,resource,n]=offer;
        const order=purchaseOrder(activeSeat,offer,getNumber($("pieces").value,"新增份数",1,n));
        const steps=readList("opening");
        if(steps.some(s=>s.Seat===activeSeat&&s.Tool==="trade_buy"&&+s.Args?.empireId===partner&&s.Args.resource===resource))
            throw new Error("已安排过从该席位购买此资源，请先编辑开局操作中的原有安排。");
        steps.push(order);
        setList("opening",steps);$("opening").closest("details").open=true;review();
    }catch(e){showError(e.message);}
};
$("advance").onchange=()=>disabled("addCulture",!$("advance").value);
$("addCulture").onclick=()=>{
    try{
        const c=$("advance").value,t=current.SourceTurn,steps=readList("prior");
        if(!pick().Choices?.includes(c))throw new Error("当前席位没有这项文化选择");
        if(steps.some(s=>s.Turn===t&&s.Seat===activeSeat&&s.Tool==="advance_era"))throw new Error("本席在该回合已有晋级安排");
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
    if(!goals.size){info.textContent="添加第一项交接目标后显示候选方案。";return;}
    try{
        const t=getNumber($("goalTurn").value,"目标回合",1,2147483646);
        const required=Array.from(goals.values()).sort((a,b)=>a.Seat-b.Seat);
        const proposals=proposeHandoffs(rows.filter(selectedRep),required,t,checked("allowOrders"));
        const exact=proposals.filter(x=>x.turn===t);
        if(!proposals.length){
            info.textContent="本分支未找到满足全部要求的已复核起点。可放宽资源数量、文化或时代。未发现的资源不会按零份计算。";
            return;
        }
        info.textContent=exact.length?"T"+t+" 有 "+exact.length+" 个候选方案。":"T"+t+" 暂无匹配。下面列出邻近回合，套用后将使用所示交接回合。";
        for(const item of (exact.length?exact:proposals.slice(0,4))){
            const {row,turn,prior,opening,notes}=item;
            const line=node("div",null,"goalResult");
            const desc=node("div");
            desc.append(node("b","读档 T"+row.SourceTurn+"　→　交接 T"+turn));
            const summary=notes.map(a=>"E"+a.seat+(a.culture?
                (a.from===a.culture?" 当回合确认延续 ":" 当回合确认选择 ")+textCulture(a.culture)+"（"+era(a.era)+"）":
                a.cut?" 将从 E"+a.partner+" 进口的"+textResource(a.resource)+"减少 "+a.cut+" 份，保留 "+a.keep+" 份":
                " 向 E"+a.partner+" 购买 "+textResource(a.resource)+" × "+a.buy));
            desc.append(node("p",summary.join("。")||"直接读档，条件与实机记录一致。"));
            for(const entry of tradeBudgets(row,opening)){
                const hint=entry.known?"预计花费 "+number(entry.total):"未记录完整报价";
                const warning=entry.after<0&&row.SourceTurn===turn?"，当前金钱不足，套用后可调整":"";
                desc.append(node("p","E"+entry.seat+" "+hint+warning,warning?"attention":""));
            }
            if(repKind(row)==="varied")desc.append(node("p","重复读档出现过差异。请在接手前锁定并核验指纹。"));
            const use=node("button","套用 T"+turn,"small");
            use.onclick=()=>{
                clear();$("preset").value="";turnChoices(row.SourceTurn);
                changeSource(row,{TargetTurn:turn,BeforeHandoff:prior,AtHandoff:opening});
                for(const g of required)tests[g.Seat]=clone(g);
                $("active").value=required[0].Seat;
                renderActive();review();
                info.textContent="已套用交接 T"+turn+"。可以在下方调整席位与库存，再导出配置。";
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
        if(!$("goalEra").value&&!$("goalCulture").value&&!resource)throw new Error("至少指定时代、文化或资源中的一项。");
        if($("goalEra").value)g.Era=+$("goalEra").value;
        if($("goalCulture").value)g.Culture=$("goalCulture").value;
        if(resource){
            const n=getNumber($("goalQty").value,"份数",0);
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
        document.querySelector("main").replaceChildren(node("h2","这个回合和本实验室的存档不匹配。请直接打开对应实验室文件。"));
    }
}else mount(0);
})();
