using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunArmyPathTimeTests(Action<string,Action> run)
    {
        run("SR37 path timing never compares an active path value with the calendar turn",()=>{
            var a=new ArmyCompleteState{ArmyGuid=1149,OwnerEmpireIndex=1,Column=29,Row=31,TileIndex=2385,MovementSpeed=4,
                Units=[new(){UnitGuid=1148,MovementRatio=1,MovementRatioExact=1}],
                GoToDestinationTileIndex=2305,OwnCondition=new(){HasGoToAction=true}};
            int PollCount(int clock){
                int stable=0;var mp=EnginePanelInspector.RemainingMovement(a);
                for(int i=1;i<=6;++i)
                    if(!SimulationOrderToolHandler.ShouldContinueMoveArmySettlePoll(a,2305,clock,2385,mp,i,ref stable,true))return stable;
                return -1;
            }
            foreach(int t in new[]{1,2,12,147})foreach(int? val in new int?[]{null,-1,0,1,2,12,148,int.MaxValue}){
                a.GoToDestinationTurn=val;
                Assert(PollCount(t)==5,"matching active path");
            }
            a.GoToDestinationTurn=1;a.OwnCondition.HasGoToAction=false;
            Assert(PollCount(12)==2,"stale endpoint");
            a.OwnCondition.HasGoToAction=true;a.GoToDestinationTileIndex=2000;
            Assert(PollCount(12)==2,"different order");
            a.IsLocked=true;Assert(PollCount(12)==0,"locked");
            a.IsLocked=false;a.TileIndex=2305;Assert(PollCount(12)==0,"arrived");
        });
        run("SR37 path timing labels only the viewer's own active and in-bounds destinations",()=>{
            var v=FieldView(1);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;
            var a=new ArmyCompleteState{ArmyGuid=1149,OwnerEmpireIndex=1,Column=29,Row=31,TileIndex=2385,
                GoToDestinationTileIndex=2305,GoToDestinationTurn=1,OwnCondition=new(){HasGoToAction=true}};
            v.Military.OwnArmies=[a];
            string Text()=>EnginePanelInspector.ArmyPathTime(v,a);
            Assert(Text().Contains("[DestinationTurn=1] (raw path estimate. Verify arrival by position.)"),"label");
            foreach(int? cell in new int?[]{null,-1,2385,3268}){
                a.GoToDestinationTileIndex=cell;
                Assert(Text()=="","wrong target");
            }
            a.GoToDestinationTileIndex=2305;a.OwnCondition.HasGoToAction=false;Assert(Text()=="","inactive");
            a.OwnCondition.HasGoToAction=true;
            foreach(int? clock in new int?[]{null,-1,int.MaxValue}){
                a.GoToDestinationTurn=clock;Assert(Text()=="","missing time");
            }
            a.GoToDestinationTurn=1;a.OwnerEmpireIndex=2;Assert(Text()=="","foreign");
            a.OwnerEmpireIndex=1;v.Military.OwnArmies.Add(a);Assert(Text()=="","ambiguous");
        });
    }
}