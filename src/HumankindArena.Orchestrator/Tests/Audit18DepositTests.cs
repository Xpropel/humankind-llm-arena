using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;
public static partial class ArchitectureUnitTests
{
    private static void Audit18DepositTests(Action<string, Action> Run)
    {
        RunCatalogFundingTests(Run);
        RunPurchaseScope41Tests(Run);
        RunDirectDistrictConflictTests(Run);
        RunSelectedDepositReadoutTests(Run);
        static EmpireCompleteHumanView PurchaseCase(int frame)
        {
            var v=Batch2BaseView(2);
            v.Meta.BridgeVersion="0.6.19";v.Meta.GameId="buy";v.Meta.LoadId="own";v.Meta.Turn=17;v.Meta.EmpireIndex=2;
            v.Meta.SandboxFrame=frame;v.Meta.WorldWidth=76;v.Meta.WorldHeight=48;
            v.Map.HexTilesIncluded=true;
            v.Map.ExploredHexTiles=[new(){TileIndex=701,Column=17,Row=9,TerritoryIndex=4,VisibilityState="LiveVisible"}];
            v.Map.ExploredTerritories=[new(){TerritoryIndex=4,SettlementGuid=1350,OwnerEmpireIndex=2}];
            v.Settlements=[new(){SettlementGuid=1350,Status="City",DepositDevelopmentOptions=[
                new(){TileIndex=701,Column=17,Row=9,TerritoryIndex=4,DepositIndex=1,ExtractorDefinitionName="Extension_Base_Luxury",
                    ResourceName="Luxury12",CanBuyWithInfluence=false,CanAffordInfluence=false,CanBuyWithMoney=false,
                    CanBuyWithPopulation=true,InfluenceTotalExact=145m,MoneyTotalExact=88m,PopulationCost=1,IsPlacementValid=true}
                ]}];
            v.Economy.InfluenceStockExact=64m;v.Economy.MoneyStockExact=44.75m;
            return v;
        }
        static GameActionCommandDto Deposit(EmpireCompleteHumanView v,string currency)
        {
            var row=v.Settlements[0].DepositDevelopmentOptions[0];
            return new(){ActionId="buy",ActionType="buyout_available_construction",Parameters=new() {
                ["settlementGuid"]="1350", ["tileIndex"]="701", ["currency"]=currency,
                ["constructibleName"]=row.ExtractorDefinitionName,["review"]=OutpostPurchase.Review(2,17,1350,row,currency)}};
        }
        Run("CityOrders11: a reviewed deposit retains its selected currency and native verdict",()=>
        {
            var v=PurchaseCase(30);
            var row=v.Settlements[0].DepositDevelopmentOptions[0];
            string? Check(GameActionCommandDto order)=>SimulationOrderToolHandler.ValidateAgainstLiveState(order,v);
            var request=Deposit(v,"Influence");
            string reason=Check(request)??"";
            Assert(reason.Contains("[DepositBuyoutUnavailable]") && reason.Contains("CanBuyWithInfluence=False") &&
                reason.Contains("InfluenceTotal=145 Stock=64") && reason.Contains("No order sent") &&
                !reason.Contains("MoneyTotal") && request.Parameters["currency"]=="Influence",
                "The site-specific denial or selected quote was lost.");
            Assert(Check(Deposit(v,"Money"))?.Contains("MoneyTotal=88 Treasury=44.75")==true &&
                Check(Deposit(v,"Population"))==null,"A different currency was substituted.");
            row.CanBuyWithInfluence=null;
            Assert(Check(request)?.Contains("DepositQuoteChanged")==true && Check(Deposit(v,"Influence"))==null,
                "A changed review was accepted or an unknown permit became a refusal.");
            row.CanBuyWithInfluence=true;
            Assert(Check(Deposit(v,"Influence"))==null,"An old balance estimate replaced a native permit.");
            row.CanBuyWithInfluence=false;row.InfluenceTotalExact=0m;
            Assert(Check(Deposit(v,"Influence"))?.Contains("InfluenceTotal=0 ")==true,"Real zero lost.");
            v.Map.ExploredTerritories[0].OwnerEmpireIndex=1;
            Assert(Check(Deposit(v,"Influence"))?.Contains("PurchaseSite")==true,"Foreign site reached the quote.");
        });
        Run("CityOrders11: later purchase checks and prices require a bound ticket, current seat, site and frame",()=>
        {
            var first=PurchaseCase(30);var next=PurchaseCase(32);
            first.Settlements[0].DepositDevelopmentOptions[0].CanBuyWithInfluence=true;
            var order=Deposit(first,"Influence");
            var receipt=new GameActionResultDto{ActionId="buy",ActionType=order.ActionType,OrderType="OrderBuyoutAvailableConstruction",
                Succeeded=false,PostOrderResponse="Invalid",ValidationStatus="Rechecked",ValidationFrame=31,
                ValidationReadings=[new(){Source="DepartmentOfIndustry.ValidateOrderBuyoutAvailableConstruction",Accepted=false}]};
            string Read(bool blocked=false)=>SimulationOrderToolHandler.PurchaseReadback(order,receipt,first,next,blocked);
            string text=Read();
            Assert(text.Contains("Separate Influence check at F31 returned False") && text.Contains("Later observation F32") &&
                text.Contains("InfluenceTotal=145 Stock=64") && !text.Contains("MoneyTotal"),"Lost provenance.");
            receipt.ActionId="another";Assert(Read()=="","Unmatched ticket leaked.");
            receipt.ActionId="buy";receipt.OrderType="OrderBuyoutAvailableConstructionWithPopulation";
            Assert(Read()=="","Different currency ticket.");receipt.OrderType="OrderBuyoutAvailableConstruction";
            next.Meta.SandboxFrame=30;Assert(!Read().Contains("InfluenceTotal"),"Stale quote.");
            next.Meta.SandboxFrame=32;next.Meta.EmpireIndex=1;
            Assert(!Read().Contains("InfluenceTotal"),"Cross-seat quote.");
            next.Meta.EmpireIndex=2;next.Meta.LoadId="another";
            Assert(!Read().Contains("InfluenceTotal"),"Cross-load quote.");
            next.Meta.LoadId="own";next.Settlements[0].DepositDevelopmentOptions[0].DepositIndex++;
            Assert(!Read().Contains("InfluenceTotal"),"Replacement deposit.");
            next.Settlements[0].DepositDevelopmentOptions[0].DepositIndex--;
            Assert(!Read(true).Contains("InfluenceTotal"),"Refresh failed.");
            next.Map.ExploredHexTiles.Clear();
            Assert(!Read().Contains("InfluenceTotal"),"Missing map visibility.");
        });
        Run("CityOrders11: queue money denial shows the selected live button and exact stock",()=>
        {
            var v=PurchaseCase(60);
            v.Economy.MoneyStockExact=25.75m;
            var item=new QueuedConstructionDto{QueueIndex=0,DefinitionName="Extension_Base_Industry",
                ConstructionId=204,FailureFlags="None",BuyoutMoneyExact=9.125m,
                Presentation=new(){MoneyAllowed=true,MoneyAffordable=false,InitialPopulationAffordable=true,FailureFlags="None"}};
            v.Settlements[0].ConstructionQueue=[item];
            var order=new GameActionCommandDto{ActionId="q",ActionType="buyout_construction",Parameters=new(){
                ["currency"]="Money",["constructionIndex"]="0",["constructionId"]="204",["settlementGuid"]="1350"}};
            string? Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(order,v);
            var msg=Check()??"";
            Assert(msg.Contains("[MoneyBuyoutUnavailable]") && msg.Contains("MoneyAffordable=False") &&
                msg.Contains("Price=9.125 Treasury=25.75") && !msg.Contains("Insufficient"),"Button status was replaced by arithmetic.");
            item.Presentation.MoneyAffordable=true;
            Assert(Check()==null,"Live permission missed.");
            item.ConstructionId++;
            Assert(Check()?.Contains("BuyoutRowChanged")==true,"Queue replacement.");
            foreach(string type in new[]{"buyout_construction","buyout_available_construction"})
            {
                string? Act()=>SimulationOrderToolHandler.MapEngineActionType(type,order.Parameters);
                foreach(string c in new[]{"Population","Money","Influence"})
                {order.Parameters["currency"]=c;Assert(Act()=="BuyoutWith"+c,"Wrong currency action.");}
                order.Parameters["currency"]="bad";Assert(Act()==null,"Malformed currency defaulted.");
                order.Parameters.Remove("currency");Assert(Act()==null,"Missing currency defaulted.");
            }
        });
        Run("Audit18.10: every displayed deposit choice round-trips one native currency and the exact quote", () =>
        {
            var v=Batch2BaseView(1);
            v.Meta.BridgeVersion="0.6.17"; v.Meta.WorldWidth=76; v.Meta.WorldHeight=16;
            v.Map.HexTilesIncluded=false;
            var d=new DepositDevelopmentOptionDto { DepositIndex=0, TileIndex=77, Column=1, Row=1,
                ResourceName="SomeResource", ExtractorDefinitionName="Extractor_X", AlreadyExtracted=false,
                CanDevelopNow=true, RecommendedAction="Money|Influence", IsInSettlementCatalog=true, IsAvailable=true,
                CatalogMatchCount=1, SimulationCatalogMatchCount=1, CanBuyWithMoney=true, CanBuyWithInfluence=true,
                CanBuyWithPopulation=true, MoneyTotalExact=0m, InfluenceTotalExact=1.001m, PopulationCost=2 };
            var c=v.Settlements[0]; c.Status="City"; c.DepositDevelopmentOptions=[d];
            c.AvailableConstructions=[new(){DefinitionName="Extractor_X",IsAvailable=true,IsPositionable=true}];
            string[] Choices()=>ActionAvailabilityEvaluator.DepositChoices(v,c,d).ToArray();
            var choices=Choices();
            Assert(choices.Length==3 && choices.All(x=>!x.Contains('|') && !x.Contains("city_queue")), "Unknown placement or merged currency.");
            var all=new HashSet<string>();
            foreach(var choice in choices)
            {
                var args=Regex.Matches(choice,"""(\w+)="?([^",)]+)"?""").ToDictionary(m=>m.Groups[1].Value,m=>m.Groups[2].Value);
                var (error,command)=SimulationOrderToolHandler.TranslateToBridgeCommand("buy","develop_deposit",args,v);
                Assert(error==null && command?.ActionType=="buyout_available_construction" &&
                    command.Parameters["currency"]==args["currency"] &&
                    OutpostPurchase.Match(v,command.Parameters,out var city)==d && city==c.SettlementGuid, "Rejected displayed option: "+error);
                all.Add(args["currency"]);
                d.IsPlacementValid=true;
                Assert(OutpostPurchase.Match(v,command!.Parameters,out _)==null,"Stale quote reused.");
                d.IsPlacementValid=null;
            }
            Assert(all.SetEquals(["Influence","Money","Population"]), "Currency missing.");
            d.CanBuyWithMoney=null; d.CanBuyWithPopulation=false; d.CanAffordInfluence=false;
            Assert(Choices().Length==0, "Denied/unknown or unaffordable purchase suggested.");
            d.IsPlacementValid=true;
            Assert(Choices() is [var q] && q.StartsWith("city_queue("),"Native placement lost.");
            d.CatalogMatchCount=2;
            Assert(Choices().Length==0, "Nonunique queue item suggested.");
            d.CanBuyWithMoney=true; d.Column=2;
            Assert(Choices().Length==0, "Inconsistent tile coordinates suggested.");
        });
    }
}
