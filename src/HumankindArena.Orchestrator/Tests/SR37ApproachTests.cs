using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37ApproachTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Field(bool after)
        {
            var v=TacticalView(0);v.Meta.Turn=94;v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
            v.Meta.SandboxFrame=after?530:525;v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=[new(){ArmyGuid=2768,OwnerEmpireIndex=0,Column=after?1:0,Row=0,TileIndex=after?1:0,
                GoToDestinationTileIndex=after?2:null,OwnCondition=new(){HasGoToAction=after,IsLockedByBattle=false}}];
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=2707;
            v.Military.VisibleForeignArmies=[new(){ArmyGuid=2707,OwnerEmpireIndex=2,Column=2,Row=0,TileIndex=2}];
            return v;
        }
        static (OrderOutcomeKind Outcome,string Feedback) Read(EmpireCompleteHumanView b,EmpireCompleteHumanView a,string? status=null,bool byId=false)
        {
            var cmd=new GameActionCommandDto{ ActionId="move",ActionType="goto_and_create_battle",
                Parameters=new(){["attackerArmyGuid"]="2768",["targetGuid"]="2707",["tileIndex"]="2",["maxTurns"]="3"} };
            var ticket=new GameActionResultDto{ActionId="move",OrderType="OrderGoToAndCreateBattle",
                OrderResponse="Valid",PostOrderResponse="Valid",Succeeded=true,SubmittedTargetKind="Army",SubmittedTargetTile=2,
                EngagementReceipt="12121212121212121212121212121212"};
            if (byId)cmd.Parameters.Remove("tileIndex");
            ticket.PathResultStatus=status;
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,ticket,b,a);
        }
        run("SR37-12 ID-only attack needs one live contact and one player map tile at dispatch",()=>
        {
            var after=Field(true);
            after.Military.VisibleForeignArmies.Clear();
            after.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            var confirmed=Read(Field(false),after,"Success",true);
            Assert(confirmed.Outcome==OrderOutcomeKind.Applied && confirmed.Feedback.Contains("F525 (0,0) -> F530 (1,0)") &&
                !confirmed.Feedback.Contains("2707"),confirmed.Feedback);
            foreach(var change in new Action<EmpireCompleteHumanView>[] {
                v=>v.Military.VisibleForeignArmies.Add(v.Military.VisibleForeignArmies.Single()),
                v=>v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=2707,OwnerEmpireIndex=3,Column=0,Row=1,TileIndex=3}),
                v=>v.Military.OwnArmies.Add(new(){ArmyGuid=2707,OwnerEmpireIndex=0}),
                v=>v.Military.VisibleForeignArmies[0].IsInvisible=true,
                v=>v.Military.VisibleForeignArmies[0].OwnerEmpireIndex=-1,
                v=>v.Military.VisibleForeignArmies[0].Column=1,
                v=>v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[2]),
                v=>v.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",
                v=>v.Map.ExploredHexTiles[2].VisibleArmyGuid=2708})
            {
                var before=Field(false);change(before);
                var rejected=Read(before,after,"Success",true);
                Assert(rejected.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                    !rejected.Feedback.Contains("Approach queued") && !rejected.Feedback.Contains("2707"),rejected.Feedback);
            }
        });
        run("SR37-12 approach receipt rejects a contradictory path result while allowing an undisclosed one",()=>
        {
            foreach(var status in new string?[]{null,"","Success","Fail","TimedOut","Success "})
            {
                var r=Read(Field(false),Field(true),status,true);
                bool accepted=string.IsNullOrEmpty(status) || status=="Success";
                Assert(r.Outcome==(accepted?OrderOutcomeKind.Applied:OrderOutcomeKind.PendingOrUnverified) &&
                    r.Feedback.Contains("Approach queued")==accepted && !r.Feedback.Contains("PathResultStatus="),r.Feedback);
            }
        });
        run("SR37-12 approach before combat distinguishes observed position, submitted destination and a later battle",()=>
        {
            var b=Field(false);var f=Field(true);
            f.Military.VisibleForeignArmies.Clear();f.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            var r=Read(b,f);
            Assert(r.Outcome==OrderOutcomeKind.Applied && r.Feedback.Contains("Approach queued for army 2768. Combat has not been verified.") &&
                r.Feedback.Contains("F525 (0,0) -> F530 (1,0)") && r.Feedback.Contains("ordered destination (2,0)") &&
                !r.Feedback.Contains("2707") && !r.Feedback.Contains("battleId="),r.Feedback);
            f.Military.OwnArmies[0].Row=9;
            Assert(!Read(b,f).Feedback.Contains("ordered destination"),"Inconsistent source position");
        });
        run("SR37-12 contradictory action flags, conflicting engagements and reused targets withhold an approach claim",()=>
        {
            var b=Field(false);
            foreach(var mutate in new Action<EmpireCompleteHumanView>[]{
                f=>f.Military.OwnArmies[0].OwnCondition.HasGoToAction=false,
                f=>f.Military.OwnArmies[0].OwnCondition.IsLockedByBattle=true,
                f=>f.Military.OwnArmies[0].GoToDestinationTileIndex=1,
                f=>f.Military.ActiveBattles.Add(new(){OwnEngagementReceipt="12121212121212121212121212121212"}),
                f=>f.Meta.LoadId="cross"})
            {
                var f=Field(true);mutate(f);var r=Read(b,f);
                Assert(r.Outcome==OrderOutcomeKind.PendingOrUnverified && !r.Feedback.Contains("Approach queued"),r.Feedback);
            }
            b.Military.OwnArmies[0].GoToDestinationTileIndex=2;
            Assert(Read(b,Field(true)).Outcome==OrderOutcomeKind.PendingOrUnverified,"Stale destination.");
        });
        static (OrderOutcomeKind Outcome,string Feedback) Repeated(
            Action<EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionResultDto>? edit=null)
        {
            var b=Field(false);var f=Field(true);
            foreach(var v in new[]{b,f})
            {
                v.Meta.EmpireGuid=44;v.Meta.IsReady=false;v.Meta.BridgeVersion="0.6.20";
                v.Meta.SeatObservationSequence=v==b?4:5;
                v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(v==b?60:61);
                v.Military.OwnArmiesTotalCount=v.Military.OwnArmyCount=1;
                var a=v.Military.OwnArmies.Single();
                a.State="Idle";a.IsAutoExplore=false;a.IsLocked=false;a.MovementSpeed=4;
                a.OwnCondition.HasGoToAction=true;a.OwnCondition.OwnRosterVerified=true;
                a.GoToDestinationTileIndex=2;a.UnitsTotalCount=1;
                a.Units=[new(){UnitGuid=771,MovementRatio=0.5f,MovementRatioExact=0.5m}];
                v.Map.ExploredHexTiles[a.TileIndex].VisibleArmyGuid=a.ArmyGuid;
            }
            var cmd=new GameActionCommandDto{ActionId="again",ActionType="goto_and_create_battle",
                Parameters=new(){["attackerArmyGuid"]="2768",["targetGuid"]="2707",["maxTurns"]="2"}};
            var t=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,
                OrderType="OrderGoToAndCreateBattle",Succeeded=true,OrderResponse="Valid",
                PostOrderResponse="Valid",PostOrderResponseValue=1,SubmittedTargetKind="Army",SubmittedTargetTile=2};
            edit?.Invoke(b,f,t);
            return SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0,cmd,t,b,f);
        }
        RunApproachConflict286(run,Repeated);
        const string oldRoute="Army 2768: GoTo was active for the submitted tile at F525 and F530.";
        run("SR37-283 previous active tile is no proof of a new approach, pursuit, combat or arrival",()=>
        {
            var current=Repeated();
            Assert(current.Outcome==OrderOutcomeKind.PendingOrUnverified &&
                current.Feedback.StartsWith(oldRoute,StringComparison.Ordinal) &&
                current.Feedback.Contains("Current army MP") && current.Feedback.Contains("Do not resend to check.") &&
                !current.Feedback.Contains("Approach queued") && !current.Feedback.Contains("2707"),current.Feedback);
            var lost=Repeated((_,f,_)=>{
                f.Military.VisibleForeignArmies.Clear();
                f.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
                f.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged";
            });
            var moved=Repeated((_,f,_)=>{
                var contact=f.Military.VisibleForeignArmies.Single();contact.Column=contact.TileIndex=0;
                f.Map.ExploredHexTiles[2].VisibleArmyGuid=0;f.Map.ExploredHexTiles[0].VisibleArmyGuid=contact.ArmyGuid;
            });
            Assert(current==lost && current==moved,"A later contact change leaked into the own route notice.");
            var stationary=Repeated((_,f,_)=>{
                var a=f.Military.OwnArmies[0];a.Column=a.TileIndex=0;
                f.Map.ExploredHexTiles[1].VisibleArmyGuid=0;f.Map.ExploredHexTiles[0].VisibleArmyGuid=a.ArmyGuid;
            });
            Assert(stationary==current,"Two observations do not prove progress or motion.");
        });
        run("SR37-283 require two complete own readings and the same accepted attack",()=>
        {
            foreach(var edit in new Action<EmpireCompleteHumanView,EmpireCompleteHumanView,GameActionResultDto>[]{
                (b,_,_)=>b.Military.OwnArmies[0].OwnCondition.HasGoToAction=false,
                (_,f,_)=>f.Military.OwnArmies[0].OwnCondition.HasGoToAction=null,
                (_,f,_)=>f.Military.OwnArmies[0].GoToDestinationTileIndex=0,
                (_,f,_)=>f.Military.OwnArmies[0].IsLocked=true,
                (_,f,_)=>f.Military.OwnArmies[0].IsAutoExplore=true,
                (_,f,_)=>f.Military.OwnArmies[0].IsRetreating=true,
                (_,f,_)=>f.Military.OwnArmies[0].OwnCondition.OwnRosterVerified=null,
                (_,f,_)=>f.Military.OwnArmies[0].Units[0].UnitGuid=772,
                (_,f,_)=>f.Military.OwnArmies[0].UnitsTotalCount=2,
                (_,f,_)=>f.Military.OwnArmies.Add(f.Military.OwnArmies[0]),
                (b,_,_)=>b.Military.VisibleForeignArmies.Add(b.Military.VisibleForeignArmies[0]),
                (b,_,_)=>b.Map.ExploredHexTiles[2].VisibilityState="ExploredFogged",
                (_,f,_)=>f.Map.ExploredHexTiles[1].VisibleArmyGuid=0,
                (_,f,_)=>f.Military.OwnArmyCount=2,
                (_,f,_)=>f.Meta.EmpireIndex=1,
                (_,f,_)=>f.Meta.LoadId="new",
                (b,f,_)=>f.Meta.CapturedAtUtc=b.Meta.CapturedAtUtc,
                (b,f,_)=>f.Meta.SeatObservationSequence=b.Meta.SeatObservationSequence,
                (_,_,t)=>t.ActionId="other",
                (_,_,t)=>t.SubmittedTargetTile=3,
                (_,_,t)=>t.PathResultStatus="Fail",
                (_,_,t)=>t.EngineFailureFlags=["Blocked"],
                (_,_,t)=>t.PostOrderResponseValue=null,
                (_,_,t)=>t.PostOrderResponse="Rejected",
                (_,_,t)=>t.IsTimeout=true,
                (_,_,t)=>t.Succeeded=false})
            {
                var r=Repeated(edit);
                Assert(r.Outcome!=OrderOutcomeKind.Applied && !r.Feedback.Contains(oldRoute),r.Feedback);
            }
        });
        run("SR37-283 preserve new approach and verified engagement precedence",()=>
        {
            var route=Repeated((b,_,_)=>{
                var a=b.Military.OwnArmies.Single();a.OwnCondition.HasGoToAction=false;a.GoToDestinationTileIndex=null;
            });
            Assert(route.Outcome==OrderOutcomeKind.Applied &&
                route.Feedback.StartsWith("Approach queued for army 2768. Combat has not been verified.",StringComparison.Ordinal) &&
                route.Feedback.EndsWith("Route active. Check the next battle alert before issuing another attack.",StringComparison.Ordinal),
                route.Feedback);
            var fight=Repeated((_,f,_)=>{
                var b=TacticalView(0).Military.ActiveBattles.Single();
                b.AttackerMainArmyGuid=2768;b.DefenderMainArmyGuid=2707;b.DefenderEmpireIndex=2;
                f.Military.ActiveBattles.Add(b);
            });
            Assert(fight.Outcome==OrderOutcomeKind.Applied && fight.Feedback.StartsWith("Engagement verified",StringComparison.Ordinal)
                && !fight.Feedback.Contains(oldRoute),fight.Feedback);
        });
    }
}
