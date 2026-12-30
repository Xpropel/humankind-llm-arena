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
    // Pass false only in the unpatched control copy. No provider, bridge or runtime orders.
    public static int RunCombinedSelection281Controls(bool patched)
    {
        int count=0;
        void Check(bool ok,string name){Assert(ok,"CombinedSelection281 "+name);count++;}
        var spec=TurnToolCatalog.AllSpecs["city_buyout"];
        static EmpireCompleteHumanView View()
        {
            var v=Batch2BaseView(0);
            var m=v.Meta;
            m.GameId="synthetic";m.LoadId="load";m.BridgeVersion="0.6.20";m.EmpireGuid=17;
            m.IsAlive=true;m.WorldSeed=null;m.WorldWidth=76;m.WorldHeight=43;
            m.SandboxFrame=20;m.Turn=12;m.SeatObservationSequence=9;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddHours(1);
            v.UnavailableSections=[];
            v.Economy.MoneyStock=180;v.Economy.MoneyStockExact=180m;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=180000;
            static QueuedConstructionDto Row(int n)=>new(){
                QueueIndex=n,ConstructionId=9007199254740993UL+(ulong)n,Category="ExtensionDistrict",
                DefinitionName=n==0?"Fixture_Q279A":"Fixture_Q279B",FailureFlags="None",
                LocalizedName=n==0?"Initial label":"New label",
                TargetTileIndex=2590+n,TargetColumn=6+n,TargetRow=34,
                BuyoutMoneyExact=64m,BuyoutMoneyCost=64f,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=true,Frozen=false,
                    FailureFlags="None",InitialPopulationAffordable=true}
            };
            v.Settlements=[new(){Status="City",Name="Sample",SettlementGuid=1025,MainTerritoryIndex=5,
                IsAbleToProduce=true,ObservedConstructionQueueLength=2,ConstructionQueue=[Row(0),Row(1)]}];
            return v;
        }
        static void After(EmpireCompleteHumanView v)
        {
            var c=v.Settlements.Single();
            c.ConstructionQueue.RemoveAt(1);c.ObservedConstructionQueueLength=1;
            c.ConstructionQueue[0].LocalizedName="New label";
            v.Meta.SandboxFrame++;v.Meta.SeatObservationSequence++;v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddSeconds(1);
        }
        static Dictionary<string,string> Read(string raw)=>TurnToolCatalog.ParseArgumentsToStringMap("city_buyout",raw);
        static (string? Error,GameActionCommandDto? Cmd) Now(EmpireCompleteHumanView v,Dictionary<string,string> args)=>
            Sim.TranslateToBridgeCommand("buy","city_buyout",args,v);
        ToolProcessOutcome? Guard(Editor.DecisionQueues d,EmpireCompleteHumanView v,Dictionary<string,string> args)=>
            d.CheckBuyout("buy",spec,args,v);
        const string indexed="""{"cityId":"1025","available":false,"mode":"money","item":"  nEw LABEL  ","index":0}""";
        const string located="""{"cityId":"1025","mode":"money","item":"  nEw LABEL  ","x":6,"y":34}""";
        const string combined="""{"cityId":"1025","mode":"money","item":"  nEw LABEL  ","index":0,"x":6,"y":34}""";
        foreach(var raw in new[]{indexed,located,combined})
        {
            var calls=new List<LlmToolCall>{
                new(){Id="remove",Name="city_queue",ArgumentsJson="""{"cityId":"1025","op":"remove","index":1}"""},
                new(){Id="buy",Name="city_buyout",ArgumentsJson=raw}};
            Check(EmpireTurnToolSession.ValidateOfferedCalls(calls,new[]{"city_queue","city_buyout"},out _,out _)==null &&
                EmpireTurnToolSession.PartitionNonTerminalCallsIntoExecutionGroups(calls) is {Count:2} groups &&
                groups.All(g=>!g.IsParallelReadOnlyBatch && g.Calls.Count==1) &&
                groups[0].Calls[0].Id=="remove" && groups[1].Calls[0].Id=="buy","offered serial pair");
            var v=View();var d=Editor.DecisionQueues.Capture(v);var input=Read(raw);
            var first=Editor.MakeQueuePlan(v,"remove",new(){["op"]="remove",["cityId"]="1025",["index"]="1"},false);
            Check(d.Matches(first) && first.Orders.Single().ActionType=="remove_construction","prior edit matches");
            Check(Guard(d,v,input)==null && Now(v,input).Error?.Contains(
                raw==indexed?"BuyoutIndexMismatch":"BuyoutItemNotInQueue")==true,"original contradiction stays rejected");
            After(v);
            Check(Now(v,input).Cmd is {ActionType:"buyout_construction"} cmd &&
                cmd.Parameters["constructionId"]=="9007199254740993" && cmd.Parameters["constructionIndex"]=="0" &&
                cmd.Parameters["currency"]=="Money" && cmd.Parameters["settlementGuid"]=="1025" &&
                !cmd.Parameters.ContainsKey("item") && Sim.ValidateAgainstLiveState(cmd,v)==null,"live-only purchase would pass");
            var stop=Guard(d,v,input);
            Check(patched ? stop is {Succeeded:false,ErrorCode:"BuyoutRowChanged",TargetKey:"1025:queue"} &&
                stop.AuditedActions.Count==0 && ReferenceEquals(stop.UpdatedView,v) &&
                stop.Feedback.Contains("did not match this item at [0]") && stop.Feedback.Contains("No order sent") &&
                !stop.Feedback.Contains("label",StringComparison.OrdinalIgnoreCase) && !stop.Feedback.Contains("900719925")
                : stop==null,"newly matching item at a previously contradictory position");
            Check((Guard(d,v,Read(raw))?.ErrorCode=="BuyoutRowChanged")==patched,"frozen copy survives a second check");
            Check(Guard(Editor.DecisionQueues.Capture(v),v,input)==null,"fresh choice is eligible");
            var key=Read(raw);key["item"]="  fiXTURE_q279a  ";
            Check(Guard(d,v,key)==null && Now(v,key).Cmd!=null,"stable definition");
            var duplicate=View();duplicate.Settlements[0].ConstructionQueue[0].LocalizedName="New label";
            var original=Editor.DecisionQueues.Capture(duplicate);
            Check(Guard(original,duplicate,input)==null && Now(duplicate,input).Cmd!=null,"original explicit disambiguation");
            After(duplicate);
            Check(Guard(original,duplicate,input)==null && Now(duplicate,input).Cmd!=null,"explicit disambiguation after edit");
            var legacy=View();legacy.Meta.BridgeVersion="0.6.19";
            var old=Editor.DecisionQueues.Capture(legacy);After(legacy);
            Check(Guard(old,legacy,input)==null,"older bridge unchanged");
        }
        var current=View();var before=Editor.DecisionQueues.Capture(current);After(current);
        var justIndex=Read(indexed);justIndex.Remove("item");
        Check(Guard(before,current,justIndex)==null && Now(current,justIndex).Cmd!=null,"index only");
        var direct=Read(located);direct["available"]="true";
        Check(Guard(before,current,direct)==null && Now(current,direct).Cmd?.ActionType!="buyout_construction","catalog stays separate");
        foreach(var bad in new[]{"mode","half","index","site","extra"})
        {
            var input=Read(combined);
            switch(bad){
                case "mode": input["mode"]="unknown"; break;
                case "half": input.Remove("y"); break;
                case "index": input["index"]="1"; break;
                case "site": input["x"]="7"; break;
                case "extra": input["unrelated"]="0"; break;
            }
            Check(Guard(before,current,input)==null && Now(current,input).Cmd==null,"keep live rejection "+bad);
        }
        return count;
    }
}
