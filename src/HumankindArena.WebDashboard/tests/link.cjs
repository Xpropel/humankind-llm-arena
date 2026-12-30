// Open two local operator files linked by their ordered save digests.
"use strict";
const pw=require("playwright-core"),assert=require("node:assert/strict");
(async()=>{
    const path=new URL(process.argv[2]);
    if(path.protocol!=="file:")throw Error("Use the exported local scenario file");
    const engine=await pw.chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    const issues=[];
    try{
        const ctx=await engine.newContext();
        ctx.setDefaultTimeout(18000);
        ctx.on("request",r=>{if(/^https?:/.test(r.url()))issues.push("unexpected connection")});
        ctx.on("page",p=>p.on("pageerror",e=>issues.push(e.message)));
        const lab=await ctx.newPage();
        await lab.goto(path.href);
        const branches=await lab.locator("#branch option").count();
        const keys=[];
        for(let i=0;i<Math.max(1,branches);i++){
            if(i>0)await lab.locator("#branch").selectOption(String(i));
            const options=await lab.locator("#source option").evaluateAll(xs=>xs.map(t=>t.value));
            const t=options.includes("356")?"356":options[Math.floor(options.length/2)];
            await lab.locator("#source").selectOption(t);
            const forward=await lab.locator("#watchTie").getAttribute("href");
            const ref=new URL(forward,path.href);
            const key=ref.searchParams.get("bank");
            assert(/^[a-f0-9]{24}$/.test(key));assert(!keys.includes(key));keys.push(key);
            const [watch]=await Promise.all([ctx.waitForEvent("page"),lab.locator("#watchTie").click()]);
            await watch.waitForFunction(t=>document.querySelector("#notice")?.hidden&&document.querySelector("#turn").textContent===t,t);
            await watch.locator("#trends").click();
            await watch.locator("#curveValues > div").first().waitFor();
            const event=options.at(-1);
            await watch.locator("#seekTurn").fill(event);
            const [back]=await Promise.all([ctx.waitForEvent("page"),watch.locator("#labTie").click()]);
            await back.waitForFunction(e=>document.querySelector("#source")?.value===e,event);
            if(branches)assert.equal(await back.locator("#branch").inputValue(),String(i));
            assert.equal(new URL(back.url()).searchParams.get("bank"),key);
            await back.close();
            ref.searchParams.set("bank","f".repeat(24));
            await watch.goto(ref.href);await watch.waitForFunction(()=>document.querySelector("#status").textContent==="No match");
            assert.equal(await watch.locator("#panel").textContent(),"");
            await watch.close();
            console.log("Branch",i,"jumped",t,"returned",event,"wrong timeline rejected");
        }
        assert.deepEqual(issues,[]);
    }finally{await engine.close();}
})().catch(e=>{console.error(e.message);process.exitCode=1;});
