using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunR289AdjacentStepTests(Action<string,Action> run)
    {
        RunR295FogMoveMemory(run);
        const string fail="Direct adjacent step failed with native PathResultStatus=Fail (0 steps returned). No order sent.";
        const string missing="A complete player route could not be confirmed. No order sent.";
        const string hint=" Own army 641 at (1,0) on input F332. This failed step does not establish whether a detour is possible.";
        static (ToolSessionContext C,EmpireCompleteHumanView V,GameActionCommandDto Cmd,GameActionResultDto R) Sample()
        {
            var v=TacticalView(1);v.Military.ActiveBattles.Clear();
            v.Meta.BridgeVersion="0.6.20";v.Meta.EmpireGuid=7;v.Meta.IsAlive=true;v.Meta.IsReady=false;
            v.Meta.SeatObservationSequence=13;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMinutes(20);
            v.Military.OwnArmies=[new(){ArmyGuid=641,OwnerEmpireIndex=1,TileIndex=1,Column=1,Row=0,
                State="Idle",IsAutoExplore=false,IsLocked=false,MovementSpeed=4,UnitsTotalCount=1,
                OwnCondition=new(){OwnRosterVerified=true,IsLockedByBattle=false,HasGoToAction=false,CanFurtherGoToAction=false},
                Units=[new(){UnitGuid=642,HealthRatio=1,MovementRatio=0.5f}]}];
            v.Military.OwnArmyCount=v.Military.OwnArmiesTotalCount=1;
            v.Map.ExploredHexTiles[1].VisibleArmyGuid=641;
            var c=new ToolSessionContext(v.Meta.Turn,1,new(),null!,null!,null!){CurrentRoundIndex=2};
            var cmd=new GameActionCommandDto{ActionId="step",ActionType="move_army",
                Parameters=new(){["armyGuid"]="641",["tileIndex"]="0",["maxTurns"]="1"}};
            var r=new GameActionResultDto{ActionId="step",ActionType="move_army",OrderResponse="PlayerPathUnavailable",
                Succeeded=false,IsTimeout=false,OutcomeKind=OrderOutcomeKind.Failed,PathResultStatus="Fail",Message=fail};
            return (c,v,cmd,r);
        }
        run("R289 adjacent step names this input without certifying a detour",()=>{
            var (ctx,v,cmd,r)=Sample();
            var read=PlainMoveRead.Capture(ctx,v,"step",cmd)??throw new Exception("No scoped input");
            string detail=SimulationOrderToolHandler.PathFailureDetail(cmd,r,v);
            string suffix=read.Hint(ctx,v,"step",cmd,r);
            string body="ERROR [PlayerPathUnavailable] "+r.Message+detail+suffix;
            Assert(suffix==hint && body.Contains("Pathfinding to (0,0) failed before an order was posted") &&
                body.Contains("range:641:1") && body.Contains("No order sent.") && !body.Contains("retry") &&
                !body.Contains("unreachable") && !body.Contains("map_route(") && !body.Contains("withheld"),"Adjacent denial lost its scope");
            Assert(ToolDeliveryProof.Capture(body,1,v.Meta.Turn,v,v)?.HasFullBody(body)==true &&
                cmd.Parameters.Count==3 && r.Message==fail && !r.Succeeded,"Signed original refusal changed");
        });
        run("R289 adjacent step is separate from a withheld route and stale origins",()=>{
            var (ctx,v,cmd,r)=Sample();
            var read=PlainMoveRead.Capture(ctx,v,"step",cmd)??throw new Exception("No scoped input");
            string Hint()=>read.Hint(ctx,v,"step",cmd,r);
            r.Message=missing;r.PathResultStatus=null;
            Assert(Hint().StartsWith(" Optional read-only map_route(",StringComparison.Ordinal) &&
                !Hint().Contains("failed step"),"Withheld route classified as a failed adjacent step");
            r.PathResultStatus="Fail";Assert(Hint()=="","Fail with another message");
            r.Message=fail;r.PathResultStatus=null;Assert(Hint()=="","Text alone supplied a verdict");
            r.PathResultStatus="Fail";r.IsTimeout=true;Assert(Hint()=="","Timeout");r.IsTimeout=false;
            r.PostOrderResponse="Valid";Assert(Hint()=="","Posted");r.PostOrderResponse=null;
            r.PostOrderResponseValue=1;Assert(Hint()=="","Native response");r.PostOrderResponseValue=null;
            r.OrderType="OrderGoTo";Assert(Hint()=="","Constructed order");r.OrderType="";
            r.OrderResponse="Invalid";Assert(Hint()=="","Different refusal");r.OrderResponse="PlayerPathUnavailable";
            r.OutcomeKind=OrderOutcomeKind.PendingOrUnverified;Assert(Hint()=="","Pending");
            r.OutcomeKind=OrderOutcomeKind.Failed;
            r.ValidationFrame=332;Assert(Hint()=="","Validation took place");r.ValidationFrame=null;
            r.ActionId="other";Assert(Hint()=="","Wrong order");r.ActionId="step";
            ctx.CurrentRoundIndex++;Assert(Hint()=="","Later round");ctx.CurrentRoundIndex--;
            ctx.ReplyOnlyGuidance=true;Assert(Hint()=="","Reply only");ctx.ReplyOnlyGuidance=false;
            ctx.NeedsFreshViewBeforeNextMutation=true;Assert(Hint()=="","Needs refresh");ctx.NeedsFreshViewBeforeNextMutation=false;
            v.Meta.SeatObservationSequence++;Assert(Hint()=="","Later read");v.Meta.SeatObservationSequence--;
            v.Meta.LoadId="second";Assert(Hint()=="","Reload");v.Meta.LoadId="current";
            var own=v.Military.OwnArmies[0];
            own.TileIndex=2;own.Column=2;v.Map.ExploredHexTiles[1].VisibleArmyGuid=0;v.Map.ExploredHexTiles[2].VisibleArmyGuid=641;
            Assert(Hint()=="","Changed origin on reused input");
            own.TileIndex=1;own.Column=1;v.Map.ExploredHexTiles[1].VisibleArmyGuid=641;v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Military.OwnArmies[0].Units[0].UnitGuid=643;Assert(Hint()=="","Changed member");
            v.Military.OwnArmies[0].Units[0].UnitGuid=642;
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";Assert(Hint()=="","Changed sight");
            v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
            Assert(Hint()==hint,"Restored baseline");
        });
        run("R289 adjacent step cannot borrow another selection or expand a hidden read",()=>{
            var (ctx,v,cmd,r)=Sample();
            string Hint()=>PlainMoveRead.Capture(ctx,v,"step",cmd)?.Hint(ctx,v,"step",cmd,r)??"";
            cmd.Parameters.Add("acceptDirectTransition","true");Assert(Hint()=="","Changed options");
            cmd.Parameters.Remove("acceptDirectTransition");
            cmd.Parameters["maxTurns"]="2";Assert(Hint()=="","Wrong horizon");cmd.Parameters["maxTurns"]="1";
            var a=v.Military.OwnArmies[0];
            a.TileIndex=2;a.Column=2;v.Map.ExploredHexTiles[1].VisibleArmyGuid=0;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=641;
            Assert(Hint()=="","Nonadjacent denial");
            a.TileIndex=1;a.Column=1;v.Map.ExploredHexTiles[1].VisibleArmyGuid=641;
            v.Map.ExploredHexTiles[2].VisibleArmyGuid=0;
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=87;Assert(Hint()=="","Occupied target");
            v.Map.ExploredHexTiles[0].VisibleArmyGuid=0;
            v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=87,OwnerEmpireIndex=2,TileIndex=0});
            Assert(Hint()=="","Foreign contact despite absent marker");v.Military.VisibleForeignArmies.Clear();
            a.OwnCondition.HasGoToAction=true;Assert(Hint()=="","Active route");a.OwnCondition.HasGoToAction=false;
            a.ViewerBattleSlot=0;Assert(Hint()=="","Battle slot");a.ViewerBattleSlot=null;
            a.IsRetreating=true;Assert(Hint()=="","Retreat");a.IsRetreating=false;
            a.OwnCondition.OwnRosterVerified=false;Assert(Hint()=="","Unverified roster");a.OwnCondition.OwnRosterVerified=true;
            v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]);Assert(Hint()=="","Duplicate destination");
            v.Map.ExploredHexTiles.RemoveAt(v.Map.ExploredHexTiles.Count-1);
            v.Meta.EmpireIndex=2;Assert(Hint()=="","Wrong viewer");v.Meta.EmpireIndex=1;
            v.Meta.BridgeVersion="0.6.19";Assert(Hint()=="","Legacy version");
        });
    }
}
