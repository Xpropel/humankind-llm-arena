using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunFoundingTransitChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView View(bool later)
        {
            var v=FieldView(3);var m=v.Meta;m.BridgeVersion=ArenaRelease.Current;m.EmpireIndex=3;
            m.GameId="g";m.LoadId="l";m.Turn=5;m.SandboxFrame=later?900:886;
            m.WorldWidth=76;m.WorldHeight=30;m.SeatObservationSequence=later?243:234;
            m.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(m.SandboxFrame);
            int tile=later?1340:1644;
            v.Settlements=[];v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=tile,Row=tile/76,Column=tile%76,VisibilityState="LiveVisible"}];
            v.Military.OwnArmies=[new(){OwnerEmpireIndex=3,ArmyGuid=696,Column=48,Row=later?17:21,TileIndex=tile,
                OwnCondition=new(){IsLockedByBattle=false,OwnRosterVerified=true,HasGoToAction=true,CanFurtherGoToAction=!later},
                IsAutoExplore=false,GoToDestinationTileIndex=later?1189:1188,MovementSpeed=4,UnitsTotalCount=1,
                Units=[new(){UnitGuid=697,MovementRatio=later?0:1,MovementRatioExact=later?0:1}]}];
            return v;
        }
        (EmpireCompleteHumanView A,EmpireCompleteHumanView B) Stopped(){
            var a=View(false);var b=View(true);
            a.Meta.WorldSeed=b.Meta.WorldSeed=null;
            var first=a.Military.OwnArmies.Single();var last=b.Military.OwnArmies.Single();
            first.IsLocked=last.IsLocked=false;first.GoToDestinationTileIndex=1189;
            last.OwnCondition.HasGoToAction=false;last.GoToDestinationTileIndex=null;last.GoToDestinationTurn=null;
            last.Units[0].MovementRatio=.25f;last.Units[0].MovementRatioExact=.25m;
            return (a,b);
        }
        run("SR37 stopped move distinguishes measured remaining MP from the end of a route",()=>{
            var (a,b)=Stopped();
            string Read()=>FoundingMovement.Stopped(a,b,696,1189);
            Assert(Read()==" Observed MP F886 4/4 -> F900 1/4. No active GoTo route.","partial "+Read());
            var first=a.Military.OwnArmies.Single();var last=b.Military.OwnArmies.Single();
            first.OwnCondition.HasGoToAction=false;first.GoToDestinationTileIndex=null;
            last.Units[0].MovementRatioExact=0;last.Units[0].MovementRatio=0;
            Assert(Read().Contains("F900 0/4. No active GoTo route."),"spent");
        });
        run("SR37 stopped move counts only complete, unique, monotone explored sets",()=>{
            for(int k=0;k<7;k++){
                var (a,b)=Stopped();a.Map.ExploredTileCount=1;b.Map.ExploredTileCount=2;
                b.Map.ExploredHexTiles.Add(new(){TileIndex=1644,Column=48,Row=21,VisibilityState="ExploredFogged"});
                var other=b.Map.ExploredHexTiles[1];
                switch(k){
                    case 1:b.Map.ExploredTileCount=3;break;
                    case 2:other.TileIndex=1645;other.Column=49;break;
                    case 3:other.VisibilityState="Unknown";break;
                    case 4:other.Row++;break;
                    case 5:b.Map.ExploredHexTiles.Add(other);b.Map.ExploredTileCount=3;break;
                    case 6:a.Map.ExploredTileCount=0;break;
                }
                var t=FoundingMovement.Stopped(a,b,696,1189);
                Assert(t.Contains("MP F886 4/4") && t.Contains("NewlyRevealedHexes=")==(k==0) &&
                    (k!=0 || t.Contains("NewlyRevealedHexes=`+1`")),"unknown explored change "+k);
            }
        });
        run("SR37 stopped move omits unsupported details on stale, diverted, hidden or conflicting observations",()=>{
            for(int i=0;i<24;i++){
                var (a,b)=Stopped();var first=a.Military.OwnArmies.Single();var last=b.Military.OwnArmies.Single();
                switch(i){
                    case 0:b.Meta.GameId="other";break;
                    case 1:b.Meta.LoadId="other";break;
                    case 2:b.Meta.SeatObservationSequence=a.Meta.SeatObservationSequence;break;
                    case 3:b.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc;break;
                    case 4:b.Meta.SandboxFrame=a.Meta.SandboxFrame;break;
                    case 5:a.Meta.EmpireIndex++;break;
                    case 6:b.Meta.WorldSeed=3;break;
                    case 7:last.OwnCondition.HasGoToAction=null;break;
                    case 8:last.OwnCondition.HasGoToAction=true;break;
                    case 9:last.OwnCondition.CanFurtherGoToAction=true;break;
                    case 10:last.GoToDestinationTileIndex=1189;break;
                    case 11:last.GoToDestinationTurn=2;break;
                    case 12:last.IsLocked=true;break;
                    case 13:first.IsAutoExplore=true;break;
                    case 14:last.OwnCondition.IsLockedByBattle=true;break;
                    case 15:last.Units[0].UnitGuid++;break;
                    case 16:last.Units[0].MovementRatioExact=null;break;
                    case 17:last.Units[0].MovementRatio=.75f;break;
                    case 18:last.MovementSpeed=-1;break;
                    case 19:last.UnitsTotalCount=2;break;
                    case 20:first.GoToDestinationTileIndex=1188;break;
                    case 21:b.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";break;
                    case 22:b.UnavailableSections.Add("Military");break;
                    case 23:last.OwnCondition.OwnRosterVerified=false;break;
                }
                Assert(FoundingMovement.Stopped(a,b,696,1189)=="","unsafe MP "+i);
            }
        });
        var c=new GameActionCommandDto{ActionId="move-settle",ActionType="goto_and_settle",
            Parameters=new(){["armyGuid"]="696",["tileIndex"]="1189",["maxTurns"]="4",["convertIntoCity"]="false"}};
        var ticket=new GameActionResultDto{ActionId=c.ActionId,ActionType=c.ActionType,OrderType="OrderGoToAndSettle",
            Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        run("SR37 pending camp routes report observed MP, a redirected target and no guaranteed arrival",()=>{
            var a=View(false);var b=View(true);var last=b.Military.OwnArmies[0];
            var (kind,message)=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,c,ticket,a,b);
            Assert(kind==OrderOutcomeKind.PendingOrUnverified && message.Contains("RouteCommittedInTransit") &&
                message.Contains("Observed F886 (48,21) MP 4/4 -> F900 (48,17) MP 0/4.") &&
                message.Contains("New target (49,15) remains active. Route continuation currently unavailable.") &&
                message.Contains("settlement remain unconfirmed") && !message.Contains("1188") && !message.Contains("Founded "),
                "Movement and foundation were conflated.");
            last.OwnCondition.CanFurtherGoToAction=null;
            Assert(FoundingMovement.Travelling(a,b,696,1189).Contains("continuation unknown"),"A missing continuation flag became false.");
            last.OwnCondition.CanFurtherGoToAction=true;last.Units[0].MovementRatioExact=.25m;last.Units[0].MovementRatio=.25f;
            Assert(FoundingMovement.Travelling(a,b,696,1189).Contains("MP 1/4") &&
                FoundingMovement.Travelling(a,b,696,1189).Contains("continuation currently available"),"Partial MP was zeroed.");
            ticket.PostOrderResponseValue=3;
            Assert(!SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,c,ticket,a,b).Feedback
                .Contains("RouteCommittedInTransit"),"Contradictory native code claimed a current route.");
            ticket.PostOrderResponseValue=1;
        });
        run("SR37 pending camp route offers two read-only checks for the bound army and coordinates",()=>{
            var a=View(false);var b=View(true);
            foreach(var v in new[]{a,b}){
                v.Meta.IsAlive=true;v.Meta.WorldSeed=null;
                var actor=v.Military.OwnArmies[0];actor.IsLocked=false;
                v.Map.ExploredHexTiles[0].VisibleArmyGuid=696;
                v.Map.ExploredHexTiles.Add(new(){TileIndex=1189,Column=49,Row=15,VisibilityState="LiveVisible"});
            }
            var accepted=new GameActionResultDto{ActionId=c.ActionId,ActionType=c.ActionType,OrderType="OrderGoToAndSettle",
                Succeeded=true,OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1,PathResultStatus="Success"};
            (OrderOutcomeKind Outcome,string Feedback) Verify()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(3,c,accepted,a,b);
            var result=Verify();
            Assert(result.Outcome==OrderOutcomeKind.PendingOrUnverified && result.Feedback.Contains("Arrival and settlement remain unconfirmed.") &&
                result.Feedback.Contains("view_panel(tab=\"military\",targetId=\"696\")") &&
                result.Feedback.Contains("Look for (49,15) in view_panel(tab=\"cities\",targetId=\"outposts\")") &&
                result.Feedback.Contains("Do not repeat found_outpost") && result.Feedback.Contains("BeingSettled") &&
                !result.Feedback.Contains("Founded "),"Tracking mistaken for settlement");
            bool Cue()=>Verify().Feedback.Contains("Check position in view_panel");
            accepted.PathResultStatus="Fail";Assert(!Cue(),"failed path");accepted.PathResultStatus="Success";
            b.Map.ExploredHexTiles[0].VisibleArmyGuid=0;Assert(!Cue(),"missing own marker");
            b.Map.ExploredHexTiles[0].VisibleArmyGuid=696;
            b.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";Assert(!Cue(),"hidden destination");
            b.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            b.Settlements.Add(new(){SettlementGuid=77,Name="Outposts",Status="City",TileIndex=93});Assert(!Cue(),"shadowed selector");
        });
        run("SR37 pending camp routes never infer invisible steps or reuse a changed roster",()=>{
            var a=View(false);
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                x=>x.Meta.Turn++,x=>x.Meta.EmpireIndex=1,x=>x.Meta.SandboxFrame=885,x=>x.Meta.SeatObservationSequence=233,
                x=>x.Meta.CapturedAtUtc=a.Meta.CapturedAtUtc,x=>x.Meta.WorldWidth++,
                x=>x.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged",x=>x.Map.HexTilesIncluded=false,
                x=>x.Map.ExploredHexTiles.Add(x.Map.ExploredHexTiles[0]),x=>x.Settlements.Add(new(){TileIndex=1189}),
                x=>x.Military.OwnArmies[0].Units[0].UnitGuid=698,x=>x.Military.OwnArmies[0].Units[0].MovementRatioExact=1,
                x=>x.Military.OwnArmies[0].OwnCondition.HasGoToAction=null,x=>x.Military.OwnArmies[0].GoToDestinationTileIndex=1188,
                x=>x.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=false,x=>x.Military.OwnArmies[0].MovementSpeed=float.NaN,
                x=>x.Military.OwnArmies[0].Row++,x=>x.Military.OwnArmies[0].UnitsTotalCount=3}){
                var b=View(true);change(b);
                Assert(FoundingMovement.Travelling(a,b,696,1189)=="","Unbound travel endpoints exposed.");
            }
        });
    }
}
