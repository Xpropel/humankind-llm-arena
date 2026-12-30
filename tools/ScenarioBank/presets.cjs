// Browser regression check for the bundled private catalog. Takes a local file, never a model profile.
"use strict";
const pw=require("playwright-core"),a=require("node:assert/strict"),fs=require("node:fs"),path=require("node:path");
const {pathToFileURL}=require("node:url");
(async()=>{
 const [pageFile,out]=process.argv.slice(2);if(!pageFile||!out)throw Error("Supply the editor path and a new local output directory");
 fs.mkdirSync(out,{mode:0o700});
 const b=await pw.chromium.launch({headless:true,channel:process.env.CHROME_BIN?undefined:"chrome",
     executablePath:process.env.CHROME_BIN||undefined,args:["--disable-background-networking"]});
 const errors=[];
 try{
  let p;
  async function openPreview(){
   if(p)await p.close();
   p=await b.newPage({viewport:{width:1440,height:1020},acceptDownloads:true});
   p.setDefaultTimeout(12000);
   p.on("pageerror",e=>errors.push(e.message));
   p.on("request",r=>{if(/^https?:/.test(r.url()))errors.push("external")});
   await p.goto(pathToFileURL(path.resolve(pageFile)).href);
  }
  await openPreview();
  const el=x=>p.locator("#"+x),select=async(id,x)=>el(id).selectOption(String(x));
  const groups=await el("library").evaluate(x=>{const obj=JSON.parse(x.textContent);return [obj,...obj.branches].map(b=>b.presets)});
  a.deepEqual(groups.map(s=>s.length),[19,3]);
  for(let g=0;g<groups.length;g++){
   if(g)await select("branch",g);
   const items=groups[g];
   for(let i=0;i<items.length;i++){
    if(i>0 && i%6===0){await openPreview();if(g)await select("branch",g);}
    const {plan,name}=items[i];await select("preset",i);
    a.equal(await el("error").isVisible(),false,name+" "+await el("error").innerText());
    a(await el("pin").isChecked(),name+" missing fingerprint");
    const draft=JSON.parse(await el("preview").textContent());
    a.equal(draft.ExpectedFingerprint,plan.ExpectedFingerprint,name);
    a.equal(draft.TargetTurn,plan.TargetTurn);
    a.equal(draft.SourceTurn,plan.SourceTurn);
    a.equal(draft.SourceSha256,plan.SourceSha256);
    // Requirements form a conjunction by seat. Action order, on the other hand, is significant.
    const sortedConditions=x=>(x?.slice()??[]).sort((a,b)=>a.Seat-b.Seat);
    a.deepEqual(sortedConditions(draft.Require),sortedConditions(plan.Require),name+" Require");
    for(const k of ["Players","Stocks","BeforeHandoff","AtHandoff"])a.deepEqual(draft[k],plan[k],name+" "+k);
    const [dl]=await Promise.all([p.waitForEvent("download"),el("export").click()]);
    const dest=path.join(out,g+"-"+String(i).padStart(2,"0")+".json");
    await dl.saveAs(dest);
    a.deepEqual(JSON.parse(fs.readFileSync(dest,"utf8")),draft);
    const cmd=await el("pairCommand").textContent();
    if(draft.AtHandoff||draft.BeforeHandoff)a(cmd.includes("--observe")&&!cmd.includes("--expect"),name);
    if(name.includes("原始负债"))a(!cmd.includes("--expect"),name);
    if(name.includes("金钱一万"))a(cmd.includes("--expect E2.MoneyStock")&&!cmd.includes("--observe"),name);
    if(name.includes("增购铁")){
     a((await el('tradeBudget').textContent()).includes("9,885"),name);
     await el("Money0").fill("12000");
     a(!(await el("pin").isChecked())&&await el("pin").isDisabled());
     await el("Money0").fill("10000");a(await el("pin").isChecked());
    }
   }
  }
  a.deepEqual(errors,[]); console.log("22 preset exports matched their plan, checklist, source, player settings, and lock. No network requests.");
 }finally{await b.close()}
})().catch(e=>{console.error((e.stack||e.message).slice(0,490));process.exitCode=1;});
