using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunCatalogFundingTests(Action<string,Action> Run)
    {
        RunSameFramePurchaseTests(Run);
        static EmpireCompleteHumanView Snapshot(int frame)
        {
            var v=Batch2BaseView(2);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="test";v.Meta.LoadId="same";
            v.Meta.EmpireIndex=2;v.Meta.Turn=27;v.Meta.SandboxFrame=frame;v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=1232,Column=16,Row=16,TerritoryIndex=5,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=5,OwnerEmpireIndex=2,SettlementGuid=1350}];
            v.Economy.MoneyStock=404.707f;v.Economy.MoneyStockExact=404.707m;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=404707;
            v.Settlements=[new(){Status="City",SettlementGuid=1350,AvailableConstructions=[new(){
                DefinitionName="Extension_Base_Science",Category="ExtensionDistrict",IsAvailable=true,
                IsPositionable=true,FailureFlags="None",FullFailureFlags="None",CanAffordMoneyBuyout=false,
                UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=623,InfluenceInstantCost=0,PopulationInstantCost=0},
                BuyoutInputs=new(){SettlementStatus="City",Captured=false,BuyoutWithMoney=true,DefinitionAllowsBuyout=true,
                    MoneyOnly=false,InfluenceOnly=false}}]}];
            return v;
        }
        Run("Resources11: T27 enabled currency, money quote and native budget remain separate",()=>
        {
            var v=Snapshot(4687);
            var x=v.Settlements[0].AvailableConstructions[0];
            string Funds()=>CatalogFunding.Read(v,x,"Money");
            Assert(CatalogQuote.Currency(x,"Money")==true && CatalogQuote.Money(x)=="623" &&
                Funds()=="MoneyQuote=623 Treasury=404.707 CatalogMoneyAffordable=False" &&
                CatalogQuote.Preview(v,x).Contains(Funds()) &&
                EnginePanelInspector.FormatAvailableConstructionLegalityTag(x,v).Contains("CatalogMoneyAffordable=False"),
                "The permitted quote hid a declined budget check.");
            x.UiBuyoutPrices.TotalBuyoutWithMoneyCost=1117;x.CanAffordMoneyBuyout=null;
            Assert(Funds().Contains("MoneyQuote=1117") && Funds().Contains("Affordable=unknown"),"Guessed a budget verdict.");
            x.UiBuyoutPrices.TotalBuyoutWithMoneyCost=0;x.CanAffordMoneyBuyout=true;
            Assert(Funds().Contains("MoneyQuote=0 ") && Funds().Contains("Affordable=True"),"Zero quote lost.");
            v.Economy.MoneyStockRaw=500000;
            Assert(Funds().Contains("Treasury=unknown"),"Mismatched fixed-point stock.");
            x.FullFailureFlags="CannotBeBoughtOutWithMoney";
            Assert(Funds()=="" && !CatalogQuote.Preview(v,x).Contains("MoneyQuote"),"Forbidden amount exposed.");
        });
        Run("Resources11: a rejected catalog purchase reads only a matched later card and its exact currency",()=>
        {
            var initial=Snapshot(4687);var latest=Snapshot(4775);
            var command=new GameActionCommandDto{ActionId="c",ActionType="buyout_available_construction",
                Parameters=new(){["settlementGuid"]="1350",["tileIndex"]="1232",["currency"]="Money",
                    ["constructibleName"]="Extension_Base_Science"}};
            var result=new GameActionResultDto{ActionId="c",ActionType=command.ActionType,OrderType="OrderBuyoutAvailableConstruction",
                Succeeded=false,PostOrderResponse="Invalid",ValidationFrame=4774,ValidationStatus="Rechecked",
                ValidationReadings=[new(){Source="DepartmentOfIndustry.ValidateOrderBuyoutAvailableConstruction",Accepted=false}]};
            string Read()=>SimulationOrderToolHandler.PurchaseReadback(command,result,initial,latest,false);
            var row=latest.Settlements[0].AvailableConstructions[0];
            row.UiBuyoutPrices.TotalBuyoutWithMoneyCost=624;
            var text=Read();
            Assert(text.Contains("F4774 returned False") && text.Contains("Snapshot F4687 MoneyQuote=623") &&
                text.Contains("Later observation F4775 MoneyQuote=624") && text.Contains("CatalogMoneyAffordable=False") &&
                !text.Contains("Insufficient") && !text.Contains("InfluenceQuote"),"Conflated the price and rejection cause.");
            latest.Meta.EmpireIndex=1;Assert(!Read().Contains("MoneyQuote"),"Foreign observation.");
            latest.Meta.EmpireIndex=2;latest.Meta.SandboxFrame=4687;
            Assert(!Read().Contains("MoneyQuote"),"Stale observation.");
            latest.Meta.SandboxFrame=4775;latest.Map.ExploredTerritories[0].SettlementGuid=33;
            Assert(!Read().Contains("MoneyQuote"),"Reassigned site.");
            latest.Map.ExploredTerritories[0].SettlementGuid=1350;row.ProviderEmpireIndex=2;
            Assert(!Read().Contains("MoneyQuote"),"Changed provider.");
            row.ProviderEmpireIndex=-1;result.ActionId="different";Assert(Read()=="","Unmatched ticket.");
            result.ActionId="c";command.Parameters["review"]="other";
            Assert(!Read().Contains("MoneyQuote"),"A failed deposit match fell back to the city catalog.");
        });
    }
}
