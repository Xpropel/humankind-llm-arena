using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunSelectedDepositReadoutTests(Action<string,Action> run)
    {
        // F8518 facts precede annexation. F8529 has a new menu price and wallet.
        // The unknown F8529 native deposit verdict and amount stay absent.
        static EmpireCompleteHumanView Fixture(bool camp)
        {
            var v=Batch2BaseView(0);var m=v.Meta;
            m.WorldWidth=76;m.WorldHeight=43;m.WorldSeed=null;
            m.BridgeVersion=ArenaRelease.Current;m.GameId="game";m.LoadId="same";m.Turn=50;m.SandboxFrame=camp?8518:8529;
            v.Economy.Resources=[new(){Name="Luxury11",MapResourceName="Luxury11",HasAppeared=true,IsDiscovered=true}];
            v.Economy.FixedPointScale=1000;
            v.Economy.MoneyStock=camp?82.468f:42.468f;v.Economy.MoneyStockExact=camp?82.468m:42.468m;
            v.Economy.MoneyStockRaw=camp?82468:42468;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=2314,Column=34,Row=30,TerritoryIndex=35,VisibilityState="LiveVisible",
                ResourceDepositIndex=86736491,ResourceDepositName="Luxury11",TerrainType="TerrainType_Grass",NodeFlags="Stoppable"}];
            ulong owner=camp?2374UL:776UL;
            v.Map.ExploredTerritories=[new(){TerritoryIndex=35,OwnerEmpireIndex=0,SettlementGuid=owner,
                ExploredResourceDeposits=[new(){TileIndex=2314,Column=34,Row=30,TerritoryIndex=35,DepositIndex=86736491,
                    ResourceName="Luxury11",ExtractorStateKnown=true,HasExtractor=false,OwnerEmpireIndex=0}]}];
            v.Settlements=[new(){SettlementGuid=owner,Status=camp?"Camp":"City",MainTerritoryIndex=camp?35:31,
                AttachedTerritoryIndices=camp?[]:[35],Population=camp?null:6,
                DepositDevelopmentOptions=[new(){TileIndex=2314,Column=34,Row=30,TerritoryIndex=35,DepositIndex=86736491,
                    ResourceName="Luxury11",ExtractorDefinitionName="Extension_Base_Luxury",AlreadyExtracted=false,
                    CatalogMatchCount=1,SimulationCatalogMatchCount=1,IsPlacementValid=true,IsAvailable=true,
                    CanBuyWithMoney=camp?false:null,CanAffordMoney=camp?false:null,MoneyTotalExact=camp?533:null,
                    CanBuyWithInfluence=camp?true:null,CanAffordInfluence=camp?true:null,InfluenceTotalExact=camp?134:null,
                    CanBuyWithPopulation=camp?false:null,CanAffordPopulation=camp?false:null,CanAffordMoneyInstant=camp?true:null}],
                AvailableConstructions=[new(){DefinitionName="Extension_Base_Luxury",IsPositionable=true,ProviderEmpireIndex=-1,
                    BuyoutMoneyExact=camp?511:null,BuyoutInputs=new(){SettlementStatus=camp?"Camp":"City",Captured=false,
                        BuyoutWithMoney=true,DefinitionAllowsBuyout=true,MoneyOnly=false,InfluenceOnly=false},
                    UiBuyoutPrices=new(){TotalBuyoutWithMoneyCost=camp?null:66}}]}];
            return v;
        }
        run("SR37 actual luxury district identity stays distinct from the development entry",()=>{
            var v=Fixture(false);v.Meta.SeatObservationSequence=3;v.Meta.IsAlive=true;
            var city=v.Settlements.Single();var d=city.DepositDevelopmentOptions.Single();
            d.IsStrategic=false;d.AlreadyExtracted=true;d.NormalizedResourceId="Luxury11";
            d.ResourceName=v.Economy.Resources[0].MapResourceName="Resource11";
            var h=v.Map.ExploredHexTiles.Single();
            h.ResourceDepositName=d.ResourceName;h.VisibleDistrictGuid=555;
            h.DistrictName="Extension_Wondrous_Resource11";
            city.Districts=[new(){DistrictGuid=555,Column=34,Row=30,TileIndex=2314,ExtractResource=true,
                IsWondrous=true,DefinitionName=h.DistrictName,ExtractorPoiConstraint="Authorized",
                ExtractorResourceName="Luxury11",InactiveFlags="None"}];
            string Rows()=>EnginePanelInspector.FormatSettlementDepositOptionsSection(city,v)+"\n"+
                EnginePanelInspector.FormatDepositDevelopmentOptionsLines(city,v);
            var text=Rows();
            Assert(text.Split("Built=Extension_Wondrous_Resource11 (districtId=555) | Development entry=Extension_Base_Luxury").Length==3,
                "The menu overwrote the current district "+text);
            var site=city.Districts.Single();
            site.DefinitionName=h.DistrictName="Extension_ArtificialWonder_Test";
            site.ExtractorPoiConstraint="AnyLuxuryDeposit";site.ExtractorResourceName="Any";
            Assert(Rows().Contains("Built=Extension_ArtificialWonder_Test (districtId=555)"),"Generic wonder facility");
            h.VisibilityState="Detected";Assert(!Rows().Contains("Built="),"Fog");
            h.VisibilityState="LiveVisible";h.VisibleDistrictGuid=999;
            Assert(!Rows().Contains("Built="),"Stale ID");
            h.VisibleDistrictGuid=555;site.InactiveFlags="Disabled";
            Assert(!Rows().Contains("Built="),"Inactive");
            site.InactiveFlags="None";city.Districts.Add(site);
            Assert(!Rows().Contains("Built="),"Ambiguous site");
        });
        static string Read(EmpireCompleteHumanView v)=>LiveMapDatabase.ExecuteMapHex(v,34,30,null,null);
        static EmpireCompleteHumanView CityPermission()
        {
            var v=Fixture(false);var city=v.Settlements.Single();
            var d=city.DepositDevelopmentOptions.Single();var b=city.AvailableConstructions.Single().BuyoutInputs!;
            d.CanBuyWithInfluence=false;d.CanAffordInfluence=true;d.InfluenceTotalExact=71;
            d.PurchaseChecks=new(){SettlementStatus="City",Captured=false,InfluenceOrder=true,InfluenceChannel=false};
            b.BuyConstructionWithInfluence=false;b.BuyoutWithInfluence=true;
            b.InfluenceActionEnabledByScenario=true;b.InfluenceActionRequiresUnlock=false;
            return v;
        }
        const string disabled="your empire has city Influence buyout disabled";
        run("SR37 city Influence quote distinguishes a successful site check from the empire permission",()=>{
            var v=CityPermission();var city=v.Settlements.Single();var d=city.DepositDevelopmentOptions.Single();
            string text=Read(v);
            Assert(text.Contains(disabled) && text.Contains("Influence check=True affordable=True SiteTotal=71") &&
                text.Split("Influence check=")[1].Split('\n')[0].Contains("allowed=False") &&
                DepositPermission.Read(city,d).Influence==false,"disabled influence route "+text);
            d.CanAffordInfluence=false;d.PurchaseChecks!.InfluenceOrder=false;
            Assert(Read(v).Contains(disabled),"underfunded site must retain the separate empire denial");
            city.AvailableConstructions[0].BuyoutInputs!.BuyConstructionWithInfluence=true;
            Assert(!Read(v).Contains(disabled) && !DepositPermission.Read(city,d).Usable(d,"Influence"),"invented permission");
        });
        run("SR37 city Influence explanation needs the correct menu, site, status and known gates",()=>{
            for(int i=0;i<19;i++){
                var v=CityPermission();var city=v.Settlements.Single();
                var d=city.DepositDevelopmentOptions.Single();var b=city.AvailableConstructions.Single().BuyoutInputs!;
                switch(i){
                    case 0:b.BuyConstructionWithInfluence=null;break;
                    case 1:b.Captured=true;break;
                    case 2:b.DefinitionAllowsBuyout=false;break;
                    case 3:b.MoneyOnly=true;break;
                    case 4:b.BuyoutWithInfluence=false;break;
                    case 5:b.InfluenceActionEnabledByScenario=false;break;
                    case 6:b.InfluenceActionRequiresUnlock=true;break;
                    case 7:d.PurchaseChecks!.InfluenceChannel=true;break;
                    case 8:d.PurchaseChecks!.Captured=true;break;
                    case 9:d.PurchaseChecks!.SettlementStatus="Camp";break;
                    case 10:b.SettlementStatus="Relocating";break;
                    case 11:d.PurchaseChecks=null;break;
                    case 12:d.CatalogMatchCount=2;break;
                    case 13:d.SimulationCatalogMatchCount=2;break;
                    case 14:city.AvailableConstructions.Add(new(){DefinitionName="Other",BuyoutInputs=new(){BuyConstructionWithInfluence=true}});break;
                    case 15:city.AvailableConstructions.Add(city.AvailableConstructions[0]);break;
                    case 16:v.Meta.BridgeVersion="0.6.19";break;
                    case 17:v.UnavailableSections.Add("Map");break;
                    case 18:city.Status=b.SettlementStatus=d.PurchaseChecks!.SettlementStatus="Camp";break;
                }
                Assert(!Read(v).Contains(disabled),"unsupported diagnosis "+i);
            }
        });
        run("Purchase50: map_hex refresh separates the camp's site totals from a newly attached city's menu",()=>
        {
            var camp=Fixture(true);var city=Fixture(false);var start=Read(camp);var end=Read(city);
            Assert(start.Contains("Controlled deposit (34,30) T50 F8518 Camp cityId=2374 item=Extension_Base_Luxury") &&
                start.Contains("Treasury=82.468") && start.Contains("Money check=False affordable=False SiteTotal=533") &&
                start.Contains("Influence check=True affordable=True SiteTotal=134") &&
                start.Contains("MoneyAffordable=True") && !start.Contains("511") && !start.Contains("86736491"),
                "The camp quote was replaced by a component or hidden. "+start);
            Assert(end.Contains("T50 F8529 City cityId=776") && end.Contains("Treasury=42.468") &&
                end.Contains("Money check=? affordable=? SiteTotal=? CatalogTotal=66") && end.Contains("Population=6") &&
                !end.Contains("2374") && !end.Contains("533") && !end.Contains("86736491"),
                "A menu price or the previous owner was mistaken for the live site quote. "+end);
            city.Economy.MoneyStockRaw=42469;
            var option=city.Settlements[0].DepositDevelopmentOptions[0];
            option.MoneyTotalExact=0;option.CanBuyWithMoney=true;
            Assert(Read(city).Contains("Treasury=?") && Read(city).Contains("Money check=True affordable=? SiteTotal=0"),
                "A real zero or inconsistent stock was rewritten.");
            option.SimulationCatalogMatchCount=2;
            Assert(Read(city).Contains("Money check=True affordable=? SiteTotal=?") && !Read(city).Contains("CatalogTotal=66"),
                "An ambiguous provider produced a synthetic price.");
        });
        run("Purchase50: no site pricing on another selector, unknown resource or mismatched territory",()=>
        {
            var v=Fixture(false);
            bool Hidden()=>!Read(v).Contains("Controlled deposit");
            Assert(!LiveMapDatabase.ExecuteMapHex(v,null,null,null,35).Contains("Controlled deposit") &&
                !LiveMapDatabase.ExecuteMapHex(v,34,30,null,null,1).Contains("Controlled deposit"),
                "A broad selection expanded the pricing panel.");
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";
            Assert(!Hidden(),"An explored and controlled resource was dropped.");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;Assert(Hidden(),"Foreign territory.");
            v=Fixture(false);v.Economy.Resources[0].HasAppeared=false;Assert(Hidden(),"Unrevealed resource.");
            v=Fixture(false);v.Map.ExploredTerritories[0].SettlementGuid=2374;Assert(Hidden(),"Stale owner.");
            v=Fixture(false);v.Settlements[0].AttachedTerritoryIndices.Clear();Assert(Hidden(),"Unconfirmed attachment.");
            v=Fixture(false);v.Settlements[0].DepositDevelopmentOptions[0].DepositIndex++;Assert(Hidden(),"Mismatched slot.");
            v=Fixture(false);v.Map.ExploredHexTiles[0].VisibilityState="GodOmniscient";Assert(Hidden(),"Unscoped vision.");
            v=Fixture(false);v.UnavailableSections.Add("Domain3.Economy");Assert(Hidden(),"Partial view.");
        });
    }
}
