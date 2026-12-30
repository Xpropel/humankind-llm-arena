using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFoodReadings283Tests(Action<string,Action> run)
    {
        const string item="Repeatable_Food",food="Status_City_RepeatableFood",science="Status_City_RepeatableScience";
        const string primary="Native completion confirmed for Repeatable_Food in settlement 510 using Money. Native payment 125 Money."+
            " Later cityId=510 F29 | Head [0] Extension_Base_Military Flags=None Frozen=False MoneyPrice=450 MoneyAffordable=True Treasury=875.125."+
            "\nOwn cityId=510 F26 -> F29 | Treasury 1000.125 -> 875.125 Money. Other changes may be included.";
        const string detail="\nCity 510 | Bought [0] constructionId=800 | Current [0] constructionId=700 | "+
            "F26 O11 Status_City_RepeatableScience running (applied T22, 2/2 turns left) | "+
            "F29 O12 Status_City_RepeatableFood running (applied T23, 2/2 turns left) | "+
            "Food output 121.75 -> 166.75 | Food net/t -5.125 -> 39.875 | Growth stock 20.25 -> 20.25. "+
            "These readings do not establish cause or expiry.";
        EmpireCompleteHumanView View(bool after)
        {
            var v=new EmpireCompleteHumanView();
            var m=v.Meta;m.Turn=23;m.EmpireIndex=0;m.EmpireGuid=77;m.GameId="sample";m.LoadId="sample-load";
            m.BridgeVersion="0.6.20";m.IsAlive=true;m.IsReady=false;m.WorldWidth=76;m.WorldHeight=43;
            m.NumberOfMajorEmpires=4;m.WorldSeed=null;m.SandboxFrame=after?29:26;m.SeatObservationSequence=after?12:11;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            decimal money=after?875.125m:1000.125m,meal=after?166.75m:121.75m,net=after?39.875m:-5.125m;
            v.Economy=new(){FixedPointScale=1000,MoneyStockRaw=(int)(money*1000),MoneyStockExact=money,MoneyStock=(float)money,
                InfluenceStockRaw=275875,InfluenceStockExact=275.875m,InfluenceStock=(float)275.875m};
            var city=new SettlementCompleteState{SettlementGuid=510,Status="City",IsAbleToProduce=true,CityFlags="None",
                TileIndex=760,Column=0,Row=10,MainTerritoryIndex=7,AttachedTerritoryIndices=[7],Population=26,
                Yields=new(){Food=(float)meal},FoodProduced=(float)meal,GrowthNet=(float)net,GrowthStock=20.25f,
                LiveMeasures=new(){ExactYields=new(){FoodProduced=meal,Population=26},Growth=new(){Net=net,Stock=20.25m}}};
            city.ActiveStatuses.Add(new(){DefinitionName=after?food:science,State="Running",RemainingTurns=2,InitialDuration=2,
                CategoryName=after?"StatusCategory_City_RepeatableFood":"StatusCategory_City_RepeatableScience",
                TurnWhenApplied=after?23:22});
            if(!after)city.ConstructionQueue.Add(new(){QueueIndex=0,ConstructionId=800,Category="Repeatable",
                DefinitionName=item,TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1,
                FailureFlags="None",BuyoutMoneyExact=125,BuyoutMoneyCost=125,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=true,Frozen=false,FailureFlags="None"}});
            for(int i=0;i<8;i++)city.ConstructionQueue.Add(new(){QueueIndex=city.ConstructionQueue.Count,
                ConstructionId=(ulong)(700+i),Category="ExtensionDistrict",DefinitionName="Extension_Base_Military",
                TargetTileIndex=836+i,TargetColumn=i,TargetRow=11,FailureFlags="None",BuyoutMoneyExact=450,BuyoutMoneyCost=450,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=true,Frozen=false,FailureFlags="None"}});
            city.ObservedConstructionQueueLength=city.ConstructionQueue.Count;
            v.Settlements=[city];v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=760,Row=10,Column=0,TerritoryIndex=7,VisibilityState="LiveVisible"}];
            return v;
        }
        (EmpireCompleteHumanView A,EmpireCompleteHumanView B,GameActionCommandDto C,GameActionResultDto T) Create()
        {
            var a=View(false);
            var cmd=SimulationOrderToolHandler.TranslateToBridgeCommand("food283","city_buyout",
                new(){["cityId"]="510",["index"]="0",["mode"]="money"},a).Cmd ?? throw new InvalidOperationException("queue selector");
            var ticket=NativeBuyoutTicket17(a,cmd,800,item,null,"OrderBuyoutConstructionAt");
            ticket.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;
            ticket.PostOrderResponseValue=1;ticket.ObservedBuyout!.MoneyPaidExact=125;
            return (a,View(true),cmd,ticket);
        }
        run("Food283 signs the two visible readings independently of the next price",()=>{
            var (a,b,c,t)=Create();
            var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,c,t,a,b);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==primary+detail && detail.Length<=400,"food receipt");
            string text="SUCCESS: "+r.Feedback;
            var proof=ToolDeliveryProof.Capture(text,0,23,a,b,"city_buyout",action:c.ActionId)!;
            Assert(proof is {InputFrame:26,InputObservation:11,ReturnedFrame:29,ReturnedObservation:12} &&
                proof.HasFullBody(text+"\n\nnext turn notice") && !proof.HasFullBody("SUCCESS: "+primary) &&
                !proof.HasFullBody(text.Replace("39.875","39.876",StringComparison.Ordinal)),"food signature");
            var historical=ToolDeliveryProof.Capture("SUCCESS: "+primary,0,23,a,b,"city_buyout",action:c.ActionId)!;
            Assert(historical.BodyChars==("SUCCESS: "+primary).Length && historical.BodySha256!=proof.BodySha256 &&
                historical.HasFullBody("SUCCESS: "+primary),
                "old signature cannot attest to a new line");
        });
        run("Food283 missing, duplicate and ambiguous city readings leave payment verbatim",()=>{
            int i=0;
            foreach(var change in new Action<SettlementCompleteState,SettlementCompleteState>[]{
                (a,b)=>a.ActiveStatuses[0].CategoryName="Other",(a,b)=>b.ActiveStatuses[0].State="TimedOut",
                (a,b)=>a.ActiveStatuses[0].DefinitionName=food,(a,b)=>a.ActiveStatuses[0].TurnWhenApplied=21,
                (a,b)=>a.ActiveStatuses[0].State="TimedOut",(a,b)=>b.ActiveStatuses[0].CategoryName="Other",
                (a,b)=>{a.ActiveStatuses[0].DefinitionName=food;a.ActiveStatuses[0].CategoryName="StatusCategory_City_RepeatableFood";},
                (a,b)=>a.ActiveStatuses[0].RemainingTurns=1,(a,b)=>b.ActiveStatuses[0].TurnWhenApplied=22,
                (a,b)=>b.ActiveStatuses[0].RemainingTurns=0,(a,b)=>b.ActiveStatuses[0].InitialDuration=3,
                (a,b)=>a.ActiveStatuses.Add(a.ActiveStatuses[0]),(a,b)=>b.ActiveStatuses.Add(a.ActiveStatuses[0]),
                (a,b)=>a.ActiveStatuses=null!,(a,b)=>b.ActiveStatuses.Clear(),
                (a,b)=>a.FoodProduced=null,(a,b)=>b.Yields.Food=1,(a,b)=>a.GrowthNet=5.125f,
                (a,b)=>b.GrowthStock=null,(a,b)=>b.LiveMeasures.Growth.Stock=41,
                (a,b)=>b.LiveMeasures.ExactYields.Population=27,(a,b)=>a.Population=25,
                (a,b)=>b.LiveMeasures.Growth.Net=null,(a,b)=>b.LiveMeasures.ExactYields.FoodProduced=166.7501m,
                (a,b)=>{b.FoodProduced=b.Yields.Food=a.FoodProduced;b.LiveMeasures.ExactYields.FoodProduced=121.75m;},
                (a,b)=>{b.GrowthNet=a.GrowthNet;b.LiveMeasures.Growth.Net=-5.125m;},
                (a,b)=>a.ConstructionQueue[0].BuyoutMoneyExact=126,(a,b)=>a.ConstructionQueue[0].Presentation.Frozen=true,
                (a,b)=>b.ConstructionQueue[^1].ConstructionId=9999,(a,b)=>b.ConstructionQueue[^1].DefinitionName="Other",
                (a,b)=>{a.ConstructionQueue[^1].TargetColumn++;b.ConstructionQueue[^1].TargetColumn++;},
                (a,b)=>{foreach(var row in new[]{a.ConstructionQueue[^1],b.ConstructionQueue[^1]}){
                    row.Category="Repeatable";row.DefinitionName=item;row.TargetTileIndex=row.TargetColumn=row.TargetRow=-1;}}}){
                var (a,b,c,t)=Create();change(a.Settlements[0],b.Settlements[0]);
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,c,t,a,b);
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==primary,"unchanged payment "+(++i));
            }
        });
        run("Food283 identity, clock, wallet or proof conflict cannot supply a status pair",()=>{
            int i=0;
            foreach(var change in new Action<EmpireCompleteHumanView,GameActionResultDto>[]{
                (b,t)=>b.Meta.LoadId="other",(b,t)=>b.Meta.EmpireGuid++,(b,t)=>b.Meta.EmpireIndex=1,
                (b,t)=>b.Meta.Turn++,(b,t)=>b.Meta.IsReady=true,(b,t)=>b.Meta.SandboxFrame=26,
                (b,t)=>b.Meta.SeatObservationSequence=11,(b,t)=>b.Meta.CapturedAtUtc=default,
                (b,t)=>b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",
                (b,t)=>b.Economy.MoneyStockRaw++,(b,t)=>b.Economy.InfluenceStockRaw=null,
                (b,t)=>{b.Economy.MoneyStockRaw=875000;b.Economy.MoneyStockExact=875;b.Economy.MoneyStock=875;},
                (b,t)=>{b.Economy.InfluenceStockRaw=276000;b.Economy.InfluenceStockExact=276;b.Economy.InfluenceStock=276;},
                (b,t)=>t.ObservedBuyout!.SettlementGuid++,(b,t)=>t.ObservedBuyout!.ConstructionId=700,
                (b,t)=>t.ObservedBuyout!.MoneyPaidExact=450,(b,t)=>t.ObservedBuyout!.CompletionMoneyPaidExact=0,
                (b,t)=>t.ObservedBuyout!.InfluencePaidExact=0,(b,t)=>t.ObservedBuyout!.Completed=false,
                (b,t)=>t.ObservedBuyout=null!}){
                var (a,b,c,t)=Create();change(b,t);
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,c,t,a,b);
                Assert(!r.Feedback.Contains(science,StringComparison.Ordinal) &&
                    !r.Feedback.Contains("Food net/t",StringComparison.Ordinal),"unsafe pair "+(++i));
            }
        });
        run("Food283 empty history and disjoint expired food keep the original detailed line",()=>{
            foreach(bool empty in new[]{true,false}){
                var (a,b,c,t)=Create();
                var prior=a.Settlements[0].ActiveStatuses;prior.Clear();
                if(!empty)prior.Add(new(){DefinitionName=food,CategoryName="StatusCategory_City_RepeatableFood",
                    State="TimedOut",TurnWhenApplied=20,InitialDuration=2,RemainingTurns=0});
                var r=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,c,t,a,b);
                Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback==primary+
                    "\nCity 510 F26 -> F29 | Bought [0] Repeatable_Food (constructionId=800) | Current [0] constructionId=700 | "+
                    "Food output 121.75 -> 166.75 | Net growth -5.125 -> 39.875/t | Growth stock 20.25 -> 20.25. "+
                    "At F29 Status_City_RepeatableFood is running (applied T23, 2 of 2 turns left). Other events may affect these readings.",
                    "legacy food line changed");
            }
        });
    }
}
