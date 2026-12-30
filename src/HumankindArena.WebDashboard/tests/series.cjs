// Run each SaveSeries fixture separately. See replay-source.cjs for source IDs and --case.
"use strict";
const pw=require("playwright-core"),assert=require("node:assert/strict"),fs=require("node:fs");
const replay=require("./replay-source.cjs");
(async()=>{
    const spec=replay.options("series");
    const target=new URL(spec.url||"http://127.0.0.1:18780/");
    if(target.protocol!=="file:"&&!["localhost","127.0.0.1","[::1]"].includes(target.hostname))throw Error("Use a local observation service");
    const dest=spec.dir;if(dest)fs.mkdirSync(dest,{recursive:true});
    const browser=await pw.chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    const errors=[],queries=[];
    try{
        const p=await browser.newPage({viewport:{width:1450,height:920}});
        p.setDefaultTimeout(9000);
        p.on("pageerror",e=>errors.push(e.message));
        p.on("request",r=>{
            const u=new URL(r.url());
            if(u.protocol.startsWith("http")&&(u.origin!==target.origin||r.method()!=="GET"))errors.push("unexpected request");
            if(u.pathname==="/api/watch/series")queries.push(u.searchParams.get("scope"));
        });
        const el=s=>p.locator(s);
        const ready=async(n,scope)=>{
            await p.waitForFunction(([turn,scope])=>document.querySelector("#notice").hidden&&
                document.querySelector("#stage").getAttribute("aria-busy")==="false"&&
                document.querySelector("[data-scope][aria-pressed=true]")?.dataset.scope===scope&&
                (turn==null || +document.querySelector("#turn").textContent===turn),[n,scope]);
        };
        const shot=async name=>{if(dest)await p.screenshot({path:dest+"/"+name+".png"});};
        const graph=async key=>{
            await el(key).click();
            await el("#curveValues > div").first().waitFor();
            assert(await el("#seekSeries").isVisible());
            assert(await el("#plot").evaluate(c=>c.width>200&&c.height>80));
        };
        await p.goto(target.href);
        const replayMenu=await replay.sources(p,spec);
        await replayMenu.select("source");
        await el("#trends").waitFor();
        await ready(null,"god");
        await graph("#trends");
        assert.equal(await el("#curveValues > div").count(),4);
        const a=+await el("#seekTurn").getAttribute("min"),b=+await el("#seekTurn").getAttribute("max");
        const linked=replay.isLinked(spec,a,b),checked=[];
        const goal=linked?351:a<=300&&b>=300?300:Math.floor((a+b)/2);
        for(const mode of ["money","income","research","population","cities","wars","warCounter","armies","influence","fame"])
            await el('[data-metric="'+mode+'"]').click();
        await el("#seekTurn").fill(String(b+1));assert(await el("#seekSubmit").isDisabled());
        await el("#seekTurn").fill(String(goal));assert(await el("#seekSubmit").isEnabled());
        await shot("fame");
        await el("#seekSubmit").click();await ready(goal,"god");await shot("main");
        for(let i=0;i<4;i++){
            const scope="e"+i;
            await el("[data-scope="+scope+"]").click();await ready(goal,scope);
            await graph("#openSeek");
            assert.equal(await el("#curveValues > div").count(),1);
            assert.equal(await el("#curveValues small").textContent(),"E"+i);
            const rec=await el("#turnEvent").textContent();
            for(let j=0;j<4;j++)if(j!==i)assert(!rec.includes("E"+j+" "));
            if(linked){
                const counter=async name=>{
                    await el('[data-metric="'+name+'"]').click();
                    const label=name==="warCounter"?"Direct wars":"Wartime rivals";
                    assert.equal(await el("#curveCaption").textContent(),"T351 · "+label);
                    return await el("#curveValues b").innerText();
                };
                const raw=await counter("warCounter");
                const opponents=await counter("wars");
                if(i===2||i===3) {
                    assert.equal(raw.replace(/\s/g,""),(i===2?"0":"2"));
                    assert.equal(opponents.replace(/\s/g,""),(i===2?"1":"3"));
                    checked.push(i);await shot("war"+i);
                }
            }
            if(i===2){
                await el("[data-metric=money]").click();await shot("cash");
                await p.setViewportSize({width:375,height:805});await p.waitForTimeout(100);await shot("phone");
                assert(await el("#seekPanel").evaluate(d=>d.scrollWidth<=d.clientWidth+2));
                await p.setViewportSize({width:1450,height:920});
            }
            await p.keyboard.press("Escape");await el("#seekPanel").waitFor({state:"hidden"});
            await p.waitForFunction(()=>document.querySelector("#curveValues").childElementCount===0);
        }
        assert.deepEqual(checked,linked?[2,3]:[],"Linked-war checks did not cover both seats at T351.");
        await p.keyboard.press("j");
        await el("#curveValues > div").first().waitFor();
        await el("#curveRange").focus();await p.keyboard.press("End");await el("#seekSubmit").click();
        await ready(b,"e3");
        assert.deepEqual(queries,target.protocol==="file:"?[]:["god","e0","e1","e2","e3","e3"]);
        replayMenu.complete();
        assert.deepEqual(errors,[]);
        console.log("Passed timeline",a,b,"jump",goal,"all perspectives, 10 indicators, event filters, clear and mobile.",
            linked?"T351 linked-war counts verified for E2 and E3.":"Main series only. Linked-war checks require --case linked-war.");
    }finally{await browser.close();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
