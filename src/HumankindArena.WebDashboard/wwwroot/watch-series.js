"use strict";
function installWatchSeries(env){
    const {state,$,show,txt,el,listen,options,count,color,dot,available,read,loadFrame,pause,describeCulture,era}=env;
    const modal=$("seekPanel"),turn=$("seekTurn"),frame=$("seekFrame"),plot=$("plot"),range=$("curveRange");
    const indicators={fame:"Fame",money:"Treasury",income:"Net income",population:"City population",cities:"Cities",armies:"Armies",warCounter:"Direct wars",wars:"Wartime rivals",
        engaged:"Active battles",sieges:"Sieges",shortfall:"Shortfalls",influence:"Influence",research:"Science",technologies:"Technologies",
        captured:"Cities occupied",occupied:"Cities under occupation",demands:"Demands",drafts:"Surrender drafts"};
    const hints={engaged:"Ongoing battles with confirmed participation. Observer markers are excluded.",
        sieges:"Sieges this seat is attacking or defending.",shortfall:"Resource types delivered below the amount licensed. Blank if license or delivery details are missing.",
        research:"Current Science output.",drafts:"Only this seat’s draft surrender terms. Opponents cannot see them.",
        demands:"Active demands made or received by this seat.",wars:"Visible enemy empires at war with this seat, including those involved through vassal ties.",
        warCounter:"Wars recorded directly by the game. Vassals may fight in a liege’s war even at zero."};
    const categories={era:"Culture and war",battle:"Battles and sieges",city:"City control",talks:"Diplomacy",cash:"Treasury and trade"};
    const types=$("eventType"),nodes=$("turnEvent");
    let events=[],selected=[];
    let metric="fame",lines=null,index=0,active=null,source=null;
    const margin=64,tail=17;
    const on=(id,handler,event="click")=>listen(id,handler,event);
    function release(){
        active?.abort();active=null;lines=null;source=null;events=[];selected=[];
        plot.width=1;plot.height=1;
        for(const id of ["seekFeedback","seekGuide","curveValues","curveHint","curveCaption","curveMarks","turnEvent","eventPreview","eventType","indicators","seekFrame"])$(id).replaceChildren();
        turn.value="";show("seekSeries",false);
        $("labTie").removeAttribute("href");show("labTie",false);
    }
    function reset(){
        if(modal.open)modal.close();
        release();
    }
    function describe(p){
        const name=describeCulture(p.culture);
        const label=era[p.era]||"";
        return [label,name].filter(Boolean).join(" · ");
    }
    function paint(){
        if(!lines||!modal.open||$("seekSeries").hidden)return;
        const w=plot.clientWidth,h=plot.clientHeight;
        if(w<=margin+tail||h<40)return;
        const scale=Math.min(2,window.devicePixelRatio||1);
        plot.width=Math.round(w*scale);plot.height=Math.round(h*scale);
        const ctx=plot.getContext("2d");ctx.scale(scale,scale);
        const n=state.points.length;
        const x=k=>margin+(w-tail-margin)*k/Math.max(1,n-1);
        let bottom=0,top=0;
        for(const line of lines)for(const p of line.points){
            const v=p[metric];if(Number.isFinite(v)){bottom=Math.min(bottom,v);top=Math.max(top,v);}
        }
        const norm=top-bottom||1;
        if(bottom===top)top=1;
        const y=v=>h-29-(v-bottom)/norm*(h-50);
        const compact=value=>{
            if(Math.abs(value)>=10000)return count(value/1000)+"k";
            return count(value);
        };
        ctx.font='11px ui-monospace,Consolas,monospace';
        ctx.textBaseline="middle";ctx.textAlign="right";
        const discrete=["cities","wars","warCounter","engaged","sieges","occupied","captured","shortfall","drafts","technologies","demands","armies"].includes(metric);
        const ticks=discrete&&top===1?[bottom,top]:[bottom,discrete?Math.round((top+bottom)*.5):(top+bottom)*.5,top];
        if(top>0&&bottom<0&&Math.abs(ticks[1])<(top-bottom)*.28)ticks[1]=0;
        for(const v of ticks){
            ctx.fillStyle="#a5b9c4";ctx.fillText(compact(v),margin-8,y(v),margin-10);
            ctx.lineWidth=1;ctx.strokeStyle=v===0?"#496371":"#2e444f";
            ctx.beginPath();ctx.moveTo(margin,y(v));ctx.lineTo(w-tail,y(v));ctx.stroke();
        }
        const slots=Math.min(n,Math.max(2,Math.min(8,Math.floor((w-margin)/62))));
        ctx.textAlign="center";
        for(let i=0;i<slots;i++){
            const k=Math.round((n-1)*i/(slots-1));
            ctx.fillText("T"+state.points[k].turn,x(k),h-10);
        }
        for(const q of selected){
            ctx.fillStyle=index===q.i?"#ffda89":"#93aebd9c";
            ctx.fillRect(x(q.i)-1,4,2,index===q.i?11:5);
        }
        ctx.lineWidth=1;ctx.strokeStyle="#d9b87288";ctx.setLineDash([4,4]);
        ctx.beginPath();ctx.moveTo(x(index),8);ctx.lineTo(x(index),h-24);ctx.stroke();ctx.setLineDash([]);
        for(const line of lines){
            const c=color(line.seat);
            ctx.lineWidth=2;ctx.strokeStyle=c;ctx.lineJoin="round";ctx.beginPath();
            let gap=true,last;
            line.points.forEach((p,k)=>{
                const v=p[metric];
                if(!Number.isFinite(v)){gap=true;return;}
                if(gap)ctx.moveTo(x(k),y(v));
                else{
                    if(discrete)ctx.lineTo(x(k),y(last));
                    ctx.lineTo(x(k),y(v));
                }
                last=v;gap=false;
            });
            ctx.stroke();
            const v=line.points[index][metric];
            if(Number.isFinite(v)){
                ctx.fillStyle=c;ctx.strokeStyle="#e9eced";ctx.lineWidth=1.5;
                ctx.beginPath();ctx.arc(x(index),y(v),4.3,0,2*Math.PI);ctx.fill();ctx.stroke();
            }
        }
    }
    function refresh(){
        if(!lines)return;
        range.max=state.points.length-1;range.value=index;
        range.setAttribute("aria-valuetext","Turn "+state.points[index].turn);
        for(const b of $("indicators").children)b.setAttribute("aria-pressed",String(b.dataset.metric===metric));
        const info=[];
        for(const line of lines){
            const p=line.points[index],value=count(p[metric]);
            const row=el("div");
            row.append(dot(line.seat),el("small","E"+line.seat),el("span",describe(p)),el("b",value));
            info.push(row);
        }
        $("curveValues").replaceChildren(...info);
        txt("curveHint",hints[metric]||"");
        txt("curveCaption","T"+state.points[index].turn+" · "+indicators[metric]);
        txt("curveMarks",selected.length?"Top markers · "+categories[types.value]:"");
        const current=selected.find(e=>e.i===index);
        nodes.value=current?String(index):"";
        txt("eventPreview",current?.text||"");
        $("olderEvent").disabled=!selected.some(e=>e.i<index);
        $("newerEvent").disabled=!selected.some(e=>e.i>index);
        plot.setAttribute("aria-label",indicators[metric]+" trend, turn "+state.points[index].turn+". "+
            lines.map(r=>"E"+r.seat+" "+count(r.points[index][metric])).join(", "));
        paint();
    }
    function sync(k,keepInput=false){
        const p=state.points[k];if(!p)return;
        index=k;
        if(!keepInput)turn.value=p.turn;
        const choices=[];
        state.points.forEach((point,i)=>{
            if(point.turn===p.turn&&available(point))choices.push([i,point.frame==null?"Opening":"F"+point.frame]);
        });
        options(frame,choices);show("seekFrame",choices.length>1);frame.value=k;
        $("seekSubmit").disabled=!available(p);
        const key=state.match?.seriesKey,editor=env.editorFile;
        show("labTie",false);
        if(editor&&/^[a-f0-9]{24}$/.test(key)&&available(p)){
            $("labTie").href="./"+encodeURIComponent(editor)+"?"+new URLSearchParams({bank:key,turn:p.turn});
            $("labTie").textContent="Plan an experiment from T"+p.turn+" ↗";
            show("labTie",true);
        }
        $("turnEvent").value="";
        txt("seekFeedback",available(p)?"":"No record for this seat at this point.");
        refresh();
    }
    function invalid(){
        const k=state.points.findIndex(p=>p.turn===turn.valueAsNumber&&available(p));
        if(k<0){
            $("seekSubmit").disabled=true;show("seekFrame",false);show("labTie",false);
            nodes.value="";txt("eventPreview","");
            txt("seekFeedback","No record for this view on that turn.");
            return;
        }
        sync(k,true);
    }
    function buildEvents(){
        events=[];
        // Index only the selected lines. A missing measure has no before/after
        // value. Do not infer a new engagement from an observer-only marker.
        for(let i=0;i<state.points.length;i++){
            const parts={};
            for(const line of lines){
                const a=line.points[i-1],b=line.points[i],seat="E"+line.seat+" ";
                function add(group,text){(parts[group]??=[]).push(seat+text);}
                function changed(group,key,title,initial=false){
                    const before=a?.[key],after=b[key];
                    if(!Number.isFinite(after))return;
                    if(!a&&initial&&after>0)add(group,title+" "+after);
                    if(Number.isFinite(before)&&before!==after)add(group,title+" "+before+" → "+after);
                }
                if(a&&((Number.isInteger(a.era)&&Number.isInteger(b.era)&&a.era!==b.era)||
                    (a.culture&&b.culture&&a.culture!==b.culture)))add("era",describe(b));
                changed("era","warCounter","Direct wars",true);
                changed("era","wars","Wartime rivals",true);
                changed("battle","engaged","Active battles",true);
                changed("battle","sieges","Sieges",true);
                changed("city","cities","Cities");
                changed("city","captured","Cities occupied",true);
                changed("city","occupied","Cities under occupation",true);
                changed("talks","drafts","Surrender drafts",true);
                changed("talks","demands","Active demands",true);
                if(Number.isFinite(a?.money)&&Number.isFinite(b.money)&&(a.money<0)!==(b.money<0))
                    add("cash",b.money<0?"Treasury went negative":"Treasury recovered to zero or above");
                changed("cash","shortfall","Shortfalls",true);
            }
            if(Object.keys(parts).length)events.push({i,parts});
        }
        const choices=Object.entries(categories).map(([id,label])=>{
            const n=events.filter(q=>q.parts[id]).length;
            return [id,label+" · "+n,n];
        }).filter(([,label,n])=>n);
        options(types,choices);show("changesBox",choices.length>0);
        filterEvents();
    }
    function filterEvents(){
        const type=types.value;
        selected=events.filter(q=>q.parts[type]).map(q=>({i:q.i,text:q.parts[type].join(", ")}));
        options(nodes,[["","Select an event or use the arrows"],...selected.map(e=>[e.i,"T"+state.points[e.i].turn+" · "+e.text])]);
        refresh();
    }
    function nextEvent(direction){
        const q=direction>0?selected.find(q=>q.i>index):selected.findLast(q=>q.i<index);
        if(q)sync(q.i);
    }
    function showGraph(data){
        if(!data||data.scope!==state.scope||!Array.isArray(data.lines))throw new Error("scope");
        const n=state.match.count;
        const allowed=state.scope==="god"?Array.from({length:n},(_,i)=>i):[+state.scope.slice(1)];
        if(data.lines.length!==allowed.length||!data.lines.every((r,i)=>r.seat===allowed[i]&&r.points.length===state.points.length&&
            r.points.every((p,k)=>p.turn===state.points[k].turn&&(state.points[k].frame===null||p.frame===state.points[k].frame)&&
                (p.warCounter==null||(Number.isInteger(p.warCounter)&&p.warCounter>=0&&p.warCounter<n)))))throw new Error("series");
        lines=data.lines;
        const metrics=Object.entries(indicators).filter(([key])=>lines.some(r=>r.points.some(p=>Number.isFinite(p[key]))));
        if(!metrics.some(([key])=>key===metric))metric=metrics[0]?.[0]||"fame";
        const items=metrics.map(([key,name])=>{
            const b=el("button",name);b.dataset.metric=key;
            b.addEventListener("click",()=>{metric=key;refresh();});
            return b;
        });
        $("indicators").replaceChildren(...items);
        show("seekSeries",true);buildEvents();
        $("indicators").querySelector('[aria-pressed="true"]')?.scrollIntoView({block:"nearest",inline:"nearest"});
    }
    async function open(){
        if(!state.match||!state.points.length||state.match.live||modal.open||state.busy||state.points.length<2)return;
        release();pause();
        const m=state.match,points=state.points,scope=state.scope,saveSeries=m.state==="SaveSeries",series=saveSeries||points.length>0;
        const start=points[0].turn,last=points.at(-1).turn;
        turn.min=start;turn.max=last;
        txt("seekTitle",series?"Trends · "+(scope==="god"?"World view":"Seat E"+scope[1]):"Choose turn");
        txt("seekGuide",(m.title==="\u5386\u53f2\u5bf9\u5c40"?"Archived match":m.title)+" · T"+start+(last>start?"–"+last:"")+(saveSeries?" · Native AI turn openings. Select a turn on the chart.":series?" · Select a turn on the chart.":""));
        sync(Math.max(0,state.idx));
        modal.showModal();turn.focus({preventScroll:true});turn.select();
        modal.scrollTop=0;
        if(!series)return;
        const job=active=new AbortController();
        source=m.id;
        const valid=()=>active===job&&modal.open&&state.match===m&&scope===state.scope&&points===state.points&&source===m.id;
        const timeout=setTimeout(()=>job.abort(),12000);
        try{
            const data=await read("series",{source:m.id,scope},job);
            if(valid()){
                showGraph(data);
                if(window.matchMedia("(pointer:coarse)").matches)turn.blur();
            }
        }catch(error){
            if(valid())txt("seekFeedback","Trends unavailable. Enter a turn number to jump there.");
        }finally{clearTimeout(timeout);}
    }
    function fromPlot(e){
        if(!lines)return;
        const x=e.clientX-plot.getBoundingClientRect().left-margin;
        const width=Math.max(1,plot.clientWidth-margin-tail);
        sync(Math.round(Math.min(1,Math.max(0,x/width))*(state.points.length-1)));
    }
    plot.addEventListener("pointerdown",e=>{plot.setPointerCapture(e.pointerId);fromPlot(e);});
    plot.addEventListener("pointermove",e=>{if(plot.hasPointerCapture(e.pointerId))fromPlot(e);});
    on("curveRange",()=>sync(+range.value),"input");
    on("eventType",filterEvents,"change");
    on("olderEvent",()=>nextEvent(-1));on("newerEvent",()=>nextEvent(1));
    on("turnEvent",e=>{if(e.target.value!==""){const value=e.target.value;sync(+value);e.target.value=value;}},"change");
    on("seekTurn",invalid,"input");on("seekFrame",()=>sync(+frame.value),"change");
    on("seekForm",e=>{
        e.preventDefault();
        const p=state.points[index];
        if(!p||turn.valueAsNumber!==p.turn||!available(p))return;
        const selected=index;
        reset();loadFrame(selected);
    },"submit");
    on("openSeek",open);on("trends",open);
    on("dismissSeek",reset);on("seekPanel",()=>{if(!modal.open)release();},"close");
    window.addEventListener("resize",paint);
    return {open,reset};
}
