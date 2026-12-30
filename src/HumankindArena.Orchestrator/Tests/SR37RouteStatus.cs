using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37RouteStatus(Action<string,Action> run)
    {
        run("SR37-04 an adjacent route may have its first step in the following turn",()=>
        {
            var v=TacticalView(2);v.Meta.Turn=93;
            var army=new ArmyCompleteState{ArmyGuid=2707,OwnerEmpireIndex=2,TileIndex=0,Column=0,Row=0};
            v.Military.OwnArmies=[army];v.Military.VisibleForeignArmies.Clear();
            var result=new RoutePreviewResponseDto{
                ViewerEmpireIndex=2,ArmyGuid=2707,OriginTileIndex=0,Turn=93,LoadId=v.Meta.LoadId,TargetTileIndex=1,
                Succeeded=true,RequestStatus="Completed",PathResultStatus="Success",AStarResultStatus="Success",
                EffectiveOptions=new(){MaxTurns=1},TotalSteps=1,TurnsRequired=2,StepTileIndices=[1],
                Steps=[new(){TileIndex=1,Column=1,Row=0,StepIndex=0,TurnIndex=2,IsExplored=true,TransitionFlags="None"}]};
            string Render()=>LiveMapDatabase.FormatRoutePreview(v,army,1,0,result);
            string shown=Render();
            Assert(shown.Contains("No step is shown for T93") && shown.Contains("First projected step T94") &&
                shown.Contains("Projected arrival T94") && shown.Contains("exceeds maxTurns=1") &&
                shown.Contains("preview sends no order"),"Search input turned into an arrival promise.");
            result.Steps[0].TurnIndex=1;result.TurnsRequired=1;
            Assert(Render().Contains("Projected arrival T93") && !Render().Contains("exceeds"),"Current turn lost");
            result.Steps[0].TurnIndex=2;
            Assert(!Render().Contains("Projected arrival"),"Conflicting final step accepted.");
            result.TurnsRequired=2;result.AStarResultStatus="Unset";
            Assert(!Render().Contains("Projected arrival"),"Unverified turn convention accepted.");
            result.AStarResultStatus="Success";result.Turn=94;
            Assert(!Render().Contains("Projected arrival"),"Other turn supplied an ETA.");
        });
        run("SR37-04 queued motion requires a current active own route and never asserts arrival",()=>
        {
            var b=FieldView();var f=FieldView();
            f.Meta.SandboxFrame++;
            b.Meta.BridgeVersion=f.Meta.BridgeVersion=ArenaRelease.Current;
            var start=b.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
            var end=f.Military.OwnArmies.Single(a=>a.ArmyGuid==33);
            start.Column=start.Row=start.TileIndex=end.Column=end.Row=end.TileIndex=0;
            start.GoToDestinationTileIndex=null;end.GoToDestinationTileIndex=2;
            end.OwnCondition??=new();end.OwnCondition.HasGoToAction=true;
            var cmd=new GameActionCommandDto{ActionType="move_army",ActionId="travel",Parameters=new(){{"armyGuid","33"},{"tileIndex","2"}}};
            var r=new GameActionResultDto{ActionType="move_army",ActionId="travel",Succeeded=true,OrderType="OrderGoTo",
                OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
            bool Applied()=>SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,b,f).Outcome==OrderOutcomeKind.Applied;
            var result=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,b,f);
            Assert(Applied() && result.Item2.Contains("No displacement observed for this order") &&
                result.Item2.Contains("Arrival is unconfirmed") && !result.Item2.Contains("moved this turn"),
                "Pending route was presented as travel.");
            end.OwnCondition.HasGoToAction=false;Assert(!Applied(),"Inactive route was confirmed.");
            end.OwnCondition.HasGoToAction=null;Assert(!Applied(),"Unpublished route was confirmed.");
            start.OwnCondition??=new();start.OwnCondition.HasGoToAction=null;
            start.Units.ForEach(u=>{u.MovementRatio=1;u.MovementRatioExact=1;});
            end.Units.ForEach(u=>{u.MovementRatio=0;u.MovementRatioExact=0;});
            var spent=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(1,cmd,r,b,f);
            Assert(spent.Outcome==OrderOutcomeKind.Applied && spent.Item2.Contains("Movement allowance decreased") &&
                spent.Item2.Contains("continued movement are unconfirmed") && !spent.Item2.Contains("queued"),
                "A cost observation became a queue claim.");
            end.OwnCondition.HasGoToAction=false;Assert(!Applied(),"A definite inactive flag was overridden by a cost.");
            end.OwnCondition.HasGoToAction=null;start.OwnCondition.HasGoToAction=false;
            Assert(!Applied(),"A missing flag in only one reading was accepted.");
            start.OwnCondition.HasGoToAction=null;
            var prior=end.Units[0].UnitGuid;end.Units[0].UnitGuid=797979;
            Assert(!Applied(),"A replacement unit proved a cost.");
            end.Units[0].UnitGuid=prior;
            end.OwnCondition.HasGoToAction=true;start.GoToDestinationTileIndex=2;
            Assert(!Applied(),"Preexisting route confirmed without a change.");
            end.GoToDestinationTileIndex=null;end.TileIndex=end.Column=2;end.OwnCondition.HasGoToAction=false;
            Assert(Applied(),"Confirmation of an actual arrival was lost.");
        });
    }
}
