using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDepositPermissionChecks(Action<string,Action> run)
    {
        const string item="Extension_Base_Strategic01";
        EmpireCompleteHumanView Fixture()
        {
            var v=FieldView(2);
            var m=v.Meta;m.EmpireIndex=2;m.IsAlive=true;m.NumberOfMajorEmpires=4;
            m.GameId="g";m.LoadId="l";m.Turn=8;m.SandboxFrame=1448;m.SeatObservationSequence=411;
            m.BridgeVersion=ArenaRelease.Current;m.WorldWidth=76;m.WorldHeight=50;m.WorldSeed=null;
            v.EraAndCulture.CurrentEraIndex=1;v.UnavailableSections.Clear();
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){Column=45,Row=8,TileIndex=653,TerritoryIndex=40,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=40,OwnerEmpireIndex=2,SettlementGuid=1014}];
            v.Economy.InfluenceStock=12;v.Economy.InfluenceStockRaw=12000;v.Economy.InfluenceStockExact=12;
            v.Economy.FixedPointScale=1000;
            v.Settlements=[new(){SettlementGuid=1014,Status="Camp",MainTerritoryIndex=40,
                AvailableConstructions=[new(){DefinitionName=item,IsAvailable=true,IsPositionable=true,
                    ProviderEmpireIndex=-1,FailureFlags="None",FullFailureFlags="None",
                    BuyoutInputs=new(){SettlementStatus="Camp",Captured=false,MoneyOnly=false,InfluenceOnly=true,
                        DefinitionAllowsBuyout=true,DefinitionAllowsPopulation=true,BuyoutWithMoney=true,
                        BuyoutWithInfluence=true,BuyoutWithPopulation=true,BuyConstructionWithInfluence=false,
                        MoneyActionEnabledByScenario=true,MoneyActionRequiresUnlock=false,
                        InfluenceActionEnabledByScenario=true,InfluenceActionRequiresUnlock=false,
                        PopulationActionEnabledByScenario=true,PopulationActionRequiresUnlock=false}}],
                DepositDevelopmentOptions=[new(){DepositIndex=11,TileIndex=653,Column=45,Row=8,TerritoryIndex=40,
                    ResourceName="Resource01",ExtractorDefinitionName=item,AlreadyExtracted=false,
                    CatalogMatchCount=1,SimulationCatalogMatchCount=1,IsInSettlementCatalog=true,IsAvailable=true,
                    IsPlacementValid=true,ExtractionUnlocked=true,MoneyTotalExact=29,InfluenceTotalExact=8,
                    CanAffordMoney=true,CanAffordInfluence=true,CanAffordPopulation=false,CanAffordMoneyInstant=true,
                    MoneyInstantCost=0,PopulationInstantCost=0,InfluenceInstantCost=0,
                    CanBuyWithMoney=true,CanBuyWithInfluence=true,CanBuyWithPopulation=false}]}];
            return v;
        }
        Dictionary<string,string> Args(string op)=>new(){{"cityId","1014"},{"item",item},{"op",op},{"x","45"},{"y","8"}};
        string? Verify(EmpireCompleteHumanView v,string currency)
        {
            var args=Args("buyout");args["currency"]=currency;
            var (error,command)=SimulationOrderToolHandler.TranslateToBridgeCommand("purchase","develop_deposit",args,v);
            return error??SimulationOrderToolHandler.ValidateAgainstLiveState(command!,v);
        }
        EmpireCompleteHumanView Upgrade(bool later)
        {
            var v=Fixture();v.Meta.Turn=10;v.Meta.SandboxFrame=later?237:234;v.Meta.SeatObservationSequence=later?13:12;
            var town=v.Settlements[0];town.TileIndex=883;town.Column=47;town.Row=11;town.IsAbleToProduce=true;
            town.Population=1;town.ObservedConstructionQueueLength=0;town.ConstructionQueue.Clear();
            var option=town.DepositDevelopmentOptions[0];var itemRow=town.AvailableConstructions[0];
            town.Status=itemRow.BuyoutInputs.SettlementStatus=later?"City":"Camp";itemRow.BuyoutInputs.InfluenceOnly=!later;
            itemRow.ProductionCost=15;itemRow.ProductionCostExact=15;
            option.NormalizedResourceId="Strategic01";option.IsStrategic=true;
            option.FullFailureFlags=option.PlacementFailureFlags=option.FailureFlags="None";
            option.MoneyTotalExact=later?53:36;option.MoneyTotalCost=later?53:36;option.MoneyBuyoutCost=option.MoneyTotalCost;
            option.InfluenceTotalExact=later?55:9;option.InfluenceBuyoutCost=option.InfluenceTotalCost=later?55:9;
            option.CanAffordInfluence=option.CanBuyWithInfluence=!later;
            option.PopulationCost=1;option.CanBuyWithPopulation=true;option.CanAffordPopulation=true;
            v.Economy.MoneyStock=55;v.Economy.MoneyStockExact=55;v.Economy.MoneyStockRaw=55000;
            v.Economy.InfluenceStock=later?6.75f:46.75f;v.Economy.InfluenceStockExact=later?6.75m:46.75m;
            v.Economy.InfluenceStockRaw=later?6750:46750;
            v.Map.ExploredTerritories[0].SettlementStatus=town.Status;
            v.Map.ExploredTerritories[0].SettlementCenterTileIndex=883;
            var tile=v.Map.ExploredHexTiles[0];tile.ResourceDepositName="Resource01";tile.ResourceDepositIndex=11;
            tile.VisibilityState="ExploredFogged";
            DepositPurchaseChecks.Bind(option,itemRow);
            return v;
        }
        string ReadUpgrade(EmpireCompleteHumanView a,EmpireCompleteHumanView b)=>
            DepositAfterEvolution.Note(a,b,a.Settlements[0],b.Settlements[0]);
        run("SR37 camp upgrade warns before spending about individually confirmed influence quotes",()=>{
            var v=Upgrade(false);var c=v.Settlements.Single();var d=c.DepositDevelopmentOptions.Single();
            v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";
            c.EvolveCityAction=new(){ActionName="EvolveToCity",IsAvailable=true,CurrencyType="Influence",
                InfluenceCost=40,InfluenceCostExact=40,Cost=40,CostExact=40,FailureFlags="None"};
            string Tip()=>CampUpgradeQuote.DepositExpiry(v,c);
            Assert(Tip().Contains("camp 1014 at F234") && Tip().Contains("Strategic01 (45,8) 9") &&
                Tip().Contains("can remove the Influence option") && CampUpgradeQuote.Advice(v,c).EndsWith(Tip()) &&
                !CampUpgradeQuote.MenuAdvice(v).Contains("Strategic01"),"Camp quote "+Tip());
            v.Map.ExploredHexTiles[0].VisibilityState="ExploredFogged";Assert(Tip()=="","Hidden site");
            v.Map.ExploredHexTiles[0].VisibilityState="LiveVisible";d.CanAffordInfluence=false;Assert(Tip()=="","Unavailable");
            d.CanAffordInfluence=true;d.InfluenceTotalExact=10;Assert(Tip()=="","Contradictory price");d.InfluenceTotalExact=9;
            c.DepositDevelopmentOptions.Add(d);Assert(Tip()=="","Duplicate deposit");c.DepositDevelopmentOptions.RemoveAt(1);
            d.PurchaseChecks.InfluenceChannel=false;Assert(Tip()=="","Hidden channel");
        });
        run("SR37 upgrade invalidates old camp quotes and recalculates the owned site's city options",()=>{
            var a=Upgrade(false);var b=Upgrade(true);var text=ReadUpgrade(a,b);
            Assert(text==" F237 cityId=1014. Earlier camp deposit quotes expired. City options by site, each priced separately. "+
                "(45,8) Strategic01 Extension_Base_Strategic01 (explored, fogged) city_queue 15 Industry or develop_deposit 53 Money or develop_deposit 1 Population. Influence unavailable.",text);
            Assert(Verify(a,"Influence")==null && Verify(a,"Money")!=null && Verify(b,"Money")==null &&
                Verify(b,"Influence")!=null && Verify(b,"Population")==null,"menu must pass translator and validator");
            var d=b.Settlements[0].DepositDevelopmentOptions[0];d.CanAffordPopulation=null;
            Assert(!ReadUpgrade(a,b).Contains("1 Population"),"unconfirmed payment");
            d.CanAffordMoney=false;
            Assert(!ReadUpgrade(a,b).Contains("53 Money") && ReadUpgrade(a,b).Contains("15 Industry"),"independent channel");
        });
        run("SR37 upgrade does not infer options from a stale palette or an unidentified tile",()=>{
            for(int i=0;i<17;i++){
                var a=Upgrade(false);var b=Upgrade(true);var town=b.Settlements[0];
                var d=town.DepositDevelopmentOptions[0];var hex=b.Map.ExploredHexTiles[0];
                switch(i){
                    case 0:b.Meta.LoadId="other";break;
                    case 1:a.Meta.SandboxFrame=237;break;
                    case 2:b.Meta.SeatObservationSequence=12;break;
                    case 3:b.Map.ExploredTerritories[0].OwnerEmpireIndex=0;break;
                    case 4:hex.VisibilityState="Detected";break;
                    case 5:hex.ResourceDepositIndex=777;break;
                    case 6:d.PurchaseChecks!.SettlementStatus="Camp";break;
                    case 7:d.AlreadyExtracted=true;break;
                    case 8:town.DepositDevelopmentOptions.Add(d);break;
                    case 9:d.NormalizedResourceId="Strategic02";break;
                    case 10:b.Map.HexTilesIncluded=false;break;
                    case 11:town.IsAbleToProduce=false;town.CityFlags="Captured";break;
                    case 12:town.ObservedConstructionQueueLength=1;break;
                    case 13:b.UnavailableSections.Add("Map");break;
                    case 14:d.FullFailureFlags="Unknown";break;
                    case 15:d.MoneyTotalExact=12;d.IsPlacementValid=false;break;
                    case 16:town.AvailableConstructions.Add(town.AvailableConstructions[0]);break;
                }
                Assert(ReadUpgrade(a,b)=="","unbound upgrade "+i);
            }
        });
        run("SR37 deposit menu hides only blocked direct sites and refreshes after a new balance",()=>{
            var v=Fixture();v.EraAndCulture.AffinityOrientation="Farmer";
            var city=v.Settlements[0];var d=city.DepositDevelopmentOptions[0];
            DepositPurchaseChecks.Bind(d,city.AvailableConstructions[0]);
            bool Offered()=>TurnToolCatalog.EvaluateDynamicPalette(v,new HashSet<string>()).ActiveToolNames.Contains("develop_deposit");
            Assert(Offered() && ActionAvailabilityEvaluator.DirectDepositAvailable(v,city)==true,"valid Influence removed");
            d.CanAffordInfluence=false;
            Assert(!Offered() && ActionAvailabilityEvaluator.DirectDepositAvailable(v,city)==false &&
                EnginePanelInspector.FormatSettlementDepositOptionsSection(city,v).Contains("No direct buyout confirmed here"),
                "price alone advertised an actionable purchase");
            d.CanAffordInfluence=true;
            Assert(Offered(),"fresh wallet did not restore tool");
            d.AlreadyExtracted=true;
            Assert(!Offered(),"extracted site kept the tool active");
            d.AlreadyExtracted=false;
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=0;
            Assert(!Offered(),"wrong owner");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=2;
            d.PurchaseChecks=null;
            Assert(ActionAvailabilityEvaluator.DirectDepositAvailable(v,city)==null && Offered(),
                "old catalog interpreted as a denial");
        });
        run("SR37 deposit menu keeps merchant investing and other settlements independent",()=>{
            var v=Fixture();v.EraAndCulture.AffinityOrientation="Builder";
            var city=v.Settlements[0];var d=city.DepositDevelopmentOptions[0];
            DepositPurchaseChecks.Bind(d,city.AvailableConstructions[0]);
            var peer=Fixture().Settlements[0];peer.SettlementGuid=736;
            var p=peer.DepositDevelopmentOptions[0];p.TileIndex=654;p.Column=46;p.DepositIndex=14;
            DepositPurchaseChecks.Bind(p,peer.AvailableConstructions[0]);p.AlreadyExtracted=true;
            v.Settlements.Add(peer);
            var state=ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit",v);
            Assert(state.IsAvailable && ActionAvailabilityEvaluator.DirectDepositAvailable(v,peer)==false &&
                ActionAvailabilityEvaluator.DirectDepositAvailable(v,city)==true,"site borrowed a sibling permission");
            d.AlreadyExtracted=true;
            Assert(!ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit",v).IsAvailable,"no purchases");
            v.EraAndCulture.AffinityOrientation="Merchant";
            Assert(ActionAvailabilityEvaluator.EvaluateToolAvailability("develop_deposit",v).Reason!="NoCurrentDirectDepositPurchase",
                "purchase gate suppressed merchant branch");
        });
        run("SR37 deposit channels block affordable 29 Money on Camp and keep 8 Influence",()=>{
            foreach(var current in new[]{false,true})
            {
                var v=Fixture();var c=v.Settlements[0];var d=c.DepositDevelopmentOptions[0];
                if(current)DepositPurchaseChecks.Bind(d,c.AvailableConstructions[0]);
                var gate=DepositPermission.Read(c,d);
                Assert(gate.Money==false && gate.Population==false && gate.Influence==true &&
                    ActionAvailabilityEvaluator.DepositChoices(v,c,d).ToArray() is [var choice] &&
                    choice.Contains("currency=\"Influence\"") && !choice.Contains("Money"),"wrong Camp channel");
                var block=Verify(v,"Money");
                Assert(block?.Contains("DirectBuyoutChannelBlocked")==true && block.Contains("cost=8, stock=12") &&
                    block.Contains("cityId=\"1014\"") && block.Contains("x=45, y=8") && Verify(v,"Influence")==null,
                    "preflight: "+block+" / "+Verify(v,"Influence"));
                try { EditableQueueToolHandler.MakeQueuePlan(v,"queue",Args("add"),false);throw new Exception("queue accepted"); }
                catch(EditableQueueToolHandler.QueueInputException ex)
                {
                    Assert(ex.Code=="OutpostCannotRunCityQueue" && ex.Message.Contains("cost=8") &&
                        ex.Message.Contains("currency=\"Influence\""),"no recovery");
                }
            }
        });
        run("SR37 deposit channels bind raw order and menu evidence separately, keep known zero",()=>{
            var v=Fixture();var c=v.Settlements[0];var d=c.DepositDevelopmentOptions[0];
            d.MoneyTotalExact=0;
            DepositPurchaseChecks.Bind(d,c.AvailableConstructions[0]);
            Assert(d.CanBuyWithMoney==false && d.CanBuyWithInfluence==true && d.MoneyTotalExact==0 &&
                d.PurchaseChecks is {MoneyOrder:true,MoneyChannel:false,InfluenceOrder:true,InfluenceChannel:true},"contradiction");
            var old=OutpostPurchase.Review(2,8,1014,d,"Influence");
            d.PurchaseChecks!.MoneyOrder=false;
            Assert(OutpostPurchase.Review(2,8,1014,d,"Influence")!=old,"changed evidence accepted");
            var missing=Fixture().Settlements[0].DepositDevelopmentOptions[0];
            DepositPurchaseChecks.Bind(missing,null);
            Assert(missing.CanBuyWithMoney==null && missing.CanBuyWithInfluence==null &&
                missing.CanBuyWithPopulation==false,"unknown gate turned into a permission or denial");
        });
        run("SR37 deposit channels withhold stale, inaccessible and underfunded suggestions",()=>{
            for(int k=0;k<10;k++)
            {
                var v=Fixture();var c=v.Settlements[0];var d=c.DepositDevelopmentOptions[0];
                var menu=c.AvailableConstructions[0];
                switch(k)
                {
                    case 0: d.CanAffordInfluence=false;break;
                    case 1: d.SimulationCatalogMatchCount=2;break;
                    case 2: d.IsPlacementValid=false;break;
                    case 3: menu.BuyoutInputs.InfluenceActionEnabledByScenario=false;break;
                    case 4: v.Map.ExploredTerritories[0].OwnerEmpireIndex=1;break;
                    case 5: v.Map.ExploredHexTiles[0].Column=44;break;
                    case 6: c.AvailableConstructions.Add(menu);break;
                    case 7: d.CanAffordMoneyInstant=false;break;
                    case 8: menu.BuyoutInputs.SettlementStatus="City";break;
                    case 9: d.CanBuyWithInfluence=null;break;
                }
                Assert(!ActionAvailabilityEvaluator.DepositChoices(v,c,d).Any() &&
                    DepositRecovery.FromQueue(v,c,Args("add"))=="","invalid alternative "+k);
            }
            var w=Fixture();var town=w.Settlements[0];var row=town.DepositDevelopmentOptions[0];
            town.Status=town.AvailableConstructions[0].BuyoutInputs.SettlementStatus="City";
            town.AvailableConstructions[0].BuyoutInputs.InfluenceOnly=false;
            Assert(DepositPermission.Read(town,row) is {Money:true,Influence:false},"city lost Money");
            town.CityFlags="Captured";
            Assert(DepositPermission.Read(town,row).Money==false,"captured city allowed Money");
        });
    }
}
