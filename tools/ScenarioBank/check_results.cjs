"use strict";
// An offline export should never need a model session, game or network.
const path=require("node:path"),fs=require("node:fs"),url=require("node:url");
const {chromium}=require("playwright-core"),assert=require("node:assert/strict");
(async()=>{
 const input=path.resolve(process.argv[2]),out=path.resolve(process.argv[3]);
 fs.mkdirSync(out,{recursive:true});
 const b=await chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
    channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
 try{
    const page=await b.newPage(),errors=[];
    page.on("pageerror",e=>errors.push(e.message));
    page.on("request",r=>{if(/^https?:/.test(r.url()))errors.push("network");});
    await page.goto(url.pathToFileURL(input).href);
    const at=s=>page.locator(s),{items,metrics}=JSON.parse(await at("#payload").textContent());
    assert(items.length>0);
    for(const w of [1400,850,610,390,320]){
      await page.setViewportSize({width:w,height:890});
      assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),"Overflow "+w);
      if(w===1400||w===390)await page.screenshot({path:path.join(out,"results-"+w+".png")});
    }
    await page.setViewportSize({width:1280,height:820});
    for(const [index,item]of items.entries()){
      await at("#study").selectOption(String(index));
      for(const id of Object.keys(item.data)){
        const target=at("#seat button").filter({hasText:"E"+id});
        await target.click();
        assert.equal(await target.getAttribute("aria-pressed"),"true");
        assert.equal(await at("#rows tr").count(),Object.keys(metrics).length);
        let pair=item.crossover?.[id];
        assert.equal(await at("#swapNote").isVisible(),!!pair);
        if(pair)for(const [arm,details]of Object.entries(pair)){
          assert.equal(await at("."+arm+" .runID strong").textContent(),details.model);
          const counts=await at("."+arm+" .ledger b").allInnerTexts();
          assert.deepEqual(counts.map(x=>Number(x.replaceAll(",",""))),
            ["Calls","AppliedOrders","PendingOrders","RejectedOrders"].map(k=>details.stats[k]));
        }
        await at("#metric").selectOption("DirectWars");
        assert.equal(await at("#graph .nums").count(),item.arms.length);
        await at("#changed").check();
        assert((await at("#rows tr").count())<=Object.keys(metrics).length);
        await at("#changed").uncheck();
      }
      const [download]=await Promise.all([page.waitForEvent("download"),at("#csv").click()]);
      const csv=fs.readFileSync(await download.path(),"utf8").trim().split(/\r?\n/);
      assert.equal(csv.length,1+Object.keys(metrics).length*Object.keys(item.data).length);
    }
    assert.deepEqual(errors,[]);
    console.log("Verified",items.length,"experiments, all seats, filter, CSV, five widths and no network.");
 }finally{await b.close();}
})().catch(e=>{console.error(e.message.slice(0,400));process.exitCode=1;});
