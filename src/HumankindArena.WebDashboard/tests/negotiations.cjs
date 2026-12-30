// Use --source-id ID for the calibrated war series in a multi-replay catalog.
"use strict";
const pw=require("playwright-core"),assert=require("node:assert/strict"),fs=require("node:fs");
const replay=require("./replay-source.cjs");
(async()=>{
    const spec=replay.options("negotiations");
    const target=new URL(spec.url||"http://127.0.0.1:18780/"),dir=spec.dir;
    if(target.protocol!=="file:"&&!["localhost","127.0.0.1","[::1]"].includes(target.hostname))throw Error("Local replay required");
    if(dir)fs.mkdirSync(dir,{recursive:true});
    const browser=await pw.chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    const errors=[];
    try{
        const p=await browser.newPage({viewport:{width:1360,height:970}});
        p.setDefaultTimeout(16000);
        p.on("pageerror",e=>errors.push(e.message));
        p.on("request",r=>{
            const u=new URL(r.url());
            if(u.protocol.startsWith("http")&&(u.origin!==target.origin||r.method()!=="GET"))errors.push("unexpected request");
        });
        const el=s=>p.locator(s),shot=async name=>{if(dir)await p.screenshot({path:dir+"/"+name+".png"});};
        const ready=async(n,s)=>p.waitForFunction(([n,s])=>document.querySelector("#notice").hidden&&
            document.querySelector("#stage").getAttribute("aria-busy")==="false"&&
            document.querySelector("[data-scope][aria-pressed=true]")?.dataset.scope===s&&
            (!n||+document.querySelector("#turn").textContent===n),[n,s]);
        const graph=async()=>{
            await el("#trends").click();
            await el("#curveValues>div").first().waitFor();
        };
        const done=async()=>{
            await p.waitForFunction(()=>["curveValues","turnEvent","eventType","eventPreview","curveHint"].every(id=>
                document.getElementById(id).textContent===""));
        };
        await p.goto(target.href);
        const replayMenu=await replay.sources(p,spec);
        await replayMenu.select("source");
        await el("#trends").waitFor();await ready(null,"god");await graph();
        await el("#eventType").selectOption("talks");
        const matches=await el("#turnEvent option").evaluateAll(opts=>opts.filter(x=>x.textContent.startsWith("T356 · ")).map(x=>x.value));
        assert(matches.length===1&&matches[0],"Expected one T356 negotiation event.");
        await el("#turnEvent").selectOption(matches[0]);
        assert.match(await el("#eventPreview").innerText(),/E3 Surrender drafts 0 → 1/);
        await el("#newerEvent").click();assert.equal(await el("#seekTurn").inputValue(),"357");
        await el("#olderEvent").click();assert.equal(await el("#seekTurn").inputValue(),"356");
        await el("[data-metric=drafts]").click();await shot("talks");
        await el("#seekSubmit").click();await ready(356,"god");await done();
        await el("[data-pane=combat]").click();
        const panel=()=>el("#panel").innerText();
        assert.match(await panel(),/Draft · Unsent/);
        assert.equal(await el(".meeting").filter({hasText:"Unsent"}).count(),1);
        assert.match(await panel(),/Liege → Vassal/);
        for(const i of [3,1,0,2]){
            const scope="e"+i;
            await el("[data-scope="+scope+"]").click();await ready(356,scope);
            assert.equal((await panel()).includes("Draft · Unsent"),i===3);
            if(i===1)assert.match(await panel(),/Liege → Vassal/);
            if(i===2)assert.match(await panel(),/Vassal → Liege/);
            if(i===3){
                await el(".meeting").first().scrollIntoViewIfNeeded();
                await shot("draft");
            }
            await graph();
            assert.equal(await el("#curveValues>div").count(),1);
            const types=await el("#eventType option").evaluateAll(list=>list.map(q=>q.value));
            if(i===3)assert(types.includes("talks"),"The E3 negotiation event is missing.");
            for(const type of types){
                await el("#eventType").selectOption(type);
                const names=await el("#turnEvent").textContent();
                for(let j=0;j<4;j++)if(i!==j)assert(!names.includes("E"+j+" "));
                if(type==="talks")assert.equal(names.includes("T356 · E3 Surrender drafts"),i===3);
            }
            if(i===3){
                await p.setViewportSize({width:375,height:805});
                await el("#eventType").selectOption("talks");await shot("mobile");
                assert(await el("#seekPanel").evaluate(s=>s.scrollWidth<=s.clientWidth+2));
                await p.setViewportSize({width:1360,height:970});
            }
            await p.keyboard.press("Escape");await done();
        }
        replayMenu.complete();
        assert.deepEqual(errors,[]);
        console.log("War branch T356, T357 event navigation, only E3 private draft, directional vassal status, four scoped graphs and mobile cleared.");
    }finally{await browser.close();}
})().catch(e=>{console.error((e.stack||e.message).slice(0,460));process.exitCode=1;});
