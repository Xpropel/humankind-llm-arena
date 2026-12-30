using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCampUpgradePriceChecks(Action<string,Action> run)
    {
        EmpireCompleteHumanView View(bool later)
        {
            var v=FieldView(0);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="g";v.Meta.LoadId="l";
            v.Meta.Turn=5;v.Meta.SandboxFrame=later?757:754;v.Meta.WorldWidth=2;v.Meta.WorldHeight=1;
            v.Economy.InfluenceStock=2;v.Economy.InfluenceStockExact=2;
            v.Economy.InfluenceStockRaw=2000;v.Economy.FixedPointScale=1000;
            SettlementActionDto Quote()=>new(){ActionName="EvolveToCity",IsAvailable=!later,CurrencyType="Influence",
                Cost=later?40:0,CostExact=later?40:0,InfluenceCost=later?40:0,InfluenceCostExact=later?40:0,
                FailureFlags=later?"NotEnoughInfluence":"None"};
            v.Settlements=[
                new(){SettlementGuid=746,MainTerritoryIndex=30,TileIndex=0,Column=0,Row=0,Status=later?"City":"Camp",EvolveCityAction=Quote()},
                new(){SettlementGuid=888,MainTerritoryIndex=27,TileIndex=1,Column=1,Row=0,Status="Camp",EvolveCityAction=Quote()}];
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[
                new(){TileIndex=0,Column=0,Row=0,TerritoryIndex=30,VisibilityState="LiveVisible"},
                new(){TileIndex=1,Column=1,Row=0,TerritoryIndex=27,VisibilityState="LiveVisible"}];
            return v;
        }

        run("SR37 camp upgrade prices are alternatives and the same site may receive a new quote",()=>{
            var a=View(false);var b=View(true);
            string Recheck()=>SimulationOrderToolHandler.OtherCampPrices(a,b,746);
            foreach(var camp in a.Settlements){
                Assert(ExpansionQuote.CanEvolve(a,camp) && CampUpgradeQuote.Advice(a,camp).Contains("One upgrade can change"),
                    "Individually eligible selections were hidden or shown as independent guarantees.");
            }
            var second=b.Settlements[1];
            Assert(!ExpansionQuote.CanEvolve(b,second) && CampUpgradeQuote.Advice(b,second)=="" &&
                CampUpgradeQuote.Declined(b,second).Contains("888 at F757 | Cost 40 Influence | Stock 2") &&
                CampUpgradeQuote.Declined(b,second).Contains("No order sent") &&
                Recheck().Contains("Other camp 888 upgrade quote F754 -> F757 | Cost 0 -> 40 Influence") &&
                Recheck().Contains("Short by 38 Influence"),"Repriced camp missing from the validated outcome.");
            b.Economy.InfluenceStock=40;b.Economy.InfluenceStockExact=40;b.Economy.InfluenceStockRaw=40000;
            second.EvolveCityAction.IsAvailable=true;second.EvolveCityAction.FailureFlags="None";
            Assert(ExpansionQuote.CanEvolve(b,second) && !Recheck().Contains("Short by") &&
                Recheck().Contains("Available True"),"A legitimate follow-up order was discouraged.");
            b.Settlements[1].EvolveCityAction=a.Settlements[1].EvolveCityAction;
            Assert(Recheck()=="","Unchanged quote presented as new.");
        });
        run("SR37 unpriced or inconsistent camps cannot claim a free or repriced upgrade",()=>{
            foreach(Action<EmpireCompleteHumanView> mutate in new Action<EmpireCompleteHumanView>[]{
                v=>v.Economy.InfluenceStockRaw=0,v=>v.Meta.LoadId="",v=>v.Settlements.Add(v.Settlements[1]),
                v=>v.Settlements[1].EvolveCityAction=null!,v=>v.Settlements[1].EvolveCityAction.CostExact=null,
                v=>v.Settlements[1].EvolveCityAction.Cost=5,v=>v.Settlements[1].EvolveCityAction.InfluenceCostExact=3,
                v=>v.Settlements[1].EvolveCityAction.InfluenceCost=float.NaN,v=>v.Settlements[1].EvolveCityAction.FailureFlags="Insufficient",
                v=>v.Settlements[1].EvolveCityAction.CurrencyType="Money",v=>v.Settlements[1].EvolveCityAction.MoneyCostExact=3,
                v=>v.Settlements[1].EvolveCityAction.PopulationCost=1,v=>v.Settlements[1].EvolveCityAction.ActionName="wrong",
                v=>v.Settlements[1].Status="Evolving"}){
                var a=View(false);mutate(a);var second=a.Settlements[1];
                Assert(!ExpansionQuote.CanEvolve(a,second) && CampUpgradeQuote.Read(a,second)==null &&
                    CampUpgradeQuote.Advice(a,a.Settlements[0])=="" &&
                    SimulationOrderToolHandler.OtherCampPrices(a,View(true),746)=="","Unsupported upgrade price escaped.");
            }
            foreach(Action<EmpireCompleteHumanView> edit in new Action<EmpireCompleteHumanView>[]{
                v=>v.Meta.EmpireIndex=1,v=>v.Meta.SandboxFrame=754,v=>v.Meta.GameId="other",v=>v.Meta.Turn++,
                v=>v.Map.ExploredHexTiles[1].VisibilityState="Detected",v=>v.Settlements[1].MainTerritoryIndex=7,
                v=>v.Settlements[0].Status="Evolving",v=>v.Settlements[1].TileIndex=0,v=>v.Map.HexTilesIncluded=false}){
                var b=View(true);edit(b);
                Assert(SimulationOrderToolHandler.OtherCampPrices(View(false),b,746)=="","Unbound upgrade comparison.");
            }
        });
    }
}
