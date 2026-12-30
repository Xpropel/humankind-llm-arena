using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void RunSameFramePurchaseTests(Action<string,Action> run)
    {
        // Replay the selected card, price and balance from T48/T50. Native switches and
        // resource identity were not in the archive. They are controlled inputs here.
        static EmpireCompleteHumanView Snapshot(bool deposit)
        {
            var v=Batch2BaseView(0);
            v.Meta.BridgeVersion=ArenaRelease.Current;v.Meta.GameId="game";v.Meta.LoadId="load";
            v.Meta.EmpireIndex=0;v.Meta.Turn=deposit?50:48;v.Meta.SandboxFrame=deposit?8529:8267;
            v.Meta.WorldWidth=76;v.Meta.WorldHeight=43;
            int x=deposit?34:27,y=deposit?30:26,area=deposit?35:31,tile=y*76+x;
            string name=deposit?"Extension_Base_Luxury":"Extension_Base_Science";
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=tile,Column=x,Row=y,TerritoryIndex=area,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=area,OwnerEmpireIndex=0,SettlementGuid=776}];
            v.Economy.MoneyStock=42.468f;v.Economy.MoneyStockExact=42.468m;
            v.Economy.FixedPointScale=1000;v.Economy.MoneyStockRaw=42468;
            v.Settlements=[new(){SettlementGuid=776,Status="City",Population=deposit?6:1,MainTerritoryIndex=31,
                AvailableConstructions=[new(){DefinitionName=name,IsPositionable=true,Category="ExtensionDistrict",
                    IsAvailable=true,FailureFlags="None",ProviderEmpireIndex=-1,
                    BuyoutInputs=new(){SettlementStatus="City",Captured=false,DefinitionAllowsBuyout=true,
                        BuyoutWithMoney=true,DefinitionAllowsPopulation=true,BuyoutWithPopulation=true,
                        MoneyOnly=false,InfluenceOnly=false},
                    UiBuyoutPrices=new(){TotalBuyoutWithPopulationCost=deposit?1:9,TotalBuyoutWithMoneyCost=deposit?66:1297}}]}];
            if(deposit)v.Settlements[0].DepositDevelopmentOptions=[new(){TileIndex=tile,TerritoryIndex=area,
                Column=x,Row=y,DepositIndex=14,ResourceName="Fixture",ExtractorDefinitionName=name,AlreadyExtracted=false,
                IsPlacementValid=true,CatalogMatchCount=1,SimulationCatalogMatchCount=1}];
            return v;
        }
        static (GameActionCommandDto Cmd,GameActionResultDto Res) Action(EmpireCompleteHumanView v,bool deposit)
        {
            var city=v.Settlements[0];
            string order="OrderBuyoutAvailableConstruction"+(deposit?"":"WithPopulation");
            var cmd=new GameActionCommandDto{ActionId="selected",ActionType="buyout_available_construction",
                Parameters=new(){["settlementGuid"]="776",["constructibleName"]=city.AvailableConstructions[0].DefinitionName,
                    ["currency"]=deposit?"Money":"Population",["tileIndex"]=deposit?"2314":"2003"}};
            if(deposit)cmd.Parameters["review"]=OutpostPurchase.Review(0,50,776,city.DepositDevelopmentOptions[0],"Money");
            return (cmd,new(){ActionId=cmd.ActionId,ActionType=cmd.ActionType,Succeeded=false,OrderType=order,
                OrderResponse="Invalid",PostOrderResponse="Invalid",ValidationFrame=v.Meta.SandboxFrame,ValidationStatus="Rechecked",
                ValidationReadings=[new(){Source="DepartmentOfIndustry.Validate"+order,Accepted=false},
                    new(){Source="AvailableConstruction.FailureFlags",ProviderEmpireIndex=-1,
                        Masks=[new(){EnumType="ConstructionFailureFlags",MaskHex="0x0",Names=[]}]}]});
        }
        run("Purchase50: identical rejection frames show the original population price without assigning a cause",()=>
        {
            var a=Snapshot(false);var b=Snapshot(false);
            var (cmd,res)=Action(a,false);
            string Read(bool failed=false)=>SimulationOrderToolHandler.PurchaseReadback(cmd,res,a,b,failed);
            var text=Read();
            Assert(text.Contains("Input F8267 cityId=776 (27,26)") && text.Contains("PopulationQuote=9") &&
                text.Contains("PopulationStock=1") && text.Contains("Recheck=False") && text.Contains("Catalog mask=0x0") &&
                !text.Contains("MoneyQuote") && !text.Contains("Later observation") && !text.Contains("Insufficient"),
                "A same-frame diagnostic was lost or misattributed. "+text);
            Assert(!Read(true).Contains("Quote="),"Failed refresh.");
            res.ValidationFrame++;Assert(!Read().Contains("Quote="),"Recheck on another frame.");
            res.ValidationFrame--;res.ValidationReadings[1].Accepted=true;
            Assert(!Read().Contains("Quote="),"The provider row was treated as an order verdict.");
            res.ValidationReadings[1].Accepted=null;res.ValidationReadings[1].ProviderEmpireIndex=1;
            Assert(!Read().Contains("Quote="),"Provider mismatch.");
            res.ValidationReadings[1].ProviderEmpireIndex=-1;res.ValidationReadings[0].Accepted=null;
            Assert(!Read().Contains("Quote="),"Unknown native verdict.");
            res.ValidationReadings[0].Accepted=false;b.Settlements[0].Population=2;
            Assert(!Read().Contains("Quote="),"Conflicting same-frame balances.");
            b.Settlements[0].Population=1;b.Settlements[0].AvailableConstructions[0].UiBuyoutPrices.TotalBuyoutWithPopulationCost=3;
            Assert(!Read().Contains("Quote="),"Conflicting same-frame prices.");
            b=Snapshot(false);b.Meta.EmpireIndex=3;Assert(!Read().Contains("Quote="),"Foreign receipt.");
            b=Snapshot(false);b.Meta.LoadId="next";Assert(!Read().Contains("Quote="),"Foreign load.");
            b=Snapshot(false);b.Meta.SandboxFrame++;
            Assert(Read().Contains("Later observation F8268") && Read().Contains("PopulationStock=1") &&
                !Read().Contains("Same frame"),"Later readings must remain distinguishable.");
        });
        run("Purchase50: T50 settlement catalog does not overwrite the selected deposit's unknown payment",()=>
        {
            var a=Snapshot(true);var b=Snapshot(true);
            var (cmd,res)=Action(a,true);
            string Read()=>SimulationOrderToolHandler.PurchaseReadback(cmd,res,a,b,false);
            var text=Read();
            Assert(text.Contains("Input F8529 cityId=776 (34,30)") &&
                text.Contains("Catalog MoneyQuote=66 Treasury=42.468") && text.Contains("CanBuyWithMoney=unknown") &&
                text.Contains("MoneyTotal=unknown") && !text.Contains("533") && !text.Contains(cmd.Parameters["review"]),
                "Deposit total was assigned from an unrelated price or the selected menu was hidden. "+text);
            b.Map.ExploredTerritories[0].SettlementGuid=2374;
            Assert(!Read().Contains("Quote="),"A territory reassignment retained an old price.");
            b=Snapshot(true);b.Map.ExploredHexTiles.Clear();Assert(!Read().Contains("Quote="),"Missing target.");
            b=Snapshot(true);b.Settlements[0].DepositDevelopmentOptions[0].MoneyTotalExact=66;
            Assert(!Read().Contains("Quote="),"Retargeted deposit review.");
            b=Snapshot(true);cmd.Parameters["review"]="wrong";
            Assert(!Read().Contains("Quote="),"Unverified deposit fell back to an ordinary catalog purchase.");
        });
    }
}
