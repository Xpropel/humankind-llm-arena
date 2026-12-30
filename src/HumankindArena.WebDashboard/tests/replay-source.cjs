"use strict";

const assert=require("node:assert/strict");
const {parseArgs}=require("node:util");

// Supply exact option values from #source. Titles can change with language and
// perspective. Never pass an option label, model name, path or plan fingerprint.
//   series.cjs [URL [SHOTS [ID]]] [--source-id ID] [--case main|linked-war]
//   negotiations.cjs [URL [SHOTS]] [--source-id ID]
//   scenarios.cjs [URL [SHOTS]] --sortie-id ID --culture-id ID --border-id ID
//   watch.cjs [URL [SHOTS]] --siege-id ID --funded-id ID
//   watch-journal.cjs FILE_URL --sortie-id ID --orders-id ID
// The two single-source tests also accept ?source=ID or a single catalog entry.
// For old exports with localized titles, use option.value in place of a title fragment.
// Declare the series case for a window covering T351. This prevents a renamed
// linked-war fixture from silently taking only the generic timeline path.
const roles={
    series:["source"],negotiations:["source"],scenarios:["sortie","culture","border"],
    watch:["siege","funded"],journal:["sortie","orders"]
};

function options(test,args=process.argv.slice(2)){
    const keys=roles[test];
    const flags=Object.fromEntries(keys.map(k=>[k+"-id",{type:"string"}]));
    if(test==="series")flags.case={type:"string"};
    const {positionals,values,tokens}=parseArgs({args,options:flags,allowPositionals:true,strict:true,tokens:true});
    const seen=new Set();
    for(const t of tokens)if(t.kind==="option"){
        assert(!seen.has(t.name),"Duplicate --"+t.name);
        seen.add(t.name);
    }
    const [url,dir,positionalId]=positionals;
    assert(positionals.length<=(test==="series"?3:test==="journal"?1:2),"Unexpected positional argument.");
    if(test==="journal")assert(url,"Supply the offline journal URL.");
    if(values.case!==undefined)assert(["main","linked-war"].includes(values.case),"Use --case main or --case linked-war.");
    const ids={};
    for(const key of keys){
        const flag=key+"-id";
        const choices=[values[flag]];
        if(key==="source"){
            choices.push(positionalId);
            if(url){
                const query=new URL(url).searchParams.getAll("source");
                assert(query.length<=1,"Duplicate source in replay URL.");
                choices.push(...query);
            }
        }
        const supplied=choices.filter(x=>x!==undefined);
        if(!supplied.length&&key==="source")continue;
        assert(supplied.length&&supplied.every(x=>typeof x==="string"&&x.trim()===x&&x.length&&x===supplied[0]),
            "Supply one unambiguous --"+flag+" using the exact source option value.");
        ids[key]=supplied[0];
    }
    assert.equal(new Set(Object.values(ids)).size,Object.keys(ids).length,"Each replay role needs a distinct source.");
    return {url,dir,ids,keys,scenario:values.case};
}

function resolve(spec,values){
    const ids={};
    for(const key of spec.keys){
        const id=spec.ids[key]??(values.length===1?values[0]:null);
        assert(id&&values.filter(x=>x===id).length===1,
            "Missing or ambiguous replay. Set --"+key+"-id to a unique source option value.");
        ids[key]=id;
    }
    return ids;
}
async function sources(page,spec){
    const menu=page.locator("#source"),entries=page.locator("#source option");
    await entries.first().waitFor({state:"attached"});
    const ids=resolve(spec,await entries.evaluateAll(options=>options.map(o=>o.value)));
    const used=new Set();
    return {
        async select(key){
            assert(Object.hasOwn(ids,key),"Unexpected replay role.");
            const id=ids[key];
            const selected=await menu.selectOption({value:id});
            assert(selected.length===1&&selected[0]===id&&await menu.inputValue()===id,
                "Replay selection changed.");
            assert.match((await page.locator("#status").textContent()).trim(),/^(Offline replay|Replay)$/);
            used.add(key);
        },
        complete(){
            assert(spec.keys.every(key=>used.has(key)),"A required replay never ran.");
        }
    };
}
function isLinked(spec,first,last){
    assert(Number.isInteger(first)&&Number.isInteger(last)&&first<=last,"Invalid series bounds.");
    const includes351=first<=351&&last>=351;
    if(includes351)assert(spec.scenario,"T351 is in range. Specify --case main or --case linked-war.");
    if(spec.scenario==="linked-war")assert(includes351,"The linked-war fixture must contain T351.");
    return spec.scenario==="linked-war";
}
module.exports={options,sources,isLinked};

// Dependency-free checks for the selectors themselves. No browser or catalog needed.
if(require.main===module){
    const main=options("series",["--case","main","--source-id","demo-main"]);
    const war=options("series",["--source-id","demo-war","--case","linked-war"]);
    const ids=["demo-main","demo-war"];
    assert.deepEqual(resolve(main,ids),{source:"demo-main"});
    assert.deepEqual(resolve(war,ids),{source:"demo-war"});
    assert.equal(isLinked(main,1,356),false);
    assert.equal(isLinked(war,351,357),true);
    assert.throws(()=>isLinked(war,352,357),/must contain T351/);
    assert.throws(()=>isLinked(options("series",[]),300,351),/Specify --case/);
    assert.throws(()=>resolve(main,["demo-main","demo-main"]),/ambiguous/);
    assert.throws(()=>resolve(main,["demo-main-2"]),/Missing/);
    assert.throws(()=>resolve(options("negotiations",[]),ids),/ambiguous/);
    assert.deepEqual(resolve(options("negotiations",[]),["demo-war"]),{source:"demo-war"});
    assert.throws(()=>options("watch",["--siege-id","same","--funded-id","same"]),/distinct/);
    assert.throws(()=>options("scenarios",["--culture-id","culture"]),/sortie-id/);
    assert.throws(()=>options("series",["--case","main","--case","linked-war"]),/Duplicate/);
    assert.throws(()=>options("series",["--case","other"]),/Use --case/);
    console.log("Replay selector controls passed.");
}
