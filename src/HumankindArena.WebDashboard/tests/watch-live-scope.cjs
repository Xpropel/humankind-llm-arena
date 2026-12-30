// Run via tools/Observer/test_live.py against its loopback fixture only.
"use strict";
const assert=require("node:assert/strict");
const {chromium}=require("playwright-core");
(async()=>{
    const url=new URL(process.argv[2]);
    assert.equal(url.protocol,"http:");
    assert.equal(url.hostname,"127.0.0.1");
    const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    try{
        const page=await browser.newPage({viewport:{width:1360,height:860}});
        const failures=[];
        page.setDefaultTimeout(7500);
        page.on("pageerror",e=>failures.push(e.message));
        let wrong=false;
        await page.route("**/*",async route=>{
            const request=route.request(),target=new URL(request.url());
            if(target.origin!==url.origin||request.method()!=="GET"){
                failures.push("unexpected request");return route.abort();
            }
            if(target.pathname.endsWith("/watch/frame")&&target.searchParams.get("scope")==="e1"){
                const raw=await route.fetch();
                const f=await raw.json();
                // A wrong-scope response must clear the grid and the old score card.
                if(wrong){f.scope="god";return route.fulfill({json:f});}
                // Reproduce a legacy contaminated payload after the API boundary.
                delete f.fameLeaderboardEnabled;
                for(const s of f.seats){s.rank=1;if(s.id!==1)s.fame=81234;}
                return route.fulfill({json:f});
            }
            return route.continue();
        });
        const text=()=>page.locator("#panel").innerText();
        const go=async scope=>{
            await page.locator('[data-scope="'+scope+'"]').click();
            await page.waitForFunction(s=>document.querySelector("#notice").hidden&&
                document.querySelector("#perspectives [aria-pressed=true]")?.dataset.scope===s,scope);
        };
        await page.goto(url.href);
        await go("god");
        assert.equal(await page.locator(".card").count(),2);
        assert.match(await text(),/72,001/);
        assert.equal(await page.locator(".resultBoard .finalScore").count(),2);
        assert.match(await text(),/T\d+ standings/);
        assert.match(await text(),/By Fame at that turn/);
        assert.match(await page.locator(".resultBoard .finalScore").first().innerText(),/E1/);
        await go("e0");
        assert.doesNotMatch(await text(),/T\d+ standings|By Fame at that turn|Final ranks/);
        assert.match(await text(),/Fame ranking disabled/);
        assert.doesNotMatch(await text(),/72,001|48,001|Fame rank\b|Changes confirmed this phase: 6/);
        assert.equal(await page.locator(".card .num").innerText(),"0");
        await go("e1");
        assert.match(await text(),/Fame ranking status unknown/);
        assert.equal(await page.locator(".resultBoard").count(),0);
        const progress=page.locator("#panel progress");
        assert.equal(await progress.getAttribute("max"),"375");
        assert.equal(await progress.getAttribute("value"),"300");
        assert.doesNotMatch(await text(),/Experiment stops at|Final standings/);
        assert.doesNotMatch(await text(),/81,234|Fame rank\b/);
        assert.equal(await page.locator(".card").count(),1);
        await go("god");
        wrong=true;
        await page.locator('[data-scope="e1"]').click();
        await page.waitForFunction(()=>!document.querySelector("#notice").hidden&&
            !document.querySelector("#retry").hidden);
        assert.equal(await page.locator("#panel").textContent(),"");
        assert.equal(await page.locator("#fieldBrief").textContent(),"");
        assert.equal(await page.locator("#tileFacts").textContent(),"");
        assert.equal(await page.locator("#coverage").textContent(),"");
        wrong=false;
        await page.setViewportSize({width:375,height:812});
        await go("e0");
        assert.equal(await page.locator(".card").count(),1);
        assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
        assert.deepEqual(failures,[]);
    }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
