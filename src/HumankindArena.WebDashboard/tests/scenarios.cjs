// Run with the recorded sortie, culture and border clips. No live game needed.
"use strict";
const pw=require("playwright-core"),assert=require("node:assert/strict"),fs=require("node:fs");
(async()=>{
    const target=new URL(process.argv[2]||"http://127.0.0.1:18780/");
    if(target.protocol!=="file:"&&!["localhost","127.0.0.1","[::1]"].includes(target.hostname))
        throw Error("Use a local observation service");
    const dir=process.argv[3];if(dir)fs.mkdirSync(dir,{recursive:true});
    const browser=await pw.chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    try{
        const page=await browser.newPage({viewport:{width:1400,height:900}});
        const errors=[];
        page.setDefaultTimeout(10500);
        page.on("pageerror",e=>errors.push(e.message));
        page.on("request",r=>{
            if(r.url().startsWith("http")&&(r.method()!=="GET"||target.protocol==="file:"||
                new URL(r.url()).origin!==target.origin))errors.push("unexpected request");
        });
        const ready=async(scope,index)=>{
            await page.waitForFunction(([s,i])=>document.querySelector("#stage").getAttribute("aria-busy")==="false"&&
                document.querySelector("#notice").hidden&&
                document.querySelector("#mapLabel").innerText&&document.querySelector("#scrub").value===String(i)&&
                document.querySelector("#perspectives [aria-pressed=true]").dataset.scope===s,[scope,index]);
        };
        const loc=s=>page.locator(s), panel=()=>loc("#panel").innerText();
        const select=async label=>{
            const id=await loc("#source option").evaluateAll((opts,k)=>opts.find(o=>o.textContent.includes(k))?.value,label);
            assert(id,label);
            await loc("#source").selectOption(id);await ready("god",0);
        };
        const seat=async(scope,i)=>{await loc('[data-scope="'+scope+'"]').click();await ready(scope,i);};
        const next=async(i,s="god")=>{await loc("#next").click();await ready(s,i);};
        const tab=n=>loc('[data-pane="'+n+'"]').click();
        const snap=async(n)=>{if(dir)await page.screenshot({path:dir+"/"+n+".png"});};
        await page.goto(target.href,{waitUntil:"domcontentloaded"});
        await loc("#source option").first().waitFor({state:"attached"});
        await select("\u51fa\u57ce\u8fce\u6218");
        await next(1);await next(2);await tab("log");
        assert.match(await panel(),/became the tactical attacker/);
        await tab("status");
        for(let i=3;i<=8;i++)await next(i);
        assert.match(await panel(),/Occupying: 1/);assert.match(await panel(),/Occupied by rivals: 1/);
        const city=loc("#panel button.locator").filter({hasText:"Byblos"});
        assert.equal(await city.count(),1);
        await city.click();
        assert.match(await loc("#tileFacts").innerText(),/Production\s*Unavailable/);
        await snap("city");
        await tab("log");assert.match(await panel(),/occupied Byblos/);
        await seat("e0",8);
        assert.equal(await loc("#tileFacts").textContent(),"");
        await tab("status");assert.match(await panel(),/Occupied by rivals: 1/);
        assert.doesNotMatch(await panel(),/Occupying:/);
        await seat("e1",8);assert.doesNotMatch(await panel(),/Occupied by rivals:|Occupying:|Byblos/);
        await seat("e2",8);assert.match(await panel(),/Occupying: 1/);
        await seat("god",8);await select("\u9884\u9009\u548c\u786e\u8ba4");
        assert.match(await panel(),/Provisional · Dutch/);
        await next(1);assert.doesNotMatch(await panel(),/Provisional · Dutch|Confirmed · Dutch/);
        await next(2);await next(3);
        assert.match(await panel(),/Confirmed · Dutch/);
        await seat("e0",3);assert.doesNotMatch(await panel(),/Dutch/);
        await seat("e3",3);assert.match(await panel(),/Effective at turn resolution/);
        assert.match(await loc('[data-scope="e3"]').innerText(),/Mongols/);await snap("culture");
        await seat("god",3);await select("\u8fb9\u754c\u884c\u52a8");
        await next(1);await next(2);await tab("log");
        assert.match(await panel(),/Ongoing actions/);assert.match(await panel(),/Turns left: 5/);
        for(let i=0;i<3;i++){
            await seat("e"+i,2);assert.doesNotMatch(await panel(),/Ongoing actions|Annexing territory/);
        }
        await seat("e3",2);assert.match(await panel(),/Ongoing actions/);
        await next(3,"e3");assert.doesNotMatch(await panel(),/Ongoing actions/);
        assert.deepEqual(errors,[]);console.log("Occupation, pending culture, cancellation and separate seat controls passed");
    }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1});
