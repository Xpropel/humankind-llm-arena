using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37PathDenials(Action<string,Action> run)
    {
        RunR289AdjacentStepTests(run);
        static EmpireCompleteHumanView Current()
        {
            var v=TacticalView(1);v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
            var b=v.Military.ActiveBattles.Single();b.ViewerTurn.VisibleReinforcementEdges=[1];b.ViewerTurn.OwnContenderVerified=true;
            v.Military.OwnArmies=[new(){ArmyGuid=3699,OwnerEmpireIndex=1,TileIndex=0,Column=0,Row=0,
                ViewerBattleSlot=-1,UnitsTotalCount=1,Units=[new(){UnitGuid=44,HealthRatio=1,MovementRatio=1}]}];
            return v;
        }
        static string Click(EmpireCompleteHumanView v,string? status=null,string key="move",string tile="1")=>
            SimulationOrderToolHandler.PathFailureDetail(new GameActionCommandDto{ActionId=key,ActionType="move_army",
                Parameters=new(){["armyGuid"]="3699",["maxTurns"]="5",["tileIndex"]=tile}},
                new GameActionResultDto{ActionId="move",ActionType="move_army",OrderType="",Succeeded=false,
                    Message="A complete player route could not be confirmed. No order sent.",IsTimeout=false,
                    OutcomeKind=OrderOutcomeKind.Failed,OrderResponse="PlayerPathUnavailable",PathResultStatus=status},v);
        static string Preview(EmpireCompleteHumanView v)=>LiveMapDatabase.FormatRoutePreview(v,v.Military.OwnArmies[0],1,0,
            new(){Succeeded=false,TerrainOnly=true,ViewerEmpireIndex=1,ArmyGuid=3699,OriginTileIndex=0,
                TargetTileIndex=1,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,TotalSteps=0,
                UnexploredBoundaryTileIndex=-1,Steps=[],StepTileIndices=[]});
        run("SR37 missing route endpoint is an input coverage observation, never a terrain diagnosis",()=>{
            var v=Current();v.Meta.SeatObservationSequence=1;
            string Detail()=>Click(v,tile:"5");
            string line=Detail();
            Assert(line.Contains("Own army 3699 at (0,0) on input F332.") &&
                line.Contains("Requested (5,0) is absent from this input's explored cells.") &&
                line.Contains("No terrain or occupancy is confirmed there.") && line.Contains("range:3699:5") &&
                !line.Contains("blocked") && !line.Contains("Plain"),line);
            Assert(!Click(v,tile:"120").Contains("absent") && !Click(v,"Fail",tile:"5").Contains("absent") &&
                !Click(v,key:"another",tile:"5").Contains("absent"),"unscoped result");
            v.Map.DetectedTileCount=2;
            Assert(Detail().Contains("absent"),"overlapping detection mask");
            v.Map.DetectedTileCount=4;
            Assert(!Detail().Contains("absent"),"impossible detection count");
            v.Map.DetectedTileCount=0;
            v.Map.ExploredTileCount++;
            Assert(!Detail().Contains("absent"),"partial list");
            v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]);
            Assert(!Detail().Contains("absent"),"duplicate cells");
            v.Map.ExploredHexTiles[^1]=new(){Column=5,Row=0,TileIndex=5,VisibilityState="ExploredFogged"};
            Assert(Detail().Contains("OutsideLiveSight") && !Detail().Contains("absent"),"fog and absence");
            v.Map.ExploredHexTiles[^1].VisibilityState="LiveVisible";v.Map.VisibleTileCount++;
            Assert(!Detail().Contains("absent"),"later discovery");
            v.Map.ExploredHexTiles[^1].TileIndex=6;v.Map.ExploredHexTiles[^1].Column=6;
            v.Meta.SeatObservationSequence=null;
            Assert(!Detail().Contains("absent"),"no observation sequence");
        });
        run("SR37-12 route denial and route preview keep edge visibility distinct from a blocking verdict",()=>
        {
            var v=Current();
            foreach(var s in new[]{Click(v),Click(v,"Fail"),Preview(v)})
                Assert(s.Contains("listed reinforcement perimeter edge of battleId=99") &&
                    s.Contains("Admission is checked separately") && !s.Contains("treats arena tiles as blocked") &&
                    !s.Contains("same blocked edge"),s);
            var u=Click(v);
            Assert(u.Contains("Own army 3699 at (0,0) on input F332") && u.Contains("maxTurns=5") &&
                u.Contains("exact cause unconfirmed") && !u.Contains("0-step Fail"),u);
            v.Military.ActiveBattles.Add(v.Military.ActiveBattles[0]);
            Assert(!Click(v).Contains("battleId=99") && !Preview(v).Contains("battleId=99"),"Ambiguous battle.");
        });
        run("SR37-12 an unconfirmed path keeps own input and fog separate and discloses no fresh endpoint",()=>
        {
            var v=Current();var target=v.Map.ExploredHexTiles[1];
            target.VisibilityState="ExploredFogged";target.DistrictName="neverShowFog";
            var u=Click(v);
            Assert(u.Contains("Own army 3699 at (0,0) on input F332") && u.Contains("OutsideLiveSight") &&
                !u.Contains("battleId") && !u.Contains("neverShowFog"),u);
            Assert(!Click(v,key:"wrong").Contains("Own army 3699"),"Mixed action.");
            v.Military.OwnArmies[0].Column=4;
            Assert(!Click(v).Contains("Own army 3699"),"Mismatched coordinates.");
        });
    }
}
