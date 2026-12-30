using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunForestTileTests(Action<string,Action> run)
    {
        static EmpireCompleteHumanView Position()
        {
            var v=TacticalView();
            v.Meta.IsAlive=true;
            v.Meta.EmpireGuid=25400;
            v.Map.ExploredHexTiles.Single(h=>h.TileIndex==2).TerrainType="TerrainType_Forest";
            v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1).VisibleArmyGuid=25401;
            v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch;
            v.Meta.SeatObservationSequence=19;
            v.Map.ExploredHexTiles.Single(h=>h.TileIndex==2).VisibilityState="LiveVisible";
            v.Military.OwnArmies.Add(new(){OwnerEmpireIndex=1,ArmyGuid=25401,TileIndex=1,Column=1,Row=0,State="Idle",
                IsLocked=false,IsAutoExplore=false,IsRetreating=false,UnitsTotalCount=1,
                OwnCondition=new(){HasGoToAction=false,CanFurtherGoToAction=false,IsLockedByBattle=false,OwnRosterVerified=true},Units={new(){UnitGuid=25402}}});
            return v;
        }
        static GameActionCommandDto Cut(string tile,string stop)=>new(){ActionId="forest",ActionType="cut_forest",
            Parameters=new(){{"armyGuid","25401"},{"tileIndex",tile},{"stop",stop}}};
        static string? Check(EmpireCompleteHumanView v,GameActionCommandDto c)=>
            SimulationOrderToolHandler.ValidateAgainstLiveState(c,v);
        run("Forest start cannot silently move an army to another visible tile",()=>{
            var v=Position();var c=Cut("2","false");var text=Check(v,c);
            Assert(text!=null && text.StartsWith("ERROR [InvalidParameters] No order sent.") &&
                text.Contains("at (1,0)") && text.Contains("move_cut_forest") && text.Contains("maxTurns") &&
                text.Contains("Omit stop") && text.Contains("map_route") && text.Contains("x=2, y=0"),text??"missing guidance");
            Assert(c.ActionType=="cut_forest" && c.Parameters["tileIndex"]=="2" && c.Parameters["stop"]=="false" &&
                c.Parameters.Count==3 && v.Military.OwnArmies.Single(a=>a.ArmyGuid==25401).TileIndex==1,"forest order was rewritten");
        });
        run("Forest stop and current tile preserve the live order contract",()=>{
            var v=Position();var text=Check(v,Cut("2","true"));
            Assert(text!=null && text.Contains("stop=true") && !text.Contains("move_cut_forest") &&
                !text.Contains("map_route"),"a stop must never invite movement");
            Assert(Check(v,Cut("1","true"))==null && Check(v,Cut("1","false"))==null,"current tile rejected");
            var remote=Cut("2","false");
            remote.ActionType="goto_and_cut_forest";
            remote.Parameters.Remove("stop");remote.Parameters["maxTurns"]="1";
            Assert(Check(v,remote)==null,"explicit path was blocked by the current-tile guard");
        });
        run("Forest guidance stays local with missing vision, movement, or unit identity",()=>{
            Action<EmpireCompleteHumanView>[] edits={
                v=>v.Map.ExploredHexTiles.Single(h=>h.TileIndex==2).VisibilityState="Explored",
                v=>v.Map.HexTilesIncluded=false,
                v=>v.Military.OwnArmies.Last().IsLocked=true,
                v=>v.Military.OwnArmies.Last().IsAutoExplore=true,
                v=>v.Military.OwnArmies.Last().State="Moving",
                v=>v.Military.OwnArmies.Last().OwnCondition!.CanFurtherGoToAction=true,
                v=>v.Military.OwnArmies.Last().OwnCondition!.CanFurtherGoToAction=null,
                v=>v.Military.OwnArmies.Last().OwnCondition!.CutForest=new(),
                v=>v.Map.ExploredHexTiles.Single(h=>h.TileIndex==2).TerrainType="Plain",
                v=>v.Map.ExploredHexTiles.Add(new(){Column=2,Row=0,TileIndex=7}),
                v=>v.Military.OwnArmies.Last().ViewerBattleSlot=0,
                v=>v.Military.OwnArmies.Last().UnitsTotalCount=2,
                v=>v.Military.OwnArmies.Last().OvertimeRemainingTurns=1,
                v=>v.Map.ExploredHexTiles.Single(h=>h.TileIndex==1).VisibleArmyGuid=0,
                v=>v.Map.ExploredHexTiles.Single(h=>h.TileIndex==2).VisibleArmyGuid=25403,
                v=>v.Military.VisibleForeignArmies.Add(new(){ArmyGuid=25403,TileIndex=2,OwnerEmpireIndex=2}),
                v=>v.Military.OwnArmies.Add(new(){ArmyGuid=25403,TileIndex=3,OwnerEmpireIndex=1,Units={new(){UnitGuid=25402}}}),
                v=>v.Military.OwnArmies.Last().IsRetreating=true,
                v=>v.Military.OwnArmies.Last().OwnCondition!.HasGoToAction=true,
                v=>v.Military.OwnArmies.Last().OwnCondition!.IsLockedByBattle=true,
                v=>v.Military.OwnArmies.Last().OwnCondition!.OwnRosterVerified=null,
                v=>v.Military.OwnArmies.Last().GoToDestinationTileIndex=2,
                v=>v.Military.OwnArmies.Last().ActiveOvertimeAction="CutForest",
                v=>v.Military.OwnArmies.Last().OwnerEmpireIndex=3,
                v=>v.Military.OwnArmies.Add(v.Military.OwnArmies.Last()),
                v=>v.Meta.WorldSeed=1, v=>v.Meta.SeatObservationSequence=null,
                v=>v.Military.OwnArmies.Last().Column=9
            };
            foreach(var edit in edits){
                var v=Position();edit(v);var text=Check(v,Cut("2","false"))??"";
                Assert(!text.Contains("map_route") && !text.Contains("move_cut_forest"),"unsafe movement hint");
            }
        });
    }
}
