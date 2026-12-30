using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunAttachmentChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView Side(bool after)
        {
            var v=FieldView(2);var m=v.Meta;
            m.GameId="attach";m.LoadId="test";m.BridgeVersion=ArenaRelease.Current;m.Turn=5;
            m.SandboxFrame=after?782:779;m.WorldWidth=4;m.WorldHeight=1;
            v.Economy.InfluenceStock=after?3:11;v.Economy.InfluenceStockExact=after?3:11;
            v.Economy.MoneyStock=12.75f;v.Economy.MoneyStockExact=12.75m;
            var city=new SettlementCompleteState{SettlementGuid=736,TileIndex=0,Column=0,Row=0,MainTerritoryIndex=41,
                Status="City",AttachedTerritoryIndices=after?[41,42]:[41],
                AttachableTerritories=after?[]:[new(){CampSettlementGuid=882,TerritoryIndex=42,CanAttachNow=true,
                    AttachCost=8,AttachCostExact=8,AttachCurrency="Influence",FailureFlags="None"}]};
            v.Settlements=[city];
            if(!after)v.Settlements.Add(new(){SettlementGuid=882,TileIndex=2,Column=2,Row=0,MainTerritoryIndex=42,
                Status="Camp",AttachedTerritoryIndices=[42]});
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[
                new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=41,VisibilityState="LiveVisible"},
                new(){TileIndex=2,Column=2,Row=0,TerritoryIndex=42,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[
                new(){TerritoryIndex=41,OwnerEmpireIndex=2,SettlementGuid=736,SettlementCenterTileIndex=0,
                    IsOwnedByCity=true,AdminCenterTileIndex=0,SettlementStatus="City"},
                new(){TerritoryIndex=42,OwnerEmpireIndex=2,SettlementGuid=after?736UL:882UL,SettlementCenterTileIndex=after?0:2,
                    IsOwnedByCity=after,AdminCenterTileIndex=2,SettlementStatus=after?"City":"Camp"}];
            return v;
        }
        var cmd=new GameActionCommandDto{ActionType="attach_territory_to_city",ActionId="attach",
            Parameters=new(){["citySettlementGuid"]="736",["campSettlementGuid"]="882",["territoryIndex"]="42",
                ["currency"]="Influence",["cost"]="8"}};
        var ticket=new GameActionResultDto{ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=true,
            OrderType="OrderAttachTerritoryToCity",OrderResponse="Valid",PostOrderResponse="Valid",PostOrderResponseValue=1};
        bool Ready(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>
            SimulationOrderToolHandler.AttachedSiteReady(cmd,a,b,736,882,out _);
        run("SR37 attachment waits for both membership and administrative control",()=>{
            var a=Side(false);var b=Side(true);
            Assert(Ready(a,b),"No valid attachment.");
            var (result,text)=SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,a,b);
            Assert(result==OrderOutcomeKind.Applied && text.Contains("Attachment quote F779 was 8 Influence") &&
                text.Contains("administrative center is (2,0), city center (0,0)"),"Wrong centers, time or currency.");
            foreach(Action<EmpireCompleteHumanView> change in new Action<EmpireCompleteHumanView>[]{
                x=>x.Settlements[0].AttachedTerritoryIndices=[41],x=>x.Settlements[0].AttachedTerritoryIndices=[41,43],
                x=>x.Settlements[0].AttachedTerritoryIndices.Add(42),x=>x.Settlements[0].AttachedTerritoryIndices.Add(20),
                x=>x.Settlements.Add(a.Settlements[1]),x=>x.Map.HexTilesIncluded=false,x=>x.Map.ExploredTerritories.Clear(),
                x=>x.Map.ExploredTerritories[1].OwnerEmpireIndex=1,x=>x.Map.ExploredTerritories[1].SettlementGuid=882,
                x=>x.Map.ExploredTerritories[1].IsOwnedByCity=null,x=>x.Map.ExploredTerritories[1].AdminCenterTileIndex=0,
                x=>x.Map.ExploredHexTiles[1].VisibilityState="Detected",x=>x.Meta.LoadId="other",x=>x.Meta.SandboxFrame=778}){
                var bad=Side(true);change(bad);
                Assert(!Ready(a,bad) && SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,a,bad)
                    .Outcome==OrderOutcomeKind.PendingOrUnverified,"Partial state prematurely terminated the settlement check.");
            }
            ticket.PostOrderResponseValue=2;
            Assert(SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(2,cmd,ticket,a,b)
                .Outcome==OrderOutcomeKind.PendingOrUnverified,"Wrong native order code.");
            ticket.PostOrderResponseValue=1;
        });
        run("SR37 attachment exact price cannot be borrowed from another currency, territory or offer",()=>{
            var a=Side(false);var b=Side(true);
            var offer=a.Settlements[0].AttachableTerritories.Single();
            offer.AttachCurrency="Money";Assert(!Ready(a,b),"Currency mismatch.");
            cmd.Parameters["currency"]="Money";Assert(Ready(a,b),"Money attachment lost.");
            offer.AttachCurrency="Influence";cmd.Parameters["currency"]="Influence";
            offer.AttachCostExact=7;Assert(!Ready(a,b),"Contradictory exact price.");
            offer.AttachCostExact=8;offer.CanAttachNow=false;Assert(!Ready(a,b),"Unavailable option.");
            offer.CanAttachNow=true;a.Settlements[0].AttachableTerritories.Add(offer);
            Assert(!Ready(a,b),"Repeated offer.");
        });
    }
}
