using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37SharedAndForeign(Action<string,Action> run)
    {
        run("SR37-29 a contributing city cannot manufacture the total from a partial sum or frozen rows",()=>
        {
            var v=FieldView(1);v.Settlements.Clear();v.Meta.BridgeVersion=ArenaRelease.Current;
            var parent=new EmpireWideConstructionDto{DefinitionName="Garden",ParticipationDefinitionName="JoinGarden",
                EmpireIndex=1,IsAllocated=true,ParticipantsObserved=true,Status="InConstruction",CostExact=700,InvestedExact=400,
                TileIndex=2,ParticipatingSettlementGuids=[949,951]};
            v.WondersAndProjects.EmpireWideConstructions=[parent];
            SettlementCompleteState Site(ulong id,float? rate)=>new(){SettlementGuid=id,Status="City",Name="Own"+id,
                Yields=new(){Industry=rate},IsAbleToProduce=true,ObservedConstructionQueueLength=1,
                ConstructionQueue=[new(){QueueIndex=0,ConstructionId=id+2,DefinitionName="JoinGarden",
                    Category="EmpireWideConstructionParticipation",TargetTileIndex=-1,Presentation=new(){Frozen=false}}]};
            var city=Site(949,20);var other=Site(951,60);v.Settlements.AddRange([city,other]);
            var row=city.ConstructionQueue[0];
            ConstructionQueueTiming Timing()=>ConstructionQueueTiming.For(row,city,v);
            string Report()=>EnginePanelInspector.FormatSharedConstructionParticipantsTag(v,parent);
            var ok=Timing();
            Assert(ok.ActiveCities==2 && ok.Rate==80 && ok.Turns==4 && !ok.Blocked,"Two active cities should fund this pool.");
            other.Yields.Industry=null;
            Assert(Timing().Rate==null && Timing().Turns==null && Report().Contains("missing city rate") &&
                !Report().Contains("~15t"),"A missing rate silently became zero.");
            other.Yields.Industry=60;other.CityFlags="Besieged";
            Assert(Timing().ActiveCities==1 && Timing().Rate==20 && Timing().Turns==15 && Report().Contains("PausedAt[0]"),
                "Besieged city counted as contributing.");
            other.CityFlags="None";other.ConstructionQueue[0].Presentation.Frozen=true;
            Assert(Timing().ActiveCities==1 && Timing().Rate==20,"Frozen contribution counted as active.");
            other.ConstructionQueue[0].Presentation.Frozen=false;parent.ParticipatingSettlementGuids=[951];
            Assert(Timing().ActiveCities<0 && Timing().Rate==null && Timing().Turns==null && Report().Contains("unverified"),
                "Unlisted city rejoined via its local queue.");
            parent.ParticipatingSettlementGuids=[949,951];parent.ParticipantsObserved=false;
            Assert(Timing().ActiveCities<0 && Timing().Rate==null,"An unmeasured membership was treated as complete.");
            parent.ProductionGainPerTurnExact=80;parent.RemainingTurns=7;row.Presentation.RemainingProductionTurns=6;
            Assert(Timing().Rate==80 && Timing().Turns==7 && Timing().Observation.Contains("project timer 7t") &&
                !Timing().Observation.Contains("rate estimate"),"The game timer was mislabelled as an estimate.");
            parent.Status="Freezed";
            Assert(Timing().Turns==null && Timing().Blocked,"Frozen project kept a finite ETA.");
        });
        run("SR37-24 a foreign target is a visible contact only when the map confirms the same identity",()=>
        {
            var v=FieldView(1);v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.IsAlive=true;
            var cell=v.Map.ExploredHexTiles.Single(x=>x.TileIndex==2);cell.VisibleArmyGuid=2707;
            var actor=new ArmyCompleteState{ArmyGuid=2707,OwnerEmpireIndex=2,TileIndex=2,Column=2,Row=0,
                TerritoryIndex=cell.TerritoryIndex,Name="PrivateName",State="HiddenIntention",GoToDestinationTileIndex=92,
                Units=[new(){UnitGuid=7777,DefinitionName="PrivateSquad"}]};
            v.Military.VisibleForeignArmies=[actor];
            string Query()=>EnginePanelInspector.InspectPanel(v,"military","2707");
            string common=EnginePanelInspector.InspectPanel(v,"military","999999");
            string seen=Query();
            Assert(seen.Contains("Visible foreign army targetId=2707 at (2,0)") && seen.Contains("targetArmyId") &&
                !seen.Contains("HiddenIntention") && !seen.Contains("Private") && !seen.Contains("7777") && !seen.Contains("92"),
                "The card omitted a public contact or displayed private orders.");
            cell.VisibilityState="ExploredFogged";Assert(Query()==common,"Old contact under fog.");
            cell.VisibilityState="LiveVisible";cell.VisibleArmyGuid=73;Assert(Query()==common,"Replaced contact.");
            cell.VisibleArmyGuid=2707;actor.Column=0;Assert(Query()==common,"Wrong coordinates.");
            actor.Column=2;v.Military.VisibleForeignArmies.Add(actor);Assert(Query()==common,"Duplicate contacts.");
            v.Military.VisibleForeignArmies.RemoveAt(1);v.Military.OwnArmies.Add(actor);Assert(Query()==common,"Cross-filed roster.");
            v.Military.OwnArmies.Remove(actor);v.Map.ExploredHexTiles[0].VisibleArmyGuid=2707;
            Assert(Query()==common,"A second map location referred to this contact.");
        });
    }
}
