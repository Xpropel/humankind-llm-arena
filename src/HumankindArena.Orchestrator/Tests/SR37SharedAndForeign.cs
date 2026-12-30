using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSR37SharedAndForeign(Action<string,Action> run)
    {
        static EmpireCompleteHumanView ContactView(int total,int rows)
        {
            var v=new EmpireCompleteHumanView
            {
                Meta=new()
                {
                    BridgeVersion="0.6.20",GameId="synthetic",LoadId="fixture",EmpireIndex=0,EmpireGuid=76,
                    Turn=35,SandboxFrame=50,SeatObservationSequence=41,CapturedAtUtc=DateTimeOffset.UnixEpoch.AddSeconds(41),
                    WorldWidth=10,WorldHeight=8,NumberOfMajorEmpires=4,IsAlive=true,FameLeaderboardEnabled=true,
                    KnownFameStandings=[new(){EmpireIndex=0,IsSelf=true,IsAlive=true},new(){EmpireIndex=2,IsAlive=true,EmpireName="Other"}]
                },
                Diplomacy=new(){GrievanceViewerEmpireIndex=0},
                Map=new()
                {
                    HexTilesIncluded=true,TotalWorldTiles=80,ExploredTileCount=1,VisibleTileCount=1,
                    ExploredTerritories=[new(){TerritoryIndex=5,Name="Coast",Claimed=true,OwnerEmpireIndex=2,
                        IsOwnedByCity=true,SettlementCenterTileIndex=-1}],
                    ExploredHexTiles=[new(){TileIndex=25,Column=5,Row=2,TerritoryIndex=5,BorderDistance=-1,
                        VisibilityState="LiveVisible",DistrictName="Extension_Base_Military",VisibleDistrictGuid=981,
                        TerrainType="TerrainType_Prairie",MovementType="Ground",NodeFlags="Stoppable"}]
                }
            };
            var army=new ArmyCompleteState{ArmyGuid=7123,OwnerEmpireIndex=2,TileIndex=25,Column=5,Row=2,
                TerritoryIndex=5,Domain="Land",UnitsTotalCount=total};
            for(int i=0;i<rows;i++)army.Units.Add(new(){DefinitionName="Warrior"});
            v.Military.VisibleForeignArmies.Add(army);
            ViewerArmyProjection.Refresh(v,0);
            return v;
        }

        run("R291 a contact on a district has a roster, a tile reading and no implied garrison count",()=>
        {
            var v=ContactView(0,0);
            var cell=v.Map.ExploredHexTiles.Single();
            string Hex()=>LiveMapDatabase.ExecuteMapHex(v,5,2,null,null,0);
            string Detail()=>EnginePanelInspector.InspectPanel(v,"military","7123");
            const string guide="Tile flags give no unit count.";
            const string noMarker="roster location only, no matching tile marker";
            // The projection can supply a unique foreign marker from the very same roster.
            Assert(cell.VisibleArmyGuid==7123,"Missing projected contact.");
            string page=Hex();
            Assert(page.Contains("Built:") && page.Contains("targetDistrictId=981") &&
                page.Contains("ForeignArmy:7123") && page.Contains(guide) && !page.Contains(noMarker) &&
                Detail().Contains("Units=unknown"),"Structure, army ID and unknown roster size must stay distinct.");
            var contact=v.Military.VisibleForeignArmies.Single();
            contact.UnitsTotalCount=1;
            contact.Units=[new(){DefinitionName="Warrior"}];
            Assert(Detail().Contains("Units=1 |") && Hex()==page,
                "A roster update must not turn the structure into another count.");
            v.Military.OwnArmies.Add(new(){ArmyGuid=7001,OwnerEmpireIndex=0,TileIndex=25,Column=5,Row=2,TerritoryIndex=5});
            cell.VisibleArmyGuid=0;
            ViewerArmyProjection.Refresh(v,0);
            Assert(cell.VisibleArmyGuid==0 && Hex().Contains("ForeignArmy:7123") && Hex().Contains(noMarker) &&
                !Hex().Contains("OwnArmy:7001") && !Detail().Contains("targetId=7123") &&
                LiveMapDatabase.VisiblePreviewChoices(v,25)=="", "A roster location cannot replace a missing marker.");
            v.Military.OwnArmies.Clear();
            cell.VisibilityState="ExploredFogged";cell.VisibleDistrictGuid=null;cell.DistrictName="";
            ViewerArmyProjection.Refresh(v,0);
            Assert(!Hex().Contains(guide) && !Hex().Contains("7123") && !Hex().Contains("981") &&
                !Detail().Contains("targetId=7123"),"A contact or district was carried through fog.");
            cell.VisibilityState="LiveVisible";
            Assert(!Hex().Contains(guide) && !Hex().Contains("7123"),"A bare tile inherited the district guide.");
        });
        run("R291 military counts agree across the opening, contact card and compact or detailed army list",()=>
        {
            var manuals=new ManualRepository();
            foreach(var (total,rows,expected,hudRow) in new (int,int,string,string)[]{
                (-1,0,"unknown","(n=unknown)"),(0,0,"unknown","(n=unknown)"),
                (-1,2,"unknown (observed=2)","(observed=2, total=unknown)"),
                (0,2,"unknown (observed=2)","(observed=2, total=unknown)"),
                (1,2,"unknown (observed=2)","(observed=2, total=unknown)"),
                (5,2,"5 (observed=2/5)","(n=5)"),(2,2,"2","(n=2)")})
            {
                var v=ContactView(total,rows);
                var a=v.Military.VisibleForeignArmies.Single();
                string hud=TurnPromptAssembler.AssembleWithReport(v,manuals,PromptBudgetPolicy.HighCapacity1M70).PromptMarkdown;
                Assert(hud.Contains(hudRow) && !hud.Contains("(n=0)") &&
                    hud.Contains(expected.StartsWith("unknown",StringComparison.Ordinal)
                        ? "foreign units total=unknown" : $"foreign units total={total}"),"Inconsistent opening count.");
                string ListRow()=>EnginePanelInspector.InspectPanel(v,"military",null).Split('\n')
                    .Single(x=>x.Contains("`targetId=7123`",StringComparison.Ordinal));
                Assert(ListRow().Contains($"Units=`{expected}`") &&
                    EnginePanelInspector.InspectPanel(v,"military","7123").Contains($"Units={expected} |"),
                    $"Detailed count mismatch for {total}/{rows}.");
                for(int i=0;i<6;i++)v.Military.OwnArmies.Add(new(){ArmyGuid=(ulong)(100+i),OwnerEmpireIndex=0,
                    TileIndex=i,Column=i,Row=0,UnitsTotalCount=1,Units=[new(){UnitGuid=(ulong)(200+i),DefinitionName="Scout"}]});
                string compact=total switch { 2=>"2",5=>"2/5",_ when rows==0=>"?",_=>"2/?" };
                Assert(ListRow().Contains($"Units={compact}, Domain=Land",StringComparison.Ordinal) &&
                    a.UnitsTotalCount==total && a.Units.Count==rows,"Compact count or source mutation.");
            }
        });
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
