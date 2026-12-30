using System;
using System.Collections.Generic;
using System.Linq;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    // Fictional rows only. The view is deliberately mutated in place between capture and selection.
    public static int RunQueuedName279Controls()
    {
        int count=0;
        void Check(bool ok,string name){Assert(ok,"QueuedName279 "+name);count++;}
        const string item="Extension_Base_Military";
        const ulong first=9007199254740993UL;
        var spec=TurnToolCatalog.AllSpecs["city_buyout"];
        EmpireCompleteHumanView View()
        {
            var v=Batch2BaseView(0);
            var m=v.Meta;
            m.GameId="synthetic";m.LoadId="new";m.BridgeVersion="0.6.20";m.EmpireGuid=17;
            m.IsAlive=true;m.WorldSeed=null;m.WorldWidth=76;m.WorldHeight=43;
            m.SandboxFrame=20;m.Turn=12;m.SeatObservationSequence=9;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(1);
            v.UnavailableSections=[];
            v.Economy.MoneyStock=180;v.Economy.MoneyStockExact=180m;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=180000;
            QueuedConstructionDto Row(int n)=>new(){
                QueueIndex=n,ConstructionId=first+(ulong)n,Category="ExtensionDistrict",
                DefinitionName=item,LocalizedName="Sample yard",FailureFlags="None",
                TargetTileIndex=2590+n,TargetColumn=6+n,TargetRow=34,
                BuyoutMoneyExact=64m,BuyoutMoneyCost=64f,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=true,Frozen=false,
                    FailureFlags="None",InitialPopulationAffordable=true}
            };
            v.Settlements=[new(){Status="City",Name="Sample",SettlementGuid=1025,MainTerritoryIndex=5,
                IsAbleToProduce=true,ObservedConstructionQueueLength=2,ConstructionQueue=[Row(0),Row(1)]}];
            return v;
        }
        static void Shrink(EmpireCompleteHumanView v)
        {
            var city=v.Settlements.Single();
            city.ConstructionQueue.RemoveAt(1);city.ObservedConstructionQueueLength=1;
            v.Meta.SandboxFrame++;v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
        }
        static Dictionary<string,string> ByName(string query)=>new(){
            ["cityId"]="1025",["mode"]="money",["item"]=query};
        static Dictionary<string,string> ByIndex()=>new(){["cityId"]="1025",["mode"]="money",["index"]="0"};
        static (string? Error,GameActionCommandDto? Cmd) Translate(EmpireCompleteHumanView v,Dictionary<string,string> input)=>
            Sim.TranslateToBridgeCommand("purchase","city_buyout",input,v);
        ToolProcessOutcome? Guard(Editor.DecisionQueues d,EmpireCompleteHumanView v,Dictionary<string,string> input)=>
            d.CheckBuyout("purchase",spec,input,v);
        static bool Selects(EmpireCompleteHumanView v,Dictionary<string,string> input,string id)=>
            Translate(v,input).Cmd is {ActionType:"buyout_construction"} cmd &&
            cmd.Parameters["constructionIndex"]=="0" && cmd.Parameters["constructionId"]==id;

        var calls=new List<LlmToolCall>{
            new(){Id="remove",Name="city_queue",ArgumentsJson="""{"cityId":"1025","op":"remove","index":1}"""},
            new(){Id="purchase",Name="city_buyout",ArgumentsJson="""{"cityId":"1025","mode":"money","item":"Extension_Base_Military"}"""}
        };
        Check(EmpireTurnToolSession.ValidateOfferedCalls(calls,new[]{"city_queue","city_buyout"},out _,out _)==null,
            "two valid tool envelopes");
        var groups=EmpireTurnToolSession.PartitionNonTerminalCallsIntoExecutionGroups(calls);
        Check(groups.Count==2 && groups.All(g=>!g.IsParallelReadOnlyBatch && g.Calls.Count==1) &&
            groups[0].Calls[0].Id=="remove" && groups[1].Calls[0].Id=="purchase","serial dispatch");
        var v=View();var decision=Editor.DecisionQueues.Capture(v);
        var plan=Editor.MakeQueuePlan(v,"remove",new(){["op"]="remove",["cityId"]="1025",["index"]="1"},false);
        Check(decision.Matches(plan) && plan.Orders.Single().ActionType=="remove_construction","removal permitted");
        var args=ByName(item);
        Check(Guard(decision,v,args)==null && Translate(v,args).Error?.Contains("AmbiguousBuyoutItem")==true,
            "unchanged ambiguity keeps existing diagnostic");
        Shrink(v);
        Check(Selects(v,args,"9007199254740993") && Sim.ValidateAgainstLiveState(Translate(v,args).Cmd!,v)==null,
            "current view alone would allow the money purchase");
        var stopped=Guard(decision,v,args);
        Check(stopped is {Succeeded:false,ErrorCode:"BuyoutRowChanged",TargetKey:"1025:queue"} &&
            stopped.AuditedActions.Count==0 && ReferenceEquals(stopped.UpdatedView,v) &&
            stopped.Feedback.Contains("multiple rows") && stopped.Feedback.Contains("No order sent for this purchase.") &&
            stopped.Feedback.Contains("1025:queue") && !stopped.Feedback.Contains("900719925474") &&
            !stopped.Feedback.Contains(item),"ambiguity survives disappearance without leaking labels");
        Check(args.Count==3 && !args.ContainsKey("constructionId") && !args.ContainsKey("index") &&
            v.Settlements[0].ConstructionQueue.Single().ConstructionId==first && v.Economy.MoneyStockExact==180m,
            "no implicit selection or mutation");
        Check(Guard(Editor.DecisionQueues.Capture(v),v,args)==null,"new decision can choose the remaining name");
        foreach(var mode in new[]{"money","influence","pop"}){
            var input=ByName("  extension_base_military  ");input["mode"]=mode;input["available"]="false";
            Check(Guard(decision,v,input)?.ErrorCode=="BuyoutRowChanged","folded name "+mode);
        }
        var indexed=ByIndex();
        Check(Guard(decision,v,indexed)==null && Selects(v,indexed,"9007199254740993"),"stable explicit head");
        indexed["item"]=item;
        Check(Guard(decision,v,indexed)==null && Selects(v,indexed,"9007199254740993"),"head and label");
        var located=ByName(item);located["x"]="6";located["y"]="34";
        Check(Guard(decision,v,located)==null && Selects(v,located,"9007199254740993"),"explicit head site");
        located["x"]="7";
        Check(Guard(decision,v,located)==null && Translate(v,located).Error?.Contains("BuyoutItemNotInQueue")==true,
            "removed exact site cannot fall back to the head");
        located.Remove("y");
        Check(Guard(decision,v,located)==null && Translate(v,located).Cmd==null,"one coordinate remains invalid");
        var direct=ByName(item);direct["available"]="true";
        Check(Guard(decision,v,direct)==null && Translate(v,direct).Cmd?.ActionType!="buyout_construction",
            "catalog never redirected to queue");
        var invalid=ByName(item);invalid["mode"]="invalid";
        Check(Guard(decision,v,invalid)==null && Translate(v,invalid).Cmd==null,"keep bad-mode rejection");
        var single=View();single.Settlements[0].ConstructionQueue[1].DefinitionName="FixtureOther";
        var original=Editor.DecisionQueues.Capture(single);
        Shrink(single);
        Check(Guard(original,single,ByName(item))==null,"unrelated tail edit");
        Check(Guard(original,single,ByName("sample yard"))?.ErrorCode=="BuyoutRowChanged","original localized aliases");
        var mutated=View();
        foreach(var row in mutated.Settlements[0].ConstructionQueue)row.DefinitionName="FixtureSyntheticDistrict279";
        var originalNames=Editor.DecisionQueues.Capture(mutated);
        mutated.Settlements[0].ConstructionQueue[1].LocalizedName="Other yard";
        Check(Guard(originalNames,mutated,ByName("Sample yard"))?.ErrorCode=="BuyoutRowChanged",
            "label copy survives mutation of an existing DTO");
        var moved=View();var old=Editor.DecisionQueues.Capture(moved);
        var q=moved.Settlements[0].ConstructionQueue;
        (q[0],q[1])=(q[1],q[0]);q[0].QueueIndex=0;q[1].QueueIndex=1;moved.Meta.SandboxFrame++;
        Check(Selects(moved,ByIndex(),"9007199254740994") && Guard(old,moved,ByIndex())?.ErrorCode=="BuyoutRowChanged",
            "new head in same response stays blocked");
        Check(Guard(Editor.DecisionQueues.Capture(moved),moved,ByIndex())==null,"new response can explicitly choose [0]");
        var oldVersion=View();oldVersion.Meta.BridgeVersion="0.6.19";
        var legacy=Editor.DecisionQueues.Capture(oldVersion);Shrink(oldVersion);
        Check(Guard(legacy,oldVersion,ByName(item))==null,"older bridge unchanged");
        return count;
    }
}
