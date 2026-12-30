'use strict';
// Run via test_telegrams.py against the synthetic loopback fixture.
const {chromium}=require("playwright-core"),assert=require("node:assert/strict");
(async()=>{
    const origin=new URL(process.argv[2]);
    assert.equal(origin.hostname,"127.0.0.1"); assert.equal(origin.protocol,"http:");
    const browser=await chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    try {
        const page=await browser.newPage({viewport:{width:1440,height:900}});
        const errors=[];
        page.on("pageerror",e=>errors.push(e.name));
        page.setDefaultTimeout(8000);
        await page.route("**/*",r=>{
            const q=r.request(),u=new URL(q.url());
            if(u.origin===origin.origin && q.method()==="GET")return r.continue();
            errors.push("unexpected request");return r.abort();
        });
        await page.goto(origin.origin+'/research.html');
        await page.locator('#runSelect').selectOption("verified");
        await page.locator('[data-pane="paneDiplomacy"]').click();
        const box=page.locator('#diplomacyList');
        const waitForText=word=>page.waitForFunction(w=>document.getElementById('diplomacyList').innerText.includes(w),word);
        await waitForText("9223372036854775807");
        assert.equal(await box.locator('[data-didx]').count(),40);
        await box.locator('[data-mail-step="1"]').click();
        assert.equal(await box.locator('[data-didx]').count(),4);
        assert.match(await box.innerText(),/9223372036854775764/);
        await page.locator('#runSelect').selectOption('second');
        await waitForText('other-sample');
        assert.doesNotMatch(await box.innerText(),/synthetic|9223372036854775807/);
        await page.locator('#runSelect').selectOption('absent');
        await waitForText('Messages hidden');
        assert.equal(await box.locator('[data-didx]').count(),0);
        assert.doesNotMatch(await box.innerText(),/synthetic|other-sample/);
        assert.deepEqual(errors,[]);
    } finally {await browser.close();}
})().catch(e=>{console.error(e.name);process.exitCode=1;});
