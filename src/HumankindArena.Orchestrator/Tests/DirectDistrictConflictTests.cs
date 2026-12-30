using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunDirectDistrictConflictTests(Action<string,Action> run)
    {
        run("R279 city headers separate fixed queue positions from visible rows", () =>
            Assert(R279CityQueueHeaderTests.Run(true) == 19, "Incomplete city queue checks."));
        run("R279 current buyout names, location and original quote", () =>
            Assert(R279BuyoutClarityTests.Run(true) == 39, "Incomplete purchase checks."));
        run("R279 past placements never serve as present construction state", () =>
            Assert(RunDistrictHistory279Controls() == 67, "Incomplete placement history checks."));
        run("R278 district purchases distinguish queued work from candidate sites", () =>
            Assert(RunOccupied278Controls() == 31, "Occupied site controls did not complete."));
        run("R279 a queued item must not become unique by losing a namesake mid-response", () =>
            Assert(RunQueuedName279Controls()==24,"Queued item selection checks did not complete."));
        run("R279 a fresh localized label cannot retarget a queued purchase within one response", () =>
            Assert(RunDecisionDrift279Controls()==24,"Queued label-drift checks did not complete."));
        run("R281 explicit queue positions retain the original item constraint", () =>
            Assert(RunCombinedSelection281Controls(true)==40,"Combined selector controls did not complete."));
        // T47 and T49 are the observed selections. Queue credentials, sight flags and the
        // other two queue entries are fixture controls, not reconstructed game evidence.
        static (EmpireCompleteHumanView V,GameActionCommandDto Cmd) Case(int seat,int turn,int frame,
            ulong city,string item,int x,int y,string currency)
        {
            var v=Batch2BaseView(seat);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="game";v.Meta.LoadId="load";
            v.Meta.EmpireIndex=seat;v.Meta.Turn=turn;v.Meta.SandboxFrame=frame;v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;
            int tile=y*76+x;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=tile,Column=x,Row=y,TerritoryIndex=5,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=5,OwnerEmpireIndex=seat,SettlementGuid=city}];
            v.Settlements=[new(){SettlementGuid=city,Status="City",Population=14,ObservedConstructionQueueLength=3,
                ConstructionQueue=[
                    new(){QueueIndex=0,DefinitionName="First",ConstructionId=18,TargetTileIndex=-1},
                    new(){QueueIndex=1,DefinitionName="Next",ConstructionId=20,TargetTileIndex=-1},
                    new(){QueueIndex=2,DefinitionName=item,ConstructionId=9007199254740993UL,
                        TargetTileIndex=tile,TargetColumn=x,TargetRow=y}],
                AvailableConstructions=[new(){DefinitionName=item,IsPositionable=true,AllowsBoroughExtension=false,
                    Category="ExtensionDistrict",ProviderEmpireIndex=-1,BuyoutInputs=new(){SettlementStatus="City",Captured=false,
                        DefinitionAllowsPopulation=true,BuyoutWithPopulation=true,MoneyOnly=false,InfluenceOnly=false},
                    UiBuyoutPrices=new(){TotalBuyoutWithPopulationCost=9,InfluenceInstantCost=0,MoneyCost=0}}]}];
            return (v,new(){ActionId="check",ActionType="buyout_available_construction",Parameters=new(){
                ["settlementGuid"]=city.ToString(),["constructibleName"]=item,["tileIndex"]=tile.ToString(),["currency"]=currency}});
        }
        run("Purchase50: direct district and an existing queue row share a site without selecting that row",()=>
        {
            var (v,cmd)=Case(0,47,8067,776,"Extension_Base_Money",24,23,"Population");
            string Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)??"";
            var first=Check();
            Assert(first.Contains("[DuplicateQueuedHex]") && first.Contains("F8067 cityId=776 (24,23)") &&
                first.Contains("queue [2]. Same item") && first.Contains("PopulationQuote=9") &&
                first.Contains("PopulationStock=14") && !first.Contains("9007199254740993") &&
                cmd.Parameters.Count==4 && cmd.ActionType=="buyout_available_construction",
                "The requested direct purchase was redirected, mislabeled or lost its queue evidence. "+first);
            v.Settlements[0].ConstructionQueue[2].DefinitionName="Other";
            Assert(Check().Contains("queue [2]. Different item"),"Queue occupancy is about the tile, not matching names.");
            v.Settlements[0].ConstructionQueue[2].TargetTileIndex++;
            Assert(Check()=="","A separate site was vetoed.");
        });
        run("Purchase50: incomplete, foreign or mismatched queue evidence cannot veto a direct placement",()=>
        {
            var (v,cmd)=Case(2,49,8432,732,"Extension_Base_Military",28,14,"Money");
            var city=v.Settlements[0];var item=city.AvailableConstructions[0];
            string Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(cmd,v)??"";
            Assert(Check().Contains("[DuplicateQueuedHex]") && Check().Contains("F8432 cityId=732 (28,14)"),
                "A direct money buyout skipped the occupied site check.");
            city.ObservedConstructionQueueLength=4;Assert(Check()=="","Incomplete queue.");
            city.ObservedConstructionQueueLength=3;item.AllowsBoroughExtension=null;Assert(Check()=="","Non-district.");
            item.AllowsBoroughExtension=true;item.ProviderEmpireIndex=1;Assert(Check()=="","Foreign menu provider.");
            item.ProviderEmpireIndex=-1;city.ConstructionQueue[2].TargetColumn++;Assert(Check()=="","Coordinate mismatch.");
            city.ConstructionQueue[2].TargetColumn--;city.ConstructionQueue[2].ConstructionId=18;
            Assert(Check()=="","Repeated identity.");
            city.ConstructionQueue[2].ConstructionId=21;v.Map.ExploredTerritories[0].OwnerEmpireIndex=3;
            Assert(Check().Contains("[PurchaseSite]") && !Check().Contains("queue [2]"),"Foreign site disclosed occupancy.");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;v.Meta.BridgeVersion="0.6.19";
            Assert(Check()=="","A legacy recording acquired a new veto.");
        });
    }
}
