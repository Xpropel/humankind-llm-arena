// Run via tools/Observer/test_projection.py with HK_ARENA_TEST_BROWSER=1.
"use strict";
const pw=require("playwright-core"),assert=require("node:assert/strict");
(async()=>{
    const target=new URL(process.argv[2]);
    if(target.protocol!=="http:"||target.hostname!=="127.0.0.1")throw Error("Local test fixture required.");
    const browser=await pw.chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    try{
        const page=await browser.newPage({viewport:{width:1360,height:820}});
        const errors=[];
        page.setDefaultTimeout(9000);
        page.on("pageerror",e=>errors.push(e.message));
        await page.route("**/*",r=>{
            const q=r.request();
            if(new URL(q.url()).origin===target.origin&&q.method()==="GET")return r.continue();
            errors.push("unexpected request");return r.abort();
        });
        const click=s=>page.locator(s).click();
        const text=(s="#panel")=>page.locator(s).innerText();
        const scope=i=>'[data-scope="'+i+'"]';
        const ready=(s,t)=>page.waitForFunction(([s,t])=>document.getElementById("notice").hidden&&
            document.getElementById("turn").innerText===String(t)&&
            document.querySelector("#perspectives button[aria-pressed=true]")?.dataset.scope===s,[s,t]);
        await page.goto(target.href);
        await ready("god",30);
        assert.match(await text(),/71,002/);
        await click(scope("e1"));await ready("e1",30);
        assert.match(await text(),/名望榜已开启/);
        assert.match(await text(),/88,002/);
        assert.equal(await page.locator(".contactLine .contactPoints").count(),2);
        await click(scope("e0"));await ready("e0",30);
        assert.match(await text(),/名望榜已关闭/);
        assert.equal(await text(".card .num"),"0");
        assert.doesNotMatch(await text(),/88,00|71,00|名望排名/);
        await click(scope("e2"));await ready("e2",30);
        assert.match(await text(),/名望榜状态未知/);
        assert.doesNotMatch(await text(),/88,00|71,001|名望排名/);
        await click(scope("god"));await ready("god",30);
        assert.match(await text(),/71,002/);
        await click('[data-pane="combat"]');
        assert.match(await text(),/围城方 2,200,011/);
        assert.match(await text(),/守城方 0/);
        assert.match(await text(),/-1.回合/);
        assert.match(await text(),/可投降/);
        assert.match(await text(),/等待围城方首次行动/);
        assert.match(await text(),/可继续围城/);
        assert.match(await text(),/可继续坚守/);
        await click(scope("e0"));await ready("e0",30);
        assert.match(await text(),/可发起强攻/);
        assert.match(await text(),/可继续围城/);
        assert.doesNotMatch(await text(),/可继续坚守/);
        assert.doesNotMatch(await text(),/可投降|可出城迎战|草案|2,500,011/);
        await click(scope("e1"));await ready("e1",30);
        assert.match(await text(),/可投降/);
        assert.match(await text(),/可继续坚守/);
        assert.doesNotMatch(await text(),/可继续围城/);
        assert.match(await text(),/草案/);
        await click('[data-pane="economy"]');
        await click("#panel summary");
        assert.match(await text(),/2,300,000.125/);
        assert.match(await text(),/界面显示 0 回合/);
        assert.match(await text(),/每回合工业/);
        assert.match(await text(),/494\.42/);
        assert.match(await text(),/生产暂停/);
        assert.match(await text(),/完工时间待定/);
        assert.match(await text(),/游戏计时读数 0/);
        assert.doesNotMatch(await text(),/游戏计时读数 -|2,147,483,647|2147483647/);
        await click(scope("e0"));await ready("e0",30);
        assert.doesNotMatch(await text(),/494\.42|ObservedBuild|FrozenBuild|StalledBuild|ZeroBuild/);
        await click(scope("e1"));await ready("e1",30);
        await click('[data-pane="combat"]');
        await click("#next");await ready("e1",31);
        assert.match(await text(),/预备队 0 单位/);
        await click(scope("e0"));await ready("e0",31);
        assert.match(await text(),/已部署单位 · 3/);
        assert.match(await text(),/预备队 12000 单位/);
        await click("#panel summary");
        await page.locator("#panel details .locator").first().click();
        assert.match(await text("#tileFacts"),/87.5%/);
        assert.match(await text("#tileFacts"),/50%/);
        await page.locator("#panel details .locator").last().click();
        assert.match(await text("#tileFacts"),/战场接触/);
        assert.doesNotMatch(await text("#tileFacts"),/海拔|HiddenFoundry|OtherIdentity/);
        // An outstanding omniscient response must not repaint a different perspective.
        let release,started;
        const hold=new Promise(r=>release=r),sent=new Promise(r=>started=r);
        await page.route("**/api/watch/frame?*",async route=>{
            if(new URL(route.request().url()).searchParams.get("scope")==="god"){
                started();await hold;
            }
            await route.continue().catch(()=>{});
        });
        await click(scope("god"));await sent;
        assert.equal(await page.locator("#tileFacts").textContent(),"");
        assert.equal(await page.locator("#panel").textContent(),"");
        assert(await page.evaluate(()=>{
            const c=document.getElementById("earth");
            return !c.getContext("2d").getImageData(0,0,c.width,c.height).data.some(Boolean);
        }));
        await click(scope("e2"));await ready("e2",31);release();
        await page.unroute("**/api/watch/frame?*");
        assert.doesNotMatch(await text(),/预备队|可投降|已部署单位|围城态势|草案|HiddenFoundry/);
        await click(scope("e1"));await ready("e1",31);
        await click("#next");await ready("e1",32);
        assert.match(await text(),/守方无部队/);
        await click("#next");await ready("e1",33);
        assert.match(await text(),/围城延续/);
        assert.doesNotMatch(await text(),/可出城迎战/);
        await click("#next");await ready("e1",34);
        await click(scope("e2"));await ready("e2",34);
        assert.doesNotMatch(await text(),/军队|预备队|已部署单位|围城态势/);
        await click("#back");await ready("e2",33);
        await click("#fit");await click("#plus");await click("#minus");
        await page.setViewportSize({width:375,height:780});
        assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
        assert.deepEqual(errors,[]);
    }finally{await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
