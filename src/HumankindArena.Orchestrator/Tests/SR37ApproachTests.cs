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
    }
}
