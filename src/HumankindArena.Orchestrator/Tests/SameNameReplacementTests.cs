using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSameNameReplacementTests(Action<string,Action> run)
    {
        const string item="Extension_Base_PublicOrder",old="Extension_Base_Industry";
        const string note="\nPaid for constructionId=81. The new head has the same name. Its quote is for constructionId=82.";
        const string key="Paid for constructionId=";
        static EmpireCompleteHumanView View(bool last)
        {
            var v=FieldView(0);var m=v.Meta;
            v.UnavailableSections.Clear();m.GameId="demo";m.LoadId="same";m.BridgeVersion="0.6.20";m.WorldSeed=null;
            m.WorldWidth=10;m.WorldHeight=5;m.NumberOfMajorEmpires=4;m.IsAlive=true;m.EmpireGuid=71;
            m.EmpireIndex=0;m.Turn=9;m.SandboxFrame=last?7:4;m.SeatObservationSequence=last?11:10;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(last?5:2);
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=last?80000:100000;
            v.Economy.MoneyStockExact=last?80:100;v.Economy.MoneyStock=last?80:100;
            var def=last?item:old;
            v.Map.HexTilesIncluded=true;
            // Only the purchased tile is visible. The successor is read from
            // our own queue and confers no sight of the second location.
            v.Map.ExploredHexTiles=[new(){Column=2,Row=1,TileIndex=12,VisibleDistrictGuid=67,
                DistrictName=def,TerritoryIndex=3,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=3,OwnerEmpireIndex=0,SettlementGuid=17,SettlementCenterTileIndex=11}];
            v.Settlements=[new(){SettlementGuid=17,Status="City",TileIndex=11,Column=1,Row=1,IsAbleToProduce=true,
                Districts=[new(){TileIndex=12,Column=2,Row=1,DistrictType="Extension",DistrictGuid=67,DefinitionName=def,
                    InactiveFlags="None",ExtractResource=false}],ObservedConstructionQueueLength=last?2:3,
                ConstructionQueue=[
                    new(){ConstructionId=82,QueueIndex=last?0:1,Category="ExtensionDistrict",DefinitionName=item,
                        TargetTileIndex=13,TargetColumn=3,TargetRow=1,FailureFlags="None",BuyoutMoneyExact=90,BuyoutMoneyCost=90,
                        Presentation=new(){Frozen=false,MoneyAllowed=true,MoneyAffordable=!last,FailureFlags="None"}},
                    new(){ConstructionId=83,QueueIndex=last?1:2,Category="SettlementImprovement",DefinitionName="Infrastructure_X",
                        TargetTileIndex=-1,TargetColumn=-1,TargetRow=-1}]}];
            if(!last)v.Settlements[0].ConstructionQueue.Insert(0,new(){QueueIndex=0,ConstructionId=81,DefinitionName=item,
                TargetTileIndex=12,TargetColumn=2,TargetRow=1,Category="ExtensionDistrict",BuyoutMoneyExact=20,BuyoutMoneyCost=20,
                FailureFlags="None",Presentation=new(){Frozen=false,MoneyAllowed=true,MoneyAffordable=true,FailureFlags="None"}});
            return v;
        }
        static (GameActionCommandDto Cmd,GameActionResultDto Result,EmpireCompleteHumanView A,EmpireCompleteHumanView B) Case()
        {
            var cmd=new GameActionCommandDto{ActionId="replace",ActionType="buyout_construction",
                Parameters=new(){["constructionIndex"]="0",["constructionId"]="81",["settlementGuid"]="17",["currency"]="Money"}};
            const string order="OrderBuyoutConstructionAt";
            var p=new OwnBuyoutCompletionDto{OrderType=order,ActionId=cmd.ActionId,GameId="demo",LoadId="same",Turn=9,
                ViewerEmpireIndex=0,SettlementGuid=17,ConstructionId=81,TileIndex=12,DefinitionName=item,
                Completed=true,HasBeenBoughtOut=true,OrderCurrencyType="Money",HasBeenBuyWith="Money",MoneyPaidExact=20,FailureFlags="None"};
            var result=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,OrderType=order,
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,ObservedBuyout=p};
            return (cmd,result,View(false),View(true));
        }

        RunBuyerFaithTests(run,Case);
        run("Queue replacement distinguishes the paid ID, the current quote and the signed tool reply",()=>{
            var (cmd,ticket,a,b)=Case();
            var (kind,body)=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
            Assert(kind==OrderOutcomeKind.Applied && body.Contains("Native payment 20 Money.",StringComparison.Ordinal) &&
                body.Contains("MoneyPrice=90 MoneyAffordable=False",StringComparison.Ordinal) &&
                body.Contains("District (2,1) now "+item+" | Treasury 100 -> 80 Money. Other changes may be included."+note,StringComparison.Ordinal) &&
                body.Split(key).Length==2 && note.Length+36<=132 && !body.Contains("(3,1)",StringComparison.Ordinal),"paid vs separate quote");
            var alt=View(false);
            alt.Map.ExploredHexTiles[0].DistrictName=alt.Settlements[0].Districts[0].DefinitionName="Extension_Other";
            var unchanged=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,alt,b);
            Assert(unchanged.Outcome==kind && unchanged.Feedback==body.Replace(note,"",StringComparison.Ordinal),
                "non-target original position and treasury bytes");
            ticket.OutcomeKind=kind;ticket.VerificationMessage=body;
            var call=new LlmToolCall{Name="city_buyout",Id=cmd.ActionId,ArgumentsJson="{\"cityId\":\"17\",\"index\":0,\"mode\":\"money\"}"};
            string reply="SUCCESS: "+body;
            var raw=new ToolProcessOutcome(true,reply,[(cmd,ticket)],b);
            var decorated=raw.PrependReadAlert("- Current observations\n  - Separate alert")
                .AppendTurnAlert("- **Updated this turn** Money=80");
            ToolDeliveryProof Stamp(ToolProcessOutcome outcome)=>
                ToolDeliveryProof.Capture(outcome.Feedback,0,9,a,b,call.Name,call.ArgumentsJson,action:call.Id)!
                    .WithFramedOrder(call,outcome,a,0,9,outcome.Feedback);
            var signed=Stamp(decorated);
            Assert(signed.OrderText is {Leading:not null,Trailing:not null} parts && parts.Reply==ReadAlertBoundary.From(reply) &&
                signed.HasFullBody(decorated.Feedback) && !signed.HasFullBody(decorated.Feedback.Replace(note,"")) &&
                Stamp(raw).OrderText==null,"preserve framed and plain shapes");
            ticket.VerificationMessage=unchanged.Feedback;
            Assert(Stamp(decorated).OrderText==null,"a former message cannot authenticate the new hint");
            var affordable=View(true);
            var fresh=affordable.Settlements[0].ConstructionQueue[0];
            fresh.BuyoutMoneyCost=60;fresh.BuyoutMoneyExact=60;fresh.Presentation.MoneyAffordable=true;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,affordable).Feedback.Contains(note,StringComparison.Ordinal),
                "a second affordable quote is still a separate entry");
        });
        run("Same-name queue evidence follows verified IDs across base district types",()=>{
            foreach(var row in new[]{
                ("Extension_Base_Food","Extension_Base_Industry",true),
                ("Extension_Base_Industry","Extension_Base_Food",true),
                ("Extension_Base_PublicOrder","Extension_Base_Food",true),
                ("Extension_Base_Industry","Extension_Base_Industry",false),
                ("Extension_Base_","Extension_Base_Food",false),
                ("Extension_Base_Food","Extension_Base_",false),
                ("Extension_Other","Extension_Base_Industry",false),
                ("Extension_Base_Food","Extension_Base_Industry ",false),
                ("Extension_Base_Food","Extension_Base_Industry_X",false)})
            {
                var (cmd,ticket,a,b)=Case();
                a.Map.ExploredHexTiles[0].DistrictName=a.Settlements[0].Districts[0].DefinitionName=row.Item1;
                b.Map.ExploredHexTiles[0].DistrictName=b.Settlements[0].Districts[0].DefinitionName=row.Item2;
                ticket.ObservedBuyout!.DefinitionName=row.Item2;
                a.Settlements[0].ConstructionQueue[0].DefinitionName=row.Item2;
                a.Settlements[0].ConstructionQueue[1].DefinitionName=row.Item2;
                b.Settlements[0].ConstructionQueue[0].DefinitionName=row.Item2;
                var read=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                Assert(read.Feedback.Contains(note,StringComparison.Ordinal)==row.Item3 &&
                    (!row.Item3 || read.Outcome==OrderOutcomeKind.Applied),"bad family binding");
            }
        });
        run("No same-name IDs from stale, ambiguous or mismatched purchase evidence",()=>{
            for(int i=0;i<38;i++){
                var (cmd,ticket,a,b)=Case();
                var city=a.Settlements[0];var end=b.Settlements[0];
                var q=city.ConstructionQueue[0];var next=end.ConstructionQueue[0];
                var initial=a.Map.ExploredHexTiles[0];var result=b.Map.ExploredHexTiles[0];
                switch(i){
                    case 0: a.Meta.WorldSeed=1;break;
                    case 1: b.Meta.EmpireGuid++;break;
                    case 2: b.Meta.LoadId="new";break;
                    case 3: b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 4: b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 5: b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 6: a.UnavailableSections.Add("Map");break;
                    case 7: initial.VisibilityState="ExploredFogged";break;
                    case 8: result.VisibilityState="Detected";break;
                    case 9: initial.VisibleDistrictGuid=null;break;
                    case 10: a.Map.ExploredHexTiles.Add(initial);break;
                    case 11: b.Map.ExploredTerritories[0].OwnerEmpireIndex=2;break;
                    case 12: a.Map.ExploredTerritories[0].SettlementGuid=22;break;
                    case 13: city.Districts[0].DistrictGuid++;break;
                    case 14: city.Districts[0].ExtractResource=null;break;
                    case 15: end.Districts[0].InactiveFlags="Inactive";break;
                    case 16: end.Districts[0].ExtractResource=true;break;
                    case 17: b.Settlements.Add(new(){SettlementGuid=23,Districts=[new(){DistrictGuid=67,TileIndex=19}]});break;
                    case 18: city.ConstructionQueue[1].ConstructionId=81;break;
                    case 19: end.ConstructionQueue[1].ConstructionId=82;break;
                    case 20: next.TargetColumn=4;break;
                    case 21: next.TargetTileIndex=city.ConstructionQueue[1].TargetTileIndex=12;
                             next.TargetColumn=city.ConstructionQueue[1].TargetColumn=2;break;
                    case 22: next.DefinitionName=city.ConstructionQueue[1].DefinitionName="Extension_Other";break;
                    case 23: next.Category="EmpireWideConstructionParticipation";break;
                    case 24: end.ConstructionQueue[1].DefinitionName="Infrastructure_Y";break;
                    case 25: end.ObservedConstructionQueueLength=null;break;
                    case 26: ticket.PostOrderResponseValue=null;break;
                    case 27: ticket.ObservedBuyout.MoneyPaidExact=21;break;
                    case 28: ticket.ObservedBuyout.ActionId="other";break;
                    case 29: ticket.ObservedBuyout.ConstructionId=82;break;
                    case 30: ticket.IsTimeout=true;break;
                    case 31: ticket.EngineFailureFlags=["bad"];break;
                    case 32: next.Presentation.Frozen=true;break;
                    case 33: next.Presentation.MoneyAffordable=true;break;
                    case 34: q.BuyoutMoneyCost=19;break;
                    case 35: b.Economy.MoneyStockRaw=79000;break;
                    case 36: cmd.Parameters["constructionIndex"]="1";break;
                    case 37: a.Meta.BridgeVersion=b.Meta.BridgeVersion="0.6.19";break;
                }
                var read=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,a,b);
                Assert(!read.Feedback.Contains(key,StringComparison.Ordinal),"unexpected ID hint "+i);
                if(i==7 || i==33 || i==35)
                    Assert(read.Outcome==OrderOutcomeKind.Applied && read.Feedback.Contains("Native payment 20 Money.",StringComparison.Ordinal),
                        "suppressing the hint must not reject a previously accepted payment");
            }
        });
    }
}
