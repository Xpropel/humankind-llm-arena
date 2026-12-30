// Browser acceptance test for the private Siege356 recording. Supply either
// a local Watch URL or an exported file URL. Requires playwright-core and Chrome.
// Pass --self-test to run the dependency-free MR-26 W1/W2/W4 check on watch.js directly.
"use strict";
const assert=require("node:assert/strict");
function runMr26SelfTests(){
    const fs=require("node:fs"),path=require("node:path"),vm=require("node:vm");
    const src=fs.readFileSync(path.join(__dirname,"..","wwwroot","watch.js"),"utf8");
    for(const banned of ["innerHTML","outerHTML","document.write","eval(","new Function","insertAdjacentHTML"])
        assert(!src.includes(banned),"Forbidden DOM/JS sink in watch.js: "+banned);
    function makeNode(tag){
        return {tagName:tag,className:"",textContent:"",title:"",hidden:false,open:false,value:"",disabled:false,
            scrollTop:0,scrollLeft:0,clientWidth:800,clientHeight:600,offsetWidth:100,offsetHeight:40,
            dataset:{},style:{setProperty(){}},attrs:{},children:[],listeners:{},
            classList:{set:new Set(),toggle(k,v){v?this.set.add(k):this.set.delete(k);},contains(k){return this.set.has(k);}},
            append(...xs){for(const x of xs)if(x!=null)this.children.push(typeof x==="string"?makeText(x):x);},
            prepend(...xs){this.children.unshift(...xs.map(x=>typeof x==="string"?makeText(x):x));},
            replaceChildren(...xs){this.children=[];this.append(...xs);},
            remove(){},addEventListener(k,fn){this.listeners[k]=fn;},
            setAttribute(k,v){this.attrs[k]=String(v);},getAttribute(k){return this.attrs[k]??null;},
            removeAttribute(k){delete this.attrs[k];},
            querySelectorAll(){return [];},querySelector(){return null;},
            getBoundingClientRect(){return {left:0,top:0,width:100,height:40};},
            scrollIntoView(){},focus(){},click(){},showModal(){this.open=true;},close(){this.open=false;},
            get childElementCount(){return this.children.length;}};
    }
    const makeText=t=>({nodeType:3,textContent:String(t),children:[]});
    const collectText=n=>n==null?"":(n.nodeType===3?n.textContent:((n.textContent||"")+" "+(n.children||[]).map(collectText).join(" "))).replace(/\s+/g," ").trim();
    const els=new Map();
    const getEl=id=>{if(!els.has(id)){const n=makeNode("div");n.id=id;els.set(id,n);}return els.get(id);};
    const recording=getEl("recording");
    recording.textContent=JSON.stringify({
        catalog:{live:null,matches:[{id:"m1",title:"MR26 Test",count:2,first:200,last:200,players:[0,1],models:["",""],state:"Completed",date:"2026-12-19T00:00:00Z"}]},
        points:{m1:[{key:"T200",turn:200,frame:10,god:true,seats:[0,1]}]},
        frames:{},series:{}
    });
    const frames={
        god:(extra={})=>({scope:"god",turn:200,frame:10,width:2,height:1,wrap:false,coverage:"world",phase:"Turn",end:"None",
            terrain:["Prairie"],labels:[""],tiles:[[0,0,1,0,0,0,0,0],[1,0,1,1,0,1,0,0]],
            seats:[
                {id:0,name:"E0",culture:"Civilization_Era6_USA",color:"547af1",era:6,fame:100.9,rank:0,alive:true,ready:true,participant:true,cities:1,armies:1,money:10,net:1,blockers:[]},
                {id:1,name:"E1",culture:"Civilization_Era6_USSR",color:"f8a850",era:6,fame:100.1,rank:1,alive:true,ready:true,participant:true,cities:1,armies:1,money:10,net:1,blockers:[]}
            ],
            cities:[],forces:[],wars:[],battles:[],resources:[],activity:[],peoples:[],relations:[],accounts:[],projects:[],...extra}),
        e0:(extra={})=>({scope:"e0",turn:200,frame:10,width:2,height:1,wrap:false,coverage:"player",phase:"Turn",end:"None",
            fameLeaderboardEnabled:true,terrain:["Prairie"],labels:[""],
            tiles:[[0,0,1,0,0,0,0,0],[1,0,1,-1,4,1,0,0]],
            seats:[
                {id:0,name:"E0",culture:"Civilization_Era6_USA",color:"547af1",era:6,fame:100.9,rank:0,alive:true,ready:true,participant:true,cities:1,armies:1,money:10,net:1,blockers:[]},
                {id:1,name:"E1",culture:"Civilization_Era6_USSR",color:"f8a850",era:6,fame:null,rank:null,alive:true,participant:false,blockers:[]}
            ],
            cities:[],forces:[],wars:[],battles:[],resources:[],activity:[],peoples:[],relations:[],accounts:[],projects:[],...extra})
    };
    const sandbox={
        console,URL,URLSearchParams,Set,Map,Object,Array,Number,String,Math,Date,JSON,RegExp,Error,Promise,
        setTimeout:()=>1,clearTimeout(){},
        history:{replaceState(){}},location:{search:"?source=m1&scope=god"},
        Option:function(text,value){const o=makeNode("option");o.textContent=text;o.value=value;return o;},
        WatchAtlas:function(){return {index:new Map([[0,{}]]),load(){},clear(){},pick(){},focus(){},fit(){},zoom(){},change(){},battle(){}};},
        installWatchJournal:()=>({reset(){},open(){}}),
        installWatchSeries:()=>({reset(){},open(){}}),
        document:{hidden:false,activeElement:null,getElementById:getEl,createElement:makeNode,
            createElementNS:(_,t)=>makeNode(t),querySelectorAll(){return [];},addEventListener(){}},
        window:{addEventListener(){},WatchAtlas:function(){return {index:new Map([[0,{}]]),load(){},clear(){},pick(){},focus(){},fit(){},zoom(){},change(){},battle(){}};},},
        AbortController:function(){this.signal={};this.abort=()=>{};}
    };
    const matchObj={id:"m1",count:2,live:false,state:"Completed"};
    const ptObj={key:"T200",turn:200,frame:10,god:true,seats:[0,1]};
    const exposed=src.replace(/catalog\(true\);\s*\}\)\(\);\s*$/,"globalThis.__mr26={state,checkFrame,drawPanel,words,progressReport,lateGameStrip};})();");
    assert.notEqual(exposed,src,"Failed to instrument watch.js for self-test.");
    vm.runInNewContext(exposed,sandbox,{filename:"watch.js"});
    const api=sandbox.__mr26;
    assert(api,"watch.js self-test export missing.");
    const panel=getEl("panel");
    const runCheck=(v,scope)=>{api.state.scope=scope;api.state.match=matchObj;api.state.frame=v;api.checkFrame(v,ptObj,matchObj,scope);};
    // W4: all 14 exact Orchestrator tool keys present
    for(const key of ["claim_wonder","rename_entity","change_unit_spawn_position","detach_territory","pick_tenet","army_cursor_order","army_action","agent_action","acknowledge_report","minor_action","map_ping","consulate_action","congress_action","culture_transition"])
        assert(Object.hasOwn(api.words,key),"Missing words label for "+key);
    // W1: valid god lateGame (active countdown + canceled strike + congress + air/missile counts)
    const godLate=frames.god({lateGame:{
        nuclearStrikes:[
            {instigator:0,target:1,at:0,radius:2,turnLaunched:198,turnToTrigger:202,canceled:false,isCanceled:false,turnsUntilDetonation:2},
            {instigator:1,target:0,at:null,radius:2,turnLaunched:197,turnToTrigger:201,canceled:true,isCanceled:true,turnsUntilDetonation:1}
        ],
        congress:{snapshotKnown:true,civicVoteUnlocked:true,anyActiveCivicVote:true,activeCivicName:"Civic",activeCivicState:"Voting",civicBallotCount:3,crisisVoteUnlocked:true,activeCrisisCount:1,consensusUnlocked:true,consensusCount:2},
        airAndMissiles:{ownSquadrons:4,visibleAirports:2,visibleMissileSilos:1},
        stealth:null
    }});
    runCheck(godLate,"god");
    api.drawPanel(false);
    const godText=collectText(panel);
    assert.match(godText,/T-2/);
    assert.match(godText,/Canceled/);
    assert.match(godText,/Target tile undisclosed/);
    assert.match(godText,/Civic vote/);
    assert.match(godText,/Crisis votes 1/);
    assert.match(godText,/Consensus 2/);
    assert.match(godText,/All squadrons 4/);
    assert.match(godText,/Visible silos 1/);
    // W1: reject malformed lateGame and FoW fogged strike tile & god-view stealth
    assert.throws(()=>runCheck(frames.god({lateGame:{nuclearStrikes:[{instigator:9}]}}),"god"),/invalid lateGame/);
    assert.throws(()=>runCheck(frames.god({lateGame:{stealth:{ownStealthArmies:1}}}),"god"),/invalid lateGame/);
    assert.throws(()=>runCheck(frames.e0({lateGame:{nuclearStrikes:[{instigator:0,target:1,at:1,turnsUntilDetonation:2}]}}),"e0"),/invalid lateGame/);
    // W1: valid e0 FoW-safe strike on live tile 0
    runCheck(frames.e0({lateGame:{nuclearStrikes:[{instigator:0,target:1,at:0,turnsUntilDetonation:3}],stealth:{ownStealthArmies:1}}}),"e0");
    // W2: validate tieBreakAuditBadge and preserve native standings order (never re-sort!)
    const badge1="truncated-tie-order-differs-from-decimal";
    const badge2="native-order-differs-from-truncated-tie-rule";
    const podiumFrame=frames.god({podium:{turn:200,standings:[{seat:1,fame:100.1},{seat:0,fame:100.9}],tieBreakAuditBadge:badge1}});
    runCheck(podiumFrame,"god");
    api.drawPanel(false);
    const pText=collectText(panel);
    assert.match(pText,/Audit note: Native tie order after truncation differs from the ranking by decimal Fame/);
    assert(pText.indexOf("E1")<pText.indexOf("E0"),"Native standings order E1 before E0 must not be re-sorted!");
    assert.deepEqual(podiumFrame.podium.standings.map(x=>x.seat),[1,0]);
    runCheck(frames.god({podium:{turn:200,standings:[{seat:0,fame:100.9},{seat:1,fame:100.1}],tieBreakAuditBadge:badge2}}),"god");
    runCheck(frames.god({podium:{turn:200,standings:[{seat:0,fame:100.9},{seat:1,fame:100.1}],tieBreakAuditBadge:null}}),"god");
    assert.throws(()=>runCheck(frames.god({podium:{turn:200,standings:[{seat:0,fame:100.9},{seat:1,fame:100.1}],tieBreakAuditBadge:"<img src=x>"}}),"god"),/invalid podium audit badge/);
    console.log("Passed MR-26 watch.js self-tests (zero XSS, W1 lateGame/FoW, W2 tieBreakAuditBadge/native-order, W4 tool labels).");
}
if(process.argv.includes("--self-test")){runMr26SelfTests();process.exit(0);}
const pw=require("playwright-core");
(async()=>{
    const target=new URL(process.argv[2] || "http://127.0.0.1:18780/");
    if(target.protocol!=="file:" && !["localhost","127.0.0.1","[::1]"].includes(target.hostname))throw Error("Use a local test service.");
    const browser=await pw.chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    try{
        const page=await browser.newPage({viewport:{width:1400,height:900}});
        const errors=[],requests=[];
        page.setDefaultTimeout(12000);
        page.on("pageerror",e=>errors.push(e.message));
        page.on("request",r=>{
            if(!r.url().startsWith("http"))return;
            if(new URL(r.url()).origin!==target.origin||target.protocol==="file:")errors.push("external request");
            if(r.method()!=="GET")errors.push("non-read request");
            if(r.url().includes("/api/watch/frame"))requests.push(new URL(r.url()).searchParams.get("scope"));
        });
        const loc=s=>page.locator(s);
        const text=sel=>loc(sel).innerText();
        const click=s=>loc(s).click();
        const ready=async(frame,scope)=>{
            await page.waitForFunction(({frame,scope})=>{
                const get=id=>document.getElementById(id);
                return get("notice").hidden&&get("mapLabel").innerText&&
                    (!frame||get("tick").innerText==="F"+frame)&&
                    (!scope||document.querySelector("#perspectives button[aria-pressed=true]")?.dataset.scope===scope);
            },{frame,scope});
            await page.evaluate(()=>new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r))));
        };
        const source=async name=>{
            const id=await loc("#source option").evaluateAll((opts,tag)=>opts.find(x=>x.textContent.includes(tag))?.value,name);
            assert(id,"missing test archive "+name);
            await loc("#source").selectOption(id);
        };
        const seat=async (n,frame)=>{await click('[data-scope="'+n+'"]');await ready(frame,n);};
        const seek=async (pos,frame)=>{
            await loc("#scrub").evaluate((s,n)=>{s.value=n;s.dispatchEvent(new Event("input"));s.dispatchEvent(new Event("change"));},pos);
            await ready(frame);
        };
        await page.goto(target.href,{waitUntil:"domcontentloaded"});
        await page.waitForFunction(()=>document.querySelector("#source option"));
        await source("\u56f4\u57ce");await ready(86,"god");
        await seat("e2",86);await click('[data-pane="combat"]');
        assert.match(await text("#panel"),/Burūsa · Siege/);
        assert.doesNotMatch(await text("#panel"),/Besieger 922|Militia fatigue|Can assault|Reserves|Deployed units/);
        await seat("e1",86);assert.match(await text("#panel"),/Can assault/);
        await seat("e0",86);assert.doesNotMatch(await text("#panel"),/Can assault/);
        await seat("god",86);await click('[data-pane="status"]');
        await seek(3,116);
        assert.match(await text("#coverage"),/3,268/);
        assert.equal(await loc(".card").count(),4);
        await click("#focusFight");
        assert.match(await text("#panel"),/Deployed units · 19/);
        assert.match(await text("#panel"),/Besieger 922/);
        assert.match(await text("#panel"),/Militia fatigue/);
        assert.match(await text("#panel"),/Reserves 4 units/);
        await loc("#panel .locator.point").click();
        assert.match(await text("#tileFacts"),/Capture point/);
        await click("#next");await ready(119);assert.match(await text("#panel"),/Deployed units · 20/);
        await click("#next");await ready(126);assert.match(await text("#panel"),/69.7%/);
        await click('[data-pane="log"]');assert.match(await text("#panel"),/100% → 69.7%/);
        await click('[data-pane="combat"]');
        await loc("#panel .locator").filter({hasText:"Fortification"}).first().click();
        assert.match(await text("#tileFacts"),/69.7%/);
        await seat("e3",126);
        assert.equal(await loc("#tileFacts").textContent(),"");
        await click('[data-pane="log"]');assert.doesNotMatch(await text("#panel"),/69.7%|Changes since last frame/);
        await click('[data-pane="combat"]');
        assert.match(await text("#coverage"),/19 \//);
        assert(!await loc("#focusFight").isVisible());
        assert.doesNotMatch(await text("#panel"),/Burūsa|69.7%|Deployed units/);
        await click('[data-pane="status"]');assert.equal(await loc(".card").count(),1);
        await click('[data-pane="economy"]');assert.equal(await loc(".card").count(),1);
        await click('[data-pane="log"]');assert(!await loc(".action .tag").evaluateAll(xs=>xs.some(x=>x.innerText!=="E3")));
        await seat("e0",126);
        assert.match(await text("#coverage"),/1,491/);
        await seek(1,104);await click('[data-pane="combat"]');
        assert.match(await text("#panel"),/Atk 0  \/  Def 9|Atk 0 \/ Def 9/);
        await seat("e1",104);
        assert.match(await text("#panel"),/Atk 10\s*\/\s*Def 0/);
        await seek(3,116);
        assert.match(await text("#panel"),/Atk 10\s*\/\s*Def 7/);
        assert.match(await text("#panel"),/Reserves 4 units/);
        await seat("e0",116);
        assert.doesNotMatch(await text("#panel"),/Reserves 4 units/);
        await seat("e2",116);
        assert.doesNotMatch(await text("#panel"),/Deployed units|Visible fortifications|Reserves|Siege status|Visible capture points/);
        await seat("god",116);await click("#speed");await click("#speed");
        await click("#play");await ready(146);
        assert.match(await text("#panel"),/India to act/);
        await click("#back");await ready(140);
        await click("#fit");await click("#plus");await click("#minus");
        await click("#layers");await click("input[data-layer=goods]");await click("input[data-layer=grid]");
        await click("#expand");assert(!await loc("aside").isVisible());
        await page.keyboard.press("Escape");assert(await loc("aside").isVisible());
        await click("#showGuide");assert(await loc("#guide").isVisible());await page.keyboard.press("Escape");
        if(target.protocol!=="file:"){
            // Delay a real world response, switch viewers before it resolves.
            // The old canvas, text and selected cell must be cleared immediately.
            await seat("e0",140);
            let old,release;
            const sent=new Promise(r=>old=r),hold=new Promise(r=>release=r);
            await page.route("**/api/watch/frame?*",async route=>{
                const scope=new URL(route.request().url()).searchParams.get("scope");
                if(scope==="god"){old();await hold;await route.continue().catch(()=>{});}
                else await route.continue();
            });
            await click("[data-scope=god]");await sent;
            const cleared=await page.evaluate(()=>{
                const c=document.getElementById("earth");
                return document.getElementById("panel").textContent===""&&
                    document.getElementById("mapLabel").textContent===""&&
                    !c.getContext("2d").getImageData(0,0,c.width,c.height).data.some(Boolean);
            });
            assert(cleared,"old frame survived viewer change");
            await seat("e3",140);release();await page.waitForTimeout(420);
            assert.match(await text("#coverage"),/19 \//);
            assert.equal(requests.at(-1),"e3");
            await page.unroute("**/api/watch/frame?*");
        }
        await seat("e0",140);
        await source("\u8865\u8db3\u8d44\u91d1\u7ec4");
        await page.waitForFunction(()=>document.querySelector("#noticeText").textContent.includes("not recorded"));
        assert.equal(await loc("#panel").textContent(),"");
        assert.equal(await loc("#mapLabel").textContent(),"");
        await seat("e2");await click("[data-pane=status]");
        assert.match(await text("#panel"),/10,000/);
        const recorded=await text("#turn");
        await click("#next");
        await page.waitForFunction(t=>document.querySelector("#turn").innerText!==t,recorded);
        await ready();assert.notEqual(await text("#turn"),recorded);
        await source("\u56f4\u57ce");await ready(86);
        for(const [width,height] of [[320,700],[390,844],[768,860],[1120,720],[1800,1030]]){
            await page.setViewportSize({width,height});
            await page.waitForTimeout(100);
            const size=await page.evaluate(()=>[document.documentElement.scrollWidth,window.innerWidth,
                document.querySelector("#earth").clientWidth,document.querySelector("#earth").clientHeight]);
            assert(size[0]<=size[1]&&size[2]>220&&size[3]>220,JSON.stringify(size));
        }
        assert.deepEqual(errors,[]);
        console.log("Passed. 5 views, contacts, replay, pause and seek controls, wall health, missing views, 5 layouts, requests",requests.length);
    }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
