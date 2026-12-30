// Full calibrated primary timeline (or the single-turn QA extracts).
"use strict";
const {chromium}=require("playwright-core"),a=require("node:assert/strict"),fs=require("node:fs");
(async()=>{
    const target=new URL(process.argv[2]||"http://127.0.0.1:18780/"),dir=process.argv[3];
    if(target.protocol!=="file:"&&!["127.0.0.1","localhost","[::1]"].includes(target.hostname))throw Error("Local replay required");
    const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    const errors=[];
    try{
        const p=await browser.newPage({viewport:{width:1420,height:1020}});
        if(dir)fs.mkdirSync(dir,{recursive:true});
        p.setDefaultTimeout(16000);
        p.on("pageerror",e=>errors.push(e.message));
        p.on("request",r=>{const url=new URL(r.url());
            if(url.protocol.startsWith("http")&&(url.origin!==target.origin||r.method()!=="GET"))errors.push("external");});
        const el=x=>p.locator(x),shot=async name=>{if(dir)await p.screenshot({path:dir+"/"+name+".png"});};
        const wait=async(t,s)=>p.waitForFunction(([t,s])=>document.querySelector("#notice").hidden&&
            document.querySelector("#stage").getAttribute("aria-busy")==="false"&&+document.querySelector("#turn").textContent===t&&
            document.querySelector("[data-scope][aria-pressed=true]")?.dataset.scope===s,[t,s]);
        const seat=async(t,s)=>{await el('[data-scope="'+s+'"]').click();await wait(t,s)};
        await p.goto(target.href);await el("#source option").first().waitFor({state:"attached"});
        await p.waitForFunction(()=>document.querySelector("#stage").getAttribute("aria-busy")==="false" &&
            document.querySelector("#notice").hidden && document.querySelector("#mapLabel").innerText);
        const jump=async(t,test)=>{
            const id=await el("#source option").evaluateAll((opts,label)=>opts.find(x=>x.innerText.includes("\u4e3b\u7ebf"))?.value||
                opts.find(x=>x.innerText.includes(label))?.value,test);
            a(id,test);
            if(await el("#source").inputValue()!==id){
                await el("#source").selectOption(id);
                await p.waitForFunction(()=>document.querySelector("#stage").getAttribute("aria-busy")==="false"&&document.querySelector("#mapLabel").innerText);
            }
            if((await el("#source option:checked").textContent()).includes("Test-")){await wait(t,"god");return;}
            if(+await el("#turn").innerText()!==t){
                await el("#openSeek").click();await el("#seekTurn").fill(String(t));await el("#seekSubmit").click();
            }
            await wait(t,"god");
        };
        const panel=()=>el("#panel").innerText();
        await jump(237,"Test-badges");
        await el('[data-pane="status"]').click();a.equal(await el(".badges").count(),3);
        await seat(237,"e1");a.equal(await el(".badges").count(),1);
        a.match(await panel(),/Thief · Level 3 · Turns left: 7/);a.doesNotMatch(await panel(),/Merchant · Level 2/);
        await seat(237,"god");await jump(273,"Test-marker");
        await seat(273,"e1");await el('[data-pane="combat"]').click();
        a.equal(await el("#panel .battle").count(),1);a.match(await panel(),/Siege/);
        a.doesNotMatch(await panel(),/Militia fatigue|Reserves|Deployed units|Siege status/);
        await seat(273,"god");await jump(300,"Test-fundAS");
        const inspect=async(t,n)=>{
            await seat(t,"e1");
            await el('[data-pane="economy"]').click();
            const detail=el("#panel .receipts");a.equal(await detail.count(),1);
            if(!await detail.evaluate(x=>x.open))await detail.locator("summary").click();
            const card=el(".receipt").filter({hasText:"Copper"}).first();
            await card.scrollIntoViewIfNeeded();
            a((await card.innerText()).includes("Purchased 13 · Delivered "+n));
            await shot("supply"+t);
        };
        await inspect(300,13);await seat(300,"god");
        await jump(356,"Test-shortAS");await inspect(356,6);
        const copper=el(".receipt").filter({hasText:"Copper"}).first();
        a.match(await copper.innerText(),/Foreign 11/);a.match(await copper.innerText(),/Shared licenses 5/);
        await seat(356,"e3");a.doesNotMatch(await panel(),/Purchased 13 · Delivered 6/);
        a.deepEqual(errors,[]);
        console.log("Badge timers, observer-local siege and paid vs shared receipts verified at T237/273/300/356");
    }finally{await browser.close();}
})().catch(e=>{console.error((e.stack||e.message).slice(0,420));process.exitCode=1;});
