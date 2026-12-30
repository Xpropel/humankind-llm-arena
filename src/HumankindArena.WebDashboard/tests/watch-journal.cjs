// No argument runs the deterministic projection tests. Supply the two-scene
// private T92 offline export to exercise every scope and both recordings.
"use strict";
const assert=require("node:assert/strict"),fs=require("node:fs"),path=require("node:path");
const source=fs.readFileSync(path.join(__dirname,"../wwwroot/watch-journal.js"),"utf8");
const api=new Function(source+"\nreturn {watchDeployment,watchActor,watchPhase,reportChanges,trimLegacyBattle};")();
const b={at:41,a:0,b:2,participant:true,siege:true,state:"ContenderRound",round:0,maximum:6,playing:0,
    sides:[{seat:0,role:"Defender"},{seat:2,role:"Attacker"}],units:[
        {seat:0,group:"Defender"},{seat:2,group:"Attacker"},{seat:3,group:"Defender"}],walls:[]};
assert.deepEqual(api.watchDeployment(b),{attack:2,defense:1,other:0});
assert.deepEqual(api.watchDeployment({...b,sides:b.sides.slice(0,1)}),{attack:1,defense:1,other:1});
assert.equal(api.watchActor(b),0);
for(const state of ["WaitingSandboxTurnBegin","Observed","ContenderRoundAcknowledge","Deployment","Result"])
    assert.equal(api.watchActor({...b,state}),null);
assert.equal(api.watchActor({...b,playing:null}),null);
assert.equal(api.watchPhase(b,x=>x),"第 1 轮 / 6");
assert.equal(api.watchPhase({...b,round:null},x=>x),"ContenderRound");
const legacy={...b,sides:b.sides.slice(0,1),units:[0,0,2].map((seat,i)=>({seat,at:i,unit:"Unknown",health:null}))};
api.trimLegacyBattle(legacy,new Set([0]),3,0);
assert.equal(legacy.units.length,1);
assert.deepEqual(api.watchDeployment(legacy),{attack:2,defense:0,other:0});
const sample=(scope,frame,health)=>({width:14,height:8,scope,frame,turn:92,cities:[],
    battles:[{...b,walls:[{at:31,seat:2,health}]}]});
const delta=(p,v)=>api.reportChanges(v,p,q=>q.state,x=>x*100+"%");
assert.deepEqual(delta(sample("god",5,1),sample("e0",6,0)),[]);
assert.deepEqual(delta(sample("e0",5,null),sample("e0",6,0)),[]);
assert.match(delta(sample("e0",5,1),sample("e0",6,0))[0],/100% → 0%/);
console.log("Battle orientation, missing readings, old contacts and isolated changes passed.");
if(process.argv[2])run(new URL(process.argv[2])).catch(e=>{console.error(e);process.exitCode=1;});
async function run(url){
    assert.equal(url.protocol,"file:");
    const browser=await require("playwright-core").chromium.launch({headless:true,
        executablePath:process.env.CHROME_BIN||undefined,channel:process.env.CHROME_BIN?undefined:"chrome",
        args:["--disable-background-networking"]});
    const failures=[];
    try{
        const p=await browser.newPage({viewport:{width:1360,height:850}});
        p.setDefaultTimeout(8000);
        p.on("pageerror",e=>failures.push(e.message));
        p.on("request",r=>{if(r.url().startsWith("http")||r.method()!=="GET")failures.push("External request");});
        const text=s=>p.locator(s).innerText();
        const ready=async (scope,frame)=>p.waitForFunction(([scope,frame])=>
            document.querySelector("#notice").hidden&&document.querySelector("#stage").getAttribute("aria-busy")==="false"&&
            document.querySelector("#perspectives [aria-pressed=true]")?.dataset.scope===scope&&
            (!frame||document.querySelector("#tick").innerText==="F"+frame),[scope,frame]);
        const open=async n=>{
            await p.click("#openJournal");
            await p.waitForFunction(n=>document.querySelectorAll(".reportItem").length===n,n);
            assert.equal(await p.locator(".reportItem[disabled]").count(),0);
            assert.doesNotMatch(await text("#journal"),/NaN|undefined|null|reasoning|ArgumentsJson|prompt|api.?key/i);
        };
        const choose=async scope=>{
            await p.click("[data-scope="+scope+"]");await ready(scope);
            assert.equal(await p.locator("#journalList").textContent(),"");
        };
        const jump=async(n,scope)=>{
            await p.locator(".reportItem").filter({has:p.getByText("F"+n,{exact:true})}).click();
            await ready(scope,n);
        };
        await p.goto(url.href);
        const matches=await p.locator("#source option").evaluateAll(xs=>xs.map(n=>[n.value,n.innerText]));
        let count=0;
        for(const [selector,total] of [["出击",14],["Qwen",18]]){
            const src=matches.find(x=>x[1].includes(selector));
            assert(src,"T92 sample unavailable");
            await p.selectOption("#source",src[0]);
            for(const scope of ["god","e0","e2","e1","e3"]){
                await choose(scope);await open(total);count+=total;
                const journal=await text("#journalList");
                if(["e1","e3"].includes(scope)){
                    assert.doesNotMatch(journal,/Sidon|可见部署|出城迎战|战术|围城指令|战场指令|进攻方/);
                    assert.equal(await p.locator("#fieldBrief").textContent(),"");
                    await p.click('[data-topic="combat"]');
                    assert.match(await text("#journalList"),/没有符合条件/);
                }
                if(total===14&&scope==="god"){
                    assert.match(journal,/E0 转为战术进攻方/);
                    assert.match(journal,/可见部署 8 → 7/);
                    await p.click('[data-topic="changes"]');
                    await jump(102,scope);
                    const msg=await text("#panel");
                    assert.match(msg,/战术进攻 E0/);assert.match(msg,/攻 3\s*\/\s*守 4/);
                    assert.match(msg,/围城 E2/);assert.match(msg,/守城 E0/);
                    await open(14);await jump(130,scope);
                    assert.match(await text("#fieldBrief"),/等待下一回合/);
                    assert.doesNotMatch(await text("#fieldBrief"),/E2 行动/);
                    await open(14);
                }
                if(total===18&&["god","e0","e2"].includes(scope)){
                    await p.click('[data-topic="orders"]');
                    await jump(223,scope);
                    const ledger=await text(".ledger");
                    if(scope!=="e0")assert.match(ledger,/围城指令 · 待核实/);
                    else assert.doesNotMatch(ledger,/E2|围城指令/);
                    if(scope!=="e2")assert.match(ledger,/预览交战 · 未通过/);
                    else assert.doesNotMatch(ledger,/E0|预览交战/);
                    await open(18);
                }
                if(total===14&&scope==="e2"){
                    for(const width of [320,375,768,1120,1650]){
                        await p.setViewportSize({width,height:810});
                        await p.waitForTimeout(80);
                        assert(await p.evaluate(()=>document.documentElement.scrollWidth<=innerWidth&&
                            document.querySelector("#journal").scrollWidth<=document.querySelector("#journal").clientWidth+1&&
                            [...document.querySelectorAll("#journalFilters button")].every(n=>n.clientHeight<=34)));
                    }
                }
                await p.keyboard.press("Escape");await p.locator("#journal").waitFor({state:"hidden"});
            }
        }
        assert.deepEqual(failures,[]);
        console.log("Scoped T92 journal passed for",count,"projections and five viewport widths.");
    }finally{await browser.close();}
}
