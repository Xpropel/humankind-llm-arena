"use strict";

// Some old, already packed replays predate the tactical sight bit. Never
// recover an off-map contact by looking at a world frame or a different seat.
// Only an original participant's own count is retained, without position,
// health or unit type. Current projections must pass the strict checks as-is.
const historicalRoster=new WeakMap();
function trimLegacyBattle(b,live,size,me){
    if(!b.participant||b.sides?.length!==1||b.sides[0].seat!==me||
        !["Deployment","ContenderRound","ContenderRoundAcknowledge"].includes(b.state)||
        !b.units.length||!b.units.every(u=>Object.keys(u).length===4&&
            ["seat","unit","at","health"].every(k=>Object.hasOwn(u,k))&&
            Number.isInteger(u.at)&&u.at>=0&&u.at<size))return;
    const visible=b.units.filter(u=>live.has(u.at));
    if(visible.length===b.units.length)return;
    const own=b.units.filter(u=>!live.has(u.at)&&u.seat===me).length;
    if(own)historicalRoster.set(b,{seat:me,count:own});
    b.units=visible;
}
const deploymentCount=b=>b.units.length+(historicalRoster.get(b)?.count||0);
// A siege's original group can stay fixed when a sortie reverses tactical roles.
// Use a unit's own seat first. A reinforcement needs an unambiguous local report.
function watchContest(b){
    return b.participant&&Number.isInteger(b.a)&&Number.isInteger(b.b)&&b.a>=0&&b.b>=0&&b.a!==b.b;
}
function watchDeployment(b){
    const role=seat=>Number.isInteger(seat)&&seat>=0
        ? (b.sides||[]).find(x=>x.seat===seat)?.role:null;
    const a=role(b.a),d=role(b.b);
    const result={attack:0,defense:0,other:0};
    for(const u of b.units){
        const distinct=b.a!==b.b;
        if(distinct&&u.seat===b.a)result.attack++;
        else if(distinct&&u.seat===b.b)result.defense++;
        else if(a&&d&&a!==d&&u.group===a)result.attack++;
        else if(a&&d&&a!==d&&u.group===d)result.defense++;
        else result.other++;
    }
    const saved=historicalRoster.get(b);
    if(saved)result[saved.seat===b.a?"attack":saved.seat===b.b?"defense":"other"]+=saved.count;
    return result;
}
function watchActor(b){
    return b.participant&&b.state==="ContenderRound"&&Number.isInteger(b.playing)&&b.playing>=0?b.playing:null;
}
function watchRound(b){
    return b.participant&&["ContenderRound","ContenderRoundAcknowledge"].includes(b.state)&&
        Number.isInteger(b.round)&&b.round>=0?b.round+1:null;
}
function watchPhase(b,label){
    const r=watchRound(b);
    if(r==null)return label(b.state)||"Phase unrecorded";
    return "Round "+r+(b.maximum>0?" / "+b.maximum:"")+
        (b.state==="ContenderRoundAcknowledge"?" · Awaiting confirmation":"");
}
function reportChanges(v,p,phase,percent){
    const out=[];
    if(!p||p.scope!==v.scope||p.width!==v.width||p.height!==v.height||
        p.turn>v.turn||p.turn===v.turn&&p.frame>=v.frame)return out;
    for(const b of v.battles){
        if(b.at==null)continue;
        const same=q=>q.at===b.at&&((q.a===b.a&&q.b===b.b)||
            (b.siege&&q.siege&&q.b===b.a&&q.a===b.b));
        const old=p.battles.filter(same);
        if(old.length===0){out.push("Battle first seen");continue;}
        if(old.length!==1||v.battles.filter(same).length!==1)continue;
        const prev=old[0];
        if(!prev.participant||!b.participant)continue;
        if(b.a!==prev.a&&watchContest(b)&&watchContest(prev))out.push("E"+b.a+" became the tactical attacker");
        if(b.state!==prev.state||watchRound(b)!==watchRound(prev))out.push(phase(prev)+" → "+phase(b));
        if(watchActor(b)!=null&&watchActor(prev)!==watchActor(b))out.push("E"+b.playing+" can now act");
        if(deploymentCount(b)!==deploymentCount(prev))
            out.push((historicalRoster.has(b)||historicalRoster.has(prev)?"Recorded deployment ":"Visible deployment ")+
                deploymentCount(prev)+" → "+deploymentCount(b));
        for(const side of b.sides||[]){
            const before=prev.sides?.find(s=>s.seat===side.seat);
            if(!before)continue;
            if(before.deployment===false&&side.deployment===true)out.push("E"+side.seat+" confirmed deployment");
            if(Number.isFinite(before.reserves)&&Number.isFinite(side.reserves)&&before.reserves!==side.reserves)
                out.push("E"+side.seat+" reserves "+before.reserves+" → "+side.reserves);
        }
        for(const wall of b.walls){
            const old=prev.walls.find(x=>x.at===wall.at&&x.seat===wall.seat);
            if(!Number.isFinite(old?.health)||!Number.isFinite(wall.health)||old.health===wall.health)continue;
            out.push("Fortification "+(wall.at%v.width)+","+Math.floor(wall.at/v.width)+" · "+percent(old.health)+" → "+percent(wall.health));
        }
        for(const point of b.points||[]){
            const old=prev.points?.find(p=>p.at===point.at);
            if(!Number.isInteger(old?.holder)||!Number.isInteger(point.holder)||old.holder===point.holder)continue;
            const mark=i=>i<0?"Neutral":"E"+i;
            out.push("Capture point "+mark(old.holder)+" → "+mark(point.holder));
        }
    }
    for(const c of v.cities){
        const old=p.cities.find(x=>x.at===c.at&&x.name===c.name);
        if(!old)continue;
        if(old.seat!==c.seat)out.push(c.name+" · E"+old.seat+" → E"+c.seat);
        else if(old.occupied===false&&c.occupied===true)out.push(c.name+" came under occupation");
        else if(old.occupied===true&&c.occupied===false)out.push(c.name+" is no longer occupied");
    }
    return out;
}

// Read a bounded page only when opened. No other perspective is ever used to
// fill a gap. A missing or rejected sample interrupts comparisons on both sides.
function installWatchJournal(env){
    const {state,$,listen,el,div,small,span,bold,button,pressed,available,read,check,words,percent,
        actionLabel,pause,liveTrack,seekLive,loadFrame,follow,wide}=env;
    const dialog=$("journal"),list=$("journalList"),hint=$("journalProgress");
    const size=32;
    let work=null,rows=[],topic="all",start=0,wasLive=false;
    function release(){
        work?.abort();work=null;rows=[];
        list.replaceChildren();hint.textContent="";
        $("journalRange").textContent=$("journalNote").textContent="";
        $("journalTitle").textContent="Journal";
    }
    function reset(){
        wasLive=false;
        if(dialog.open)dialog.close();
        release();
    }
    function jump(i){
        if(!dialog.open)return;
        const live=state.match.live,mode=topic;
        reset();
        wide(false);
        state.pane=mode==="orders"?"log":"combat";
        if(live)seekLive(i);
        else loadFrame(i,true);
    }
    function draw(){
        const nodes=[];
        for(const entry of rows){
            if(topic!=="all"&&!entry[topic])continue;
            const {idx,tag,heading,subtitle,events,orders,missing}=entry;
            const selected=idx===state.idx;
            const q=button(null,()=>jump(idx),"reportItem");
            q.dataset.index=idx;
            q.setAttribute("aria-current",String(selected));
            q.disabled=!!missing;
            const [turn,frame]=tag.split(" · ");
            const left=div("reportStamp",bold(frame||turn));
            if(frame)left.append(small(turn));
            if(selected)left.append(small("Current"));
            const info=div("reportBody",bold(heading));
            if(subtitle)info.append(small(subtitle));
            if(events?.length)info.append(span(events.join(" · "),"reportDelta"));
            if(orders)info.append(small(orders,"reportOrder"));
            q.append(left,info,span(missing?"":"›","reportChevron"));nodes.push(q);
        }
        if(!nodes.length)nodes.push(el("p","No matching records on this page.","empty"));
        list.replaceChildren(...nodes);
        list.scrollTop=0;
        const active=list.querySelector('[aria-current="true"]');
        if(active)active.scrollIntoView({block:"center"});
        for(const n of $("journalFilters").children)pressed(n,n.dataset.topic===topic);
    }
    function summarize(v,last,idx){
        const phase=b=>watchPhase(b,words);
        const stamp=state.points[idx].frame!=null?"T"+v.turn+" · F"+v.frame:"T"+v.turn;
        const updates=reportChanges(v,last,phase,percent);
        const titles=[],facts=[];
        for(const b of v.battles){
            const city=v.cities.find(c=>c.at===b.at);
            const title=city?.name||(b.at==null?"Location unrecorded":(b.at%v.width)+","+Math.floor(b.at/v.width));
            const actor=watchActor(b);
            titles.push(title+" · "+phase(b)+(actor!=null?" · E"+actor+" to act":""));
            if(!b.participant)continue;
            const stages=[...new Set((b.sides||[]).map(x=>x.siege).filter(q=>q&&!q.fromFallback)
                .map(q=>({Sortie:"Sortie",Assault:"Assault"})[q.stage]).filter(Boolean))];
            if(stages.length===1)facts.push(stages[0]);
            if(watchContest(b))facts.push("Atk E"+b.a+" / Def E"+b.b);
            if(deploymentCount(b)){
                const n=watchDeployment(b);
                facts.push((historicalRoster.has(b)?"Recorded deployment ":"Visible deployment ")+n.attack+" / "+n.defense+(n.other?" · Ungrouped "+n.other:""));
            }
        }
        const ops=v.activity.filter(t=>t.outcome!=="notice");
        const key=x=>x&&[x.seat,x.name,x.round,x.outcome].join("/");
        const old=last?.turn===v.turn?last.activity.filter(t=>t.outcome!=="notice"):null;
        // Snapshots repeat the tail of the log. Never sum those entries across frames.
        const latest=ops[0],changed=old&&latest&&(key(latest)!==key(old[0])||ops.length>old.length);
        const timed=state.match.live||state.points[idx].frame!=null;
        const orders=latest?(timed?"Recent":"This turn")+" · E"+latest.seat+" "+actionLabel(latest):"";
        return {idx,tag:stamp,heading:titles.join(" ")||"No battles visible in this view",subtitle:facts.join(" · "),
            events:updates,combat:titles.length>0,orders,changes:updates.length>0||!!(timed&&changed)};
    }
    async function scan(first){
        release();
        for(const n of $("journalFilters").children)pressed(n,n.dataset.topic===topic);
        const m=state.match,scope=state.scope,points=state.points;
        const end=Math.min(first+size,points.length);
        start=first;
        $("journalTitle").textContent="Journal · "+(scope==="god"?"World view":scope.toUpperCase()+" view");
        $("journalNote").textContent=(m.live?"Live history":"Replay")+" · Select an entry to jump to its frame. Only adjacent samples are compared. Fewer visible units can also reflect a change in visibility.";
        $("journalRange").textContent=(first+1)+"–"+end+" / "+points.length;
        $("journalBack").disabled=first===0;
        $("journalNext").disabled=end===points.length;
        const controller=work=new AbortController();
        const valid=()=>work===controller&&dialog.open&&state.scope===scope&&m===state.match&&points===state.points;
        const job={valid,signal:controller.signal};
        const pending=[];
        let previous=null,unread=0;
        for(let i=Math.max(0,first-1);i<end;i++){
            if(!valid())return;
            const p=points[i];
            hint.textContent="Checking sample "+(i+1)+"…";
            try{
                if(!available(p,scope))throw new Error();
                const v=m.live?liveTrack.frames[i]:i===state.idx?state.frame:
                    await read("frame",{source:m.id,point:p.key,scope},job);
                if(!valid())return;
                check(v,p,m,scope);
                if(i>=first)pending.push(summarize(v,previous,i));
                previous=v;
            }catch{
                if(!valid())return;
                previous=null;
                if(i>=first){
                    unread++;
                    pending.push({idx:i,tag:p.frame==null?"T"+p.turn:"F"+p.frame,missing:true,heading:"No verifiable record in this view"});
                }
            }
        }
        if(!valid())return;
        rows=pending;
        hint.textContent="Samples checked: "+(rows.length-unread)+(unread?" · Missing: "+unread:"")+
            ". Tool records may repeat across frames. Turn snapshots can precede actions.";
        draw();
    }
    function open(){
        if(!state.frame||state.busy||dialog.open)return;
        topic="all";wasLive=state.match.live&&!liveTrack.paused;
        if(wasLive)seekLive(state.idx);else pause();
        dialog.showModal();
        scan(Math.floor(state.idx/size)*size);
    }
    listen("openJournal",open);
    listen("closeJournal",()=>dialog.close());
    listen("journal",()=>{
        if(dialog.open)return;
        const resume=wasLive;
        release();wasLive=false;
        if(resume&&state.match?.live)follow();
    },"close");
    listen("journalFilters",e=>{
        const choice=e.target.closest("button[data-topic]");
        if(choice){topic=choice.dataset.topic;draw();}
    });
    listen("journalBack",()=>scan(Math.max(0,start-size)));
    listen("journalNext",()=>scan(start+size));
    window.addEventListener("resize",()=>{
        if(dialog.open)list.querySelector('[aria-current="true"]')?.scrollIntoView({block:"center"});
    });
    return {open,reset};
}
