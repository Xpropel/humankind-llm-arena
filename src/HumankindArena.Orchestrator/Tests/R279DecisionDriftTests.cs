using System;
using System.Collections.Generic;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using Editor=HumankindArena.Orchestrator.Tools.EditableQueueToolHandler;
using Sim=HumankindArena.Orchestrator.Tools.SimulationOrderToolHandler;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static int RunDecisionDrift279Controls()
    {
        int count=0;
        void Check(bool ok,string label){Assert(ok,"DecisionDrift279 "+label);count++;}
        var spec=TurnToolCatalog.AllSpecs["city_buyout"];
        static EmpireCompleteHumanView View(bool tail)
        {
            var v=Batch2BaseView(0);
            var m=v.Meta;
            m.GameId="game";m.LoadId="load";m.BridgeVersion="0.6.20";m.EmpireGuid=5;
            m.IsAlive=true;m.WorldSeed=null;m.WorldWidth=76;m.WorldHeight=43;m.Turn=60;
            m.SandboxFrame=10;m.SeatObservationSequence=7;m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddDays(1);
            v.UnavailableSections=[];
            v.Settlements=[new(){Status="City",SettlementGuid=27,IsAbleToProduce=true,
                ObservedConstructionQueueLength=tail?2:1,ConstructionQueue=[
                    new(){QueueIndex=0,DefinitionName="Fixture_Q279A",LocalizedName="Initial label",
                        TargetTileIndex=77,TargetColumn=1,TargetRow=1,ConstructionId=9007199254740993UL}]}];
            if(tail)v.Settlements[0].ConstructionQueue.Add(new(){QueueIndex=1,DefinitionName="Fixture_Q279B",
                LocalizedName="New label",TargetTileIndex=78,TargetColumn=2,TargetRow=1,ConstructionId=9007199254740994UL});
            return v;
        }
        static void Refresh(EmpireCompleteHumanView v)
        {
            var c=v.Settlements[0];var rows=c.ConstructionQueue;
            if(rows.Count==2)rows.RemoveAt(1);
            c.ObservedConstructionQueueLength=1;rows[0].LocalizedName="New label";
            v.Meta.SandboxFrame++;v.Meta.SeatObservationSequence++;
            v.Meta.CapturedAtUtc=v.Meta.CapturedAtUtc.AddMilliseconds(41);
        }
        static Dictionary<string,string> Read(string raw)=>TurnToolCatalog.ParseArgumentsToStringMap("city_buyout",raw);
        static (string? Error,GameActionCommandDto? Cmd) Now(EmpireCompleteHumanView v,Dictionary<string,string> args)=>
            Sim.TranslateToBridgeCommand("purchase","city_buyout",args,v);
        const string raw="""{"cityId":"27","available":false,"item":"  nEw LABEL  ","mode":"money"}""";
        var input=Read(raw);
        Check(input["available"]=="false" && input["item"]=="  nEw LABEL  ","raw JSON false and untrimmed item");
        foreach(bool tail in new[]{false,true}){
            var v=View(tail);var before=Editor.DecisionQueues.Capture(v);
            ToolProcessOutcome? Prior(Dictionary<string,string> args)=>before.CheckBuyout("purchase",spec,args,v);
            Check(Now(v,input).Error?.Contains(tail?"BuyoutCurrentOnly":"BuyoutItemNotInQueue")==true &&
                Prior(input)==null,"original diagnostic");
            Refresh(v);
            Check(Now(v,input).Cmd is {ActionType:"buyout_construction"} current &&
                current.Parameters["constructionId"]=="9007199254740993","label now matches head");
            var denied=Prior(input);
            Check(denied is {ErrorCode:"BuyoutRowChanged",Succeeded:false,TargetKey:"27:queue"} &&
                denied.AuditedActions.Count==0 && ReferenceEquals(denied.UpdatedView,v) &&
                denied.Feedback.Contains("did not match this item at [0]") && !denied.Feedback.Contains("New label") &&
                !denied.Feedback.Contains("900719925") && input.Count==4,"no rebind or label disclosure");
            Check(Editor.DecisionQueues.Capture(v).CheckBuyout("next",spec,input,v)==null,"new decision");
            var byId=Read(raw);byId["item"]="  fIxTuRE_Q279a  ";
            Check(Prior(byId)==null && Now(v,byId).Cmd!=null,"stable definition");
            var head=Read("""{"cityId":"27","available":false,"index":0,"mode":"money"}""");
            Check(Prior(head)==null && Now(v,head).Cmd!=null,"explicit unchanged [0]");
            var site=Read(raw);site["item"]="Fixture_Q279A";site["x"]="1";site["y"]="1";
            Check(Prior(site)==null && Now(v,site).Cmd!=null,"explicit site");
            var direct=Read(raw.Replace(":false",":true"));
            Check(direct["available"]=="true" && Prior(direct)==null &&
                ToolSessionContext.BuildTargetScopeKey(spec,direct)=="27:catalog","raw JSON true stays catalog");
            var bad=Read(raw.Replace(":false",":0"));
            Check(Prior(bad)==null && Now(v,bad).Error?.Contains("BuyoutSelection")==true,"numeric zero is invalid");
            Check(Prior(Read(raw))?.ErrorCode=="BuyoutRowChanged","repeated read cannot consume a decision");
        }
        var camp=View(false);camp.Settlements[0].Status="Camp";
        var old=Editor.DecisionQueues.Capture(camp);Refresh(camp);
        Check(old.CheckBuyout("camp",spec,input,camp)?.ErrorCode=="CannotBuyoutOutpost","camp money gate");
        var influence=Read(raw.Replace("money","influence"));
        Check(old.CheckBuyout("camp",spec,influence,camp)?.ErrorCode=="BuyoutRowChanged","camp influence label drift");
        var legacy=View(true);legacy.Meta.BridgeVersion="0.6.19";
        var untouched=Editor.DecisionQueues.Capture(legacy);Refresh(legacy);
        Check(untouched.CheckBuyout("legacy",spec,input,legacy)==null,"legacy selection");
        return count;
    }
}
