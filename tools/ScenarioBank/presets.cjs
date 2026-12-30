// Browser regression for the 22-plan catalog. Supply the local editor page and a new output directory.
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
  // Identify fixtures by their pinned plan and source row. Historical catalog
  // resource labels go through the editor's read alias, never a filename match.
  const groups=await el("library").evaluate(x=>{
   const obj=JSON.parse(x.textContent);
   return [obj,...obj.branches].map(bank=>bank.presets.map(({plan})=>{
    const rows=bank.rows.filter(r=>r.SourceTurn===plan.SourceTurn);
    if(rows.length!==1||!plan.SourceSha256||rows[0].SourceSha256.toLowerCase()!==plan.SourceSha256.toLowerCase())
     throw Error("Unbound preset source.");
    const seats=rows[0].Seats.map(({Seat,Money,Influence,PublicDebt})=>({Seat,Money,Influence,PublicDebt}));
    const buys=(plan.AtHandoff||[]).filter(step=>step.Seat===0&&step.Tool==="trade_buy"&&step.Args?.op==="buy");
    const iron=buys.some(({Args})=>{
     const key=Args.resource;
     if(typeof key!=="string")return false;
     const label=bank.resources?.[key]||key;
     return /(?:^|_)Iron$/i.test(key)||(typeof resourceLabel==="function"?resourceLabel(label):label)==="Iron";
    });
    return {plan,seats,iron,orders:buys.length};
   }));
  });
  a.deepEqual(groups.map(s=>s.length),[19,3]);
  const covered={debt:0,funded:0,iron:0,observe:0};
  for(let g=0;g<groups.length;g++){
   if(g)await select("branch",g);
   const items=groups[g];
   for(let i=0;i<items.length;i++){
    if(i>0 && i%6===0){await openPreview();if(g)await select("branch",g);}
    const {plan,seats,iron,orders}=items[i],name="Branch "+g+", preset "+i;
    await select("preset",i);
    a.equal(await el("preset").inputValue(),String(i),name);
    a.equal(await el("source").inputValue(),String(plan.SourceTurn),name);
    a.equal(await el("error").isVisible(),false,name+" "+await el("error").innerText());
    a(await el("pin").isChecked(),name+" missing fingerprint");
    const draft=JSON.parse(await el("preview").textContent());
    a.equal(draft.ExpectedFingerprint,plan.ExpectedFingerprint,name);
    a.equal(draft.TargetTurn,plan.TargetTurn);
    a.equal(draft.SourceTurn,plan.SourceTurn);
    a.equal(draft.SourceSha256,plan.SourceSha256);
    // Requirements combine by seat. Keep the original sequence for actions.
    const sortedConditions=x=>(x?.slice()??[]).sort((a,b)=>a.Seat-b.Seat);
    a.deepEqual(sortedConditions(draft.Require),sortedConditions(plan.Require),name+" Require");
    for(const k of ["Players","Stocks","BeforeHandoff","AtHandoff"])a.deepEqual(draft[k],plan[k],name+" "+k);
    const [dl]=await Promise.all([p.waitForEvent("download"),el("export").click()]);
    const dest=path.join(out,g+"-"+String(i).padStart(2,"0")+".json");
    await dl.saveAs(dest);
    a.deepEqual(JSON.parse(fs.readFileSync(dest,"utf8")),draft);
    const cmd=await el("pairCommand").textContent();
    const edited=plan.Stocks||[];
    const delayed=plan.SourceTurn!==plan.TargetTurn;
    const setup=delayed||plan.AtHandoff?.length>0||plan.BeforeHandoff?.length>0;
    a(cmd.includes("--out "),name+" missing pair command");
    if(setup){
     a(cmd.includes("--observe")&&!cmd.includes("--expect"),name);
     covered.observe++;
    }else{
     const expected=[];
     for(const entry of edited){
      const original=seats.filter(s=>s.Seat===entry.Seat);
      a.equal(original.length,1,name+" missing stock owner");
      for(const field of ["Money","Influence"])
       if(entry[field]!=null&&entry[field]!==original[0][field])expected.push("E"+entry.Seat+"."+field+"Stock");
     }
     a(!cmd.includes("--observe"),name);
     const actual=[...cmd.matchAll(/--expect\s+(\S+)/g)].map(m=>m[1]);
     a.deepEqual(actual,expected,name+" stock expectations");
     if(!edited.length){
      a(!cmd.includes("--expect"),name);
      if(seats.some(s=>s.PublicDebt===true||Number.isFinite(s.Money)&&s.Money<0))covered.debt++;
     }
     if(edited.some(s=>s.Seat===2&&s.Money===10000)){
      a(actual.includes("E2.MoneyStock"),name);
      covered.funded++;
     }
    }
    if(!delayed&&iron&&edited.some(s=>s.Seat===0&&s.Money===10000)){
     const budget=async balance=>{
      a(await el("tradeBudget").isVisible(),name+" missing import budget");
      const lines=(await el("tradeBudget").locator("p").allTextContents()).filter(line=>line.startsWith("E0 · "));
      a.deepEqual(lines,["E0 · Orders "+orders+" · Estimated cost 115 · Balance after trade only "+balance],name);
     };
     await budget("9,885");
     await el("Money0").fill("12000");
     a(!(await el("pin").isChecked())&&await el("pin").isDisabled());
     await budget("11,885");
     await el("Money0").fill("10000");
     a(await el("pin").isChecked()&&await el("pin").isEnabled());
     await budget("9,885");
     a.deepEqual(JSON.parse(await el("preview").textContent()),draft,name+" restored plan");
     covered.iron++;
    }
   }
  }
  for(const [key,n] of Object.entries(covered))a(n>0,"Required preset check did not run: "+key);
  a.deepEqual(errors,[]);
  console.log("22 preset exports matched. Stock, debt, iron pricing and observation checks ran.",covered);
 }finally{await b.close()}
})().catch(e=>{console.error((e.stack||e.message).slice(0,490));process.exitCode=1;});
