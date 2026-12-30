using J=System.Text.Json.JsonElement;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Source;

internal sealed partial class Trial
{
    static void GrantControls(Action<bool,string> check,Func<J,Action<JsonNode>,J> edit)
    {
        J Row(object o)=>JsonSerializer.SerializeToElement(o);
        string id="osmosis:"+new string('e',32);
        const string kind="resolve_osmosis_event",order="OrderDiscardCulturalOsmosisEvent";
        var sale=new{IsChoice=true,PlayerEventId=id,Receiver=2,SettlementGuid=736,TerritoryIndex=41,OsmosisType="TechnologyForSale",
            ItemName="Tech_B",CivicChoiceName="",AcceptMoneyCostExact=18,AcceptFailureFlags="NotEnoughMoney",
            DiscardOrderValid=true,DiscardFailureFlags="None",DiscardScienceBoost=36,DiscardScienceBoostExact=36,
            DiscardInfluenceCostExact=0,DiscardInfluenceCost=0};
        var items=new[]{("Tech_A",9,8,9),("Tech_B",9,0,9),("Tech_C",25,0,25),("Tech_D",45,0,1),("Tech_E",30,0,0)};
        J View(bool after){
            int frame=after?970:967;
            var nodes=items.Select(n=>new{DefinitionName=n.Item1,EraIndex=1,Cost=n.Item2,CostExact=n.Item2,
                InvestedScience=after?n.Item4:n.Item3,InvestedScienceExact=after?n.Item4:n.Item3,
                State=after && n.Item4==n.Item2?"Completed":"Available",IsInQueue=!after || n.Item4!=n.Item2}).ToArray();
            return Row(new{Meta=new{Turn=6,EmpireIndex=2,GameId="g",LoadId="l",SandboxFrame=frame,BridgeVersion="0.6.20",
                SeatObservationSequence=after?93:92,IsAlive=true},UnavailableSections=Array.Empty<string>(),
                Settlements=new[]{new{SettlementGuid=736,MainTerritoryIndex=41}},
                Economy=new{FixedPointScale=1000,MoneyStock=16,MoneyStockExact=16,MoneyStockRaw=16000,
                    InfluenceStock=13,InfluenceStockExact=13,InfluenceStockRaw=13000},
                CultureAndCivics=new{OsmosisListComplete=true,ActiveOsmosisEvents=after?Array.Empty<object>():new object[]{sale}},
                Technology=new{QueueObserved=true,QueueViewerEmpireIndex=2,QueueSource="Simulation.TechnologyQueue",
                    CurrentResearchStock=0,ResearchStockExact=0,ResearchStockSource="Simulation.TechnologyQueue.CurrentResourceStock",
                    AllTechnologies=nodes,CompletedCount=after?3:0,Queue=nodes.Where(t=>t.IsInQueue).Select((n,i)=>new{
                        QueueIndex=i,n.EraIndex,n.DefinitionName,n.InvestedScienceExact,n.InvestedScience,n.Cost,n.CostExact}).ToArray()}});
        }
        var ticket=Row(new{OrderType=order,ActionType=kind,Succeeded=true,IsTimeout=false,OrderResponse="Valid",PostOrderResponse="Valid",
            PostOrderResponseValue=1,FailureCode=(string?)null,EngineFailureFlags=Array.Empty<string>()});
        var w=new ActionWitness(6,2,1,2,970,kind,order,Row(new{playerEventId=id,decision="discard"}),
            Row(new{eventId=id,choice="discard"}),View(false),View(true),"",null){Primary=ticket};
        var grant=GrantReading(w);check(grant is {Charge:0,Total:36,Remainder:0,Ending:3},"39.award");
        if(grant==null)return;
        check(grant.Steps.Select(n=>n.Final-n.Prior).SequenceEqual([1M,9M,25M,1M,0M]),"39.distribution");
        const string header="SUCCESS: Cultural osmosis `TechnologyForSale`, `Tech_B`";
        const string tail=" resolved via `discard`. Observed changes including concurrent actions. Money 16 → 16, Influence 13 → 13, completed technologies 0 → 3.";
        string legacy=header+" ``"+tail;
        string full=header+tail+ResearchBreakdown(grant);
        check(GrantMessage(grant,legacy)=="CompletionOnly" && GrantMessage(grant,full)=="Match" &&
            full.Contains("Tech_C +25 (0 -> 25/25 completed)") && full.Contains("Tech_D +1 (0 -> 1/45)"),"39.reply");
        foreach(string text in new[]{full+"\nUnspent Science 12.",full.Replace("Tech_C","Tech_E"),full.Replace("+25","+24"),
            full.Replace("+36","+35"),full.Replace("→ 16","→ 15"),full.Replace(" 0 -> 0."," 0 -> 1.")})
            check(GrantMessage(grant,text)=="Mismatch","39.invalid-reply-"+Digest(text)[..8]);
        check(GrantReading(w with{Primary=edit(ticket,n=>n["PostOrderResponseValue"]=2)})==null &&
            GrantReading(w with{Args=edit(w.Args,n=>n["eventId"]="other")})==null &&
            GrantReading(w with{Parameters=edit(w.Parameters,n=>n["decision"]="purchase")})==null,"39.order");
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("wrong",n=>n["Receiver"]=3),("passive",n=>n["IsChoice"]=false),("raw-id",n=>n["PoolAllocationIndex"]=2),
            ("unknown",n=>n["DiscardScienceBoostExact"]=null),("exact",n=>n["DiscardScienceBoostExact"]=37),
            ("cost",n=>n["DiscardInfluenceCost"]=1),("city",n=>n["SettlementGuid"]=1),("territory",n=>n["TerritoryIndex"]=40),
            ("stale",n=>n["DiscardOrderValid"]=false),("boost",n=>{n["DiscardScienceBoost"]=35;n["DiscardScienceBoostExact"]=35;})})
            check(GrantReading(w with{Before=edit(w.Before,n=>change(n["CultureAndCivics"]!["ActiveOsmosisEvents"]![0]!))})==null,
                "39.offer-"+key);
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("clock",n=>n["Meta"]!["SandboxFrame"]=967),("scope",n=>n["Meta"]!["LoadId"]="x"),
            ("order",n=>n["Technology"]!["Queue"]![0]!["QueueIndex"]=3),("view",n=>n["Technology"]!["QueueSource"]="AI"),
            ("row",n=>n["Technology"]!["Queue"]![0]!["InvestedScienceExact"]=2),
            ("limit",n=>n["Technology"]!["AllTechnologies"]![1]!["CostExact"]=10),
            ("prior",n=>n["Technology"]!["AllTechnologies"]![2]!["State"]="Available"),("count",n=>n["Technology"]!["CompletedCount"]=2),
            ("stock",n=>n["Technology"]!["ResearchStockExact"]=1),("influence",n=>n["Economy"]!["InfluenceStockRaw"]=12999),
            ("cash",n=>n["Economy"]!["MoneyStockRaw"]=16001),("list",n=>n["CultureAndCivics"]!["OsmosisListComplete"]=false),
            ("retained",n=>n["CultureAndCivics"]!["ActiveOsmosisEvents"]!.AsArray().Add(JsonSerializer.SerializeToNode(sale)))})
            check(GrantReading(w with{After=edit(w.After,change)})==null,"39.change-"+key);
        SimulationWitness Native(bool after){
            int f=after?970:967;
            var card=new{Viewer=2,Settlement=736,Technology="Tech_B",Boost=36000,InfluenceCost=0,CashPrice=18000,Discard="None",Purchase="NotEnoughMoney"};
            var s=new{Seat=2,Frame=f+1,EconomicReadback=1,Balances=new{Money=16000,Influence=13000},ScienceOfferReadback=1,
                ScienceOffers=new{Viewer=2,Updated=f,VisibleChoices=after?[]:new[]{card}},
                Science=new{Updated=f,Stock=0,Rows=items.Select((v,i)=>new{Index=8+i,Definition=v.Item1,EraIndex=1,Cost=v.Item2*1000,
                    Invested=(after?v.Item4:v.Item3)*1000}).Skip(after?3:0).ToArray()}};
            return new(6,2,f,76,40,1000,Row(s),"digest",Row(new{ScienceOfferReadback=1,DetailSchema=3,EconomicReadback=1,
                Seats=new[]{new{Seat=2,Simulation=s}}}));
        }
        var x=Native(false);var y=Native(true);
        string NativeProof(SimulationWitness first,SimulationWitness last)=>ScienceTransition(w,first,last).State;
        check(OfferSchema(x.Snapshot)==1 && OfferSchema(Row(new{}))==0 &&
            OfferSchema(edit(x.Snapshot,n=>n["ScienceOfferReadback"]=3))<0 &&
            OfferSchema(edit(x.Snapshot,n=>n["Seats"]![0]!["Simulation"]!["ScienceOfferReadback"]=null))<0,"39.readback");
        check(NativeProof(x,y)=="Match" &&
            NativeProof(x with{Actual=edit(x.Actual,n=>n.AsObject().Remove("ScienceOfferReadback"))},y)=="ContextOnly","39.direct-limits");
        foreach(var (key,change,want) in new (string,Action<JsonNode>,string)[]{
            ("double",n=>{var a=n["ScienceOffers"]!["VisibleChoices"]!.AsArray();a.Add(a[0]!.DeepClone());},"Unavailable"),
            ("missing",n=>n["ScienceOffers"]=null,"Unavailable"),("scope",n=>n["ScienceOffers"]!["Viewer"]=1,"Unavailable"),
            ("stamp",n=>n["ScienceOffers"]!["Updated"]=969,"Unavailable"),
            ("boost",n=>n["ScienceOffers"]!["VisibleChoices"]![0]!["Boost"]=36001,"Mismatch"),
            ("stock",n=>n["Science"]!["Stock"]=1,"Mismatch"),("site",n=>n["Science"]!["Rows"]![3]!["Index"]=99,"Mismatch"),
            ("cash",n=>n["Balances"]!["Money"]=10000,"Mismatch"),("price",n=>n["ScienceOffers"]!["VisibleChoices"]![0]!["CashPrice"]=0,"Mismatch")})
            check(NativeProof(x with{Actual=edit(x.Actual,change)},y)==want,"39.source-"+key);
        J Idle(bool done)=>edit(View(false),r=>{
            if(done)r["CultureAndCivics"]!["ActiveOsmosisEvents"]=new JsonArray();
            r["Meta"]!["CapturedAtUtc"]=done?"2026-01-01T03:00:04Z":"2026-01-01T03:00:02Z";
            r["Meta"]!["SandboxFrame"]=done?970:967;
            r["Meta"]!["SeatObservationSequence"]=done?93:92;
            var v=r["Technology"]!;
            v["Queue"]=new JsonArray();v["QueueConstraints"]=new JsonArray();
            v["ResearchStockExact"]=done?99:63;v["CurrentResearchStock"]=done?99:63;
            foreach(var n in v["AllTechnologies"]!.AsArray())n!["IsInQueue"]=false;
        });
        var idle=w with{Before=Idle(false),After=Idle(true)};
        var detail=GrantReading(idle);
        check(detail is {Initial:63,Total:36,Remainder:99,Starting:0,Ending:0,Steps.Length:0},"146.balance");
        if(detail==null)return;
        var oldLine=header+tail.Replace("0 → 3.","0 → 0.");
        var receipt=oldLine+ResearchBreakdown(detail);
        check(GrantMessage(detail,oldLine)=="CompletionOnly" && GrantMessage(detail,receipt)=="Match" &&
            receipt.EndsWith("Queue allocations [none]. Unspent Science 63 -> 99."),"146.breakdown");
        foreach(var text in new[]{receipt.Replace(" 63"," 0"),receipt.Replace(" -> 99"," -> 36"),
            receipt.Replace("none","Tech_B"),receipt.Replace(" +36"," +99"),receipt+"\nUnspent Science 63 -> 99."})
            check(GrantMessage(detail,text)=="Mismatch","146.body-"+Digest(text)[..8]);
        foreach(var (key,change) in new (string,Action<JsonNode>)[]{
            ("read",n=>n["Meta"]!["CapturedAtUtc"]=null),("clock",n=>n["Meta"]!["CapturedAtUtc"]="2026-01-01T03:00:02Z"),
            ("time",n=>n["Meta"]!["CapturedAtUtc"]="2026-01-01T02:00:00Z"),
            ("viewer",n=>n["Technology"]!["QueueViewerEmpireIndex"]=1),("links",n=>n["Technology"]!["QueueConstraints"]=null),
            ("constraint",n=>n["Technology"]!["QueueConstraints"]=new JsonArray(3)),
            ("prior",n=>{n["Technology"]!["ResearchStockExact"]=36;n["Technology"]!["CurrentResearchStock"]=36;}),
            ("surplus",n=>{n["Technology"]!["ResearchStockExact"]=100;n["Technology"]!["CurrentResearchStock"]=100;}),
            ("stock",n=>n["Technology"]!["CurrentResearchStock"]=98),("amount",n=>n["Technology"]!["ResearchStockExact"]=98),
            ("duplicate",n=>n["Technology"]!["AllTechnologies"]![2]!["DefinitionName"]="Tech_A"),
            ("era",n=>n["Technology"]!["AllTechnologies"]![3]!["EraIndex"]=2),
            ("spent",n=>{var node=n["Technology"]!["AllTechnologies"]![0]!;node["InvestedScienceExact"]=7;node["InvestedScience"]=7;}),
            ("price",n=>{var node=n["Technology"]!["AllTechnologies"]![0]!;node["CostExact"]=8;node["Cost"]=8;}),
            ("state",n=>n["Technology"]!["AllTechnologies"]![0]!["State"]="LockedByTechnology"),
            ("position",n=>n["Technology"]!["AllTechnologies"]![0]!["IsInQueue"]=null),
            ("progress",n=>n["Technology"]!["AllTechnologies"]![0]!["InvestedScienceExact"]=null),
            ("row",n=>n["Technology"]!["AllTechnologies"]![1]!["Cost"]=null)})
            check(GrantReading(idle with{After=edit(idle.After,change)})==null,"146.reject-"+key);
        var start=x with{Actual=edit(x.Actual,n=>{n["Science"]!["Stock"]=63000;n["Science"]!["Rows"]=new JsonArray();})};
        var final=y with{Actual=edit(y.Actual,n=>{n["Science"]!["Stock"]=99000;n["Science"]!["Rows"]=new JsonArray();})};
        check(ScienceTransition(idle,start,final).State=="Match","146.direct");
        check(ScienceTransition(idle,start with{Actual=edit(start.Actual,n=>n["Science"]!["Stock"]=0)},final).State=="Mismatch","146.direct-before");
        check(ScienceTransition(idle,start,final with{Actual=edit(final.Actual,n=>n["Science"]!["Stock"]=36000)}).State=="Mismatch","146.direct-after");
        check(ScienceTransition(idle,start,final with{Actual=edit(final.Actual,n=>n["Science"]!["Rows"]=null)}).State=="Unavailable","146.direct-missing");
    }
}
