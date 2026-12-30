// node --test tools/ScenarioBank/test_goal_search.cjs
const fs=require("node:fs"),path=require("node:path"),vm=require("node:vm");
const test=require("node:test"),a=require("node:assert/strict");
const code=fs.readFileSync(path.join(__dirname,"goal_search.js"),"utf8");
const {proposeHandoffs,reduceOrder,tradeBudgets,pairSuggestion,validStock,enteredAmount,operatorList,
    cultureOrder,purchaseOrder,validatePreparation,displayQuote,measured}=vm.runInNewContext(code+
    "\n;({proposeHandoffs,reduceOrder,tradeBudgets,pairSuggestion,validStock,enteredAmount,operatorList,"+
    "cultureOrder,purchaseOrder,validatePreparation,displayQuote,measured})");
const plain=x=>JSON.parse(JSON.stringify(x));
function baseline(){
    return {SourceTurn:300,Fingerprint:"A".repeat(64),Seats:[0,1,2,3].map(i=>({
        Seat:i,Alive:true,Era:3,Culture:"old"+i,Access:{Copper:58,Iron:1,Coal:2},
        Trade:[[2,"Timber",8,20,1],[1,"Iron",4,50,1],[2,"Iron",4,10,0]],
        Reductions:[[1,"Iron",1,1],[2,"Coal",1,1],[1,"Coal",1,1],[1,"Copper",13,13]],
        Choices:["A","B","old"+i]
    }))};
}
const exact=goal=>[{Seat:0,ExactAccess:goal}];
const find=(row,goals,allow=true,t=300)=>plain(proposeHandoffs([row],goals,t,allow));
const cut=(who,key,n,keep)=>({Seat:0,Tool:"trade_buy",ExpectedPurchased:n,ExpectedReceived:n,
    Args:{op:"reduce",empireId:who,resource:key,count:keep}});
test("keep a positive TOTAL, or cancel precisely one license",()=>{
    const r=baseline(),data=JSON.stringify(r);
    a.deepEqual(find(r,exact({Copper:57}))[0].opening,[cut(1,"Copper",13,12)]);
    a.deepEqual(find(r,exact({Iron:0}))[0].opening,[cut(1,"Iron",1,0)]);
    a.deepEqual(find(r,exact({Coal:1}))[0].opening,[cut(1,"Coal",1,0)]);
    a.deepEqual(find(r,exact({Coal:0}))[0].opening,[cut(1,"Coal",1,0),cut(2,"Coal",1,0)]);
    a.equal(JSON.stringify(r),data);
});
test("zero is observed, unknown is not zero, no editing domestic supply",()=>{
    const r=baseline();
    for(const goal of [{Copper:44},{Iron:-1},{Coal:1.5},{Timber:0},{Salt:0},{Timber:8}])
        a.equal(find(r,exact(goal)).length,0);
    a.equal(find(r,exact({Copper:57}),false).length,0);
    a.deepEqual(find(r,[{Seat:0,MinimumAccess:{Copper:57}}],false)[0].opening,[]);
    a.deepEqual(find(r,exact({Copper:58}),false)[0].opening,[]);
    a.equal(find(r,[{Seat:0,MinimumAccess:{Iron:4},ExactAccess:{Iron:3}}]).length,0);
    a.equal(find({...r,Fingerprint:null},exact({Copper:58})).length,0);
});
test("short delivery, suspended, unreconciled, duplicate and eliminated seller never drive exact matching",()=>{
    for(const n of [0,1,null,14,undefined]){
        const r=baseline();r.Seats[0].Reductions[3][3]=n;
        a.equal(find(r,exact({Copper:57})).length,0);
    }
    const r=baseline();r.Seats[0].Reductions.push([1,"Iron",1,1]);
    a.equal(find(r,exact({Iron:0})).length,0);
    r.Seats[1].Alive=false;
    a.equal(find(r,exact({Copper:57})).length,0);
    for(const args of [[0,0,"Iron",2,1],[0,2,"Iron,Coal",2,1],[0,2,"Iron",2,2],[0,2,"Iron",2,1,3]])
        a.throws(()=>reduceOrder(...args));
    a.equal(reduceOrder(0,2,"Iron",2,0,0).ExpectedReceived,0);
});
test("select visible offers, compare quotes, increase total from the chosen seller",()=>{
    const r=baseline();
    const orders=find(r,exact({Iron:6}))[0].opening;
    a.deepEqual(orders.map(o=>[o.Args.empireId,o.ExpectedPurchased,o.Args.count]),[[2,0,4],[1,1,2]]);
    a.equal(find(r,exact({Iron:10})).length,0);
    r.Seats[0].Trade.push([2,"Iron",4,10,0]);
    a.equal(find(r,exact({Iron:3})).length,0);
});
test("reserve scarce culture, respect turn boundaries and keep goals in one world",()=>{
    const r=baseline(),g=[{Seat:0,Era:4},{Seat:1,Culture:"A",Era:4}];
    const [plan]=find(r,g,true,301);
    a.equal(plan.distance,0);a.equal(plan.turn,301);
    a.deepEqual(plan.prior.map(x=>[x.Seat,x.Turn,x.Args.culture]),[[0,300,"B"],[1,300,"A"]]);
    a.equal(find(r,g,false).length,0);
    a.equal(find(r,[{Seat:0,Culture:"A"},g[1]]).length,0);
    a.equal(find(r,[{Seat:0,Culture:"A",Era:3}]).length,0);
    a.equal(find(r,[{Seat:0,Culture:"old0",Era:4}])[0].prior[0].Args.transcend,true);
    a.throws(()=>find(r,[{Seat:0},{Seat:0}]));
    const later=baseline();later.SourceTurn=301;
    r.Seats[0].Access.Copper=0;later.Seats[1].Access.Iron=0;later.Seats[1].Trade=[];
    a.equal(proposeHandoffs([r,later],[{Seat:0,ExactAccess:{Copper:58}},{Seat:1,ExactAccess:{Iron:1}}],300,true).length,0);
});

test("trade budget sums increments not license totals, omits refunds and retains unknowns",()=>{
    const r=baseline();
    r.Seats[0].Money=-69.305;
    r.Seats[0].Trade=[[1,"Iron",62,115,1,0,"NotEnoughMoney"],[1,"Coal",4,0,1,3,"None"]];
    const steps=find(r,exact({Iron:2,Coal:3}))[0].opening;
    steps.push(reduceOrder(0,2,"Coal",1,0,1));
    let [info]=tradeBudgets(r,steps);
    a.equal(info.total,115);a.equal(info.after,-184.305);a.equal(info.orders,2);a(info.limited);
    [info]=tradeBudgets(r,steps,[{Seat:0,Money:10000}]);
    a.equal(info.after,9885);
    a.equal(tradeBudgets(r,steps,[{Seat:0,Money:115}])[0].after,0);
    r.Seats[0].Trade[0][3]=null;
    a.equal(tradeBudgets(r,steps)[0].total,null);
    a.equal(tradeBudgets(r,steps)[0].after,null);
    a.equal(tradeBudgets(r,[steps.at(-1)]).length,0);
});

test("pair instructions reflect the actual edited seats, zero settings and downstream effects",()=>{
    const r=baseline(),plan={SourceTurn:300,TargetTurn:300};
    r.Seats[2].Money=310;r.Seats[1].Influence=5;
    a(!pairSuggestion(r,plan).text.includes("--expect"));
    plan.Stocks=[{Seat:2,Money:310},{Seat:1,Influence:0},{Seat:3,Money:-400}];
    const text=pairSuggestion(r,plan).text;
    a(text.includes("--expect E1.InfluenceStock --expect E3.MoneyStock"));
    a(!text.includes("E2.MoneyStock"));
    for(const override of [{TargetTurn:301},{AtHandoff:[{}]},{BeforeHandoff:[{}]}]){
        const cmd=pairSuggestion(r,{...plan,...override}).text;
        a(cmd.includes("--observe")&&!cmd.includes("--expect")&&!cmd.includes("--play"));
    }
    a.equal(pairSuggestion(r,{...plan,CheckpointTitle:"mine"}).text,"");
});

const step=(Tool,Args,patch={})=>({Seat:0,Tool,Args,...patch});
const check=(...list)=>validatePreparation(baseline(),300,[],list);
const before=(...list)=>validatePreparation(baseline(),301,list,[]);
const advance=Args=>step("advance_era",Args,{Turn:300});
test("culture selection is explicit for immediate confirmation, including transcendence",()=>{
    const r=baseline(),p=r.Seats[0];
    a.deepEqual(plain(cultureOrder(p,"A",300)),advance({culture:"A",defer:false}));
    a.deepEqual(plain(cultureOrder(p,p.Culture,300)),advance({transcend:true,defer:false}));
    a.deepEqual(find(r,[{Seat:0,Culture:"old0",Era:4}])[0].prior,[advance({transcend:true,defer:false})]);
    a.throws(()=>cultureOrder(p,"Unknown",300));
    before(advance({culture:"A",defer:false}));
    before(advance({transcend:"true",defer:"false"}));
    for(const args of [{culture:"A"},{defer:false},{culture:"B",defer:true},{culture:"old0",defer:false},
        {culture:"C",defer:false},{transcend:false,defer:false},{culture:"A",transcend:true,defer:false}])
        a.throws(()=>before(advance(args)));
    a.throws(()=>check(advance({culture:"A",defer:false})));
    a.throws(()=>before(advance({culture:"A",defer:false}),advance({culture:"B",defer:false})));
    a.throws(()=>before(advance({culture:"A",defer:false}),{...advance({culture:"A",defer:false}),Seat:1}));
    p.Culture=null;
    a.equal(find(r,[{Seat:0,Culture:"A"}]).length,0);
});

test("one unambiguous trade mode with the correct price and total semantics",()=>{
    const r=baseline(),seller=1;
    const trade=(args,patch={})=>step("trade_buy",{empireId:seller,...args},patch);
    const buy=trade({op:"buy",resource:"Iron",count:3},{ExpectedPurchased:1});
    a.deepEqual(plain(purchaseOrder(0,r.Seats[0].Trade[1],2)),buy);
    for(const qty of [null,0,5,1.5])a.throws(()=>purchaseOrder(0,r.Seats[0].Trade[1],qty));
    check(buy);
    check(trade({op:"buy",resource:"Iron",buyAllAffordable:true}));
    check(trade({op:"buy",category:"Luxury"}));
    a.throws(()=>check(trade({op:"cancel",cancelAll:true})));
    a.throws(()=>check(trade({op:"cancel",resource:"Coal, Iron"})));
    check(trade({op:"reduce",resource:"Iron",count:0},{ExpectedPurchased:2}));
    check(trade({op:"reduce",resource:"Iron",count:1},{ExpectedPurchased:2,ExpectedReceived:0}));
    const base={op:"buy",resource:"Iron"};
    for(const args of [{resource:"Iron",count:2},base,{...base,count:false},{...base,count:0},
        {...base,count:1,buyAllAffordable:true},{...base,category:"Luxury"},{...base,buyAllAffordable:false},
        {...base,count:1,empireId:0},{...base,count:1,empireId:4},{...base,count:1,empireId:null},
        {...base,count:1,resource:"Iron,Coal"},{op:"reduce",resource:"Iron",count:-1},
        {op:"cancel"},{op:"cancel",resource:"Iron, iron"},{op:"cancel",resource:"Iron",cancelAll:true},
        {op:"cancel",resource:"Iron",count:1}])
        a.throws(()=>check(trade(args)));
    for(const patch of [{ExpectedPurchased:3},{ExpectedPurchased:1,ExpectedReceived:2},{ExpectedReceived:0}])
        a.throws(()=>check(trade({...base,count:3},patch)));
});

test("budget uses recorded decimal places, flags duplicate quotes and never fills unknown cash",()=>{
    const r=baseline(),p=r.Seats[0];
    p.Money=1.00002;
    p.Trade=[[1,"A",8,0.00001,0],[2,"B",1,1,0]];
    const x=purchaseOrder(0,p.Trade[0],2),y=purchaseOrder(0,p.Trade[1],1);
    let [b]=tradeBudgets(r,[x,y]);
    a.equal(b.total,p.Money);a.equal(b.after,0);
    a.equal(tradeBudgets(r,[x,x])[0].total,null);
    p.Money=null;
    [b]=tradeBudgets(r,[x]);a.equal(b.after,null);a.equal(b.total,0.00002);
    p.Trade[0][4]=null;a.equal(tradeBudgets(r,[x])[0].total,null);
    a.deepEqual(plain(tradeBudgets(r,[step("trade_buy",{empireId:1,resource:"A",count:2})])),[]);
});

test("engine amount scale and currency are independent of display fallbacks",()=>{
    for(const invalid of [null,undefined,false,"",NaN,Infinity])a.equal(measured(invalid),"Unknown");
    a.equal(displayQuote(0,"Money"),"0 Money");
    a.equal(displayQuote(0.00001,"Population"),"0.00001 Population");
    a.equal(displayQuote(null,"Influence"),"Unknown Influence");
    a.equal(displayQuote(7),"7 unit unknown");
    a(validStock(0,16));a(validStock(-12.0625,16));a(!validStock(-12.001,16));
    a(validStock(0.000001,null));a(!validStock(1,0));a(!validStock(null,1000));
    a(validStock(2147483.646,1000));a(!validStock(2147483.647,1000));
    a(validStock(-2147483.647,1000));a(!validStock(-2147483.648,1000));
});

test("development cannot infer a city, investment or currency from a tile",()=>{
    const purchase={op:"buyout",x:0,y:0,cityId:"18446744073709551615",item:"Extractor",currency:"Influence"};
    const deposit=(args)=>check(step("develop_deposit",args));
    for(const c of ["Influence","Money","Population"])deposit({...purchase,currency:c});
    deposit({op:"invest",x:0,y:2});
    for(const field of Object.keys(purchase)){
        const edited={...purchase};delete edited[field];a.throws(()=>deposit(edited));
    }
    for(const args of [{x:1,y:2},{...purchase,op:"invest"},{...purchase,currency:"Power"},{...purchase,cityId:0},
        {...purchase,cityId:18446744073709551615},{...purchase,cityId:"18446744073709551616"}])
        a.throws(()=>deposit(args));
});

test("military actions preserve route flags and disallow cross-mode or missing inputs",()=>{
    const move={armyId:"2268",x:24,y:20,maxTurns:1,acceptFriendlyAtDestination:false};
    const attack={armyId:"2268",targetId:"1846",x:24,y:21,mode:"direct",useInstantResolve:false};
    const approach={...move,targetId:"1846",mode:"move",forcedPenultimateTile:0};
    check(step("move_army",move),step("attack",attack));
    check(step("attack",approach));
    for(const field of Object.keys(attack)){
        const args={...attack};delete args[field];a.throws(()=>check(step("attack",args)));
    }
    for(const args of [{...attack,maxTurns:1},{...approach,useInstantResolve:true},{...attack,targetId:2268},
        {...attack,useInstantResolve:0},{...approach,maxTurns:0},{...approach,acceptFriendlyAtDestination:"yes"}])
        a.throws(()=>check(step("attack",args)));
    for(const args of [{...move,useInstantResolve:false},{...move,maxTurns:0},{...move,targetId:"3"},{armyId:1,x:2,y:0}])
        a.throws(()=>check(step("move_army",args)));
    a.throws(()=>before(step("attack",attack,{Turn:300})));
    a.throws(()=>before(step("move_army",move,{Turn:300})));
});

test("duplicate JSON keys even under escaped names cannot replace submitted intent",()=>{
    a.deepEqual(plain(operatorList('[{"Args":{"x":0}},{"Args":{"x":2,"item":"a { b } :"}}]')),
        [{Args:{x:0}},{Args:{x:2,item:"a { b } :"}}]);
    for(const input of ['[{"Seat":0,"seat":1}]','[{"Args":{"op":"add","op":"remove"}}]',
        '[{"Args":{"x":1,"\\u0078":2}}]','{}','[{"Args":{"items":[{"item":"A","item":"B"}]}}]'])
        a.throws(()=>operatorList(input));
});

test("integer operation syntax and exact operator values survive JSON conversion",()=>{
    for(const bad of ['[{"x":1e1}]','[{"x":1.00000000000000001}]','[{"cityId":18446744073709551615}]'])
        a.throws(()=>operatorList(bad));
    a.equal(operatorList('[{"cityId":"18446744073709551615"}]')[0].cityId,"18446744073709551615");
    a.equal(operatorList('[{"ExactMoney":-0.125}]',true)[0].ExactMoney,-0.125);
    for(const value of ["-0.000001","-.5","0.000","1e1","-2147483.647"])a.equal(enteredAmount(value),Number(value));
    for(const value of [null,"","1e-999","1.0000000000000000001","1e999","Infinity","000.00001.2"])
        a.equal(enteredAmount(value),null);
});

test("strict batch, settlement, minor and queue selections also apply to manual JSON",()=>{
    const city=(args)=>check(step("city_queue",{cityId:"23",...args}));
    city({op:"move",from:1,to:0});city({op:"start_shared",x:1,y:2,item:"Wonder"});
    city({op:"add",items:[{item:"A"},{item:"B",x:1,y:0}]});
    for(const args of [{op:"add",item:"A",items:[]},{op:"add",items:[{item:"A",x:0}]},
        {op:"add",items:[{item:"A",x:0,y:0},{item:"B",x:0,y:0}]},{op:"move",from:0,to:0},
        {op:"add",items:'[{"item":"A","item":"B"}]'},{op:"shared",item:"A",x:0,y:0}])
        a.throws(()=>city(args));
    check(step("city_buyout",{mode:"pop",cityId:"123",index:0}));
    check(step("city_workers",{cityId:"23",job:"food",delta:-1}));
    check(step("research_queue",{op:"add",techs:["TechA","TechB"]}));
    check(step("minor_action",{op:"treaty",minorId:4,treaty:"ProfitSharing"}));
    check(step("army_upkeep",{op:"heal",armyId:"23",units:"98,99"}));
    for(const bad of [
        step("city_buyout",{mode:"money",cityId:23}),step("city_workers",{cityId:23,job:"food",delta:0}),
        step("city_workers",{cityId:23,job:"food",delta:-1,toJob:"money"}),
        step("research_queue",{op:"top",techs:["A"]}),step("minor_action",{op:"set_streams",minorId:4,moneyLevel:"Low"}),
        step("army_upkeep",{op:"heal",armyId:"23",units:"98,098"}),step("diplomacy",{action:"DeclareFormalWar",empireId:0}),
        step("upgrade_outpost",{outpostId:32},{Seat:4}),step("upgrade_outpost",{outpostId:32},{ExpectedPurchased:0})])
        a.throws(()=>check(bad));
});
