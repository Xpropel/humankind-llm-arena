using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunScienceReceipt282Tests(Action<string,Action> run)
    {
        const string item="Repeatable_Science",status="Status_City_RepeatableScience";
        const string baseText="Native completion confirmed for Repeatable_Science in settlement 1204 using Money. Native payment 45 Money."+
            " Later cityId=1204 F272 | Head [0] Extension_Base_Military Flags=None Frozen=False MoneyPrice=700 MoneyAffordable=False Treasury=55.0."+
            "\nOwn cityId=1204 F269 -> F272 | Treasury 100 -> 55 Money. Other changes may be included.";
        const string detail="\nCity 1204 F269 -> F272 | Bought [0] Repeatable_Science (constructionId=1231) | Current [0] constructionId=969 | "+
            "City science/t 906 -> 1026.8 | Status_City_RepeatableScience running at F272 (2/2 turns left, applied T67). "+
            "Rates alone do not confirm research progress.";
        EmpireCompleteHumanView View(bool last)
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;m.Turn=67;m.EmpireIndex=1;m.EmpireGuid=88;m.GameId="demo";m.LoadId="current";
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;m.NumberOfMajorEmpires=4;m.WorldWidth=76;m.WorldHeight=43;m.WorldSeed=null;
            m.SandboxFrame=last?272:269;m.SeatObservationSequence=last?81:80;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            int cash=last?55:100;decimal rate=last?1026.8m:906;
            v.Economy=new(){FixedPointScale=1000,MoneyStockRaw=cash*1000,MoneyStock=cash,MoneyStockExact=cash,
                InfluenceStockRaw=70000,InfluenceStock=70,InfluenceStockExact=70};
            var c=new SettlementCompleteState{SettlementGuid=1204,Status="City",IsAbleToProduce=true,CityFlags="None",
                TileIndex=760,Column=0,Row=10,MainTerritoryIndex=7,AttachedTerritoryIndices=[7],Population=20,
                Yields=new(){Science=(float)rate},LiveMeasures=new(){ExactYields=new(){Science=rate,Population=20},
                    ScienceNetAfterAffinityBonuses=(float)rate,ScienceNetAfterAffinityBonusesExact=rate}};
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=760,Row=10,Column=0,TerritoryIndex=7,VisibilityState="LiveVisible"}];
            v.Settlements=[c];
            if(last)c.ActiveStatuses.Add(new(){DefinitionName=status,CategoryName="StatusCategory_City_RepeatableScience",
                State="Running",TurnWhenApplied=67,InitialDuration=2,RemainingTurns=2});
            else c.ConstructionQueue.Add(new(){QueueIndex=0,ConstructionId=1231,DefinitionName=item,Category="Repeatable",
                TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,FailureFlags="None",BuyoutMoneyExact=45,BuyoutMoneyCost=45,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=true,Frozen=false,FailureFlags="None"}});
            for(int i=0;i<20;i++)c.ConstructionQueue.Add(new(){QueueIndex=c.ConstructionQueue.Count,
                ConstructionId=(ulong)(969+i),Category="ExtensionDistrict",DefinitionName="Extension_Base_Military",
                TargetTileIndex=836+i,TargetColumn=i,TargetRow=11,FailureFlags="None",BuyoutMoneyExact=700,BuyoutMoneyCost=700,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=false,Frozen=false,FailureFlags="None"}});
            c.ObservedConstructionQueueLength=c.ConstructionQueue.Count;
            return v;
        }
        (EmpireCompleteHumanView A,EmpireCompleteHumanView B,GameActionCommandDto Cmd,GameActionResultDto Ticket) Create()
        {
            var a=View(false);
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("science","city_buyout",
                new(){["cityId"]="1204",["index"]="0",["mode"]="money"},a).Cmd
                ?? throw new InvalidOperationException("queue selector");
            var ticket=NativeBuyoutTicket17(a,cmd,1231,item,null,"OrderBuyoutConstructionAt");
            ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
            ticket.PostOrderResponseValue=1;ticket.ObservedBuyout!.MoneyPaidExact=45;
            return (a,View(true),cmd,ticket);
        }

        run("Science282 signed receipt distinguishes payment, the next quote and the city rate",()=>{
            var (a,b,cmd,t)=Create();
            var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,a,b);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==baseText+detail,"receipt "+r.Outcome+" | base "+(r.Feedback==baseText)+" | length "+r.Feedback.Length);
            string text="SUCCESS: "+r.Feedback;
            var proof=ToolDeliveryProof.Capture(text,1,67,a,b,"city_buyout",action:cmd.ActionId)!;
            Assert(proof is {InputFrame:269,ReturnedFrame:272,InputObservation:80,ReturnedObservation:81} &&
                proof.HasFullBody(text+"\n\nseparate notice") && !proof.HasFullBody("SUCCESS: "+baseText) &&
                !proof.HasFullBody(text.Replace("1026.8","1026.9",StringComparison.Ordinal)),"lost or altered reading");
        });

        run("Science282 unsupported status or measurements keep the exact original success",()=>{
            int i=0;
            foreach(var edit in new Action<SettlementCompleteState,SettlementCompleteState>[]{
                (a,b)=>a.ActiveStatuses.Add(b.ActiveStatuses[0]),(a,b)=>b.ActiveStatuses.Clear(),
                (a,b)=>b.ActiveStatuses.Add(b.ActiveStatuses[0]),(a,b)=>b.ActiveStatuses[0].TurnWhenApplied--,
                (a,b)=>b.ActiveStatuses[0].State="TimedOut",(a,b)=>b.ActiveStatuses[0].RemainingTurns=1,
                (a,b)=>b.ActiveStatuses[0].CategoryName="Other",(a,b)=>b.ActiveStatuses[0].DefinitionName="Status_City_RepeatableFood",
                (a,b)=>a.Yields.Science=0,(a,b)=>b.LiveMeasures.ExactYields.Science=null,
                (a,b)=>b.LiveMeasures.ScienceNetAfterAffinityBonusesExact=null,(a,b)=>a.LiveMeasures.ScienceNetAfterAffinityBonuses=905,
                (a,b)=>{b.Yields.Science=1027;b.LiveMeasures.ExactYields.Science=1027;},
                (a,b)=>a.ConstructionQueue[0].BuyoutMoneyExact=44,(a,b)=>a.ConstructionQueue[0].Presentation.Frozen=true,
                (a,b)=>b.ConstructionQueue[^1].ConstructionId=444,(a,b)=>b.ConstructionQueue[^1].TargetTileIndex++,
                (a,b)=>b.ConstructionQueue[^1].DefinitionName="Extension_Other",(a,b)=>a.ObservedConstructionQueueLength=null,
                (a,b)=>{foreach(var q in new[]{a.ConstructionQueue[^1],b.ConstructionQueue[^1]}){
                    q.DefinitionName=item;q.Category="Repeatable";q.TargetColumn=q.TargetRow=q.TargetTileIndex=-1;}}}){
                var (a,b,cmd,t)=Create();edit(a.Settlements[0],b.Settlements[0]);
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,a,b);
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==baseText,"preserve payment "+(++i));
            }
        });

        run("Science282 equal invalid coordinates on a surviving row cannot support the rate notice",()=>{
            var (a,b,cmd,t)=Create();
            var old=a.Settlements.Single().ConstructionQueue[1];
            var current=b.Settlements.Single().ConstructionQueue[0];
            Assert(old.ConstructionId==current.ConstructionId && old.TargetTileIndex==current.TargetTileIndex,
                "The surviving row must be the same construction.");
            old.TargetColumn++;current.TargetColumn++;
            var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,a,b);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==baseText,
                "An inconsistent tile must keep the original payment receipt and omit the optional rate notice.");
        });

        run("Science282 foreign, stale or unbound orders cannot supply a science status",()=>{
            int i=0;
            foreach(var edit in new Action<EmpireCompleteHumanView,GameActionResultDto>[]{
                (b,t)=>b.Meta.LoadId="other",(b,t)=>b.Meta.EmpireIndex=2,(b,t)=>b.Meta.EmpireGuid++,
                (b,t)=>b.Meta.IsReady=null,(b,t)=>b.Meta.IsReady=true,
                (b,t)=>b.Meta.Turn++,(b,t)=>b.Meta.SandboxFrame=269,(b,t)=>b.Meta.SeatObservationSequence=80,
                (b,t)=>b.Meta.CapturedAtUtc=default,(b,t)=>b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                (b,t)=>b.Economy.MoneyStockRaw++,(b,t)=>b.Economy.InfluenceStockRaw=null,
                (b,t)=>t.ObservedBuyout!.MoneyPaidExact=46,(b,t)=>t.ObservedBuyout!.ConstructionId=969,
                (b,t)=>t.ObservedBuyout!.Completed=false,(b,t)=>t.ObservedBuyout=null!}){
                var (a,b,cmd,t)=Create();edit(b,t);
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,t,a,b);
                Assert(!r.Feedback.Contains(status,StringComparison.Ordinal) &&
                    !r.Feedback.Contains("City science/t",StringComparison.Ordinal),"unbound observation "+(++i));
            }
        });
    }
}
