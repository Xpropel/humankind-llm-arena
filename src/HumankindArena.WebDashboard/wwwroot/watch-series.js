"use strict";
function installWatchSeries(env){
    const {state,$,show,txt,el,listen,options,count,color,dot,available,read,loadFrame,pause,describeCulture,era}=env;
    const modal=$("seekPanel"),turn=$("seekTurn"),frame=$("seekFrame"),plot=$("plot"),range=$("curveRange");
    const indicators={fame:"名望",money:"国库",income:"净收入",population:"城内人口",cities:"城市",armies:"军队",warCounter:"直接战争",wars:"交战方",
        engaged:"参与战斗",sieges:"参与围城",shortfall:"到货不足",influence:"影响力",research:"科研",technologies:"已研科技",
        captured:"占领他方",occupied:"本方被占",demands:"索赔",drafts:"投降草案"};
    const hints={engaged:"计入本方有参战记录的未结束战斗。旁观标记不计入。",
        sieges:"计入本席正在攻打或防守的围城。",shortfall:"付费许可中实际到货不足的资源种数。缺少许可或到货明细时留空。",
        research:"显示当前的科研产出。",drafts:"只计本方仍在拟定的投降条款。对方无法查看。",
        demands:"本席提出或收到且当时有效的索赔数量。",wars:"本席可见的交战帝国数，包含通过附庸关系参战的帝国。",
        warCounter:"游戏直接记录的战争数。附庸可能在计数为零时仍参与宗主的战争。"};
    const categories={era:"文化与战争",battle:"参战与围城",city:"城市控制",talks:"外交议程",cash:"国库与贸易"};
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
            if(Math.abs(value)>=10000)return count(value/10000)+"万";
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
        range.setAttribute("aria-valuetext","第 "+state.points[index].turn+" 回合");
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
        txt("curveCaption","T"+state.points[index].turn+"　"+indicators[metric]);
        txt("curveMarks",selected.length?"上沿标记 · "+categories[types.value]:"");
        const current=selected.find(e=>e.i===index);
        nodes.value=current?String(index):"";
        txt("eventPreview",current?.text||"");
        $("olderEvent").disabled=!selected.some(e=>e.i<index);
        $("newerEvent").disabled=!selected.some(e=>e.i>index);
        plot.setAttribute("aria-label",indicators[metric]+"趋势，第 "+state.points[index].turn+" 回合。"+
            lines.map(r=>"E"+r.seat+" "+count(r.points[index][metric])).join("，"));
        paint();
    }
    function sync(k,keepInput=false){
        const p=state.points[k];if(!p)return;
        index=k;
        if(!keepInput)turn.value=p.turn;
        const choices=[];
        state.points.forEach((point,i)=>{
            if(point.turn===p.turn&&available(point))choices.push([i,point.frame==null?"开局":"F"+point.frame]);
        });
        options(frame,choices);show("seekFrame",choices.length>1);frame.value=k;
        $("seekSubmit").disabled=!available(p);
        const key=state.match?.seriesKey,editor=env.editorFile;
        show("labTie",false);
        if(editor&&/^[a-f0-9]{24}$/.test(key)&&available(p)){
            $("labTie").href="./"+encodeURIComponent(editor)+"?"+new URLSearchParams({bank:key,turn:p.turn});
            $("labTie").textContent="从 T"+p.turn+" 设计实验 ↗";
            show("labTie",true);
        }
        $("turnEvent").value="";
        txt("seekFeedback",available(p)?"":"此处没有当前席位的记录。");
        refresh();
    }
    function invalid(){
        const k=state.points.findIndex(p=>p.turn===turn.valueAsNumber&&available(p));
        if(k<0){
            $("seekSubmit").disabled=true;show("seekFrame",false);show("labTie",false);
            nodes.value="";txt("eventPreview","");
            txt("seekFeedback","该回合没有当前视角的记录。");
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
                changed("era","warCounter","直接战争",true);
                changed("era","wars","交战方",true);
                changed("battle","engaged","参与战斗",true);
                changed("battle","sieges","参与围城",true);
                changed("city","cities","城市");
                changed("city","captured","占领他方",true);
                changed("city","occupied","本方被占",true);
                changed("talks","drafts","投降草案",true);
                changed("talks","demands","有效索赔",true);
                if(Number.isFinite(a?.money)&&Number.isFinite(b.money)&&(a.money<0)!==(b.money<0))
                    add("cash",b.money<0?"国库转负":"国库恢复非负");
                changed("cash","shortfall","到货不足",true);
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
        selected=events.filter(q=>q.parts[type]).map(q=>({i:q.i,text:q.parts[type].join("，")}));
        options(nodes,[["","选节点或点两侧按钮"],...selected.map(e=>[e.i,"T"+state.points[e.i].turn+"　"+e.text])]);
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
        txt("seekTitle",series?"历史趋势 · "+(scope==="god"?"上帝视角":"席位 E"+scope[1]):"选择回合");
        txt("seekGuide",m.title+"　T"+start+(last>start?"–"+last:"")+(saveSeries?"　原生 AI 存档开局，点图可选取回合。":series?"　点图可选取回合。":""));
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
            if(valid())txt("seekFeedback","趋势数据暂不可用，可直接输入回合数。");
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
