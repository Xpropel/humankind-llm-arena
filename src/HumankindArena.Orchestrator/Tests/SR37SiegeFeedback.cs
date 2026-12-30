using HumankindArena.Contracts;
using HumankindArena.CliHost;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunSR37SiegeFeedback(Action<string,Action> run)
    {
        run("SR37-12 a siege score cannot establish whether opposing troops are still deployed",()=>
        {
            var v=TacticalView(0);var b=v.Military.ActiveBattles.Single();
            b.ViewerTurn.OwnContenderVerified=true;
            b.Report.Units.RemoveAt(1);b.BattleUnits.RemoveAt(1);
            string Emit()=>EnginePanelInspector.BattleContacts(v,b);
            Assert(Emit().Contains("Opposing units still deployed: unknown") && Emit().Contains("Siege strength") &&
                !Emit().Contains("enemy eliminated"),Emit());
            b.ViewerTurn.EmpireIndex=1;Assert(Emit()=="","Cross-seat battle.");
        });
        run("SR37-12 keep withheld paths independent of cursor policy and distinguish menu checks from approach checks",()=>
        {
            var q=new BattlePreviewRequestDto{ArmyGuid=2768,TargetArmyGuid=2707,ExpectedTurn=94,
                ExpectedGameId="sample",ExpectedLoadId="own",Approach=new(){MaxTurns=3}};
            var p=new BattlePreviewDto{UnavailableReason="ApproachUnavailable"};
            string Read()=>BattleApproachFeedback.Unconfirmed(q,p);
            string prior=Read();q.Approach.AcceptHostileAtDestination=true;
            Assert(Read()==prior && prior.Contains("AttackArmy") && prior.Contains("foreign army") &&
                !prior.Contains("2707") && !prior.Contains("acceptHostileAtDestination") && !prior.Contains("PathResultStatus"),prior);
            q.Approach.AcceptHostileAtDestination=false;Assert(Read()==prior,"Inferred a cursor setting.");
        });
        run("SR37-12 only a visible foreign formation receives map route advice about endpoint permission",()=>
        {
            var v=TacticalView(0);v.Meta.IsAlive=true;v.Meta.BridgeVersion=ArenaRelease.Current;
            v.Military.ActiveBattles.Clear();
            v.Military.OwnArmies=[new(){ArmyGuid=2768,OwnerEmpireIndex=0,Column=0,Row=0,TileIndex=0,ViewerBattleSlot=-1}];
            v.Military.VisibleForeignArmies=[new(){ArmyGuid=2707,OwnerEmpireIndex=2,Column=2,Row=0,TileIndex=2,IsInvisible=false}];
            var h=v.Map.ExploredHexTiles[2];h.VisibleArmyGuid=2707;
            string Read()=>LiveMapDatabase.FormatRoutePreview(v,v.Military.OwnArmies.Single(),2,0,
                new(){Succeeded=false,TerrainOnly=true,ViewerEmpireIndex=0,ArmyGuid=2768,OriginTileIndex=0,
                    TargetTileIndex=2,LoadId=v.Meta.LoadId,Turn=v.Meta.Turn,TotalSteps=0,UnexploredBoundaryTileIndex=-1,
                    Steps=[],StepTileIndices=[]});
            var message=Read();
            Assert(message.Contains("acceptHostileAtDestination=true") && message.Contains("including an ally") &&
                message.Contains("does not prove a path") && message.Contains("No order sent"),message);
            v.Military.VisibleForeignArmies[0].IsInvisible=true;
            Assert(!Read().Contains("acceptHostileAtDestination=true"),"Hidden army leaked.");
            v.Military.VisibleForeignArmies[0].IsInvisible=false;h.VisibilityState="ExploredFogged";
            Assert(!Read().Contains("acceptHostileAtDestination=true"),"Fog leaked.");
        });
    }
}
