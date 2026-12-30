// Local UI test. Download stays in a temporary QA directory and is never used for play.
"use strict";
const fs=require("node:fs"),path=require("node:path"),url=require("node:url");
const {chromium}=require("playwright-core"),assert=require("node:assert/strict");
(async()=>{
    const file=path.resolve(process.argv[2]),out=path.resolve(process.argv[3]);
    fs.mkdirSync(out,{recursive:true});
    const b=await chromium.launch({headless:true,executablePath:process.env.CHROME_BIN||undefined,
        channel:process.env.CHROME_BIN?undefined:"chrome",args:["--disable-background-networking"]});
    const errors=[];
    try{
        const p=await b.newPage();
        p.on("pageerror",e=>errors.push(e.message));
        p.on("request",r=>{if(/^https?:/.test(r.url()))errors.push("external");});
        await p.goto(url.pathToFileURL(file).href);
        const el=v=>p.locator(v),check=el(".sheet input");
        const {rows,design}=JSON.parse(await el("#input").textContent());
        assert.equal(await check.count(),rows.length);
        assert.equal(rows.length,design.ExpectedChanges.length);
        const text=await el("#rows").textContent();
        for(const row of rows)assert(text.includes(row.path));
        for(const w of [1400,800,690,390,320]){
            await p.setViewportSize({width:w,height:900});await p.waitForTimeout(100);
            if([1400,390].includes(w))await p.screenshot({path:path.join(out,"layout"+w+".png")});
            assert(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1));
            assert(!await p.evaluate(()=>Array.from(document.querySelectorAll(".line")).some(x=>x.scrollWidth>x.clientWidth+1)));
        }
        assert(await el("#save").isDisabled() && await el("#accept").isDisabled()===(rows.length>0));
        for(let i=0;i<rows.length;i++)await check.nth(i).check();
        await el("#accept").check();assert(await el("#save").isEnabled());
        if(rows.length){
            const toggle=check.nth(Math.floor(rows.length/2));
            await toggle.uncheck();assert(await el("#save").isDisabled()&&!(await el("#accept").isChecked()));
            await toggle.check();await el("#accept").check();
        }
        const [download]=await Promise.all([p.waitForEvent("download"),el("#save").click()]);
        const criteria=path.join(out,"reviewed.json");
        await download.saveAs(criteria);
        const doc=JSON.parse(fs.readFileSync(criteria,"utf-8"));
        assert.equal(doc.Reviewed,true);assert.deepEqual(doc.ExpectedChanges,design.ExpectedChanges);
        assert.equal(doc.Turn,design.Turn);assert.equal(doc.Mode,"ReviewedOpening");
        assert.deepEqual(doc,{...design,Reviewed:true});
        await el("#reset").click();assert(await el("#save").isDisabled());
        assert.equal(await el(".sheet input:checked").count(),0);
        assert.deepEqual(errors,[]);
        console.log("Checked",rows.length,"changes. Confirm, reset, isolated export and five viewport widths passed.");
    }finally{await b.close();}
})().catch(e=>{console.error((e.stack||e.message).slice(0,400));process.exitCode=1;});
