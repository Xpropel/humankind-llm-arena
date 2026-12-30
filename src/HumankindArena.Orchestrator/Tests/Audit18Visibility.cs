using System.Text.Json;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static EmpireCompleteHumanView LateMapExample()
    {
        var v=BuildBaseEra1View();
        v.Meta.NumberOfMajorEmpires=4;v.Meta.KnownFameStandings=[new(){EmpireIndex=1}];
        v.Meta.SandboxFrame=55;
        v.Map.HexTilesIncluded=true;
        v.Settlements=[new(){SettlementGuid=791,MainTerritoryIndex=8,Districts=[new(){DistrictGuid=35,TileIndex=5}]}];
        v.Map.ExploredHexTiles=[
            new(){TileIndex=3,Column=3,TerritoryIndex=6,VisibilityState="LiveVisible",VisibleDistrictGuid=33},
            new(){TileIndex=4,Column=4,TerritoryIndex=7,VisibilityState="LiveVisible",VisibleDistrictGuid=34},
            new(){TileIndex=5,Column=5,TerritoryIndex=8,VisibilityState="ExploredFogged"},
            new(){TileIndex=6,Column=6,TerritoryIndex=6,VisibilityState="ExploredFogged"}];
        v.Map.ExploredTerritories=[
            new(){TerritoryIndex=6,OwnerEmpireIndex=1,Claimed=true,SettlementGuid=900,SettlementCenterTileIndex=4,AdminCenterTileIndex=3},
            new(){TerritoryIndex=7,OwnerEmpireIndex=1,Claimed=true,SettlementGuid=900,SettlementCenterTileIndex=4,AdminCenterTileIndex=4},
            new(){TerritoryIndex=8,OwnerEmpireIndex=0,Claimed=true,SettlementGuid=791,SettlementCenterTileIndex=5,AdminCenterTileIndex=5}];
        v.LateWarTelemetry=new(){ViewerEmpireIndex=0,Turn=v.Meta.Turn,SandboxFrame=55,DistrictCombatDetails=[
            new(){TileIndex=3,DistrictGuid=33,SettlementGuid=900,IsOwnedByViewer=false,HasTrainStation=true},
            new(){TileIndex=5,DistrictGuid=35,SettlementGuid=791,IsOwnedByViewer=true,HasTrainStation=true}]};
        v.LateSocietyEconomy=new(){ViewerEmpireIndex=0,Turn=v.Meta.Turn,SandboxFrame=55,ExploredTransitLinks=[
            new(){TransitKind="PrimaryLandTransit",LeftTerritoryIndex=6,LeftEndpointTileIndex=3,RightTerritoryIndex=8,RightEndpointTileIndex=5}]};
        return v;
    }

    private static void Audit18Visibility(Action<string,Action> run)
    {
        RunForeignDistrict51Tests(run);
        run("Audit19 Map-bound district facts keep the visible district and withhold the fogged main city",()=>{
            var v=LateMapExample();var war=v.LateWarTelemetry!;
            var row=war.DistrictCombatDetails[0];
            bool Valid()=>PlayerViewBoundary.ScopedLateWar(v);
            Assert(Valid(),"Valid attached districts or fogged own districts were hidden.");
            v.Map.ExploredHexTiles[1].VisibilityState="ExploredFogged";
            var map=new LateMapVisibility(v);
            Assert(!Valid() && map.District(3,33,false,900,out var safe) && safe==null,
                "An attached district disclosed its fogged settlement.");
            row.SettlementGuid=null;
            Assert(Valid(),"The visible district should survive without its city.");
            var b=new StringBuilder();
            LateWarTelemetryPanels.AppendFullLateWarSubView(b,v,war,"fortifications");
            Assert(!b.ToString().Contains("settlementId=0") && !b.ToString().Contains("900") &&
                b.ToString().Contains("settlement unavailable"),"A fabricated settlement appeared in the panel.");
            row.SettlementGuid=900;v.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            v.Map.ExploredTerritories[1].SettlementGuid=901;Assert(!Valid(),"Mismatched main city.");
            v.Map.ExploredTerritories[1].SettlementGuid=900;v.Meta.KnownFameStandings.Clear();
            Assert(!Valid(),"Unknown owner disclosed.");
            row.SettlementGuid=null;row.IsOwnedByViewer=true;Assert(!Valid(),"Forged owner bit.");
            row.IsOwnedByViewer=false;row.DistrictGuid=34;Assert(!Valid(),"Wrong district joined.");
            row.DistrictGuid=33;v.Map.ExploredHexTiles.Add(v.Map.ExploredHexTiles[0]);Assert(!Valid(),"Duplicate tile.");
        });
        run("Audit19 Transit requires current endpoints, own territory proof and station identity",()=>{
            var v=LateMapExample();var link=v.LateSocietyEconomy!.ExploredTransitLinks[0];
            bool Valid()=>PlayerViewBoundary.ScopedLateWar(v);
            var scope=new LateMapVisibility(v);
            Assert(Valid() && scope.Matches(0,v.Meta.Turn,55) && !scope.Matches(1,v.Meta.Turn,55) &&
                !scope.Matches(0,v.Meta.Turn,56),"Foreign or stale map accepted.");
            Assert(scope.TransitTile(5) && !scope.TransitTile(6),"Own route lost or fogged path disclosed.");
            link.TransitKind="Trainline";Assert(Valid(),"Verified train line dropped.");
            v.LateWarTelemetry!.DistrictCombatDetails[0].HasTrainStation=false;Assert(!Valid(),"Phantom train station.");
            link.TransitKind="PrimaryLandTransit";v.LateWarTelemetry=null;
            Assert(Valid(),"Primary link should not require war telemetry.");
            link.LeftTerritoryIndex=7;Assert(!Valid(),"Endpoint in wrong territory.");link.LeftTerritoryIndex=6;
            v.Map.ExploredTerritories[0].AdminCenterTileIndex=6;Assert(!Valid(),"Retired endpoint.");
            v.Map.ExploredTerritories[0].AdminCenterTileIndex=3;
            v.Map.ExploredHexTiles[0].VisibilityState="Detected";Assert(!Valid(),"Detected foreign endpoint.");
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";Assert(!Valid(),"Fogged endpoint.");
            v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";v.Settlements.Clear();
            Assert(!Valid(),"No owned settlement proves the fogged endpoint.");
        });
        run("Audit19 Visible transit endpoints survive unknown paths without turning them into failed or empty routes",()=>{
            var v=LateMapExample();var links=v.LateSocietyEconomy!.ExploredTransitLinks;
            string Show()=>LateSocietyEconomyPanels.FormatTransitNetwork(v,links);
            Assert(Show().Contains("t=`3`") && Show().Contains("t=`5`") && Show().Contains("unknown path") &&
                !Show().Contains("Path=`Fail`"),"Fogged intermediate steps erased endpoints or manufactured a failure.");
            links[0].PathResultStatus="Fail";
            Assert(Show().Contains("Path=`Fail`") && !Show().Contains("unknown path"),"Native path failure was lost.");
            Assert(LateSocietyEconomyPanels.FormatTransitNetwork(v,null).Contains("unavailable") &&
                LateSocietyEconomyPanels.FormatTransitNetwork(v,[]).Contains("None"),"Unavailable graph read as empty.");
        });
        run("Audit19 A visible road cannot reveal third-party traffic, bilateral conditions or a foreign-only graph",()=>{
            var v=LateMapExample();var row=v.LateSocietyEconomy!.ExploredTransitLinks[0];
            bool Safe()=>PlayerViewBoundary.ScopedLateWar(v);
            Assert(Safe(),"A visible endpoint linked to our own settlement was lost.");
            row.NumberOfTradeRoad=0;Assert(!Safe(),"Zero global count still revealed trade.");
            v.Meta.BridgeVersion=ArenaRelease.Current;
            Assert(!LateSocietyEconomyPanels.FormatTransitNetwork(v,[row]).Contains("Roads="),"Global count surfaced in a live panel.");
            row.NumberOfTradeRoad=null;
            row.TransitConnexionFlags="AlliedEmpire";Assert(!Safe(),"Foreign connection policy disclosed.");row.TransitConnexionFlags=null;
            row.TurnNumberAtFirstActivation=0;Assert(!Safe(),"Foreign opening claim disclosed.");row.TurnNumberAtFirstActivation=null;
            row.RightEndpointTileIndex=4;row.RightTerritoryIndex=7;
            Assert(!Safe(),"Both district pins are visible, but neither belongs to this seat.");
            row.RightEndpointTileIndex=5;row.RightTerritoryIndex=8;
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=0;
            v.Map.ExploredTerritories[0].SettlementGuid=791;
            v.Settlements[0].AttachedTerritoryIndices=[6];
            v.Settlements[0].Districts.Add(new(){DistrictGuid=33,TileIndex=3});
            var owned=v.LateWarTelemetry!.DistrictCombatDetails[0];
            owned.SettlementGuid=791;owned.IsOwnedByViewer=true;
            row.TransitConnexionFlags="SameEmpire";
            Assert(Safe(),"Private domestic connection missing.");
            row.NumberOfTradeRoad=3;Assert(!Safe(),"Domestic road gave the worldwide trade count.");row.NumberOfTradeRoad=null;
            v.LateWarTelemetry!.OwnSettlementSurveillance=[new(){SettlementGuid=791,OccupiedCityTerritoryCount=0}];
            Assert(!Safe(),"Empire occupation silently copied to a city.");
        });
        run("Audit19 Compact telemetry omits position-dependent records without changing the full capture",()=>{
            var v=LateMapExample();var war=v.LateWarTelemetry!;var society=v.LateSocietyEconomy!;
            war.OwnArmyStealthDetails=[new(){ArmyGuid=601,IsDecoy=false,QueuedPathTileIndices=[3,4]}];
            war.TerritoryAirPatrols=[new(){TerritoryIndex=6,ForeignPatrollingUnitCount=2}];
            var full=JsonSerializer.Serialize(v);
            var small=LateMapVisibility.CompactWar(war);var compact=LateMapVisibility.CompactSociety(society);
            Assert(full==JsonSerializer.Serialize(v) && small.DistrictCombatDetails==null &&
                small.TerritoryAirPatrols==null && compact.ExploredTransitLinks==null &&
                small.OwnArmyStealthDetails[0].QueuedPathTileIndices==null && small.OwnArmyStealthDetails[0].IsDecoy==false,
                "A compact request mutated or exposed the original.");
            v.Map.HexTilesIncluded=false;v.Map.ExploredHexTiles.Clear();
            v.LateWarTelemetry=small;v.LateSocietyEconomy=compact;
            Assert(PlayerViewBoundary.ScopedLateWar(v),"Safe compact telemetry rejected.");
            small.OwnArmyStealthDetails[0].QueuedPathTileIndices=[3];Assert(!PlayerViewBoundary.ScopedLateWar(v),"Compact path accepted.");
            small.OwnArmyStealthDetails[0].QueuedPathTileIndices=null;
            small.DistrictCombatDetails=war.DistrictCombatDetails;Assert(!PlayerViewBoundary.ScopedLateWar(v),"Compact district accepted.");
            v.LateWarTelemetry=null;v.LateSocietyEconomy=society;
            Assert(!PlayerViewBoundary.ScopedLateWar(v),"Compact link accepted with no war telemetry.");
        });
        run("Audit19 Bilateral pages put newest turns first without removing or reordering ties",()=>{
            var entries=new List<DiplomaticLogEntryDto>{
                new(){TurnNumber=1,LogEntryType="First"},new(){TurnNumber=22,LogEntryType="NewA"},
                new(){TurnNumber=null,LogEntryType="Undated"},new(){TurnNumber=22,LogEntryType="NewB"}};
            var b=new StringBuilder();
            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(b,new(){
                DiplomaticExhaustionAndLogs=[new(){OtherEmpireIndex=2,RecentLogEntries=entries}]},2);
            string output=b.ToString();
            int Pos(string value)=>output.IndexOf(value,StringComparison.Ordinal);
            Assert(Pos("NewA")>=0 && Pos("NewA")<Pos("NewB") && Pos("NewB")<Pos("First") &&
                Pos("First")<Pos("Undated") && entries[0].TurnNumber==1 && output.Contains("4 entries"),
                "History truncated, unstable or changed in place.");
        });
        run("Audit18.02 Legacy watcher and tracker bits cannot change a panel or survive serialization",()=>{
            string Panel(string old)
            {
                var x=JsonSerializer.Deserialize<LateWarTelemetryDto>(old)!;
                string wire=JsonSerializer.Serialize(x);
                Assert(!wire.Contains("KnownEmpireIndices"),"Foreign identity array must not enter a player payload.");
                var b=new StringBuilder();
                LateWarTelemetryPanels.AppendStealthIntelAndSurveillance(b,x);
                LateWarTelemetryPanels.AppendUnitAttritionAndArmyStealth(b,x,42);
                LateWarTelemetryPanels.AppendSettlementCrisisAndFortification(b,x,10);
                return b.ToString();
            }
            const string row="""{"OwnSettlementSurveillance":[{"SettlementGuid":10,"IsManipulated":true,"WatchingKnownEmpireIndices":[1,2]}],"OwnArmyStealthDetails":[{"ArmyGuid":42,"IsWatchingCity":true,"TrackingKnownEmpireIndices":[1,2]}]}""";
            string standard=Panel(row.Replace("[1,2]","[]"));
            Assert(Panel(row)==standard && standard.Contains("Manipulated=`true`") && standard.Contains("WatchingCity=`true`") &&
                !standard.Contains("WatchedBy") && !standard.Contains("TrackedBy"),"Keep own state, conceal foreign identities and alert counts.");
        });
        run("Audit18.13 Full bilateral history, end turn, late society and cross-seat isolation",()=>{
            var v=BuildBaseEra1View();v.Meta.Turn=320;v.Meta.SandboxFrame=55;v.Meta.EmpireIndex=1;v.Meta.NumberOfMajorEmpires=4;
            v.Meta.KnownFameStandings=[new(){EmpireIndex=2}];
            v.LateSocietyEconomy=new(){ViewerEmpireIndex=1,Turn=320,SandboxFrame=55};
            var history=Enumerable.Range(1,36).Select(t=>new DiplomaticLogEntryDto{TurnNumber=t,InitiatorEmpireIndex=2,LogEntryType="DiplomaticTransaction"}).ToList();
            v.LateWarTelemetry=new(){ViewerEmpireIndex=1,Turn=320,SandboxFrame=55,
                DiplomaticExhaustionAndLogs=[new(){OtherEmpireIndex=2,RecentLogEntries=history,TimeoutEndTurn=322}]};
            bool Valid()=>PlayerViewBoundary.ScopedLateWar(v);
            var sb=new StringBuilder();
            LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sb,v.LateWarTelemetry,2);
            Assert(Valid() && sb.ToString().Contains("36 entries") && sb.ToString().Contains("TimeoutEndTurn=`322`"),"History truncated.");
            history[0].InitiatorEmpireIndex=3;Assert(!Valid(),"Hidden third party allowed.");
            history[0].InitiatorEmpireIndex=1;history[1].TurnNumber=321;Assert(!Valid(),"Future turn allowed.");
            history[1].TurnNumber=2;v.LateSocietyEconomy.SandboxFrame=54;Assert(!Valid(),"Stale society payload.");
            v.LateSocietyEconomy.SandboxFrame=55;v.LateSocietyEconomy.ViewerEmpireIndex=0;Assert(!Valid(),"Wrong society seat.");
        });
        run("Audit18.02 Reject stale late-war data and a queued path crossing fog",()=>{
            var v=BuildBaseEra1View();v.Meta.SandboxFrame=21;v.Meta.EmpireIndex=1;
            v.LateWarTelemetry=new(){ViewerEmpireIndex=1,Turn=v.Meta.Turn,SandboxFrame=21,
                OwnArmyStealthDetails=new(){new(){ArmyGuid=501,QueuedPathTileIndices=new(){1,2}}}};
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=new(){new(){TileIndex=1,Column=1,Row=0,VisibilityState="LiveVisible"},
                new(){TileIndex=2,Column=2,Row=0,VisibilityState="ExploredFogged"}};
            Assert(!PlayerViewBoundary.ScopedLateWar(v),"Fog path accepted.");
            v.Map.ExploredHexTiles[1].VisibilityState="LiveVisible";
            Assert(PlayerViewBoundary.ScopedLateWar(v),"Current path unavailable.");
            v.LateWarTelemetry.SandboxFrame=20;
            Assert(!PlayerViewBoundary.ScopedLateWar(v),"Stale telemetry accepted.");
            v.LateWarTelemetry.SandboxFrame=21;v.LateWarTelemetry.ViewerEmpireIndex=0;
            Assert(!PlayerViewBoundary.ScopedLateWar(v),"Foreign telemetry accepted.");
        });
    }
}
